using System.Collections.Generic;
using RepoModKit;
using UnityEngine;
using UnityEngine.AI;

namespace ChibiClub
{
    internal enum Phase { Lurk, Windup, ChibiHunt, PlayerHunt, Leaving }

    /// <summary>
    /// The jealous girl, host only. She lurks and watches; jealousy fills while she can see a player near a chibi;
    /// full, she hunts every chibi, then every player, by sight and hearing, and finally gives up.
    /// </summary>
    internal sealed class GirlBrain
    {
        private const float SightRange = 22f, NoiseRange = 22f;

        internal readonly GirlView View;
        private readonly NavMeshAgent _agent;

        internal Phase Phase { get; private set; }
        internal float Jealousy;

        private PlayerAvatar _offender, _target, _victim;
        private ChibiBrain _prey;
        private Vector3 _lastDestination, _face, _lastKnown, _exit;
        private bool _hasFace, _canSee, _hasStrike;
        private int _stage;
        private float _phaseStart, _nextSense, _nextSound, _relocate, _blind, _stared, _pauseUntil, _strikeAt, _seenAt,
            _search, _progressAt, _bestDistance, _nextRepath, _nextHeard, _knownAt, _lookUntil;

        private readonly Dictionary<PlayerAvatar, Vector3> _was = new Dictionary<PlayerAvatar, Vector3>();
        private readonly Dictionary<PlayerAvatar, float> _spared = new Dictionary<PlayerAvatar, float>();

        internal GirlBrain(GirlView view, NavMeshAgent agent)
        {
            View = view;
            _agent = agent;
            _relocate = Time.time + 8f;
        }

        internal Vector3 Pos => View.transform.position;
        private Vector3 Eye => Pos + Vector3.up * (1.35f * Cfg.GirlScale.Value);

        internal void Tick(float dt)
        {
            if (View == null || _agent == null) return;
            if (!_agent.enabled || !_agent.isOnNavMesh) Nav.Warp(_agent, Pos);
            if (!_agent.isOnNavMesh) return;

            switch (Phase)
            {
                case Phase.Lurk: TickLurk(dt); break;
                case Phase.Windup: TickWindup(); break;
                case Phase.ChibiHunt: TickChibiHunt(); break;
                case Phase.PlayerHunt: TickPlayerHunt(dt); break;
                default: TickLeaving(); break;
            }
            Turn(dt);
        }

        private void Enter(Phase phase)
        {
            Kit.Info($"girl: {Phase} -> {phase}");
            Phase = phase;
            _phaseStart = Time.time;
            _pauseUntil = 0f;
            _hasStrike = false;
            _prey = null;
            _target = null;
            Halt();
        }

        // ------------------------------------------------------------------ lurking
        private void TickLurk(float dt)
        {
            if (Time.time >= _nextSense)
            {
                _nextSense = Time.time + 0.25f;
                Watch();
            }

            float rise = _offender != null ? dt / Cfg.JealousSeconds.Value : -dt / Cfg.CalmSeconds.Value;
            Jealousy = Mathf.Clamp01(Jealousy + rise);
            if (Jealousy >= 1f) { Snap(); return; }

            int stage = Jealousy >= 0.75f ? 3 : Jealousy >= 0.5f ? 2 : Jealousy >= 0.25f ? 1 : 0;
            if (stage != _stage)
            {
                Kit.Info($"girl: jealousy {Jealousy:0.00}, stage {_stage} -> {stage}");
                if (stage > _stage) _nextSound = 0f;
                _stage = stage;
            }
            if (_stage > 0 && Time.time >= _nextSound)
            {
                _nextSound = Time.time + (_stage == 1 ? 7f : _stage == 2 ? 3.2f : 3.8f);
                Grunt(_stage == 1 ? Snd.Hm : _stage == 2 ? Snd.Huff : Snd.Growl);
                if (_stage == 2 && Random.value < 0.5f) Grunt(Snd.Stomp);
            }
            View.SetPose(_stage == 3 ? GirlPose.Glow : _stage == 2 ? GirlPose.Huff : _stage == 1 ? GirlPose.Stare : GirlPose.Lurk);

            Vector3 focus = _offender != null ? Nav.Head(_offender) : ClosestChibi()?.Pos + Vector3.up * 0.3f ?? Director.Center;
            View.Aim = focus;
            View.HasAim = true;

            bool relocate = Time.time >= _relocate || _blind > 6f || _stared > 2.5f;
            if (_stage == 3 && _offender != null && PlayerUtil.FlatDist(Pos, Director.PosOf(_offender)) > 3.8f)
            {
                // creeping closer
                _agent.speed = 0.7f;
                if (Nav.Sample(Director.PosOf(_offender), 2f, out Vector3 p)) Move(p);
            }
            else if (_stage > 0 && _canSee) Halt();
            else if (relocate)
            {
                _relocate = Time.time + Random.Range(14f, 28f);
                _blind = 0f;
                _stared = 0f;
                if (LurkSpot(out Vector3 spot))
                {
                    _agent.speed = 1.6f;
                    Move(spot);
                }
            }
            if (!Moving()) Face(focus);
        }

