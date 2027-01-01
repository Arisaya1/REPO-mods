using RepoModKit;
using UnityEngine;
using UnityEngine.AI;

namespace ChibiClub
{
    internal enum Job { Roam, Guide, Alarm, Carry, Gift, Flee }

    /// <summary>One chibi's behaviour, host only. Director hands out the helpful jobs.</summary>
    internal sealed class ChibiBrain
    {
        private const float CarryReach = 3.5f;

        internal readonly ChibiView View;
        private readonly NavMeshAgent _agent;

        internal Job Job { get; private set; }
        internal PlayerAvatar Player { get; private set; }
        internal PhysGrabObject Carried { get; private set; }
        internal float AlarmReady;

        private ValuableObject _loot;
        private Transform _enemy;
        private Vector3 _goal, _lastDestination, _face;
        private bool _hasFace, _arrived, _helping;
        private float _started, _until, _nextSqueak, _pause, _lost, _lookUp;

        internal ChibiBrain(ChibiView view, NavMeshAgent agent)
        {
            View = view;
            _agent = agent;
            _nextSqueak = Time.time + Random.Range(2f, 10f);
        }

        internal Vector3 Pos => View.transform.position;
        /// <summary>Can be given something more useful to do.</summary>
        internal bool Free => Job == Job.Roam;

        // ------------------------------------------------------------------ jobs
        private void Begin(Job job, PlayerAvatar player)
        {
            if (Job == Job.Guide && job != Job.Guide) Director.GuideEnded();
            Job = job;
            Player = player;
            Carried = null;
            _loot = null;
            _enemy = null;
            _started = Time.time;
            _until = 0f;
            _lost = 0f;
            _arrived = false;
            _helping = false;
            _hasFace = false;
            _nextSqueak = Time.time + 0.2f;
            View.HasAim = false;
            View.Pose = ChibiPose.Stand;
        }

        internal void Roam()
        {
            Begin(Job.Roam, null);
            _pause = Time.time + Random.Range(0.3f, 1.5f);
            _nextSqueak = Time.time + Random.Range(6f, 16f);
        }

        internal void Guide(PlayerAvatar player, ValuableObject loot, Vector3 goal)
        {
            Begin(Job.Guide, player);
            _loot = loot;
            _goal = goal;
            _pause = Time.time + 1.4f;   // get their attention first
            Squeak(Snd.Question);
            _nextSqueak = Time.time + 2.6f;
            Kit.Info($"chibi {View.Id}: leading {Director.Name(player)} to {loot.name} ({PlayerUtil.FlatDist(Pos, goal):0} m)");
        }

        internal void Alarm(Transform enemy)
        {
            Begin(Job.Alarm, null);
            _enemy = enemy;
            _until = Time.time + 4f;
            AlarmReady = Time.time + 12f;
            _nextSqueak = 0f;
            Kit.Info($"chibi {View.Id}: ALARM, enemy at {enemy.position}");
        }

        internal void Carry(PlayerAvatar player, PhysGrabObject carried)
        {
            Begin(Job.Carry, player);
            Carried = carried;
            Kit.Info($"chibi {View.Id}: helping {Director.Name(player)} with {carried.name} (mass {carried.massOriginal:0.0})");
        }

        internal void Gift(PlayerAvatar player)
        {
            Begin(Job.Gift, player);
            Squeak(Snd.Question);
            Kit.Info($"chibi {View.Id}: bringing {Director.Name(player)} a little heal");
        }

        internal void Flee()
        {
            Begin(Job.Flee, null);
            _pause = 0f;
            _nextSqueak = Time.time + Random.Range(0.2f, 1.5f);
        }

        // ------------------------------------------------------------------ tick
        internal void Tick(float dt)
        {
            if (View == null || _agent == null) return;
            if (!_agent.enabled || !_agent.isOnNavMesh) Nav.Warp(_agent, Pos);
            if (!_agent.isOnNavMesh) return;

            switch (Job)
            {
                case Job.Guide: TickGuide(dt); break;
                case Job.Alarm: TickAlarm(); break;
                case Job.Carry: TickCarry(dt); break;
                case Job.Gift: TickGift(); break;
                case Job.Flee: TickFlee(); break;
                default: TickRoam(); break;
            }
            Turn(dt);
        }

