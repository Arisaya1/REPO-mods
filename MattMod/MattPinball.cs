using System;
using System.Collections.Generic;
using UnityEngine;

namespace MattMod
{
    public static class MattPinballManager
    {
        public static float ActiveTimer { get; private set; }
        public static float GraceTimer { get; private set; }

        /// <summary>True whenever the local player is protected from all damage/death due to Matt's bat.</summary>
        public static bool IsLocalPlayerProtected => ActiveTimer > 0f || GraceTimer > 0f;

        private static MattPinballBody _activeBody;

        public static void TickTimers(float dt)
        {
            if (ActiveTimer > 0f)
            {
                ActiveTimer = Mathf.Max(0f, ActiveTimer - dt);
                if (ActiveTimer <= 0f)
                {
                    GraceTimer = Mathf.Max(GraceTimer, MattConfig.PostRicochetGraceDuration.Value);
                    Plugin.Log.LogInfo($"[MattPinball] Ricochet finished. Entering {GraceTimer:F1}s landing grace protection.");
                }
            }
            else if (GraceTimer > 0f)
            {
                GraceTimer = Mathf.Max(0f, GraceTimer - dt);
            }

            // Keep local player vanilla invincibility/fall-damage timers topped off while protected
            if (IsLocalPlayerProtected)
            {
                var local = PlayerAvatar.instance;
                if (local != null)
                {
                    if (local.playerHealth != null)
                        local.playerHealth.InvincibleSet(Mathf.Max(0.5f, ActiveTimer + GraceTimer));
                    local.FallDamageResetSet(Mathf.Max(0.5f, ActiveTimer + GraceTimer));
                    if (local.tumble != null)
                        local.tumble.ImpactHurtSet(0f, 0);
                }
            }
        }

        public static void StartPinball(PlayerAvatar localPlayer, Vector3 launchDir, int sourceMattViewId, Vector3 hitPos)
        {
            if (localPlayer == null || localPlayer.tumble == null)
            {
                Plugin.Log.LogWarning("[MattPinball] StartPinball called but localPlayer or tumble is null.");
                return;
            }

            float duration = Mathf.Max(1.0f, MattConfig.RicochetDuration.Value);
            ActiveTimer = duration;
            GraceTimer = MattConfig.PostRicochetGraceDuration.Value;

            if (localPlayer.playerHealth != null)
                localPlayer.playerHealth.InvincibleSet(duration + GraceTimer);
            localPlayer.FallDamageResetSet(duration + GraceTimer + 0.5f);

            var tumble = localPlayer.tumble;
            tumble.ImpactHurtSet(0f, 0);
            tumble.TumbleRequest(true, false);
            tumble.TumbleOverrideTime(duration);
            tumble.TumbleStunTime(0f);

            // Attach MattPinballBody directly on the Rigidbody's GameObject so OnCollisionEnter fires reliably!
            GameObject rbHost = tumble.rb != null ? tumble.rb.gameObject : tumble.gameObject;
            var body = rbHost.GetComponent<MattPinballBody>();
            if (body == null)
                body = rbHost.AddComponent<MattPinballBody>();

            _activeBody = body;
            body.Begin(localPlayer, tumble, launchDir, duration, sourceMattViewId, hitPos);

            try { SemiFunc.CameraShakeImpact(10f, 0.45f); } catch { }
            Plugin.Log.LogInfo($"[MattPinball] Local player launched! duration={duration:F1}s launchDir={launchDir} initialSpeed={MattConfig.InitialLaunchSpeed.Value:F1} m/s");
        }

        public static void ResetOnLevelChange()
        {
            ActiveTimer = 0f;
            GraceTimer = 0f;
            if (_activeBody != null)
                _activeBody.ForceEnd();
            _activeBody = null;
        }

