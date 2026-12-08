using System.Collections.Generic;
using HarmonyLib;
using Photon.Pun;
using UnityEngine;
using UnityEngine.AI;

namespace CowMod
{
    /// <summary>
    /// The cow's behaviour, riding on a vanilla Animal enemy. The game moves the physical body,
    /// syncs it, and handles grabbing / slamming / weapons / stuns / death. The host runs this brain:
    ///   Roam  - grazes slowly between level points
    ///   Flee  - bolts away from nearby players, and after being grabbed or hurt
    ///   Chase - once the rampage starts: hunts the nearest player and bites
    /// Every client: keeps the vanilla model hidden, plays the moos, flashes red when hurt.
    /// </summary>
    public class CowBrain : MonoBehaviour
    {
        internal static readonly List<CowBrain> All = new List<CowBrain>();
        internal static readonly HashSet<EnemyAnimal> Animals = new HashSet<EnemyAnimal>();
        internal static readonly HashSet<EnemyHealth> Healths = new HashSet<EnemyHealth>();

        private enum State { Roam, Flee, Chase }

        internal Enemy enemy;
        internal EnemyParent parent;
        internal EnemyHealth health;
        private EnemyRigidbody _body;
        private EnemyNavMeshAgent _agent;
        private EnemyAnimal _animal;
        private PhotonView _view;
        private Material _material;
        private readonly List<Renderer> _vanillaRenderers = new List<Renderer>();

        private State _state = State.Roam;
        private bool _wasSpawned;
        private bool _wasDead;
        private int _lastHealth = -1;
        private float _healthSetAt = -1f;

        private float _repath;
        private float _roamWait;
        private bool _hasRoamTarget;
        private Vector3 _roamTarget;
        private float _spookUntil;
        private float _calmTimer;
        private float _attackCooldown;
        private float _stuckCheck;
        private Vector3 _stuckPos;
        private float _stuckSeconds;
        private float _nextMoo;
        private float _flash;
        private float _deathTime;

        internal bool IsHost { get { return SemiFunc.IsMasterClientOrSingleplayer(); } }
        internal bool Alive { get { return parent != null && parent.Spawned && health != null && !health.dead; } }
        internal Vector3 Position { get { return _body != null ? _body.transform.position : transform.position; } }

        private void Awake()
        {
            parent = GetComponentInParent<EnemyParent>();
            GameObject root = parent != null ? parent.gameObject : gameObject;
            enemy = root.GetComponentInChildren<Enemy>(true);
            health = root.GetComponentInChildren<EnemyHealth>(true);
            _body = root.GetComponentInChildren<EnemyRigidbody>(true);
            _animal = root.GetComponentInChildren<EnemyAnimal>(true);
            _view = GetComponent<PhotonView>();
            _agent = enemy != null ? enemy.NavMeshAgent : null;

            foreach (Renderer r in root.GetComponentsInChildren<Renderer>(true))
            {
                if (r.gameObject.name == "CowModel")
                    _material = r.material; // own instance so hurt flashes are per cow
                else if (r is MeshRenderer || r is SkinnedMeshRenderer)
                    _vanillaRenderers.Add(r);
            }

            if (_animal != null) Animals.Add(_animal);
            if (health != null) Healths.Add(health);
            All.Add(this);
            _nextMoo = Time.time + Random.Range(2f, 8f);
        }

        private void OnDestroy()
        {
            All.Remove(this);
            if (_animal != null) Animals.Remove(_animal);
            if (health != null) Healths.Remove(health);
        }