        private void Watch()
        {
            _offender = null;
            _canSee = false;
            Vector3 eye = Eye;
            float radius = Cfg.JealousRadius.Value, closest = float.MaxValue;
            List<PlayerAvatar> players = SemiFunc.PlayerGetAll();

            foreach (ChibiBrain chibi in Director.Chibis)
            {
                Vector3 c = chibi.Pos + Vector3.up * 0.35f;
                if ((c - eye).sqrMagnitude > 25f * 25f) continue;
                bool seesChibi = Nav.Sight(eye, c);
                _canSee |= seesChibi;
                foreach (PlayerAvatar p in players)
                {
                    if (!PlayerUtil.Alive(p)) continue;
                    Vector3 them = Director.PosOf(p);
                    float d = PlayerUtil.FlatDist(them, chibi.Pos);
                    if (d > radius || d >= closest || Mathf.Abs(them.y - chibi.Pos.y) > 2f) continue;
                    if (!seesChibi && !Nav.Sight(eye, Nav.Head(p))) continue;
                    closest = d;
                    _offender = p;
                }
            }
            _blind = _canSee ? 0f : _blind + 0.25f;

            bool watched = false;
            foreach (PlayerAvatar p in players)
                if (PlayerUtil.Alive(p) && PlayerUtil.FlatDist(Director.PosOf(p), Pos) < 10f && Nav.Looking(p, eye, 0.9f) && Nav.Sight(Nav.Head(p), eye))
                    watched = true;
            // being stared at sends her off to another hiding place, unless she is too cross to care
            _stared = watched && _stage == 0 ? _stared + 0.25f : 0f;
        }

        private bool LurkSpot(out Vector3 spot)
        {
            ChibiBrain chibi = ClosestChibi();
            Vector3 at = chibi != null ? chibi.Pos : Director.Center;
            Vector3 low = at + Vector3.up * 0.35f;
            float up = 1.35f * Cfg.GirlScale.Value;
            return Nav.SpotNear(at, 6f, 13f, out spot, p => Nav.Sight(p + Vector3.up * up, low) && !Nav.Seen(p)) ||
                   Nav.SpotNear(at, 4f, 11f, out spot, p => Nav.Sight(p + Vector3.up * up, low)) ||
                   Nav.SpotNear(at, 4f, 9f, out spot);
        }

        private ChibiBrain ClosestChibi()
        {
            ChibiBrain best = null;
            float bd = float.MaxValue;
            foreach (ChibiBrain c in Director.Chibis)
            {
                float d = (c.Pos - Pos).sqrMagnitude;
                if (d < bd) { bd = d; best = c; }
            }
            return best;
        }

        // ------------------------------------------------------------------ rampage
        internal void Snap()
        {
            if (Phase != Phase.Lurk) return;
            Jealousy = 1f;
            PlayerAvatar who = _offender != null ? _offender : PlayerUtil.NearestAlive(Pos);
            Kit.Info($"girl: SNAP ({Director.Name(who)} got too close to the chibis)");
            if (who != null)
            {
                _lastKnown = Director.PosOf(who);
                Face(_lastKnown);
                View.Aim = Nav.Head(who);
                View.HasAim = true;
            }
            else _lastKnown = Pos;
            Enter(Phase.Windup);
            View.SetPose(GirlPose.Rampage);
            Grunt(Snd.Rage);
            foreach (ChibiBrain c in Director.Chibis) c.Flee();
        }

        /// <summary>Debug: forget it all.</summary>
        internal void Calm()
        {
            Jealousy = 0f;
            _stage = 0;
            _offender = null;
            Enter(Phase.Lurk);
            foreach (ChibiBrain c in Director.Chibis) c.Roam();
        }

        private void TickWindup()
        {
            View.SetPose(GirlPose.Rampage);
            if (Time.time - _phaseStart >= 3f) Enter(Phase.ChibiHunt);
        }