        /// <summary>
        /// Exponential momentum damage formula:
        ///   damage = Base * exp(Rate * (momentum - MinSpeed))
        /// Higher speed/momentum ramps damage exponentially!
        /// </summary>
        public static int ComputeExponentialDamage(float speed, float mass)
        {
            float minSpeed = MattConfig.MinDamageSpeed.Value;
            if (speed < minSpeed) return 0;

            float massFactor = Mathf.Clamp(mass / 1.5f, 0.8f, 2.5f);
            float momentum = speed * massFactor;
            float excess = Mathf.Max(0f, momentum - minSpeed);
            float raw = MattConfig.BaseImpactDamage.Value * Mathf.Exp(MattConfig.ExponentialDamageRate.Value * excess);
            return Mathf.Clamp(Mathf.RoundToInt(raw), 1, MattConfig.MaxImpactDamage.Value);
        }
    }

    public class MattPinballBody : MonoBehaviour
    {
        private PlayerAvatar _player;
        private PlayerTumble _tumble;
        private Rigidbody _rb;

        private bool _active;
        private float _remaining;
        private float _elapsed;
        private int _sourceMattViewId;
        private Vector3 _launchDir;
        private Vector3 _launchPos;
        private Vector3 _lastSafePos;
        private bool _launchApplied;
        private int _launchBoostTicks;
        private float _launchWaitTimer;

        private Vector3 _prevVelocity;
        private float _lowSpeedTimer;
        private float _lastBounceSfxTime;
        private int _bounceCount;

        private PhysicsMaterial _bouncyMat;
        private PhysicsMaterial[] _savedMats;
        private readonly Dictionary<int, float> _hitCooldowns = new Dictionary<int, float>();
        private readonly Collider[] _overlapBuf = new Collider[32];

        public void Begin(PlayerAvatar player, PlayerTumble tumble, Vector3 launchDir, float duration, int sourceMattViewId, Vector3 hitPos)
        {
            _player = player;
            _tumble = tumble;
            _rb = tumble.rb;
            _active = true;
            _remaining = duration;
            _elapsed = 0f;
            _sourceMattViewId = sourceMattViewId;
            _launchDir = launchDir.sqrMagnitude > 0.001f ? launchDir.normalized : Vector3.forward;
            _launchPos = hitPos;
            _lastSafePos = hitPos + Vector3.up * 0.5f;
            _launchApplied = false;
            _launchBoostTicks = 0;
            _launchWaitTimer = 0f;
            _lowSpeedTimer = 0f;
            _bounceCount = 0;
            _hitCooldowns.Clear();

            ApplyBouncyMaterial();

            // If tumble rb is already live and dynamic, launch right away
            if (_rb != null && !_rb.isKinematic && _tumble.isTumbling)
                ApplyInitialLaunch();
        }

        private void ApplyInitialLaunch()
        {
            _launchApplied = true;
            _launchBoostTicks = 2;
            float speed = MattConfig.InitialLaunchSpeed.Value;
            Vector3 vel = _launchDir * speed;
            _rb.linearVelocity = vel;
            _rb.angularVelocity = UnityEngine.Random.onUnitSphere * 24f;
            _prevVelocity = vel;
            _tumble.TumbleForce(vel * 0.5f);
            _tumble.TumbleTorque(UnityEngine.Random.onUnitSphere * 18f);
        }

        private void ApplyBouncyMaterial()
        {
            if (_tumble == null || _tumble.colliders == null) return;
            if (_bouncyMat == null)
            {
                _bouncyMat = new PhysicsMaterial("MattPinballBouncy")
                {
                    bounciness = 1.0f,
                    dynamicFriction = 0.0f,
                    staticFriction = 0.0f,
                    bounceCombine = PhysicsMaterialCombine.Maximum,
                    frictionCombine = PhysicsMaterialCombine.Minimum,
                    hideFlags = HideFlags.HideAndDontSave
                };
            }

            if (_savedMats == null || _savedMats.Length != _tumble.colliders.Length)
            {
                _savedMats = new PhysicsMaterial[_tumble.colliders.Length];
                for (int i = 0; i < _tumble.colliders.Length; i++)
                {
                    if (_tumble.colliders[i] != null)
                        _savedMats[i] = _tumble.colliders[i].sharedMaterial;
                }
            }

            for (int i = 0; i < _tumble.colliders.Length; i++)
            {
                if (_tumble.colliders[i] != null)
                    _tumble.colliders[i].sharedMaterial = _bouncyMat;
            }
        }

