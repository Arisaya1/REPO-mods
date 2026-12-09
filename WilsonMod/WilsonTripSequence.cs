using System;
using System.Collections;
using UnityEngine;

namespace WilsonMod
{
    /// <summary>
    /// Runs on the victim's own client when the local player walks into Wilson:
    ///   1. Forces the player into the game's Q-tumble physics ball state.
    ///   2. Launches them upward and away with spin so Wilson knocks them around (non-lethal).
    ///   3. On ground impact, protects the player from lethal impact/explosion damage, spawns a
    ///      harmless comedic explosion + knockback, and broadcasts the echoing 3D reverb
    ///      "I'm sorry Wilson!" audio to every player in the lobby.
    /// </summary>
    internal class WilsonTripSequence : MonoBehaviour
    {
        internal static bool IsActive { get; private set; }

        private WilsonBrain _wilson;
        private Vector3 _wilsonPos;

        internal static void Begin(WilsonBrain wilson, Vector3 wilsonPos)
        {
            if (IsActive)
                return;

            PlayerAvatar me = PlayerAvatar.instance;
            if (me == null || me.isDisabled || me.tumble == null)
                return;
            if (me.playerHealth != null && me.playerHealth.health <= 0)
                return;

            IsActive = true;
            var go = new GameObject("WilsonTripSequence");
            DontDestroyOnLoad(go);
            WilsonTripSequence seq = go.AddComponent<WilsonTripSequence>();
            seq._wilson = wilson;
            seq._wilsonPos = wilsonPos;
        }

        private IEnumerator Start()
        {
            GroundImpactWatcher watcher = null;
            try
            {
                PlayerAvatar me = PlayerAvatar.instance;
                PlayerTumble tumble = me != null ? me.tumble : null;
                if (me == null || tumble == null)
                    yield break;

                WilsonPlugin.Log.LogInfo("Local player tripped on Wilson! Launching into non-lethal tumble.");

                // Notify Wilson so he immediately wanders off to another part of the map.
                if (_wilson != null)
                    _wilson.NotifyPlayerTripped();

                // Protect player from taking lethal fall/impact damage while Wilson knocks them around.
                if (me.playerHealth != null)
                {
                    try { me.playerHealth.InvincibleSet(4.5f); } catch { }
                }

                // 1. Put player into the Q-tumble physics state.
                tumble.TumbleRequest(true, false);
                tumble.TumbleOverrideTime(2.6f);

                for (float t = 0f; t < 0.5f && !tumble.isTumbling; t += Time.deltaTime)
                    yield return null;
                yield return new WaitForFixedUpdate();

                if (me == null || tumble == null)
                    yield break;

                // 2. Launch upward & away from Wilson with chaotic tumble spin.
                Vector3 playerPos = BodyPos(tumble, me);
                Vector3 horiz = playerPos - _wilsonPos;
                horiz.y = 0f;
                if (horiz.sqrMagnitude < 0.01f)
                {
                    Camera cam = SemiFunc.MainCamera();
                    horiz = cam != null ? cam.transform.forward : Vector3.forward;
                    horiz.y = 0f;
                }
                if (horiz.sqrMagnitude < 0.01f)
                    horiz = Vector3.forward;
                horiz.Normalize();

                Vector3 launchDir = (horiz * WilsonPlugin.LaunchForwardRatio.Value + Vector3.up * WilsonPlugin.LaunchUpRatio.Value).normalized;
                float force = WilsonPlugin.LaunchForce.Value;

                tumble.TumbleForce(launchDir * force);
                tumble.TumbleTorque(UnityEngine.Random.onUnitSphere * force * 0.8f);
                try { SemiFunc.CameraShake(3.5f, 0.35f); } catch { }

                // 3. Watch for the player landing on the ground.
                float launchTime = Time.time;
                float armTime = launchTime + 0.30f;

                if (tumble.rb != null)
                {
                    watcher = tumble.rb.gameObject.AddComponent<GroundImpactWatcher>();
                    watcher.ArmTime = armTime;
                }

                bool grounded = false;
                Vector3 impactPos = BodyPos(tumble, me);
                float maxFlightSeconds = 3.5f;

                while (Time.time - launchTime < maxFlightSeconds)
                {
                    yield return new WaitForFixedUpdate();

                    if (me == null || tumble == null)
                        break;

                    impactPos = BodyPos(tumble, me);

                    if (me.isDisabled || (me.playerHealth != null && me.playerHealth.health <= 0))
                    {
                        grounded = true;
                        break;
                    }

                    float elapsed = Time.time - launchTime;
                    if (elapsed < 0.30f)
                        continue;

                    // Check 1: Direct physics collision with floor/ground surface on tumble.rb.
                    if (watcher != null && watcher.HitGround)
                    {
                        impactPos = watcher.ImpactPoint != Vector3.zero ? watcher.ImpactPoint : impactPos;
                        WilsonPlugin.Log.LogInfo($"Non-lethal ground impact detected via collision after {elapsed:F2}s at {impactPos}.");
                        grounded = true;
                        break;
                    }

                    // Check 2: Descending/landed raycast fallback.
                    if (elapsed >= 0.40f && tumble.rb != null && tumble.rb.linearVelocity.y <= 0.6f)
                    {
                        if (HasGroundBelow(impactPos, out Vector3 floorHit))
                        {
                            if (tumble.rb.linearVelocity.y <= 0.1f || elapsed >= 0.70f)
                            {
                                impactPos = floorHit + Vector3.up * 0.25f;
                                WilsonPlugin.Log.LogInfo($"Non-lethal ground impact detected via floor check after {elapsed:F2}s at {impactPos}.");
                                grounded = true;
                                break;
                            }
                        }
                    }
                }

                if (!grounded)
                    WilsonPlugin.Log.LogInfo("Ground impact fallback timeout reached; triggering non-lethal boom.");

                // 4. Non-lethal landing bounce + harmless comedic explosion + echoing 3D reverb sound!
                TriggerNonLethalBoom(me, tumble, impactPos);
            }
            finally
            {
                if (watcher != null)
                    Destroy(watcher);
                IsActive = false;
                Destroy(gameObject);
            }
        }