        private void TickChibiHunt()
        {
            if (Time.time < _pauseUntil)
            {
                if (_hasStrike && Time.time >= _strikeAt)
                {
                    _hasStrike = false;
                    if (_prey != null) Director.KillChibi(_prey);
                    _prey = null;
                }
                return;
            }
            View.SetPose(GirlPose.Rampage);

            if (_prey == null || !Director.Chibis.Contains(_prey))
            {
                _prey = ClosestChibi();
                _bestDistance = float.MaxValue;
                _progressAt = Time.time;
                if (_prey == null)
                {
                    Enter(Phase.PlayerHunt);
                    _search = 2f;
                    _seenAt = -99f;
                    _knownAt = Time.time;
                    Grunt(Snd.Rage);
                    return;
                }
            }

            Vector3 at = _prey.Pos;
            View.Aim = at;
            View.HasAim = true;
            float d = PlayerUtil.FlatDist(Pos, at);
            if (d < 0.95f && Mathf.Abs(at.y - Pos.y) < 1.2f)
            {
                Halt();
                Face(at);
                View.SetPose(GirlPose.Strike);
                _strikeAt = Time.time + 0.45f;
                _pauseUntil = Time.time + 1.9f;
                _hasStrike = true;
                return;
            }

            // stuck or cut off: she is simply there
            if (d < _bestDistance - 0.8f) { _bestDistance = d; _progressAt = Time.time; }
            else if (Time.time - _progressAt > 8f)
            {
                _progressAt = Time.time;
                _bestDistance = float.MaxValue;
                if (!Nav.SpotNear(at, 1.2f, 3f, out Vector3 beside, p => !Nav.Seen(p))) beside = at;
                Kit.Info($"girl: could not reach chibi {_prey.View.Id}, warping next to it");
                Nav.Warp(_agent, beside);
                return;
            }

            _agent.speed = Cfg.ChibiHuntSpeed.Value;
            Repath(at);
            _hasFace = false;
            if (Time.time >= _nextSound)
            {
                _nextSound = Time.time + Random.Range(2.5f, 4.5f);
                Grunt(Random.value < 0.6f ? Snd.Growl : Snd.Hm);
            }
        }

        private void TickPlayerHunt(float dt)
        {
            bool anyone = false;
            foreach (PlayerAvatar p in SemiFunc.PlayerGetAll()) anyone |= PlayerUtil.Alive(p);
            if (!anyone) { Leave("nobody left"); return; }
            if (Time.time - _phaseStart >= Cfg.HuntSeconds.Value) { Leave("gave up"); return; }

            if (Time.time >= _nextSense)
            {
                float since = 0.2f;
                _nextSense = Time.time + since;
                Sense(since);
            }

            if (Time.time < _pauseUntil)
            {
                if (_hasStrike && Time.time >= _strikeAt)
                {
                    _hasStrike = false;
                    Catch(_victim);
                }
                return;
            }
            View.SetPose(GirlPose.Rampage);

            float cap = PlayerController.instance != null && PlayerController.instance.SprintSpeed > 1f ? PlayerController.instance.SprintSpeed * 0.75f : 4f;
            _agent.speed = Mathf.Min(Cfg.PlayerHuntSpeed.Value, cap);
            bool sees = _target != null && PlayerUtil.Alive(_target) && Time.time - _seenAt < 0.5f;

            if (sees)
            {
                Vector3 them = Director.PosOf(_target);
                View.Aim = Nav.Head(_target);
                View.HasAim = true;
                if (PlayerUtil.FlatDist(Pos, them) < 1.15f && Mathf.Abs(them.y - Pos.y) < 1.7f && Nav.Sight(Eye, Nav.Head(_target)))
                {
                    Halt();
                    Face(them);
                    View.SetPose(GirlPose.Lunge);
                    _victim = _target;
                    _strikeAt = Time.time + 0.4f;
                    _pauseUntil = Time.time + 2.2f;
                    _hasStrike = true;
                    return;
                }
                Repath(them);
                _hasFace = false;
            }
            else
            {
                View.HasAim = false;
                // first to where she last saw or heard somebody (unless that spot turns out unreachable)
                if (_search <= 2f && Time.time - _knownAt < 10f && PlayerUtil.FlatDist(Pos, _lastKnown) > 1.3f &&
                    Nav.Sample(_lastKnown, 2f, out _))
                {
                    Repath(_lastKnown);
                    _hasFace = false;
                    _lookUntil = 0f;
                }
                else if (!Moving())
                {
                    // stop, look around, then poke about wider and wider
                    if (_lookUntil <= 0f) _lookUntil = Time.time + 1.2f;
                    else if (Time.time >= _lookUntil)
                    {
                        _lookUntil = 0f;
                        _search = Mathf.Min(16f, Mathf.Max(3f, _search + 1.5f));
                        if (Nav.SpotNear(_lastKnown, 1.5f, _search, out Vector3 spot)) Move(spot);
                    }
                }
            }
            if (Time.time >= _nextSound)
            {
                _nextSound = Time.time + Random.Range(3f, 6f);
                Grunt(sees ? Snd.Growl : Snd.Hm);
            }
        }