        private void RestoreMaterials()
        {
            if (_tumble == null || _tumble.colliders == null || _savedMats == null) return;
            int n = Mathf.Min(_tumble.colliders.Length, _savedMats.Length);
            for (int i = 0; i < n; i++)
            {
                if (_tumble.colliders[i] != null)
                    _tumble.colliders[i].sharedMaterial = _savedMats[i];
            }
            _savedMats = null;
        }

        public void ForceEnd()
        {
            if (!_active) return;
            _active = false;
            RestoreMaterials();
        }

        private void OnDestroy()
        {
            RestoreMaterials();
            if (_bouncyMat != null)
                Destroy(_bouncyMat);
        }

        private void FixedUpdate()
        {
            if (!_active) return;

            if (_player == null || _tumble == null || _player.isDisabled)
            {
                ForceEnd();
                return;
            }

            if (_rb == null) _rb = _tumble.rb;
            if (_rb == null) return;

            float dt = Time.fixedDeltaTime;
            _elapsed += dt;
            _remaining -= dt;

            // Keep tumble forced and self-damage suppressed
            _tumble.ImpactHurtSet(0f, 0);
            _tumble.DisableCustomGravity(0.15f);

            // Ensure initial launch lands once PlayerTumble activates the rigidbody
            if (!_launchApplied)
            {
                _launchWaitTimer += dt;
                if (!_rb.isKinematic && (_tumble.isTumbling || _launchWaitTimer > 0.12f))
                {
                    ApplyInitialLaunch();
                }
                else
                {
                    _tumble.TumbleRequest(true, false);
                    return;
                }
            }
            else if (_launchBoostTicks > 0)
            {
                _launchBoostTicks--;
                if (!_rb.isKinematic && _rb.linearVelocity.magnitude < MattConfig.InitialLaunchSpeed.Value * 0.6f)
                {
                    _rb.linearVelocity = _launchDir * MattConfig.InitialLaunchSpeed.Value;
                }
            }

            if (_remaining <= 0f)
            {
                EndRicochetCleanly();
                return;
            }

            // Keep player tumbling for remaining duration
            if (_tumble.tumbleOverrideTimer < _remaining)
                _tumble.TumbleOverrideTime(_remaining);

            // Light counter-gravity so pinball arcs soar off ceilings & across rooms
            _rb.AddForce(Vector3.up * 5.2f, ForceMode.Acceleration);

            // Void/pit safety rescue so you genuinely CANNOT die from being batted!
            Vector3 pos = _rb.position;
            if (pos.y < _launchPos.y - 12f)
            {
                Plugin.Log.LogInfo("[MattPinball] Void rescue triggered — bouncing player safely back into level.");
                _rb.position = _lastSafePos + Vector3.up * 1.2f;
                Vector3 rescueDir = (Vector3.up * 0.7f + UnityEngine.Random.insideUnitSphere * 0.5f).normalized;
                _rb.linearVelocity = rescueDir * MattConfig.MinBounceSpeed.Value;
                pos = _rb.position;
            }
            else if (Physics.Raycast(pos, Vector3.down, 4.5f))
            {
                _lastSafePos = pos;
            }

            Vector3 vel = _rb.linearVelocity;
            float speed = vel.magnitude;

            // Near end (last 0.35s): gently ease velocity so landing feels clean
            float minSpd = _remaining > 0.35f ? MattConfig.MinBounceSpeed.Value : MattConfig.MinBounceSpeed.Value * 0.5f;
            float maxSpd = MattConfig.MaxBounceSpeed.Value;

            if (speed > maxSpd)
            {
                vel = vel.normalized * maxSpd;
                _rb.linearVelocity = vel;
                speed = maxSpd;
            }

            // Anti-stuck kick if wedged in a tight corner/prop
            if (speed < minSpd * 0.72f)
            {
                _lowSpeedTimer += dt;
                if (_lowSpeedTimer >= 0.12f)
                {
                    _lowSpeedTimer = 0f;
                    Vector3 kickDir = (UnityEngine.Random.onUnitSphere + Vector3.up * 0.45f).normalized;
                    vel = kickDir * Mathf.Max(minSpd, _prevVelocity.magnitude);
                    _rb.linearVelocity = vel;
                    _rb.angularVelocity = UnityEngine.Random.onUnitSphere * 24f;
                    speed = vel.magnitude;
                }
            }
            else
            {
                _lowSpeedTimer = 0f;
            }

            _prevVelocity = vel;

            // High-speed hit scan for Enemies and Friendly-Fire Teammates (prevents tunneling at 30+ m/s)
            CheckProximityImpacts(pos, vel, speed);
        }

