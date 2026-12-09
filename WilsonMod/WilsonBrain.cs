using System.Collections.Generic;
using HarmonyLib;
using Photon.Pun;
using UnityEngine;
using UnityEngine.AI;

namespace WilsonMod
{
    /// <summary>
    /// Controls Wilson's behaviour on top of the cloned vanilla Duck enemy:
    ///   - Host: roams around the map; only rolls toward a player when Wilson actually has
    ///     unobstructed line of sight to them. After knocking a player around once, Wilson
    ///     wanders off to a distant part of the map and leaves players alone for a while.
    ///   - Every client: keeps vanilla duck renderers hidden, rolls the 3D volleyball smoothly in
    ///     physical sync with its world movement, and checks if the local player walks into Wilson.
    ///   - RPCs: syncs wander-off state and the non-lethal landing explosion + echoing 3D reverb
    ///     "I'm sorry Wilson!" sound across all clients.
    /// </summary>
    public class WilsonBrain : MonoBehaviour
    {
        internal static readonly List<WilsonBrain> All = new List<WilsonBrain>();
        internal static readonly HashSet<EnemyDuck> Ducks = new HashSet<EnemyDuck>();

        private enum State { Roam, RollToPlayer, WanderOff }

        internal Enemy enemy;
        internal EnemyParent parent;
        internal EnemyHealth health;
        private EnemyRigidbody _body;
        private EnemyNavMeshAgent _agent;
        private EnemyDuck _duck;
        private PhotonView _view;
        private Transform _rollPivot;
        private readonly List<Renderer> _vanillaRenderers = new List<Renderer>();

        private State _state = State.Roam;
        private bool _wasSpawned;
        private bool _wasDead;
        private float _deathTime;

        private float _repath;
        private float _sightCheck;
        private float _roamWait;
        private bool _hasRoamTarget;
        private Vector3 _roamTarget;

        // Line-of-sight chase memory
        private Vector3 _lastSeenPos;
        private float _lastSeenTime = -999f;

        // Wander-off state (after knocking someone around once)
        private bool _hasWanderTarget;
        private Vector3 _wanderTarget;
        private float _wanderStartedAt;
        private float _wanderMinUntil;
        private float _wanderMaxUntil;

        private float _stuckCheck;
        private Vector3 _stuckPos;
        private float _stuckSeconds;

        // Visual rolling state (every client)
        private Vector3 _lastWorldPos;
        private bool _hasLastPos;
        private Quaternion _rollRotation = Quaternion.identity;

        // Local trip cooldown & grab grace
        private float _localTripCooldownUntil;
        private bool _wasGrabbedByLocal;
        private float _releaseGraceUntil;

        internal bool IsHost { get { return SemiFunc.IsMasterClientOrSingleplayer(); } }
        internal bool Alive { get { return parent != null && parent.Spawned && health != null && !health.dead; } }
        internal Vector3 Position { get { return _rollPivot != null ? _rollPivot.position : (_body != null ? _body.transform.position : transform.position); } }

        private void Awake()
        {
            parent = GetComponentInParent<EnemyParent>();
            GameObject root = parent != null ? parent.gameObject : gameObject;
            enemy = root.GetComponentInChildren<Enemy>(true);
            health = root.GetComponentInChildren<EnemyHealth>(true);
            _body = root.GetComponentInChildren<EnemyRigidbody>(true);
            _duck = root.GetComponentInChildren<EnemyDuck>(true);
            _view = GetComponent<PhotonView>();
            _agent = enemy != null ? enemy.NavMeshAgent : null;

            foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
            {
                if (t.name == "WilsonRollPivot")
                {
                    _rollPivot = t;
                    break;
                }
            }

            foreach (Renderer r in root.GetComponentsInChildren<Renderer>(true))
            {
                if (r.gameObject.name == "WilsonModel")
                    continue;
                if (r is MeshRenderer || r is SkinnedMeshRenderer)
                    _vanillaRenderers.Add(r);
            }

            if (_duck != null)
                Ducks.Add(_duck);
            All.Add(this);
        }