        private void TickRoam()
        {
            _agent.speed = 1.2f;
            bool moving = Moving();
            if (!moving && Time.time >= _pause)
            {
                _pause = Time.time + Random.Range(2.5f, 6f);
                PlayerAvatar near = PlayerUtil.NearestAlive(Pos);
                // now and then trot over to somebody and stare up at them
                if (near != null && PlayerUtil.FlatDist(Pos, Director.PosOf(near)) < 6f && Random.value < 0.3f &&
                    Nav.SpotNear(Director.PosOf(near), 0.8f, 1.6f, out Vector3 by))
                {
                    Move(by);
                    _lookUp = Time.time + 7f;
                }
                else if (Nav.SpotNear(Director.Center, 0.5f, 4.5f, out Vector3 spot)) Move(spot);
            }

            View.Pose = ChibiPose.Stand;
            _hasFace = false;
            if (!moving && Time.time < _lookUp)
            {
                PlayerAvatar near = PlayerUtil.NearestAlive(Pos);
                if (near != null && PlayerUtil.FlatDist(Pos, Director.PosOf(near)) < 2.5f)
                {
                    View.Pose = ChibiPose.LookUp;
                    Face(Director.PosOf(near));
                }
            }
            if (Time.time >= _nextSqueak)
            {
                _nextSqueak = Time.time + Random.Range(7f, 20f);
                Squeak(Snd.Chirp);
            }
        }

        private void TickGuide(float dt)
        {
            if (_loot == null || _loot.discovered || Director.Grabbed(_loot))
            {
                // found it: celebrate, then go back to the others
                if (_until <= 0f)
                {
                    _until = Time.time + 2f;
                    Squeak(Snd.Happy);
                    Halt();
                }
                View.Pose = ChibiPose.Happy;
                View.HasAim = false;
                if (Time.time >= _until) Roam();
                return;
            }
            if (!PlayerUtil.Alive(Player) || Time.time - _started > 50f) { Roam(); return; }

            Vector3 them = Director.PosOf(Player);
            float away = PlayerUtil.FlatDist(Pos, them);
            _lost = away > 20f ? _lost + dt : 0f;
            if (_lost > 8f) { Roam(); return; }

            Vector3 loot = _loot.transform.position;
            View.Aim = loot;
            View.HasAim = true;

            if (!_arrived && (PlayerUtil.FlatDist(Pos, _goal) < 0.6f || (Time.time > _pause && _agent.hasPath && !_agent.pathPending && _agent.remainingDistance < 0.4f)))
            {
                _arrived = true;
                _until = 0f;
                _started = Time.time - 38f;   // wait there for about 12 s
                _nextSqueak = 0f;
            }

            if (_arrived || Time.time < _pause || away > 6f)
            {
                Halt();
                View.Pose = ChibiPose.Point;
                Face(_arrived || Time.time % 2.4f > 1.2f ? loot : them);
                if (Time.time >= _nextSqueak)
                {
                    _nextSqueak = Time.time + (_arrived ? 1.6f : 2.6f);
                    Squeak(_arrived ? Snd.Excited : Snd.Question);
                }
                return;
            }

            _agent.speed = 2.7f;
            Move(_goal);
            View.Pose = ChibiPose.Stand;
            _hasFace = false;
            if (Time.time >= _nextSqueak)
            {
                _nextSqueak = Time.time + 2.2f;
                Squeak(Snd.Chirp);
            }
        }

        private void TickAlarm()
        {
            if (_enemy == null || !_enemy.gameObject.activeInHierarchy || Time.time >= _until) { Roam(); return; }
            Halt();
            View.Pose = ChibiPose.Alarm;
            View.Aim = _enemy.position;
            View.HasAim = true;
            Face(_enemy.position);
            if (Time.time >= _nextSqueak)
            {
                _nextSqueak = Time.time + 1.3f;
                Squeak(Snd.Alarm);
            }
        }

        private void TickCarry(float dt)
        {
            bool held = Carried != null && PlayerUtil.Alive(Player) && Director.Holds(Player, Carried);
            _lost = held ? 0f : _lost + dt;
            if (Carried == null || !PlayerUtil.Alive(Player) || _lost > 2f) { Roam(); return; }

            Vector3 them = Director.PosOf(Player);
            float away = PlayerUtil.FlatDist(Pos, them);
            float side = View.Id % 2 == 0 ? 0.75f : -0.75f;
            Transform body = Player.playerTransform != null ? Player.playerTransform : Player.transform;
            Vector3 beside = them + body.right * side - body.forward * 0.4f;
            if (away > 18f) Nav.Warp(_agent, beside);
            else
            {
                _agent.speed = away > 3f ? 6f : 3.5f;
                if (away > 1.1f && Nav.Sample(beside, 1.5f, out Vector3 p)) Move(p);
                else Halt();
            }

            bool helps = held && Cfg.CarryHelp.Value && away <= CarryReach && Mathf.Abs(them.y - Pos.y) < 2f;
            if (helps)
            {
                // the game's own timed mass override: it lapses by itself a moment after we stop calling it
                Carried.OverrideMass(Carried.massOriginal * Cfg.CarryMassFactor.Value, 0.2f);
                if (!_helping)
                {
                    _helping = true;
                    Kit.Info($"chibi {View.Id}: lightening {Carried.name}, {Carried.massOriginal:0.00} -> {Carried.massOriginal * Cfg.CarryMassFactor.Value:0.00}");
                    Squeak(Snd.Happy);
                    _nextSqueak = Time.time + 3f;
                }
            }
            View.Pose = helps ? ChibiPose.Carry : ChibiPose.Stand;
            if (helps) Face(Carried.transform.position);
            else _hasFace = false;
            if (helps && Time.time >= _nextSqueak)
            {
                _nextSqueak = Time.time + Random.Range(2.5f, 5f);
                Squeak(Snd.Chirp);
            }
        }