        private void OnCollisionEnter(Collision col)
        {
            if (!_active || !_launchApplied || _rb == null || col == null || col.contactCount == 0)
                return;

            // Ignore own player colliders
            if (IsOwnCollider(col.collider)) return;

            float impactSpeed = Mathf.Max(_prevVelocity.magnitude, col.relativeVelocity.magnitude);

            // Check if we struck an enemy or teammate directly
            bool hitLiving = TryDamageFromCollider(col.collider, col.GetContact(0).point, impactSpeed);

            // Compute average contact normal
            Vector3 avgNormal = Vector3.zero;
            for (int i = 0; i < col.contactCount; i++)
                avgNormal += col.GetContact(i).normal;
            if (avgNormal.sqrMagnitude < 0.0001f)
                avgNormal = Vector3.up;
            else
                avgNormal.Normalize();

            // Reflect incoming velocity off surface normal
            Vector3 incoming = _prevVelocity.sqrMagnitude > 0.5f ? _prevVelocity.normalized : -avgNormal;
            Vector3 reflected = Vector3.Reflect(incoming, avgNormal);

            // Ensure reflection moves away from the surface
            if (Vector3.Dot(reflected, avgNormal) < 0.15f)
                reflected = (reflected + avgNormal * 0.75f).normalized;

            // Add chaotic pinball scatter so you bounce into crazy places!
            Quaternion scatter = Quaternion.Euler(
                UnityEngine.Random.Range(-15f, 15f),
                UnityEngine.Random.Range(-18f, 18f),
                UnityEngine.Random.Range(-12f, 12f));
            reflected = (scatter * reflected).normalized;

            // Give floor hits generous upward loft so you ricochet off ceilings & upper walls
            if (avgNormal.y > 0.55f && reflected.y < 0.35f)
            {
                reflected.y = UnityEngine.Random.Range(0.38f, 0.72f);
                reflected.Normalize();
            }

            // Build momentum on every ricochet (clamped cleanly)
            float minSpd = MattConfig.MinBounceSpeed.Value;
            float maxSpd = MattConfig.MaxBounceSpeed.Value;
            float boost = _remaining > 0.4f ? MattConfig.BounceSpeedMultiplier.Value : 0.85f;
            float newSpeed = Mathf.Clamp(Mathf.Max(impactSpeed, minSpd) * boost, minSpd, maxSpd);

            _rb.linearVelocity = reflected * newSpeed;
            _rb.angularVelocity = UnityEngine.Random.onUnitSphere * Mathf.Clamp(newSpeed * 1.1f, 14f, 34f);
            _prevVelocity = _rb.linearVelocity;
            _bounceCount++;

            // Networked ricochet BOING SFX + screen punch
            if (!hitLiving && Time.time - _lastBounceSfxTime >= 0.075f)
            {
                _lastBounceSfxTime = Time.time;
                float pitch = Mathf.Clamp(0.85f + (newSpeed / maxSpd) * 0.75f + UnityEngine.Random.Range(-0.06f, 0.06f), 0.75f, 1.75f);
                MattNetwork.SendPinballSfx(MattNetwork.SFX_RICOCHET, col.GetContact(0).point, pitch);
                try { SemiFunc.CameraShakeImpact(Mathf.Clamp(newSpeed * 0.18f, 1.5f, 6f), 0.12f); } catch { }
            }
        }