        private void Update()
        {
            if (parent == null || health == null)
                return;

            if (_agent == null && enemy != null)
                _agent = enemy.NavMeshAgent;

            bool spawned = parent.Spawned;
            if (spawned && !_wasSpawned)
                OnSpawned();
            _wasSpawned = spawned;

            // Health scaling, once the game has finished its own spawn setup.
            if (_healthSetAt > 0f && Time.time >= _healthSetAt)
            {
                _healthSetAt = -1f;
                int hp = CowPlugin.HealthPerPlayer.Value * Mathf.Max(1, CowDirector.CountAlive(SemiFunc.PlayerGetAll()));
                health.health = hp;
                health.healthCurrent = hp;
                _lastHealth = hp;
            }

            // Hurt flash (and on the host: getting hurt makes it bolt).
            if (_lastHealth >= 0 && health.healthCurrent < _lastHealth)
            {
                _flash = 0.2f;
                _spookUntil = Time.time + 8f;
            }
            _lastHealth = health.healthCurrent;

            bool dead = health.dead;
            if (dead && !_wasDead)
            {
                _deathTime = Time.time;
                if (IsHost)
                    CowDirector.OnCowKilled(this);
            }
            _wasDead = dead;

            // Safety: if the game did not despawn it after dying, do it ourselves.
            if (dead && IsHost && spawned && Time.time - _deathTime > 3f)
            {
                _deathTime = Time.time;
                parent.Despawn();
            }

            if (!spawned || dead)
                return;

            UpdateFlash();

            if (!IsHost)
                return;

            // During the rampage cows never wander off to despawn.
            if (CowDirector.RampageActive)
                parent.SpawnedTimer = Mathf.Max(parent.SpawnedTimer, 60f);

            UpdateMoo();

            bool grabbed = _body != null && _body.grabbed;
            if (grabbed)
                _spookUntil = Time.time + 8f;

            if (_agent == null || grabbed || (enemy != null && enemy.IsStunned()))
                return;

            Think();
        }

        private void LateUpdate()
        {
            // The vanilla Animal stays invisible no matter what the game toggles.
            for (int i = 0; i < _vanillaRenderers.Count; i++)
            {
                Renderer r = _vanillaRenderers[i];
                if (r != null && r.enabled)
                    r.enabled = false;
            }
        }

        private void OnSpawned()
        {
            _state = CowDirector.RampageActive ? State.Chase : State.Roam;
            _hasRoamTarget = false;
            _spookUntil = 0f;
            _healthSetAt = Time.time + 0.5f;
            _nextMoo = Time.time + Random.Range(0.5f, 3f);
            if (IsHost)
                CowDirector.OnCowSpawned(this);
        }

        internal void EnterRampage()
        {
            _state = State.Chase;
            _repath = 0f;
            _nextMoo = Time.time;
        }

        // ------------------------------------------------------------------
        // Brain (host)
        // ------------------------------------------------------------------
        private void Think()
        {
            float dt = Time.deltaTime;
            _attackCooldown -= dt;

            PlayerAvatar target = NearestPlayer(out float flat, out float dy);

            if (CowDirector.RampageActive)
            {
                _state = State.Chase;
                if (target != null)
                    Chase(target, flat, dy);
                else
                    Roam();
            }
            else
            {
                bool spooked = flat <= CowPlugin.SpookRange.Value * (_state == State.Flee ? 1.4f : 1f) || Time.time < _spookUntil;

                if (spooked)
                {
                    if (_state != State.Flee)
                    {
                        _state = State.Flee;
                        _repath = 0f;
                        if (Random.value < 0.5f)
                            _nextMoo = Mathf.Min(_nextMoo, Time.time + 0.2f); // startled moo
                    }
                    _calmTimer = 0f;
                }
                else if (_state == State.Flee && (_calmTimer += dt) > 3f)
                {
                    _state = State.Roam;
                    _hasRoamTarget = false;
                    _roamWait = Random.Range(1f, 3f);
                }

                if (_state == State.Flee)
                    Flee();
                else
                    Roam();
            }

            FaceMovement(target, flat);
            CheckStuck(flat);
        }

        private void Roam()
        {
            Move(CowPlugin.RoamSpeed.Value);

            if (_roamWait > 0f)
            {
                _roamWait -= Time.deltaTime;
                return;
            }

            bool arrived = _hasRoamTarget && FlatDistance(Position, _roamTarget) < 1.5f;
            if (!_hasRoamTarget || arrived || !_agent.HasPath())
            {
                if (arrived)
                {
                    _hasRoamTarget = false;
                    _roamWait = Random.Range(2f, 6f); // stop and graze
                    _agent.ResetPath();
                    return;
                }

                if (PickRoamTarget(out _roamTarget))
                {
                    _hasRoamTarget = true;
                    _agent.SetDestination(_roamTarget);
                }
                else
                    _roamWait = 2f;
            }
        }

