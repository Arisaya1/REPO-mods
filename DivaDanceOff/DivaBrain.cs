using System;
using System.Collections.Generic;
using RepoModKit;
using UnityEngine;
using UnityEngine.AI;

namespace DivaDanceOff
{
    /// <summary>
    /// Rides on the cloned enemy. Every client: the DivaBody view (grounded, facing, speed, emotes).
    /// Host only: roam, spot a player by line of sight, chase, hold a dance spot, walk off.
    /// </summary>
    public sealed class DivaBrain : MonoBehaviour
    {
        public DivaId who;

        internal enum Mode { Roam, Chase, Perform, WalkOff }

        internal static readonly List<DivaBrain> All = new List<DivaBrain>();

        internal static DivaBrain Get(DivaId id)
        {
            foreach (DivaBrain b in All)
                if (b != null && b.who == id) return b;
            return null;
        }

        private EnemyParent _parent;
        private Enemy _enemy;
        private EnemyRigidbody _body;
        private EnemyNavMeshAgent _agent;
        private EnemyHealth _health;

        // ---- view (all clients)
        private Transform _root;
        private DivaBody _view;
        private bool _viewFailed, _hasLast, _hasY, _dancing;
        private Vector3 _lastPos;
        private Quaternion _yaw = Quaternion.identity;
        private float _speed, _y, _hover = -1f, _danceUntil, _killUntil, _nextViewLog;
        /// <summary>Actor number of the player to face (0 = face the way she walks). Set by EncounterClient.</summary>
        internal int FaceActor;
        /// <summary>A spot to face instead (the body after a kill).</summary>
        internal Vector3? FacePoint;

        // ---- AI (host)
        internal Mode CurrentMode { get; private set; }
        private PlayerAvatar _target;
        private bool _wasSpawned, _hasDest, _sees, _placeNear;
        private Vector3 _dest, _spot, _lastSeen, _stuckPos;
        private float _lastSeenAt, _nextScan, _nextPath, _pauseUntil, _stuckAt, _walkOffUntil, _placeAt, _nextErr;

        internal bool Spawned => _parent != null && _parent.Spawned;
        internal Vector3 Feet => _root != null ? _root.position : (_body != null ? _body.transform.position : transform.position);
        internal Vector3 Head => Feet + Vector3.up * 1.45f;
        internal bool InPlace => PlayerUtil.FlatDist(Feet, _spot) < 0.7f;

        private void Awake()
        {
            _parent = GetComponentInChildren<EnemyParent>(true);
            if (_parent == null) _parent = GetComponentInParent<EnemyParent>();
            _enemy = GetComponentInChildren<Enemy>(true);
            _body = GetComponentInChildren<EnemyRigidbody>(true);
            _health = GetComponentInChildren<EnemyHealth>(true);
            All.Add(this);
            Kit.Info($"{who}: instance created (body {(_body != null ? "ok" : "MISSING")}, parent {(_parent != null ? "ok" : "MISSING")})");
        }

        private void OnDestroy()
        {
            All.Remove(this);
            EncounterHost.OnBrainLost(this);
        }

        // =====================================================================================
        // view
        // =====================================================================================
        private void EnsureView()
        {
            if (_view != null || _viewFailed || _body == null || !_body.gameObject.activeInHierarchy) return;
            try
            {
                if (_root == null)
                {
                    _root = new GameObject("DivaView").transform;
                    _root.SetParent(_body.transform, false);
                    _yaw = Quaternion.Euler(0f, _body.transform.eulerAngles.y, 0f);
                }
                _view = DivaBody.Create(who, _root);
            }
            catch (Exception e)
            {
                _viewFailed = true;
                Kit.Error(who + ": DivaBody.Create failed: " + e);
            }
        }

