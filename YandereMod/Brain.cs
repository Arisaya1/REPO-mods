using System.Collections.Generic;
using RepoModKit;
using UnityEngine;
using UnityEngine.AI;
using YandereMod.Logic;

namespace YandereMod
{
    /// <summary>Host-only behaviour: movement and the knife swing. Darling and mood in Brain.Social.cs, what players do to
    /// her and praise in Brain.Actions.cs, the hunt and apology in Brain.Hunt.cs, pranks in Brain.Mischief.cs and
    /// Brain.Pranks.cs, hugs, drags and ambushes in Brain.Attacks.cs, loot in Brain.Loot.cs, how she shows what she means
    /// (she never speaks) in Brain.Express.cs, mini games in Games/.</summary>
    internal sealed partial class Brain : MonoBehaviour
    {
        private enum S { Follow, FetchLoot, CarryLoot, FetchThrow, Aim, Nudge, Prank, SnapPause, Chase, Swing, Recover }

        private const float SwingWindup = 0.5f, SwingLength = 1.1f, SwingStartRange = 1.8f, SwingHitRange = 2.5f;

        internal readonly Mood Mood = new Mood();
        private S _state = S.Follow;
        private float _stateAt;

        private YumiView _view;
        private NavMeshAgent _agent;
        private NavMeshQueryFilter _filter;
        private NavMeshPath _path;
        private PlayerAvatar _her, _offender;

        private float _nextSync, _nextDest, _nextWarnScan, _nextWarnAt, _nextFake;
        private float _nextError, _nextSwing, _slowUntil, _nextStuckCheck, _nextTeleport, _nextStatus, _offMeshSince = -1f;
        private Vector3 _stuckFrom;
        private bool _swingResolved, _swingHit;
        private float _sprintSeen, _rageUntil, _frenzyUntil, _nextGamble, _spawnedAt;

        private readonly List<(float at, System.Action act)> _later = new List<(float, System.Action)>();
        private readonly Dictionary<EnemyParent, float> _warned = new Dictionary<EnemyParent, float>();

        private float Elapsed => Time.time - _stateAt;
        private bool Moving => _agent.enabled && _agent.velocity.sqrMagnitude > 0.09f;

        internal void Init(NavMeshAgent agent, NavMeshQueryFilter filter, Vector3 spot)
        {
            _view = GetComponent<YumiView>();
            _agent = agent;
            _filter = filter;
            _path = new NavMeshPath();
            _spawnedAt = Time.time;

            agent.agentTypeID = filter.agentTypeID;
            agent.areaMask = filter.areaMask;
            agent.radius = 0.3f;
            agent.height = 1.55f;
            agent.baseOffset = 0f;
            agent.acceleration = 30f;
            agent.angularSpeed = 0f;
            agent.updateRotation = false;
            agent.autoBraking = true;
            agent.obstacleAvoidanceType = ObstacleAvoidanceType.NoObstacleAvoidance;
            agent.enabled = true;
            bool warped = agent.Warp(spot);
            Kit.Info($"agent warped: {warped}, on navmesh: {agent.isOnNavMesh}");

            Mood.InsultCooldown = Cfg.InsultCooldown.Value;
            Mood.ComplimentCooldown = Cfg.ComplimentCooldown.Value;
            Mood.NeglectWarnAfter = Cfg.NeglectWarn.Value;
            Mood.NeglectStrikeAfter = Cfg.NeglectStrike.Value;
            Mood.ComplimentsPerForgive = Mathf.Max(1, Cfg.ComplimentsPerForgive.Value);
            Mood.Reset(Time.time);

            _nextFake = Time.time + Random.Range(150f, 240f);
            _nextHug = Time.time + Cfg.HugEvery.Value * 0.7f;
            _nextCreep = Time.time + 40f;
            _nextLoot = Time.time + 10f;
            _nextMischief = Time.time + 25f;
            _nextGame = Time.time + Cfg.GameEvery.Value * 0.5f;
            _nextHum = Time.time + 20f;
            _stuckFrom = spot;
            _stateAt = Time.time;
        }

        private void Go(S next, string why)
        {
            if (next == _state) return;
            Kit.Info($"state {_state} -> {next} ({why})");
            if (_state == S.Prank) EndJob();
            if (next == S.Follow) _forced = false;
            else if (_state == S.Follow) _stalk = Stalking.Off;   // busy with something else; she slips away again after
            _state = next;
            _stateAt = Time.time;
            _stuckFrom = transform.position;
            _nextStuckCheck = Time.time + 4f;
            if (_agent.enabled && _agent.isOnNavMesh)
            {
                _agent.isStopped = false;
                _agent.ResetPath();
            }
        }