        private void Flee()
        {
            Move(CowPlugin.FleeSpeed.Value);
            _repath -= Time.deltaTime;
            if (_repath > 0f && _agent.HasPath())
                return;
            _repath = 0.8f;
            _agent.SetDestination(PickFleeTarget());
        }

        private void Chase(PlayerAvatar target, float flat, float dy)
        {
            Move(CowPlugin.RampageSpeed.Value * Mathf.Min(2f, ChaosLink.Multiplier));
            Vector3 targetPos = PlayerPosition(target);

            if (flat <= CowPlugin.AttackRange.Value && Mathf.Abs(dy) < 2.5f)
            {
                if (_attackCooldown <= 0f)
                {
                    _attackCooldown = CowPlugin.AttackCooldown.Value;
                    _agent.Stop(0.25f);
                    HurtPlayer(target);
                }
                return;
            }

            _repath -= Time.deltaTime;
            if (_repath > 0f)
                return;
            _repath = 0.35f;
            if (NavMesh.SamplePosition(targetPos, out NavMeshHit hit, 4f, NavMesh.AllAreas))
                targetPos = hit.position;
            _agent.SetDestination(targetPos);
        }

        private void Move(float speed)
        {
            _agent.OverrideAgent(speed, Mathf.Max(12f, speed * 4f), 0.3f);
        }

        private void FaceMovement(PlayerAvatar target, float flat)
        {
            Transform follow = _body != null && _body.followTarget != null ? _body.followTarget : null;
            if (follow == null || _agent.Agent == null)
                return;

            Vector3 dir = _agent.Agent.velocity;
            if (_state == State.Chase && target != null && flat <= CowPlugin.AttackRange.Value + 0.5f)
                dir = PlayerPosition(target) - Position;
            dir.y = 0f;
            if (dir.sqrMagnitude < 0.04f)
                return;

            follow.rotation = Quaternion.Slerp(follow.rotation, Quaternion.LookRotation(dir.normalized, Vector3.up), 1f - Mathf.Exp(-6f * Time.deltaTime));
        }

        private void CheckStuck(float flat)
        {
            _stuckCheck += Time.deltaTime;
            if (_stuckCheck < 1f)
                return;
            _stuckCheck = 0f;

            float moved = FlatDistance(Position, _stuckPos);
            _stuckPos = Position;

            bool shouldMove = _state == State.Flee || (_state == State.Chase && flat > CowPlugin.AttackRange.Value + 1f);
            if (!shouldMove || moved > 0.3f)
            {
                _stuckSeconds = 0f;
                return;
            }

            _stuckSeconds += 1f;
            if (_stuckSeconds >= 2f)
                _repath = 0f;

            if (_stuckSeconds >= 6f)
            {
                _stuckSeconds = 0f;
                if (_state == State.Chase)
                    TeleportNearTarget();
                else
                {
                    _state = State.Roam; // cornered: calm down and wander elsewhere
                    _hasRoamTarget = false;
                    _spookUntil = 0f;
                }
            }
        }

        private void TeleportNearTarget()
        {
            PlayerAvatar target = NearestPlayer(out _, out _);
            if (target == null)
                return;

            Vector3 center = PlayerPosition(target);
            for (int i = 0; i < 16; i++)
            {
                Vector2 c = Random.insideUnitCircle.normalized * Random.Range(10f, 16f);
                if (!NavMesh.SamplePosition(center + new Vector3(c.x, 0f, c.y), out NavMeshHit hit, 4f, NavMesh.AllAreas))
                    continue;
                if (CowVision.CanSeePosition(hit.position, 40f))
                    continue;

                _agent.Warp(hit.position, true);
                enemy.EnemyTeleported(hit.position);
                _repath = 0f;
                return;
            }
        }