        private void TriggerNonLethalBoom(PlayerAvatar me, PlayerTumble tumble, Vector3 impactPos)
        {
            // Keep player protected from any explosion/physics impact damage — Wilson never kills you.
            if (me != null && me.playerHealth != null)
            {
                try { me.playerHealth.InvincibleSet(2.0f); } catch { }
            }

            // Extra playful tumble pop on landing so you bounce around before getting up.
            if (tumble != null && tumble.isTumbling)
            {
                try
                {
                    Vector3 bounce = (UnityEngine.Random.onUnitSphere * 0.6f + Vector3.up * 0.8f).normalized;
                    tumble.TumbleForce(bounce * (WilsonPlugin.LaunchForce.Value * 0.45f));
                    tumble.TumbleTorque(UnityEngine.Random.onUnitSphere * 12f);
                }
                catch { }
            }

            // Broadcast harmless explosion + echoing 3D reverb "I'm sorry Wilson!" to every client.
            if (_wilson != null)
            {
                _wilson.TriggerExplosionAndSound(impactPos);
            }
            else
            {
                WilsonExplosion.Spawn(impactPos, dealSplashDamage: false);
                ModAudio.PlayEchoReverb(WilsonPlugin.SorryWilsonClip, impactPos, WilsonPlugin.SoundVolume.Value, WilsonPlugin.SoundRange.Value);
            }
        }

        private static Vector3 BodyPos(PlayerTumble tumble, PlayerAvatar me)
        {
            if (tumble != null && tumble.rb != null)
                return tumble.rb.position;
            if (me != null && me.playerTransform != null)
                return me.playerTransform.position + Vector3.up * 0.5f;
            return me != null ? me.transform.position + Vector3.up * 0.5f : Vector3.zero;
        }

        private static bool HasGroundBelow(Vector3 pos, out Vector3 hitPoint)
        {
            hitPoint = pos;
            RaycastHit[] hits = Physics.SphereCastAll(pos + Vector3.up * 0.15f, 0.2f, Vector3.down, 0.55f, ~0, QueryTriggerInteraction.Ignore);
            float closest = float.MaxValue;
            bool found = false;
            foreach (RaycastHit h in hits)
            {
                if (h.collider == null)
                    continue;
                if (h.collider.GetComponentInParent<PlayerAvatar>() != null)
                    continue;
                if (h.collider.GetComponentInParent<PlayerTumble>() != null)
                    continue;
                if (h.collider.GetComponentInParent<WilsonBrain>() != null)
                    continue;
                if (h.normal.y < 0.45f)
                    continue;
                if (h.distance < closest)
                {
                    closest = h.distance;
                    hitPoint = h.point;
                    found = true;
                }
            }
            return found;
        }

        private class GroundImpactWatcher : MonoBehaviour
        {
            internal float ArmTime;
            internal bool HitGround;
            internal Vector3 ImpactPoint;

            private void OnCollisionEnter(Collision collision) { Check(collision); }
            private void OnCollisionStay(Collision collision) { Check(collision); }

            private void Check(Collision collision)
            {
                if (HitGround || Time.time < ArmTime || collision == null || collision.collider == null)
                    return;
                if (collision.collider.GetComponentInParent<PlayerAvatar>() != null)
                    return;
                if (collision.collider.GetComponentInParent<PlayerTumble>() != null)
                    return;
                if (collision.collider.GetComponentInParent<WilsonBrain>() != null)
                    return;

                int count = collision.contactCount;
                for (int i = 0; i < count; i++)
                {
                    ContactPoint cp = collision.GetContact(i);
                    if (cp.normal.y > 0.45f)
                    {
                        HitGround = true;
                        ImpactPoint = cp.point;
                        return;
                    }
                }
            }
        }
    }
}