        private void LateUpdate()
        {
            EnsureView();
            float dt = Time.deltaTime;
            if (_root == null || !_root.gameObject.activeInHierarchy) { _hasLast = false; _hasY = false; return; }
            if (dt <= 0f) return;

            Vector3 pos = _body.transform.position;
            Vector3 delta = _hasLast ? pos - _lastPos : Vector3.zero;
            delta.y = 0f;
            _lastPos = pos;
            _hasLast = true;
            float raw = delta.magnitude > 3f ? 0f : delta.magnitude / dt;   // > 3 m in a frame = teleport
            _speed = Mathf.Lerp(_speed, raw, 1f - Mathf.Exp(-8f * dt));

            // feet on the floor: the vanilla body hovers well above it
            float floor = pos.y - Mathf.Max(0f, _hover);
            if (Ground.Ray(pos + Vector3.up * 0.3f, 10f, out RaycastHit hit, transform))
            {
                float drop = pos.y - hit.point.y;
                if ((_hover < 0f && drop < 3f) || (_hover >= 0f && drop < _hover + 0.7f))
                {
                    _hover = _hover < 0f ? drop : Mathf.Lerp(_hover, drop, 1f - Mathf.Exp(-2f * dt));
                    floor = hit.point.y;
                }
            }
            _y = _hasY && Mathf.Abs(_y - floor) < 2f ? Mathf.Lerp(_y, floor, 1f - Mathf.Exp(-14f * dt)) : floor;
            _hasY = true;
            _root.position = new Vector3(pos.x, _y, pos.z);

            Vector3 face = Vector3.zero;
            if (TryLookAt(out Vector3 look)) face = look - pos;
            else if (raw > 0.25f && !_dancing) face = delta;
            face.y = 0f;
            if (face.sqrMagnitude > 1e-6f)
                _yaw = Quaternion.Slerp(_yaw, Quaternion.LookRotation(face.normalized, Vector3.up), 1f - Mathf.Exp(-10f * dt));
            _root.rotation = _yaw;   // world rotation: stays upright however the physics body is turned

            if (_view != null) _view.SetSpeed(_dancing || Time.time < _killUntil ? 0f : _speed);
            if (_dancing && Time.time >= _danceUntil) StopDance();

            if (Time.time >= _nextViewLog)
            {
                _nextViewLog = Time.time + 10f;
                Kit.Info($"{who}: at {_root.position}, speed {_speed:0.0}, hover {_hover:0.00}, mode {(LevelState.IsHost ? CurrentMode.ToString() : "client")}");
            }
        }

        private bool TryLookAt(out Vector3 point)
        {
            point = Vector3.zero;
            if (FacePoint.HasValue) { point = FacePoint.Value; return true; }
            PlayerAvatar p = FaceActor != 0 ? Sight.Find(FaceActor) : null;
            if (p == null) return false;
            point = PlayerUtil.Pos(p);
            return true;
        }

        internal void Dance(int emote, float seconds)
        {
            if (_view == null) return;
            _view.PlayEmote(emote);
            _dancing = true;
            _danceUntil = Time.time + seconds;
        }

        internal void StopDance()
        {
            if (!_dancing) return;
            _dancing = false;
            if (_view != null) _view.StopEmote();
        }

        internal void KillAnim(Vector3 victim)
        {
            StopDance();
            _killUntil = Time.time + 2f;
            if (_view != null) _view.PlayKill(victim);
        }

        // =====================================================================================
        // host AI
        // =====================================================================================
        private void Update()
        {
            try { HostTick(); }
            catch (Exception e)
            {
                if (Time.time >= _nextErr) { _nextErr = Time.time + 5f; Kit.Error(who + ": AI error: " + e); }
            }
        }

        private void HostTick()
        {
            if (_parent == null || _enemy == null || !Plugin.Running() || !LevelState.IsHost) return;
            if (_agent == null) _agent = _enemy.NavMeshAgent;

            bool wanted = Spawner.Wanted(who);
            if (!_parent.Spawned)
            {
                _wasSpawned = false;
                _parent.DespawnedTimer = wanted ? Mathf.Min(_parent.DespawnedTimer, 1f) : 99999f;
                return;
            }
            if (!wanted)
            {
                Kit.Info(who + ": despawning (not active this level)");
                _parent.Despawn();
                _parent.DespawnedTimer = 99999f;
                return;
            }

            _parent.SpawnedTimer = Mathf.Max(_parent.SpawnedTimer, 100000f);
            if (_health != null) { _health.health = 100000; _health.healthCurrent = 100000; }

            if (!_wasSpawned)
            {
                _wasSpawned = true;
                StartRoam();
                Relocate(Spawner.SpawnNear);
            }
            if (_placeAt > 0f && Time.time >= _placeAt) Place();
            if (_agent == null || _placeAt > 0f) return;

            if (CurrentMode == Mode.Perform && _body != null && _body.grabbed) _body.GrabRelease(false, 0.5f);

            switch (CurrentMode)
            {
                case Mode.Roam: RoamTick(); break;
                case Mode.Chase: ChaseTick(); break;
                case Mode.Perform: PerformTick(); break;
                case Mode.WalkOff: WalkOffTick(); break;
            }
            TurnBody();
        }