        private void CheckProximityImpacts(Vector3 pos, Vector3 vel, float speed)
        {
            if (speed < MattConfig.MinDamageSpeed.Value) return;

            // 1. Overlap sphere for Enemies & Physics bodies
            int hitCount = Physics.OverlapSphereNonAlloc(pos, 0.9f, _overlapBuf);
            for (int i = 0; i < hitCount; i++)
            {
                var c = _overlapBuf[i];
                if (c == null || IsOwnCollider(c)) continue;
                TryDamageFromCollider(c, pos, speed);
            }

            // 2. Direct player proximity check for Friendly Fire (catches standing/crouching teammates cleanly)
            if (MattConfig.FriendlyFireEnabled.Value)
            {
                var players = SemiFunc.PlayerGetAll();
                if (players != null)
                {
                    foreach (var other in players)
                    {
                        if (other == null || other == _player || other.isDisabled) continue;
                        Vector3 otherPos = GetPlayerCenter(other);

                        if ((otherPos - pos).sqrMagnitude <= 1.25f * 1.25f)
                        {
                            TryDamageTeammate(other, otherPos, vel, speed);
                        }
                    }
                }
            }
        }

        // Null-safe world position for another player (remote avatars may lack playerTransform / tumble.rb).
        private static Vector3 GetPlayerCenter(PlayerAvatar p)
        {
            if (p.isTumbling && p.tumble != null && p.tumble.rb != null)
                return p.tumble.rb.position;
            Transform t = p.playerTransform != null ? p.playerTransform : p.transform;
            return t.position + Vector3.up * 0.7f;
        }

        private bool TryDamageFromCollider(Collider col, Vector3 hitPos, float speed)
        {
            if (speed < MattConfig.MinDamageSpeed.Value) return false;

            // Check Enemy
            var ep = col.GetComponentInParent<EnemyParent>();
            if (ep != null && ep.Enemy != null)
            {
                return TryDamageEnemy(ep.Enemy, hitPos, _prevVelocity, speed);
            }

            // Check other Player (Friendly Fire)
            if (MattConfig.FriendlyFireEnabled.Value)
            {
                var otherPlayer = col.GetComponentInParent<PlayerAvatar>();
                if (otherPlayer == null)
                {
                    var otherTumble = col.GetComponentInParent<PlayerTumble>();
                    if (otherTumble != null) otherPlayer = otherTumble.playerAvatar;
                }
                if (otherPlayer != null && otherPlayer != _player && !otherPlayer.isDisabled)
                {
                    return TryDamageTeammate(otherPlayer, hitPos, _prevVelocity, speed);
                }
            }

            return false;
        }