        private void HurtPlayer(PlayerAvatar player)
        {
            if (player == null || player.playerHealth == null)
                return;

            int damage = CowPlugin.AttackDamage.Value;
            try
            {
                if (player.isLocal)
                {
                    player.playerHealth.Hurt(damage, false, -1, false);
                    SemiFunc.CameraShake(1.5f, 0.25f);
                }
                else
                    player.playerHealth.HurtOther(damage, Position, false, -1, false);
            }
            catch (System.Exception e)
            {
                CowPlugin.Log.LogError($"Failed to hurt player:\n{e}");
            }
        }

        private PlayerAvatar NearestPlayer(out float flat, out float dy)
        {
            flat = float.MaxValue;
            dy = 0f;
            PlayerAvatar best = null;
            List<PlayerAvatar> players = SemiFunc.PlayerGetAll();
            if (players == null)
                return null;

            foreach (PlayerAvatar p in players)
            {
                if (p == null || p.isDisabled || (p.playerHealth != null && p.playerHealth.health <= 0))
                    continue;
                Vector3 d = PlayerPosition(p) - Position;
                float f = new Vector2(d.x, d.z).magnitude;
                if (f < flat)
                {
                    flat = f;
                    dy = d.y;
                    best = p;
                }
            }
            return best;
        }

        private bool PickRoamTarget(out Vector3 result)
        {
            result = Vector3.zero;
            List<LevelPoint> points = LevelGenerator.Instance != null ? LevelGenerator.Instance.LevelPathPoints : null;
            if (points != null && points.Count > 0)
            {
                for (int i = 0; i < 12; i++)
                {
                    LevelPoint p = points[Random.Range(0, points.Count)];
                    if (p == null || p.Truck)
                        continue;
                    float d = Vector3.Distance(p.transform.position, Position);
                    if (d < 6f || d > 40f)
                        continue;
                    if (NavMesh.SamplePosition(p.transform.position, out NavMeshHit hit, 4f, NavMesh.AllAreas))
                    {
                        result = hit.position;
                        return true;
                    }
                }
            }

            Vector2 c = Random.insideUnitCircle.normalized * Random.Range(6f, 14f);
            if (NavMesh.SamplePosition(Position + new Vector3(c.x, 0f, c.y), out NavMeshHit fallback, 6f, NavMesh.AllAreas))
            {
                result = fallback.position;
                return true;
            }
            return false;
        }

        // A spot far from every player and not too far from the cow.
        private Vector3 PickFleeTarget()
        {
            List<LevelPoint> points = LevelGenerator.Instance != null ? LevelGenerator.Instance.LevelPathPoints : null;
            Vector3 best = Position;
            float bestScore = float.MinValue;

            if (points != null)
            {
                for (int i = 0; i < 14 && points.Count > 0; i++)
                {
                    LevelPoint p = points[Random.Range(0, points.Count)];
                    if (p == null || p.Truck)
                        continue;
                    float fromCow = Vector3.Distance(p.transform.position, Position);
                    if (fromCow < 6f || !NavMesh.SamplePosition(p.transform.position, out NavMeshHit hit, 4f, NavMesh.AllAreas))
                        continue;
                    float score = CowDirector.NearestPlayerDistance(hit.position) - 0.25f * fromCow;
                    if (score > bestScore)
                    {
                        bestScore = score;
                        best = hit.position;
                    }
                }
            }
            return best;
        }

        private static Vector3 PlayerPosition(PlayerAvatar p)
        {
            return p.playerTransform != null ? p.playerTransform.position : p.transform.position;
        }

        private static float FlatDistance(Vector3 a, Vector3 b)
        {
            a.y = 0f;
            b.y = 0f;
            return Vector3.Distance(a, b);
        }