        private void Later(float delay, System.Action act) => _later.Add((Time.time + delay, act));

        private void RunLater(float now)
        {
            for (int i = _later.Count - 1; i >= 0; i--)
            {
                if (i >= _later.Count || now < _later[i].at) continue;
                System.Action act = _later[i].act;
                _later.RemoveAt(i);
                act();
            }
        }

        private void Update()
        {
            if (!LevelState.InLevel() || !LevelState.IsHost) return;
            try { Tick(); }
            catch (System.Exception e)
            {
                if (Time.time < _nextError) return;
                _nextError = Time.time + 2f;
                Kit.Error("brain: " + e);
                DropErrand("error recovery");
                Go(Mood.Strikes >= 4 ? S.Chase : S.Follow, "error recovery");
            }
        }

        private void Tick()
        {
            float now = Time.time;
            WatchSprint();

            if (!_agent.isOnNavMesh) { Reattach(); Sync(now); return; }
            _offMeshSince = -1f;

            Devotion(now);
            MoodTick(now);
            ActionsTick(now);
            _armsOut = now < _armsUntil;

            switch (_state)
            {
                case S.Follow: Follow(now); break;
                case S.FetchLoot:
                case S.FetchThrow: Fetch(now); break;
                case S.CarryLoot: Carry(now); break;
                case S.Aim: Aim(now); break;
                case S.Nudge: Nudge(now); break;
                case S.Prank: PrankTick(now); break;
                case S.SnapPause:
                    Hold();
                    Face(_offender != null ? _offender : _her);
                    if (Elapsed > 2.5f) Go(S.Chase, "snapped");
                    break;
                case S.Chase: Chase(now); break;
                case S.Swing: Swing(now); break;
                case S.Recover:
                    Hold();
                    // a moment before she laughs about it
                    if (_swingHit && Elapsed > 0.4f) { _swingHit = false; if (Random.value < 0.5f) React(Feel.Laugh); }
                    if (Elapsed > 1.3f) Go(S.Chase, "recovered");
                    break;
            }

            Traps.HostTick(this);
            RunLater(now);
            Rotate();
            TeleportCheck(now);
            Expression(now);
            Warnings(now);
            Sync(now);
        }

        // ------------------------------------------------------------------ movement
        private void MoveTo(Vector3 where, float speed, float stopping)
        {
            // the last steps of a creep are slow enough to look like one (faster and her legs would be running)
            if (Time.time < _sneakUntil && _her != null && !Walking(_her) && Flat(where) < 3.5f) speed = Mathf.Min(speed, SneakPace);
            _agent.isStopped = false;
            _agent.speed = speed;
            _agent.stoppingDistance = stopping;
            if (_agent.pathPending || (Time.time < _nextDest && _agent.hasPath)) return;
            _nextDest = Time.time + 0.2f;
            if (Nav.Sample(_filter, where, 2.5f, out Vector3 p)) _agent.SetDestination(p);
        }

        private const float SneakPace = 1.1f;

        private static bool Walking(PlayerAvatar p)
        {
            PlayerController pc = p == SemiFunc.PlayerAvatarLocal() ? PlayerController.instance : null;
            return pc != null ? pc.moving : p.isMoving;
        }

        private void Hold()
        {
            _agent.isStopped = true;
            _agent.velocity = Vector3.zero;
        }

        private void Face(PlayerAvatar p)
        {
            if (p != null) FacePoint(PlayerUtil.Pos(p), 8f);
        }

        private void FacePoint(Vector3 point, float rate)
        {
            Vector3 d = point - transform.position; d.y = 0f;
            if (d.sqrMagnitude < 0.02f) return;
            transform.rotation = Quaternion.Slerp(transform.rotation, Quaternion.LookRotation(d), 1f - Mathf.Exp(-rate * Time.deltaTime));
        }

        private void Rotate()
        {
            if (_state == S.Swing || _state == S.Aim || _state == S.SnapPause) return;
            if (_dragged != null) { Face(_dragged); return; }   // she walks backwards, watching them
            Vector3 v = _agent.velocity; v.y = 0f;
            if (v.sqrMagnitude > 0.09f) FacePoint(transform.position + v, 10f);
            else if (Time.time < _lookUntil) FacePoint(_lookAt, 10f);
            else if (_state == S.Chase) FacePoint(_known, 8f);   // hunting: she only faces where she thinks you are
            else Face(_state == S.Recover ? _offender : _her != null ? _her : PlayerUtil.NearestAlive(transform.position));
        }