        /// <summary>Sight (a wide cone, walls block it) and the sound of running feet.</summary>
        private void Sense(float since)
        {
            Vector3 eye = Eye, forward = View.transform.forward;
            PlayerAvatar best = null;
            float bd = float.MaxValue;
            foreach (PlayerAvatar p in SemiFunc.PlayerGetAll())
            {
                if (!PlayerUtil.Alive(p)) { _was.Remove(p); continue; }
                Vector3 them = Director.PosOf(p);
                float speed = _was.TryGetValue(p, out Vector3 before) ? PlayerUtil.FlatDist(before, them) / since : 0f;
                _was[p] = them;
                if (_spared.TryGetValue(p, out float until) && Time.time < until) continue;

                float d = Vector3.Distance(Pos, them);
                float range = p.isCrouching || p.isCrawling ? SightRange * 0.45f : SightRange;
                Vector3 to = them - Pos;
                to.y = 0f;
                if (d <= range && (d < 3f || Vector3.Angle(forward, to) < 100f) &&
                    (Nav.Sight(eye, Nav.Head(p)) || Nav.Sight(eye, them + Vector3.up * 0.7f)))
                {
                    if (d < bd) { bd = d; best = p; }
                }
                else if (speed > 3.8f && speed < 15f && d < 11f) Heard(them, "footsteps");
            }
            if (best == null) return;
            if (best != _target) Kit.Info("girl: sees " + Director.Name(best));
            _target = best;
            _lastKnown = Director.PosOf(best);
            _seenAt = Time.time;
            _knownAt = Time.time;
            _search = 2f;
        }

        internal void Hear(Vector3 at, float reach)
        {
            if (Phase != Phase.PlayerHunt) return;
            if (Vector3.Distance(Pos, at) <= Mathf.Min(reach, NoiseRange)) Heard(at, "noise");
        }

        private void Heard(Vector3 at, string what)
        {
            if (Time.time - _seenAt < 0.6f) return;   // eyes beat ears
            _lastKnown = at;
            _knownAt = Time.time;
            _search = 2f;
            if (Time.time < _nextHeard) return;
            _nextHeard = Time.time + 3f;
            Kit.Info($"girl: heard {what} at {at}");
        }

        private void Catch(PlayerAvatar p)
        {
            if (!PlayerUtil.Alive(p)) return;
            Vector3 them = Director.PosOf(p);
            if (PlayerUtil.FlatDist(Pos, them) > 1.7f || !Nav.Sight(Eye, Nav.Head(p))) return;   // dodged it
            Kit.Info("girl: caught " + Director.Name(p));
            _spared[p] = Time.time + 6f;
            _target = null;
            _seenAt = -99f;
            _lastKnown = them;
            _knownAt = Time.time;
            Net.Kill(PlayerUtil.ActorOf(p), them);
        }

        // ------------------------------------------------------------------ leaving
        private void Leave(string why)
        {
            Kit.Info("girl: leaving, " + why);
            Enter(Phase.Leaving);
            View.SetPose(GirlPose.Leaving);
            View.HasAim = false;
            Grunt(Snd.Hm);
            LevelPoint far = SemiFunc.LevelPointGetFurthestFromPlayer(Pos, 10f);
            _exit = far != null ? far.transform.position : Pos;
            _agent.speed = 2f;
            if (Nav.Sample(_exit, 3f, out Vector3 p)) Move(p);
            _hasFace = false;
        }

        private void TickLeaving()
        {
            float age = Time.time - _phaseStart;
            if (age < 4f) return;
            if (age < 15f && Nav.Seen(Pos) && Moving()) return;
            Net.GirlGone("she left");
        }

        // ------------------------------------------------------------------ helpers
        private bool Moving() => _agent.pathPending || (_agent.hasPath && _agent.remainingDistance > 0.3f);

        private void Move(Vector3 to)
        {
            if ((_agent.hasPath || _agent.pathPending) && (to - _lastDestination).sqrMagnitude < 0.09f) return;
            _lastDestination = to;
            _agent.SetDestination(to);
        }

        private void Repath(Vector3 to)
        {
            if (Time.time < _nextRepath) return;
            _nextRepath = Time.time + 0.2f;
            if (Nav.Sample(to, 2f, out Vector3 p)) Move(p);
        }

        private void Halt()
        {
            if (_agent != null && _agent.enabled && _agent.isOnNavMesh && _agent.hasPath) _agent.ResetPath();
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
            if (dir.sqrMagnitude < 0.05f)
            {
                if (!_hasFace) return;
                dir = _face - Pos;
                dir.y = 0f;
            }
            if (dir.sqrMagnitude < 0.001f) return;
            View.transform.rotation = Quaternion.Slerp(View.transform.rotation, Quaternion.LookRotation(dir), 1f - Mathf.Exp(-6f * dt));
        }

        private void Grunt(Snd sound) => Net.Sound(-1, sound);
    }
}