        private void TickGift()
        {
            if (_arrived)
            {
                // healed already: a moment of being pleased about it
                if (Time.time >= _until) Roam();
                return;
            }
            if (!PlayerUtil.Alive(Player) || Time.time - _started > 15f) { Director.GiftFailed(); Roam(); return; }
            Vector3 them = Director.PosOf(Player);
            if (PlayerUtil.FlatDist(Pos, them) > 1.3f || Mathf.Abs(them.y - Pos.y) > 1.5f)
            {
                _agent.speed = 3.2f;
                if (Nav.Sample(them, 2f, out Vector3 p)) Move(p);
                _until = 0f;
                View.Pose = ChibiPose.Stand;
                _hasFace = false;
                return;
            }
            Halt();
            Face(them);
            View.Pose = ChibiPose.Gift;
            if (_until <= 0f) { _until = Time.time + 1.3f; return; }
            if (Time.time < _until) return;
            _arrived = true;
            _until = Time.time + 2f;
            View.Pose = ChibiPose.Happy;
            Director.GiveHeal(Player, Pos);
        }

        private void TickFlee()
        {
            GirlBrain girl = Director.Girl;
            Vector3 her = girl != null ? girl.Pos : Director.Center;
            float distance = PlayerUtil.FlatDist(Pos, her);
            _agent.speed = 1.8f;   // slower than she is: she will get there

            if (distance < 6f && Time.time >= _pause)   // further off they just cower
            {
                _pause = Time.time + (Moving() ? 2.5f : 1f);
                Vector3 best = Pos;
                float bestDistance = distance;
                for (int i = 0; i < 5; i++)
                    if (Nav.SpotNear(Pos, 3f, 7f, out Vector3 spot) && PlayerUtil.FlatDist(spot, her) > bestDistance)
                    {
                        best = spot;
                        bestDistance = PlayerUtil.FlatDist(spot, her);
                    }
                if (best != Pos) Move(best);
            }

            bool cornered = !Moving();
            View.Pose = cornered ? ChibiPose.Cower : ChibiPose.Alarm;
            View.HasAim = false;
            if (cornered) Face(her);
            else _hasFace = false;
            if (Time.time >= _nextSqueak)
            {
                _nextSqueak = Time.time + (distance < 5f ? Random.Range(0.6f, 1.2f) : Random.Range(2f, 4f));
                Squeak(Snd.Scared);
            }
        }

        // ------------------------------------------------------------------ helpers
        private bool Moving() => _agent.pathPending || (_agent.hasPath && _agent.remainingDistance > 0.25f);

        private void Move(Vector3 to)
        {
            if ((_agent.hasPath || _agent.pathPending) && (to - _lastDestination).sqrMagnitude < 0.09f) return;
            _lastDestination = to;
            _agent.SetDestination(to);
        }

        private void Halt()
        {
            if (_agent.hasPath) _agent.ResetPath();
        }

        private void Face(Vector3 at)
        {
            _face = at;
            _hasFace = true;
        }

        private void Turn(float dt)
        {
            Vector3 dir = _agent.velocity;
            dir.y = 0f;
            if (dir.sqrMagnitude < 0.09f)
            {
                if (!_hasFace) return;
                dir = _face - Pos;
                dir.y = 0f;
            }
            if (dir.sqrMagnitude < 0.001f) return;
            View.transform.rotation = Quaternion.Slerp(View.transform.rotation, Quaternion.LookRotation(dir), 1f - Mathf.Exp(-10f * dt));
        }

        private void Squeak(Snd sound) => Net.Sound(View.Id, sound);
    }
}