        private void OnDestroy()
        {
            All.Remove(this);
            if (_duck != null)
                Ducks.Remove(_duck);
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

            bool dead = health.dead;
            if (dead && !_wasDead)
            {
                _deathTime = Time.time;
                WilsonPlugin.Log.LogInfo("Wilson was defeated.");
            }
            _wasDead = dead;

            if (dead && IsHost && spawned && Time.time - _deathTime > 3f)
            {
                _deathTime = Time.time;
                parent.Despawn();
            }

            if (!spawned || dead)
                return;

            UpdateLocalGrabGrace();
            CheckLocalPlayerTrip();

            if (!IsHost)
                return;

            parent.SpawnedTimer = Mathf.Max(parent.SpawnedTimer, 60f);

            bool grabbed = _body != null && _body.grabbed;
            if (_agent == null || grabbed || (enemy != null && enemy.IsStunned()))
                return;

            Think();
        }

        private void LateUpdate()
        {
            for (int i = 0; i < _vanillaRenderers.Count; i++)
            {
                Renderer r = _vanillaRenderers[i];
                if (r != null && r.enabled)
                    r.enabled = false;
            }

            UpdateVisualRoll();
        }

        private void OnSpawned()
        {
            _state = State.Roam;
            _hasRoamTarget = false;
            _hasWanderTarget = false;
            _roamWait = 0.5f;
            _hasLastPos = false;
            _rollRotation = Quaternion.identity;
            WilsonPlugin.Log.LogInfo($"Wilson spawned into level at {Position}.");
        }

        // ------------------------------------------------------------------
        // Physical 3D rolling visuals (every client)
        // ------------------------------------------------------------------
        private void UpdateVisualRoll()
        {
            if (_rollPivot == null)
                return;

            Vector3 curPos = _rollPivot.position;
            if (!_hasLastPos)
            {
                _lastWorldPos = curPos;
                _hasLastPos = true;
                _rollRotation = _rollPivot.rotation;
                return;
            }

            bool grabbed = _body != null && _body.grabbed;
            if (grabbed)
            {
                _rollRotation = _rollPivot.rotation;
                _lastWorldPos = curPos;
                return;
            }

            Vector3 delta = curPos - _lastWorldPos;
            _lastWorldPos = curPos;

            Vector3 flatDelta = new Vector3(delta.x, 0f, delta.z);
            float dist = flatDelta.magnitude;
            float radius = Mathf.Max(0.1f, WilsonPlugin.BallDiameter.Value * 0.5f);

            if (dist > 0.0004f && dist < 3f)
            {
                Vector3 axis = Vector3.Cross(Vector3.up, flatDelta).normalized;
                float angleDeg = (dist / radius) * Mathf.Rad2Deg;
                _rollRotation = Quaternion.AngleAxis(angleDeg, axis) * _rollRotation;
            }
            else if (dist <= 0.0004f && _state != State.WanderOff)
            {
                // When paused and a player is in line of sight, gently turn Wilson's face toward them.
                PlayerAvatar near = FindVisiblePlayer(14f, out _);
                if (near != null)
                {
                    Vector3 toPlayer = PlayerPosition(near) - curPos;
                    toPlayer.y = 0f;
                    if (toPlayer.sqrMagnitude > 0.01f)
                    {
                        Quaternion face = Quaternion.LookRotation(toPlayer.normalized, Vector3.up);
                        _rollRotation = Quaternion.Slerp(_rollRotation, face, 1f - Mathf.Exp(-2.5f * Time.deltaTime));
                    }
                }
            }

            _rollPivot.rotation = _rollRotation;
        }

        // ------------------------------------------------------------------
        // Local player walk-into-Wilson trip check (victim's own client)
        // ------------------------------------------------------------------
        private void UpdateLocalGrabGrace()
        {
            PlayerAvatar me = PlayerAvatar.instance;
            bool grabbedByMe = false;
            if (me != null && me.physGrabber != null && _body != null && _body.physGrabObject != null)
            {
                grabbedByMe = me.physGrabber.grabbed && me.physGrabber.grabbedPhysGrabObject == _body.physGrabObject;
            }

            if (_wasGrabbedByLocal && !grabbedByMe)
                _releaseGraceUntil = Time.time + 0.65f;
            _wasGrabbedByLocal = grabbedByMe;
        }