        /// <summary>Host: move her to a level point away from the players shortly (near = force start).</summary>
        internal void Relocate(bool near)
        {
            _placeNear = near;
            _placeAt = Time.time + 0.25f;
        }

        private void Place()
        {
            _placeAt = 0f;
            LevelPoint point = _enemy.TeleportToPoint(_placeNear ? 8f : 18f, _placeNear ? 22f : 60f);
            if (point == null) point = _enemy.TeleportToPoint(5f, 500f);
            _hasDest = false;
            _stuckAt = Time.time;
            _stuckPos = Feet;
            Kit.Info($"{who}: spawned at {(point != null ? point.transform.position.ToString() : "the default spot (no level point)")}, near={_placeNear}");
        }

        internal void StartRoam()
        {
            CurrentMode = Mode.Roam;
            _target = null;
            _hasDest = false;
            _pauseUntil = 0f;
            _stuckAt = Time.time;
        }

        internal void StartWalkOff(Vector3 awayFrom)
        {
            CurrentMode = Mode.WalkOff;
            _target = null;
            _walkOffUntil = Time.time + 25f;
            _hasDest = PickPoint(awayFrom, 18f, 60f, out _dest);
            _stuckAt = Time.time;
            _stuckPos = Feet;
            Kit.Info($"{who}: walking off");
        }

        internal void Perform(Vector3 spot)
        {
            CurrentMode = Mode.Perform;
            _target = null;
            _spot = spot;
            _nextPath = 0f;
        }

        internal void Warp()
        {
            if (_agent == null) return;
            _agent.Warp(_spot, true);
            _enemy.EnemyTeleported(_spot);
            Kit.Info($"{who}: warped to dance spot {_spot}");
        }

        private void Go(Vector3 dest, float speed)
        {
            _agent.OverrideAgent(speed, Mathf.Max(8f, speed * 4f), 0.3f);
            if (Time.time < _nextPath) return;
            _nextPath = Time.time + 0.25f;
            if (SampleNav(dest, 2.5f, out Vector3 p)) dest = p;
            _agent.SetDestination(dest);
        }

        private void Halt()
        {
            _agent.ResetPath();
            _agent.Stop(0.2f);
        }

        /// <summary>Nearest point on the navmesh this enemy walks on.</summary>
        internal bool SampleNav(Vector3 at, float range, out Vector3 result)
        {
            result = at;
            NavMeshAgent a = _agent != null ? _agent.Agent : null;
            if (a == null) return false;
            var filter = new NavMeshQueryFilter { agentTypeID = a.agentTypeID, areaMask = a.areaMask };
            if (!NavMesh.SamplePosition(at, out NavMeshHit hit, range, filter)) return false;
            result = hit.position;
            return true;
        }

        private bool PickPoint(Vector3 from, float min, float max, out Vector3 result)
        {
            result = Feet;
            LevelGenerator lg = LevelGenerator.Instance;
            if (lg == null || lg.LevelPathPoints == null || lg.LevelPathPoints.Count == 0) return false;
            var points = lg.LevelPathPoints;
            for (int i = 0; i < 40; i++)
            {
                LevelPoint p = points[UnityEngine.Random.Range(0, points.Count)];
                if (p == null || p.Truck) continue;
                float d = PlayerUtil.FlatDist(from, p.transform.position);
                if (i < 30 && (d < min || d > max)) continue;
                result = p.transform.position;
                return true;
            }
            return false;
        }

        // moves toward _dest; drops it on arrival or when no progress for 4 s
        private bool Walk(float speed)
        {
            if (!_hasDest) return false;
            if (PlayerUtil.FlatDist(Feet, _dest) < 1.2f) { _hasDest = false; return false; }
            if (Time.time - _stuckAt > 4f)
            {
                bool stuck = PlayerUtil.FlatDist(Feet, _stuckPos) < 0.4f;
                _stuckPos = Feet;
                _stuckAt = Time.time;
                if (stuck) { _hasDest = false; return false; }
            }
            Go(_dest, speed);
            return true;
        }