        private bool TryDamageEnemy(Enemy enemy, Vector3 hitPos, Vector3 vel, float speed)
        {
            if (enemy == null || enemy.Health == null || enemy.Health.dead) return false;

            int enemyViewId = enemy.PhotonView != null ? enemy.PhotonView.ViewID : 0;
            // Don't hit the Matt who just batted you on frame 0; after 0.7s ricocheting back into him is fair game!
            if (enemyViewId != 0 && enemyViewId == _sourceMattViewId && _elapsed < 0.7f)
                return false;

            int key = enemy.GetInstanceID();
            if (_hitCooldowns.TryGetValue(key, out float readyAt) && Time.time < readyAt)
                return false;
            _hitCooldowns[key] = Time.time + 0.35f;

            float mass = _rb != null ? _rb.mass : 1.5f;
            int dmg = MattPinballManager.ComputeExponentialDamage(speed, mass);
            if (dmg <= 0) return false;

            Vector3 hitDir = vel.sqrMagnitude > 0.1f ? vel.normalized : (enemy.transform.position - transform.position).normalized;
            Plugin.Log.LogInfo($"[MattPinball] Slammed enemy '{enemy.EnemyParent?.enemyName ?? enemy.name}' at {speed:F1} m/s (mass={mass:F1}) -> {dmg} exponential dmg!");

            if (enemyViewId != 0)
            {
                MattNetwork.SendPinballEnemyHit(enemyViewId, dmg, hitDir, speed, hitPos);
            }
            else if (SemiFunc.IsMasterClientOrSingleplayer())
            {
                enemy.Health.Hurt(dmg, hitDir);
                MattNetwork.SendPinballSfx(MattNetwork.SFX_SLAM, hitPos, 1.0f);
            }

            try { SemiFunc.CameraShakeImpact(Mathf.Clamp(speed * 0.3f, 3f, 10f), 0.2f); } catch { }
            return true;
        }

        private bool TryDamageTeammate(PlayerAvatar victim, Vector3 hitPos, Vector3 vel, float speed)
        {
            if (victim == null || victim == _player || victim.isDisabled || victim.photonView == null)
                return false;

            int key = victim.GetInstanceID();
            if (_hitCooldowns.TryGetValue(key, out float readyAt) && Time.time < readyAt)
                return false;
            _hitCooldowns[key] = Time.time + 0.45f;

            float mass = _rb != null ? _rb.mass : 1.5f;
            int baseDmg = MattPinballManager.ComputeExponentialDamage(speed, mass);
            int ffDmg = Mathf.Clamp(Mathf.RoundToInt(baseDmg * MattConfig.FriendlyFireMultiplier.Value), 1, MattConfig.MaxImpactDamage.Value);
            if (ffDmg <= 0) return false;

            Vector3 hitDir = vel.sqrMagnitude > 0.1f ? vel.normalized : (GetPlayerCenter(victim) - transform.position).normalized;
            int myViewId = _player != null && _player.photonView != null ? _player.photonView.ViewID : 0;

            Plugin.Log.LogInfo($"[MattPinball] FRIENDLY FIRE! Slammed '{victim.playerName}' at {speed:F1} m/s -> {ffDmg} exponential dmg!");
            MattNetwork.SendFriendlyFireHit(myViewId, victim.photonView.ViewID, ffDmg, hitDir, speed, hitPos);

            try { SemiFunc.CameraShakeImpact(Mathf.Clamp(speed * 0.3f, 3f, 10f), 0.22f); } catch { }
            return true;
        }

        private bool IsOwnCollider(Collider col)
        {
            if (col == null) return true;
            if (_tumble != null && col.transform.IsChildOf(_tumble.transform)) return true;
            if (_player != null && col.transform.IsChildOf(_player.transform)) return true;
            return false;
        }

        private void EndRicochetCleanly()
        {
            _active = false;
            RestoreMaterials();

            if (_rb != null && !_rb.isKinematic)
            {
                _rb.linearVelocity *= 0.25f;
                _rb.angularVelocity *= 0.25f;
            }
            if (_tumble != null)
            {
                _tumble.ImpactHurtSet(0f, 0);
                _tumble.TumbleOverrideTime(0.15f);
            }
            Plugin.Log.LogInfo($"[MattPinball] Pinball ride complete after {_bounceCount} bounces!");
        }
    }
}