        private void CheckLocalPlayerTrip()
        {
            if (WilsonTripSequence.IsActive)
                return;
            if (Time.time < _localTripCooldownUntil || Time.time < _releaseGraceUntil)
                return;
            if (_body != null && _body.grabbed)
                return;

            PlayerAvatar me = PlayerAvatar.instance;
            if (me == null || me.isDisabled || me.tumble == null)
                return;
            if (me.playerHealth != null && me.playerHealth.health <= 0)
                return;

            Vector3 pPos = PlayerPosition(me);
            Vector3 wPos = Position;
            Vector3 diff = pPos - wPos;
            float dy = Mathf.Abs(diff.y);
            diff.y = 0f;

            float tripRadius = Mathf.Max(0.35f, WilsonPlugin.TripRadius.Value);
            if (diff.magnitude <= tripRadius && dy <= 1.35f)
            {
                // Cooldown long enough that Wilson rolls away without immediately re-tripping you.
                _localTripCooldownUntil = Time.time + Mathf.Max(6f, WilsonPlugin.TripCooldown.Value);
                WilsonTripSequence.Begin(this, wPos);
            }
        }

        // ------------------------------------------------------------------
        // Host AI: Roam -> Line-of-Sight RollToPlayer -> WanderOff to another part of the map
        // ------------------------------------------------------------------
        private void Think()
        {
            if (_state == State.WanderOff)
            {
                UpdateWanderOff();
                CheckStuck();
                return;
            }

            // Periodically check line of sight (not omniscient — walls/doors block Wilson!).
            if (Time.time >= _sightCheck)
            {
                _sightCheck = Time.time + 0.2f;
                float range = _state == State.RollToPlayer
                    ? WilsonPlugin.ChaseRange.Value * 1.25f
                    : WilsonPlugin.ChaseRange.Value;

                PlayerAvatar visible = FindVisiblePlayer(range, out float dist);
                if (visible != null)
                {
                    _lastSeenPos = PlayerPosition(visible);
                    _lastSeenTime = Time.time;
                    if (_state != State.RollToPlayer)
                    {
                        _state = State.RollToPlayer;
                        _repath = 0f;
                        WilsonPlugin.Log.LogInfo($"Wilson spotted '{visible.playerName}' in line of sight ({dist:F1}m away) — rolling after them.");
                    }
                }
            }

            if (_state == State.RollToPlayer)
            {
                float sinceSeen = Time.time - _lastSeenTime;
                bool reachedLastSeen = FlatDistance(Position, _lastSeenPos) < 1.5f;
                if (sinceSeen > WilsonPlugin.LoseSightMemory.Value || (sinceSeen > 0.4f && reachedLastSeen))
                {
                    WilsonPlugin.Log.LogInfo("Wilson lost line of sight — going back to roaming.");
                    _state = State.Roam;
                    _hasRoamTarget = false;
                    _roamWait = Random.Range(0.8f, 2f);
                    _agent.ResetPath();
                }
                else
                {
                    RollTowardLastSeen();
                }
            }
            else
            {
                Roam();
            }

            CheckStuck();
        }

        private void RollTowardLastSeen()
        {
            float speed = Mathf.Max(0.5f, WilsonPlugin.ChaseSpeed.Value);
            _agent.OverrideAgent(speed, Mathf.Max(10f, speed * 4f), 0.3f);

            _repath -= Time.deltaTime;
            if (_repath > 0f)
                return;
            _repath = 0.25f;

            Vector3 targetPos = _lastSeenPos;
            if (NavMesh.SamplePosition(targetPos, out NavMeshHit hit, 4f, NavMesh.AllAreas))
                targetPos = hit.position;
            _agent.SetDestination(targetPos);
        }