        private void RoamTick()
        {
            PlayerAvatar seen = Scan();
            if (seen != null)
            {
                _target = seen;
                _lastSeen = PlayerUtil.Pos(seen);
                _lastSeenAt = Time.time;
                _sees = true;
                CurrentMode = Mode.Chase;
                Kit.Info($"{who}: sees {seen.playerName}, chasing");
                return;
            }

            if (_hasDest)
            {
                if (!Walk(Cfg.RoamSpeed.Value)) { _pauseUntil = Time.time + UnityEngine.Random.Range(1f, 4f); Halt(); }
            }
            else if (Time.time >= _pauseUntil)
            {
                _hasDest = PickPoint(Feet, 6f, 35f, out _dest);
                _stuckAt = Time.time;
                _stuckPos = Feet;
                if (!_hasDest) _pauseUntil = Time.time + 1f;
            }
        }

        private void WalkOffTick()
        {
            if (Time.time >= _walkOffUntil || !Walk(Cfg.RoamSpeed.Value * 1.4f)) StartRoam();
        }

        private bool CanSee(PlayerAvatar p)
        {
            Vector3 eye = Head;
            Vector3 head = Sight.PlayerHead(p);
            Vector3 to = head - eye;
            float d = to.magnitude;
            if (d > Cfg.SightRange.Value) return false;
            to.y = 0f;
            // nothing behind her back unless it is very close
            if (d > 3.5f && _root != null && Vector3.Dot(_root.forward, to.normalized) < -0.1f) return false;
            return Sight.Clear(eye, head) || Sight.Clear(eye, PlayerUtil.Pos(p) + Vector3.up * 0.4f);
        }

        private static bool Eligible(PlayerAvatar p) => PlayerUtil.Alive(p) && !EncounterHost.OnCooldown(PlayerUtil.ActorOf(p));

        private PlayerAvatar Scan()
        {
            if (Time.time < _nextScan || EncounterHost.Active) return null;
            _nextScan = Time.time + 0.2f;
            PlayerAvatar best = null;
            float bestDist = float.MaxValue;
            foreach (PlayerAvatar p in SemiFunc.PlayerGetAll())
            {
                if (!Eligible(p)) continue;
                float d = Vector3.Distance(Feet, PlayerUtil.Pos(p));
                if (d >= bestDist || !CanSee(p)) continue;
                best = p;
                bestDist = d;
            }
            return best;
        }

        private void ChaseTick()
        {
            if (_target == null || !Eligible(_target) || EncounterHost.Active) { StartRoam(); return; }

            if (Time.time >= _nextScan)
            {
                _nextScan = Time.time + 0.2f;
                _sees = CanSee(_target);
            }
            Vector3 tp = PlayerUtil.Pos(_target);
            if (_sees) { _lastSeen = tp; _lastSeenAt = Time.time; }
            else
            {
                float unseen = Time.time - _lastSeenAt;
                if (unseen > 6f || (unseen > 2.5f && PlayerUtil.FlatDist(Feet, _lastSeen) < 1.4f))
                {
                    Kit.Info($"{who}: lost {_target.playerName}");
                    StartRoam();
                    return;
                }
            }

            Go(_sees ? tp : _lastSeen, Cfg.ChaseSpeed.Value);

            if (_sees && PlayerUtil.FlatDist(Feet, tp) <= Cfg.Reach.Value && Mathf.Abs(Feet.y - tp.y) < 1.8f)
                EncounterHost.Begin(this, _target);
        }

        private void PerformTick()
        {
            if (PlayerUtil.FlatDist(Feet, _spot) > 0.35f) Go(_spot, Cfg.ChaseSpeed.Value * 1.25f);
            else Halt();
        }

        // turn the physics body too, so its collider matches the model
        private void TurnBody()
        {
            if (_body == null || _body.followTarget == null) return;
            Vector3 dir = TryLookAt(out Vector3 look) ? look - _body.transform.position
                : (_agent.Agent != null ? _agent.Agent.velocity : Vector3.zero);
            dir.y = 0f;
            if (dir.sqrMagnitude < 0.04f) return;
            _body.followTarget.rotation = Quaternion.Slerp(_body.followTarget.rotation,
                Quaternion.LookRotation(dir.normalized, Vector3.up), 1f - Mathf.Exp(-6f * Time.deltaTime));
        }
    }
}