        private void Reattach()
        {
            if (_offMeshSince < 0f) { _offMeshSince = Time.time; Kit.Warn("agent is off the navmesh at " + transform.position); }
            if (Nav.Sample(_filter, transform.position, 3f, out Vector3 p)) _agent.Warp(p);
            PlayerAvatar anchor = _her != null ? _her : PlayerUtil.NearestAlive(transform.position);
            if (!_agent.isOnNavMesh && Time.time - _offMeshSince > 3f && anchor != null)
            {
                _offMeshSince = Time.time;
                TeleportNear(anchor, 3f, 9f, "off navmesh");
            }
        }

        internal bool TeleportNear(PlayerAvatar p, float minR, float maxR, string why, bool hiddenOnly = false)
        {
            if (p == null) return false;
            Vector3 at = PlayerUtil.Pos(p);
            if (!Nav.SpotNear(_filter, at, minR, maxR, true, out Vector3 spot) &&
                (hiddenOnly || !Nav.SpotNear(_filter, at, minR, maxR + 4f, false, out spot)))
            {
                Kit.Info($"teleport ({why}): no reachable spot near {Director.Name(p)}");
                return false;
            }
            TeleportTo(spot, $"{why}, near {Director.Name(p)}");
            return true;
        }

        private void TeleportTo(Vector3 spot, string why)
        {
            _agent.enabled = false;
            transform.position = spot;
            _agent.enabled = true;
            _agent.Warp(spot);
            _stuckFrom = spot;
            Kit.Info($"teleport ({why}) to {spot}");
        }

        private void TeleportCheck(float now)
        {
            if (_state == S.Swing || _state == S.Prank || now < _nextTeleport) return;   // pranks have their own timeouts
            bool chasing = _state == S.Chase;
            bool sneaking = _state == S.Follow && Sneaking;
            PlayerAvatar anchor = chasing ? _offender : _her;
            if (anchor == null) return;
            // hunting, she has no idea where you are beyond what she saw or heard: never teleports after you
            float dist = Vector3.Distance(transform.position, chasing ? _known : PlayerUtil.Pos(anchor));
            float minR = sneaking ? Cfg.StalkMin.Value : 4f;
            float maxR = sneaking ? Cfg.StalkMax.Value : 9f;

            if (!chasing && dist > Cfg.TeleportDistance.Value)
            {
                _nextTeleport = now + 3f;
                if (_state == S.Follow) _apart += 8f;   // they left her behind
                // while stalking she never pops up in view
                if (TeleportNear(anchor, minR, maxR, "too far", sneaking)) Go(S.Follow, "teleported");
                return;
            }

            if (now < _nextStuckCheck) return;
            bool wantsToMove = !_agent.isStopped && (_agent.pathPending || _agent.hasPath) && _agent.remainingDistance > _agent.stoppingDistance + 0.6f;
            bool unreachable = chasing && dist > 5f && _agent.pathStatus != NavMeshPathStatus.PathComplete;
            float moved = Vector3.Distance(transform.position, _stuckFrom);
            _stuckFrom = transform.position;
            _nextStuckCheck = now + 4f;
            if ((wantsToMove && moved < 0.35f) || (unreachable && moved < 1f))
            {
                Kit.Info($"stuck: moved {moved:0.00} m in 4 s, {dist:0.0} m from where she is headed, path {_agent.pathStatus}");
                _nextTeleport = now + 6f;
                if (sneaking) _hasGoal = false;
                if (chasing) HuntStuck(now);
                else if (dist > (sneaking ? maxR + 4f : 6f)) TeleportNear(anchor, minR, Mathf.Min(maxR, dist), "stuck", sneaking);
                else _agent.ResetPath();
            }
        }

        private void WatchSprint()
        {
            PlayerController pc = PlayerController.instance;
            if (pc == null || !pc.sprinting) return;
            Vector3 v = pc.Velocity; v.y = 0f;
            if (v.magnitude > _sprintSeen + 0.4f && v.magnitude < 20f)
            {
                _sprintSeen = v.magnitude;
                Kit.Info($"observed player sprint speed {_sprintSeen:0.00} m/s (chase speed {Cfg.ChaseSpeed.Value:0.00})");
            }
        }

        // ------------------------------------------------------------------ behaviour
        /// <summary>No darling yet: she drifts towards whoever is nearest but waits for them to make the last step.</summary>
        private void Shy(float now)
        {
            PlayerAvatar p = PlayerUtil.NearestAlive(transform.position);
            if (p == null) { Hold(); return; }
            float d = PlayerUtil.FlatDist(transform.position, PlayerUtil.Pos(p));
            if (now - _spawnedAt > 20f && d > 6.5f) MoveTo(PlayerUtil.Pos(p), Cfg.FollowSpeed.Value, 5.5f);
            else if (_agent.hasPath && _agent.remainingDistance <= _agent.stoppingDistance) _agent.ResetPath();
        }