        private void UpdateWanderOff()
        {
            float speed = Mathf.Max(WilsonPlugin.RoamSpeed.Value, WilsonPlugin.ChaseSpeed.Value * 0.95f);
            _agent.OverrideAgent(speed, Mathf.Max(10f, speed * 4f), 0.3f);

            if (!_hasWanderTarget)
            {
                if (PickDistantWanderTarget(out _wanderTarget))
                {
                    _hasWanderTarget = true;
                    _agent.SetDestination(_wanderTarget);
                    WilsonPlugin.Log.LogInfo($"Wilson wandering off to distant area {_wanderTarget} ({FlatDistance(Position, _wanderTarget):F1}m away).");
                }
                else if (PickRoamTarget(out _wanderTarget))
                {
                    _hasWanderTarget = true;
                    _agent.SetDestination(_wanderTarget);
                }
            }

            bool arrived = _hasWanderTarget && FlatDistance(Position, _wanderTarget) < 2.5f;
            bool minTimeDone = Time.time >= _wanderMinUntil;
            bool maxTimeDone = Time.time >= _wanderMaxUntil;

            // If Wilson arrived before minimum wander-off time is over, keep rolling to another far point.
            if (arrived && !minTimeDone)
            {
                _hasWanderTarget = false;
                return;
            }

            if ((arrived && minTimeDone) || maxTimeDone)
            {
                WilsonPlugin.Log.LogInfo("Wilson finished wandering off — resuming normal roaming.");
                _state = State.Roam;
                _hasWanderTarget = false;
                _hasRoamTarget = false;
                _roamWait = Random.Range(1f, 3f);
            }
        }

        private void Roam()
        {
            float speed = Mathf.Max(0.5f, WilsonPlugin.RoamSpeed.Value);
            _agent.OverrideAgent(speed, Mathf.Max(8f, speed * 3.5f), 0.3f);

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
                    _roamWait = Random.Range(0.8f, 2.5f);
                    _agent.ResetPath();
                    return;
                }