        // ------------------------------------------------------------------
        // Moo (host decides when, everyone hears it from the cow)
        // ------------------------------------------------------------------
        private void UpdateMoo()
        {
            if (Time.time < _nextMoo || CowPlugin.Moos.Count + CowPlugin.AltSounds.Count == 0)
                return;

            // Usually a moo, sometimes the alternative sound. Alt sounds are sent as index + AltOffset.
            bool alt = CowPlugin.AltSounds.Count > 0 && (CowPlugin.Moos.Count == 0 || Random.value < CowPlugin.AltSoundChance.Value);
            int index = alt ? AltOffset + Random.Range(0, CowPlugin.AltSounds.Count) : Random.Range(0, CowPlugin.Moos.Count);
            float pitch = Random.Range(0.88f, 1.1f) * (CowDirector.RampageActive ? 0.85f : 1f);
            float clipLength = ClipFor(index).length / pitch;
            float pauseMin = CowPlugin.SoundPauseMin.Value;
            _nextMoo = Time.time + clipLength + Random.Range(pauseMin, Mathf.Max(pauseMin, CowPlugin.SoundPauseMax.Value))
                * (CowDirector.RampageActive ? 0.5f : 1f);

            PlayMoo(index, pitch);
            if (SemiFunc.IsMultiplayer() && _view != null && _view.ViewID != 0)
                _view.RPC(nameof(CowMooRPC), RpcTarget.Others, index, pitch);
        }

        [PunRPC]
        public void CowMooRPC(int index, float pitch)
        {
            PlayMoo(index, pitch);
        }

        private const int AltOffset = 1000;

        private static AudioClip ClipFor(int index)
        {
            if (index >= AltOffset)
                return index - AltOffset < CowPlugin.AltSounds.Count ? CowPlugin.AltSounds[index - AltOffset] : null;
            return index >= 0 && index < CowPlugin.Moos.Count ? CowPlugin.Moos[index] : null;
        }

        private void PlayMoo(int index, float pitch)
        {
            AudioClip clip = ClipFor(index);
            if (clip == null)
                return;
            Transform from = _body != null ? _body.transform : transform;
            ModAudio.Play(clip, from, from.position, CowPlugin.SoundVolume.Value, CowPlugin.SoundRange.Value, pitch);
        }

        private void UpdateFlash()
        {
            if (_material == null || !_material.HasProperty("_Color"))
                return;
            if (_flash > 0f)
                _flash = Mathf.Max(0f, _flash - Time.deltaTime);
            _material.color = Color.Lerp(Color.white, new Color(1f, 0.25f, 0.25f), _flash / 0.2f);
        }
    }

    // ----------------------------------------------------------------------
    // Keep the vanilla Animal's own AI and noises out of the cow.
    // ----------------------------------------------------------------------
    [HarmonyPatch(typeof(EnemyAnimal))]
    internal static class AnimalPatches
    {
        private static bool NotCow(EnemyAnimal a) { return !CowBrain.Animals.Contains(a); }

        [HarmonyPrefix, HarmonyPatch("Update")] private static bool Update(EnemyAnimal __instance) { return NotCow(__instance); }
        [HarmonyPrefix, HarmonyPatch("OnHurt")] private static bool OnHurt(EnemyAnimal __instance) { return NotCow(__instance); }
        [HarmonyPrefix, HarmonyPatch("OnVision")] private static bool OnVision(EnemyAnimal __instance) { return NotCow(__instance); }
        [HarmonyPrefix, HarmonyPatch("OnInvestigate")] private static bool OnInvestigate(EnemyAnimal __instance) { return NotCow(__instance); }
        [HarmonyPrefix, HarmonyPatch("OnGrabbed")] private static bool OnGrabbed(EnemyAnimal __instance) { return NotCow(__instance); }
    }

    /// <summary>Optional: rampage cows shrug off damage (config).</summary>
    [HarmonyPatch(typeof(EnemyHealth), nameof(EnemyHealth.Hurt))]
    internal static class CowHurtPatch
    {
        [HarmonyPrefix]
        private static bool Prefix(EnemyHealth __instance)
        {
            return !(CowDirector.RampageActive && CowPlugin.SwarmInvulnerable.Value && CowBrain.Healths.Contains(__instance));
        }
    }
}