        /// <summary>A level point well away from her darling (somewhere to hide stolen loot).</summary>
        private bool PickRoamGoal(out Vector3 goal)
        {
            goal = transform.position;
            if (LevelGenerator.Instance == null || !Nav.Sample(_filter, transform.position, 2f, out Vector3 from)) return false;
            List<LevelPoint> points = LevelGenerator.Instance.LevelPathPoints;
            Vector3 darling = _her != null ? PlayerUtil.Pos(_her) : transform.position;
            for (int i = 0; i < 15 && points.Count > 0; i++)
            {
                LevelPoint lp = points[Random.Range(0, points.Count)];
                if (lp == null) continue;
                Vector3 at = lp.transform.position;
                float mine = Vector3.Distance(at, transform.position);
                if (mine < 5f || mine > 40f || (i < 10 && PlayerUtil.FlatDist(at, darling) < 10f)) continue;
                if (!Nav.Sample(_filter, at, 1.5f, out Vector3 p) || !NavMesh.CalculatePath(from, p, _filter, _path) ||
                    _path.status != NavMeshPathStatus.PathComplete) continue;
                goal = p;
                return true;
            }
            return Nav.SpotNear(_filter, transform.position, 5f, 12f, false, out goal);
        }

        private void Swing(float now)
        {
            Hold();
            if (_offender == null) { Go(S.Chase, "lost target"); return; }
            Vector3 p = PlayerUtil.Pos(_offender);
            if (Elapsed < SwingWindup) FacePoint(p, 12f);
            else if (!_swingResolved)
            {
                _swingResolved = true;
                float d = PlayerUtil.FlatDist(transform.position, p);
                if (PlayerUtil.Alive(_offender) && d < SwingHitRange && Mathf.Abs(p.y - transform.position.y) < 1.8f)
                {
                    _swingHit = true;
                    Vector3 dir = p - transform.position; dir.y = 0f;
                    dir = dir.sqrMagnitude > 0.01f ? dir.normalized : transform.forward;
                    Net.Hit(PlayerUtil.ActorOf(_offender), dir, Net.HitBat, p + Vector3.up);
                }
                else Kit.Info($"swing missed (distance {d:0.00} m)");
            }
            if (Elapsed >= SwingLength)
            {
                if (_swingHit) _slowUntil = now + 4f;
                Go(S.Recover, _swingHit ? "hit" : "missed");
            }
        }

        // ------------------------------------------------------------------ sync
        private void Sync(float now)
        {
            _view.Carrying = _held != null;
            // while she has lost them the chase music fades: that is how you can tell
            _view.Chasing = (_state == S.Chase && _hunt != Hunt.Lost) || _state == S.Swing || _state == S.Recover;
            _view.Violent = Violent;
            _view.SweetFace = SweetAct && !_view.Violent;
            _view.Moving = Moving;
            _view.ArmsOut = _armsOut;
            _view.TargetActor = PlayerUtil.ActorOf(_state == S.Chase || _state == S.Swing || _state == S.Recover ? _offender : _her);
            int resting = Show.BaseIndex(Resting(now));
            Stage.For(_view).SetBase(Show.Bases[resting]);

            if (now >= _nextStatus)
            {
                _nextStatus = now + 10f;
                Kit.Info($"status: {_state}{(_state == S.Follow ? " (" + _stalk + ")" : _game != null ? " (" + _game.Name + ")" : "")}, strikes {Mood.Strikes}, pos {transform.position}, " +
                         $"{(_her != null ? PlayerUtil.FlatDist(transform.position, PlayerUtil.Pos(_her)).ToString("0.0") : "?")} m from {Director.Name(_her)}, " +
                         $"speed {_agent.velocity.magnitude:0.0}, {System.Math.Max(0.0, Mood.SinceCompliment(now)):0}s since compliment");
            }

            if (now < _nextSync) return;
            _nextSync = now + 0.1f;
            int flags = (_view.Carrying ? Net.FlagCarry : 0) | (_view.Chasing ? Net.FlagChase : 0) | (_view.Moving ? Net.FlagMove : 0) |
                        (_view.ArmsOut ? Net.FlagArms : 0) | (_view.Violent ? Net.FlagViolent : 0) | (_view.SweetFace ? Net.FlagSweetFace : 0) |
                        (resting << Net.BaseShift);
            Net.State(transform.position, transform.eulerAngles.y, Mood.Strikes, flags, _view.TargetActor);
        }

        private void OnDestroy()
        {
            if (_held != null) Release("she is gone", true);
            if (_gripped > 0) Net.GripEnd(_gripped);
            EndGame();
            DoorLock.Release("she is gone");
        }
    }
}