                if (PickRoamTarget(out _roamTarget))
                {
                    _hasRoamTarget = true;
                    _agent.SetDestination(_roamTarget);
                }
                else
                {
                    _roamWait = 1.5f;
                }
            }
        }

        private void CheckStuck()
        {
            _stuckCheck += Time.deltaTime;
            if (_stuckCheck < 1.2f)
                return;
            _stuckCheck = 0f;

            float moved = FlatDistance(Position, _stuckPos);
            _stuckPos = Position;

            if ((_state == State.Roam && _roamWait > 0f) || moved > 0.25f)
            {
                _stuckSeconds = 0f;
                return;
            }

            _stuckSeconds += 1.2f;
            if (_stuckSeconds >= 2.4f)
            {
                _repath = 0f;
                _hasRoamTarget = false;
                if (_state == State.WanderOff)
                    _hasWanderTarget = false;
                _stuckSeconds = 0f;
            }
        }

        private bool PickRoamTarget(out Vector3 result)
        {
            result = Vector3.zero;
            List<LevelPoint> points = LevelGenerator.Instance != null ? LevelGenerator.Instance.LevelPathPoints : null;
            if (points != null && points.Count > 0)
            {
                for (int i = 0; i < 14; i++)
                {
                    LevelPoint p = points[Random.Range(0, points.Count)];
                    if (p == null || p.Truck)
                        continue;
                    float d = Vector3.Distance(p.transform.position, Position);
                    if (d < 5f || d > 45f)
                        continue;
                    if (NavMesh.SamplePosition(p.transform.position, out NavMeshHit hit, 4f, NavMesh.AllAreas))
                    {
                        result = hit.position;
                        return true;
                    }
                }
            }

            Vector2 c = Random.insideUnitCircle.normalized * Random.Range(6f, 15f);
            if (NavMesh.SamplePosition(Position + new Vector3(c.x, 0f, c.y), out NavMeshHit fallback, 6f, NavMesh.AllAreas))
            {
                result = fallback.position;
                return true;
            }
            return false;
        }

        /// <summary>Pick a reachable LevelPathPoint in a far-away part of the map away from players.</summary>
        private bool PickDistantWanderTarget(out Vector3 result)
        {
            result = Vector3.zero;
            List<LevelPoint> points = LevelGenerator.Instance != null ? LevelGenerator.Instance.LevelPathPoints : null;
            if (points == null || points.Count == 0)
                return false;

            List<PlayerAvatar> players = SemiFunc.PlayerGetAll();
            Vector3 best = Vector3.zero;
            float bestScore = float.MinValue;
            bool found = false;

            int samples = Mathf.Min(points.Count, 28);
            for (int i = 0; i < samples; i++)
            {
                LevelPoint p = points[Random.Range(0, points.Count)];
                if (p == null || p.Truck)
                    continue;
                if (!NavMesh.SamplePosition(p.transform.position, out NavMeshHit hit, 4f, NavMesh.AllAreas))
                    continue;

                float fromWilson = FlatDistance(hit.position, Position);
                if (fromWilson < 10f)
                    continue;

                float nearestPlayer = NearestPlayerDistance(hit.position, players);
                // Strongly prefer points far from every player and reasonably far from current spot.
                float score = nearestPlayer * 1.4f + Mathf.Min(fromWilson, 45f) * 0.4f;
                if (score > bestScore)
                {
                    bestScore = score;
                    best = hit.position;
                    found = true;
                }
            }

            if (found)
            {
                result = best;
                return true;
            }
            return false;
        }

        /// <summary>
        /// Returns the closest living player that Wilson actually has clear 3D line of sight to.
        /// Walls, closed doors, floors, and solid level geometry block sight.
        /// </summary>
        private PlayerAvatar FindVisiblePlayer(float maxRange, out float bestFlat)
        {
            bestFlat = float.MaxValue;
            PlayerAvatar best = null;
            List<PlayerAvatar> players = SemiFunc.PlayerGetAll();
            if (players == null)
                return null;

            foreach (PlayerAvatar p in players)
            {
                if (p == null || p.isDisabled || (p.playerHealth != null && p.playerHealth.health <= 0))
                    continue;
                Vector3 pPos = PlayerPosition(p);
                Vector3 d = pPos - Position;
                if (Mathf.Abs(d.y) > 4.5f)
                    continue;
                float flat = new Vector2(d.x, d.z).magnitude;
                if (flat > maxRange || flat >= bestFlat)
                    continue;

                if (!HasLineOfSight(pPos))
                    continue;

                bestFlat = flat;
                best = p;
            }

            return best;
        }

        private bool HasLineOfSight(Vector3 playerPos)
        {
            Vector3 origin = Position + Vector3.up * 0.35f;
            // Check both upper body (~1.05m) and crouch/waist height (~0.45m).
            if (IsRayClear(origin, playerPos + Vector3.up * 1.05f))
                return true;
            if (IsRayClear(origin, playerPos + Vector3.up * 0.45f))
                return true;
            return false;
        }

        private static bool IsRayClear(Vector3 from, Vector3 to)
        {
            Vector3 dir = to - from;
            float dist = dir.magnitude;
            if (dist < 0.35f)
                return true;

            RaycastHit[] hits = Physics.RaycastAll(from, dir / dist, dist - 0.15f, ~0, QueryTriggerInteraction.Ignore);
            foreach (RaycastHit h in hits)
            {
                if (h.collider == null)
                    continue;
                if (h.collider.GetComponentInParent<WilsonBrain>() != null)
                    continue;
                if (h.collider.GetComponentInParent<PlayerAvatar>() != null)
                    continue;
                if (h.collider.GetComponentInParent<PlayerTumble>() != null)
                    continue;
                // Any solid wall, door, floor, or obstacle blocks line of sight.
                return false;
            }
            return true;
        }

        private static float NearestPlayerDistance(Vector3 pos, List<PlayerAvatar> players)
        {
            float nearest = 50f;
            if (players == null)
                return nearest;
            foreach (PlayerAvatar p in players)
            {
                if (p == null || p.isDisabled)
                    continue;
                nearest = Mathf.Min(nearest, FlatDistance(pos, PlayerPosition(p)));
            }
            return nearest;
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
        // Networked RPCs (WanderOff after knocking someone + Explosion & 3D Reverb Audio)
        // ------------------------------------------------------------------
        internal void NotifyPlayerTripped()
        {
            BeginWanderOff();
            if (SemiFunc.IsMultiplayer() && _view != null && _view.ViewID != 0)
                _view.RPC(nameof(OnPlayerTrippedRPC), RpcTarget.Others);
        }

        [PunRPC]
        public void OnPlayerTrippedRPC()
        {
            BeginWanderOff();
        }

        private void BeginWanderOff()
        {
            _state = State.WanderOff;
            _hasWanderTarget = false;
            _wanderStartedAt = Time.time;
            float dur = Mathf.Max(8f, WilsonPlugin.WanderOffSeconds.Value);
            _wanderMinUntil = Time.time + dur * 0.65f;
            _wanderMaxUntil = Time.time + dur * 1.4f;
            // Also give everyone a brief trip cooldown so Wilson doesn't immediately bump someone else while leaving.
            _localTripCooldownUntil = Mathf.Max(_localTripCooldownUntil, Time.time + Mathf.Max(6f, WilsonPlugin.TripCooldown.Value));
            WilsonPlugin.Log.LogInfo($"Wilson knocked a player around — wandering off to another part of the map for ~{dur:F0}s.");
        }

        internal void TriggerExplosionAndSound(Vector3 impactPos)
        {
            PlayExplosionAndSoundLocal(impactPos);
            if (SemiFunc.IsMultiplayer() && _view != null && _view.ViewID != 0)
                _view.RPC(nameof(PlayerExplodedRPC), RpcTarget.Others, impactPos);
        }

        [PunRPC]
        public void PlayerExplodedRPC(Vector3 impactPos)
        {
            PlayExplosionAndSoundLocal(impactPos);
        }

        private void PlayExplosionAndSoundLocal(Vector3 impactPos)
        {
            WilsonExplosion.Spawn(impactPos, dealSplashDamage: false);

            if (WilsonPlugin.SorryWilsonClip != null)
            {
                AudioSource src = ModAudio.PlayEchoReverb(
                    WilsonPlugin.SorryWilsonClip,
                    impactPos,
                    WilsonPlugin.SoundVolume.Value,
                    WilsonPlugin.SoundRange.Value,
                    1f);
                WilsonPlugin.Log.LogInfo($"Playing 'I'm sorry Wilson!' with 3D echo+reverb at {impactPos} (src={(src != null ? "ok" : "null")}).");
            }
            else
            {
                WilsonPlugin.Log.LogWarning("SorryWilsonClip not loaded yet; cannot play audio.");
            }
        }
    }

    // ----------------------------------------------------------------------
    // Silence the vanilla Duck's AI and sounds on Wilson clones only.
    // ----------------------------------------------------------------------
    [HarmonyPatch(typeof(EnemyDuck))]
    internal static class DuckPatches
    {
        private static bool NotWilson(EnemyDuck d) { return !WilsonBrain.Ducks.Contains(d); }

        [HarmonyPrefix, HarmonyPatch("Update")] private static bool Update(EnemyDuck __instance) { return NotWilson(__instance); }
        [HarmonyPrefix, HarmonyPatch("OnSpawn")] private static bool OnSpawn(EnemyDuck __instance) { return NotWilson(__instance); }
        [HarmonyPrefix, HarmonyPatch("OnHurt")] private static bool OnHurt(EnemyDuck __instance) { return NotWilson(__instance); }
        [HarmonyPrefix, HarmonyPatch("OnVision")] private static bool OnVision(EnemyDuck __instance) { return NotWilson(__instance); }
        [HarmonyPrefix, HarmonyPatch("OnInvestigate")] private static bool OnInvestigate(EnemyDuck __instance) { return NotWilson(__instance); }
        [HarmonyPrefix, HarmonyPatch("OnGrabbed")] private static bool OnGrabbed(EnemyDuck __instance) { return NotWilson(__instance); }
        [HarmonyPrefix, HarmonyPatch("OnObjectHurt")] private static bool OnObjectHurt(EnemyDuck __instance) { return NotWilson(__instance); }
        [HarmonyPrefix, HarmonyPatch("OnDeath")] private static bool OnDeath(EnemyDuck __instance) { return NotWilson(__instance); }
    }
}
