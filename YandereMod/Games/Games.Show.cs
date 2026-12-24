using System.Collections.Generic;
using System.Text.RegularExpressions;
using RepoModKit;
using UnityEngine;

namespace YandereMod
{
    /// <summary>The face-to-face games: which hand, charades, copy me, the staring contest and the treasure hunt.</summary>
    internal sealed partial class Brain
    {
        // ------------------------------------------------------------------ which hand
        private sealed class WhichHand : MiniGame
        {
            private bool _offering;
            private int _prize;
            private float _until, _again;

            internal override string Name => "which hand";
            internal override string Icon => "n ? n";
            internal override float QuitDistance => 9f;

            internal override void Tick(float now)
            {
                if (!_offering)
                {
                    bool there = B.ComeBefore(Who, 1.4f);
                    if ((!there && now < Started + 8f) || Gap > 3f)
                    {
                        if (now > Started + 20f) Cancel("could not get in front of them");
                        return;
                    }
                    _offering = true;
                    _until = now + 18f;
                    _prize = Random.Range(1, 3);
                    Offer(now);
                    Show.Act(null, Emotes.Question, "hum");
                    Show.Sign("n ? n\nE", 18f);
                    Net.Prompt(Actor, 2);
                    return;
                }
                Watch();
                if (now >= _again) Offer(now);
                if (now < _until) return;
                Show.Act("shake_head", Emotes.Sweat, "sob");
                B.EndOfPatience(this);
            }

            private void Offer(float now)
            {
                Show.Once("offer_two_fists");
                _again = now + Mathf.Max(1f, Stage.LastDuration - 0.15f);
            }

            internal override void Choose(int choice, float now)
            {
                if (!_offering) return;
                Net.Prompt(Actor, 0);
                if (choice == _prize)
                {
                    Kit.Info("which hand: the right one");
                    B.GivePrize(Who);
                    Won("they picked the full hand");
                    return;
                }
                // the empty hand has a price
                switch (Random.Range(0, 3))
                {
                    case 0:
                        Net.Burst(Nav.Head(Who) + Nav.LookDir(Who) * 0.9f, 0);
                        Net.Sound("bonk", Them + Vector3.up, 15f);
                        break;
                    case 1: Net.Flashlight(Actor, 7f); break;
                    default: Net.Steps(Actor, 4f); break;
                }
                Lost("an empty hand");
            }
        }

        /// <summary>An offer nobody took up: it just ends, no penalty.</summary>
        private void EndOfPatience(MiniGame g)
        {
            g.Over = true;
            Kit.Info($"game {g.Name}: they never answered");
        }

        // ------------------------------------------------------------------ charades
        private enum Charade { None, Heavy, Fragile, Drink, Monster }

        private Charade _lastCharade;

        private static readonly Regex DrinkName =
            new Regex("Bottle|Cup|Goblet|Mug|Milk|Potion|Cocktail|Kettle|Chalice|Water|Sippy|Flask|Drink", RegexOptions.IgnoreCase);
        private static readonly Regex FragileName =
            new Regex("Vase|Glass|Crystal|Diamond|Globe|Egg|Ship in a bottle|Porcelain", RegexOptions.IgnoreCase);

        private static bool Obtainable(ValuableObject v)
        {
            PhysGrabObject o = v != null ? v.physGrabObject : null;
            if (o == null || o.dead || o.rb == null || !o.gameObject.activeInHierarchy) return false;
            RoomVolumeCheck room = v.roomVolumeCheck;
            return room == null || (!room.inTruck && !room.inExtractionPoint);
        }

        private static IEnumerable<Enemy> LiveMonsters()
        {
            if (EnemyDirector.instance == null) yield break;
            foreach (EnemyParent ep in EnemyDirector.instance.enemiesSpawned)
            {
                if (ep == null || !ep.Spawned || ep.Enemy == null) continue;
                Enemy e = ep.Enemy;
                if (e.CurrentState == EnemyState.Despawn || (e.HasHealth && e.Health != null && e.Health.dead)) continue;
                yield return e;
            }
        }

        private sealed class Charades : MiniGame
        {
            private Charade _kind;
            private float _heavyFrom, _fragileFrom, _until, _nextMime, _mimingUntil, _nextCheck, _nextSign, _looking;
            private bool _placed;
            private readonly HashSet<PhysGrabObject> _already = new HashSet<PhysGrabObject>();   // beside her before she asked

            internal override string Name => "charades";
            internal override string Icon => "m ? w";
            internal override float QuitDistance => 0f;
            internal override float MonsterRadius => _kind == Charade.Monster ? 0f : 7f;

            private string Symbol => _kind == Charade.Heavy ? "w" : _kind == Charade.Fragile ? "q" : _kind == Charade.Drink ? "p" : "m";
            private string Mime => _kind == Charade.Heavy ? "mime_heavy" : _kind == Charade.Fragile ? "mime_fragile"
                : _kind == Charade.Drink ? "mime_drink" : "mime_monster";

            /// <summary>Only asks for what this level has, and not the same kind twice running.</summary>
            internal override bool Prepare()
            {
                if (ValuableDirector.instance == null) return false;
                var masses = new List<float>();
                var frail = new List<float>();
                foreach (ValuableObject v in ValuableDirector.instance.valuableList)
                {
                    if (!Obtainable(v)) continue;
                    masses.Add(v.physGrabObject.rb.mass);
                    if (v.durabilityPreset != null) frail.Add(v.durabilityPreset.fragility);
                }
                // "heavy" and "fragile" are relative to what lies around here
                masses.Sort();
                frail.Sort();
                _heavyFrom = masses.Count > 0 ? Mathf.Max(2.5f, masses[(int)((masses.Count - 1) * 0.7f)]) : float.MaxValue;
                _fragileFrom = frail.Count > 0 ? Mathf.Max(1f, frail[(int)((frail.Count - 1) * 0.7f)]) : float.MaxValue;

                var options = new List<Charade>();
                foreach (Charade c in new[] { Charade.Heavy, Charade.Fragile, Charade.Drink })
                    foreach (ValuableObject v in ValuableDirector.instance.valuableList)
                        if (Obtainable(v) && Fits(v, c)) { options.Add(c); break; }
                foreach (Enemy unused in LiveMonsters()) { options.Add(Charade.Monster); break; }
                if (options.Count > 1) options.Remove(B._lastCharade);
                if (options.Count == 0) return false;
                _kind = options[Random.Range(0, options.Count)];
                return true;
            }

            private bool Fits(ValuableObject v, Charade c)
            {
                if (c == Charade.Drink) return DrinkName.IsMatch(v.name);
                if (c == Charade.Fragile)
                    return FragileName.IsMatch(v.name) || (v.durabilityPreset != null && v.durabilityPreset.fragility >= _fragileFrom);
                return v.physGrabObject.rb.mass >= _heavyFrom;
            }

            internal override void Begin(float now)
            {
                B._lastCharade = _kind;
                Kit.Info($"charades: wants {_kind} (heavy from mass {_heavyFrom:0.0}, fragile from {_fragileFrom:0})");
            }

            internal override void Tick(float now)
            {
                if (!_placed)
                {
                    if (!B.ComeBefore(Who, 2.2f) && now < Started + 8f) return;
                    _placed = true;
                    _until = now + Cfg.CharadeSeconds.Value;
                    _nextMime = now;
                    foreach (ValuableObject v in ValuableDirector.instance.valuableList)
                        if (v != null && v.physGrabObject != null && B.Flat(v.physGrabObject.transform.position) < 4f)
                            _already.Add(v.physGrabObject);
                }
                if (now >= _until) { Lost("time is up"); return; }

                if (now >= _nextSign)
                {
                    _nextSign = now + 1f;
                    Show.Sign(Symbol + " ?\n" + Mathf.CeilToInt(_until - now), 1.3f);
                }
                if (now >= _nextMime && Gap < 7f && Nav.Clear(B.transform.position + Vector3.up, Them + Vector3.up))
                {
                    _nextMime = now + 8f;
                    _mimingUntil = now + 3f;
                    Show.Act(Mime, Emotes.Question, _kind == Charade.Monster ? "growl" : _kind == Charade.Drink ? "hum" : "gasp");
                }
                if (now >= _mimingUntil && Gap > 5f) B.MoveTo(Them, Gap > 9f ? Cfg.RunSpeed.Value : Cfg.FollowSpeed.Value, 3.5f);
                else Watch();

                if (now < _nextCheck) return;
                _nextCheck = now + 0.2f;
                if (_kind == Charade.Monster) LookForMonster();
                else LookForItem();
            }

            private void LookForMonster()
            {
                Vector3 eye = Nav.Head(Who);
                bool seen = false;
                foreach (Enemy e in LiveMonsters())
                {
                    Vector3 at = e.CenterTransform != null ? e.CenterTransform.position : EnemyPos(e) + Vector3.up;
                    Vector3 to = at - eye;
                    if (to.magnitude < 25f && Vector3.Angle(Nav.LookDir(Who), to) < 18f && Nav.Sight(eye, at)) { seen = true; break; }
                }
                _looking = seen ? _looking + 0.2f : 0f;
                if (_looking >= 0.8f) Won("they went and looked at a monster");
            }

            private void LookForItem()
            {
                foreach (ValuableObject v in ValuableDirector.instance.valuableList)
                {
                    if (v == null || v.physGrabObject == null || v.physGrabObject.dead || v.physGrabObject.rb == null) continue;
                    PhysGrabObject o = v.physGrabObject;
                    if (B.Flat(o.transform.position) > 3.2f || Mathf.Abs(o.transform.position.y - B.transform.position.y) > 2.2f || !Fits(v, _kind))
                        continue;
                    bool held = false;
                    foreach (PhysGrabber g in o.playerGrabbing)
                        if (g != null && g.playerAvatar == Who) held = true;
                    // set down at her feet counts too, unless it was lying there all along
                    if (!held && (o.lastPlayerGrabbing != Who || _already.Contains(o))) continue;
                    Kit.Info($"charades: they brought {o.name}");
                    Won("they brought what she mimed");
                    return;
                }
            }
        }

        // ------------------------------------------------------------------ copy me
        private enum Move { None = -1, Crouch, Jump, Spin, LookUp, Wave }

        private static readonly string[] MoveClips = { "pose_crouch", "pose_jump", "pose_spin", "pose_lookup", "wave" };
        private static readonly char[] MoveSymbols = { 'd', '^', 'o', 'u', '<' };

        /// <summary>What a player just did with their body: crouched, jumped, turned right round, looked up or shook their
        /// view from side to side (their way of waving).</summary>
        private sealed class MoveWatch
        {
            private float _yaw, _y, _at, _spin, _swing, _swungAt, _restUntil;
            private int _way, _swings;
            private bool _primed, _low, _up;

            internal void Rest(float now)
            {
                _restUntil = now + 0.8f;
                _primed = false;
            }

            internal Move Tick(PlayerAvatar p, float now)
            {
                Vector3 look = Nav.LookDir(p);
                float yaw = Mathf.Atan2(look.x, look.z) * Mathf.Rad2Deg, y = PlayerUtil.Pos(p).y;
                bool low = IsLow(p), up = look.y > 0.7f;
                if (!_primed || now < _restUntil)
                {
                    _primed = true;
                    _yaw = yaw; _y = y; _at = now; _low = low; _up = up;
                    _spin = _swing = 0f;
                    _swings = _way = 0;
                    return Move.None;
                }
                float dt = now - _at;
                if (dt < 0.05f) return Move.None;
                float turn = Mathf.DeltaAngle(_yaw, yaw), rise = (y - _y) / dt;
                bool crouched = low && !_low, lookedUp = up && !_up;
                _yaw = yaw; _y = y; _at = now; _low = low; _up = up;

                if (Mathf.Abs(turn) > 1.5f)
                {
                    int way = turn > 0f ? 1 : -1;
                    if (way != _way)
                    {
                        if (_swing > 9f) { _swings++; _swungAt = now; }
                        if (Mathf.Abs(turn) > 5f) _spin = 0f;
                        _way = way;
                        _swing = 0f;
                    }
                    _swing += Mathf.Abs(turn);
                    _spin += turn;
                }
                if (now - _swungAt > 1.2f) _swings = 0;

                if (crouched) return Move.Crouch;
                if (rise > 1.6f && !p.isTumbling) return Move.Jump;
                if (lookedUp) return Move.LookUp;
                if (Mathf.Abs(_spin) > 300f) return Move.Spin;
                return _swings >= 3 ? Move.Wave : Move.None;
            }
        }

        private sealed class CopyMe : MiniGame
        {
            private readonly List<Move> _moves = new List<Move>();
            private readonly MoveWatch _watch = new MoveWatch();
            private int _phase, _index, _lives = 2;
            private float _next, _deadline;

            internal override string Name => "copy me";
            internal override string Icon => "i ^ o";
            internal override float QuitDistance => 14f;

            internal override void Begin(float now)
            {
                Add();
                Add();
            }

            private void Add()
            {
                int last = _moves.Count > 0 ? (int)_moves[_moves.Count - 1] : -1;
                int next = Random.Range(0, last < 0 ? 5 : 4);
                if (last >= 0 && next >= last) next++;
                _moves.Add((Move)next);
            }

            private string Progress() => new string('.', _index) + new string(',', _moves.Count - _index);

            private void Demonstrate(float now, float delay)
            {
                _phase = 1;
                _index = 0;
                _next = now + delay;
            }

            internal override void Tick(float now)
            {
                if (_phase == 0)
                {
                    if (B.ComeBefore(Who, 2.5f) || now > Started + 8f) Demonstrate(now, 0.8f);
                    return;
                }
                Watch();
                if (_phase == 1)
                {
                    // watch me
                    if (now < _next) return;
                    if (_index < _moves.Count)
                    {
                        int m = (int)_moves[_index++];
                        Show.Act(MoveClips[m], null, "count_beep");
                        Show.Sign("i\n" + MoveSymbols[m], 1.5f);
                        _next = now + Mathf.Max(1.8f, Stage.LastDuration + 0.4f);
                        return;
                    }
                    // your turn
                    _phase = 2;
                    _index = 0;
                    _deadline = now + 8f;
                    _watch.Rest(now - 0.5f);
                    Show.Act("beckon", Emotes.Exclaim, "giggle");
                    Show.Sign("n\n" + Progress(), 30f);
                    return;
                }

                Move did = _watch.Tick(Who, now), want = _moves[_index];
                if (did == want)
                {
                    _index++;
                    _deadline = now + 8f;
                    _watch.Rest(now);
                    Show.Act("nod", null, "giggle");
                    Show.Sign("v\n" + Progress(), 30f);
                    if (_index < _moves.Count) return;
                    if (_moves.Count >= 4) { Won("they copied her all the way"); return; }
                    Add();
                    Demonstrate(now, 1.6f);
                    return;
                }
                // spinning and waving happen by accident while looking about, so only the clear ones count against them
                bool wrong = did == Move.Crouch || did == Move.Jump || did == Move.LookUp;
                if (!wrong && now < _deadline) return;
                Show.Act("shake_head", Emotes.Sweat, "gasp");
                if (--_lives <= 0) { Lost("two mistakes"); return; }
                Show.Sign("x\nH h", 2f);
                Demonstrate(now, 2.2f);
            }
        }

        // ------------------------------------------------------------------ staring contest
        private sealed class Staring : MiniGame
        {
            private int _phase, _trick = -1;
            private float _until, _lapse, _nextTrick, _nextSign;
            private Vector3 _step;
            private bool _stepping;

            internal override string Name => "staring contest";
            internal override string Icon => "i i";
            internal override float QuitDistance => 8f;

            internal override void Tick(float now)
            {
                if (_phase == 0)
                {
                    if (!B.ComeBefore(Who, 2.2f) && now < Started + 8f) return;
                    _phase = 1;
                    _until = now + 3f;
                    return;
                }
                if (now >= _nextSign)
                {
                    _nextSign = now + 1f;
                    Show.Sign("i i\n" + Mathf.CeilToInt(Mathf.Max(0f, _until - now)), 1.3f);
                    if (_phase == 1) Show.Sound("count_beep");
                }
                if (_phase == 1)
                {
                    Watch();
                    if (now < _until) return;
                    _phase = 2;
                    _until = now + Cfg.StareSeconds.Value;
                    _nextTrick = now + 2f;
                    Show.Once("head_tilt");
                    return;
                }

                if (_stepping && B.Flat(_step) > 0.15f) B.MoveTo(_step, Cfg.FollowSpeed.Value * 0.6f, 0.05f);
                else
                {
                    _stepping = false;
                    Watch();
                }

                Vector3 eye = Nav.Head(Who), face = B.transform.position + Vector3.up * 1.3f * Cfg.ModelScale.Value;
                bool looking = Vector3.Angle(Nav.LookDir(Who), face - eye) < 22f && Nav.Clear(eye, face);
                _lapse = looking ? Mathf.Max(0f, _lapse - Time.deltaTime * 2f) : _lapse + Time.deltaTime;
                if (_lapse > 0.7f)
                {
                    Show.Act("point", Emotes.Exclaim, "scream_laugh");
                    Lost("they looked away");
                    return;
                }
                if (now >= _until)
                {
                    Show.Act("blush", Emotes.Heart, "gasp");
                    Won("they never looked away");
                    return;
                }
                if (now >= _nextTrick)
                {
                    _nextTrick = now + Random.Range(2.3f, 3.5f);
                    Trick(Them);
                }
            }

            /// <summary>Anything to make them look somewhere else.</summary>
            private void Trick(Vector3 them)
            {
                int next = Random.Range(0, _trick < 0 ? 8 : 7);
                if (_trick >= 0 && next >= _trick) next++;
                _trick = next;

                Vector3 to = them - B.transform.position;
                to.y = 0f;
                Vector3 side = Vector3.Cross(Vector3.up, to.normalized) * (Random.value < 0.5f ? 1f : -1f);
                switch (_trick)
                {
                    case 0: Net.Steps(Actor, 1.6f); break;
                    case 1: Net.Lights(them, 10f, 1.2f); break;
                    case 2: Net.Flashlight(Actor, 1.2f); break;
                    case 3: Show.Act("pose_spin", null, "giggle"); break;
                    case 4: Show.Act("point", Emotes.Exclaim, "gasp"); break;
                    case 5: Step(B.transform.position + side * 0.9f); break;
                    case 6:
                        Vector3 beside = Nav.Head(Who) + Nav.ViewForward(Who) * 0.8f + side * 1.4f;
                        Net.Burst(beside, 0);
                        Net.Sound("bonk", beside, 15f);
                        break;
                    default:
                        // right up close, or back again
                        Step(them - to.normalized * (to.magnitude > 1.6f ? 1.1f : 2.2f));
                        break;
                }
            }

            private void Step(Vector3 to) => _stepping = Nav.Sample(B._filter, to, 0.5f, out _step);
        }

        // ------------------------------------------------------------------ treasure hunt
        private sealed class Treasure : MiniGame
        {
            private Vector3 _spot;
            private float _until, _next, _last;
            private bool _givingUp, _opened;

            internal override string Name => "treasure hunt";
            internal override string Icon => "g ?";
            internal override float QuitDistance => 0f;
            internal override float MonsterRadius => 7f;

            internal override bool Prepare() =>
                Nav.SpotNear(B._filter, Them, 10f, 22f, true, out _spot) || Nav.SpotNear(B._filter, Them, 8f, 18f, false, out _spot);

            internal override void Begin(float now)
            {
                Net.Gift(1, _spot);
                _until = now + Cfg.TreasureSeconds.Value;
                _next = now + 3.5f;
                _last = B.WalkDistance(Them, _spot);
                Show.Act("beckon", Emotes.Exclaim, "giggle");
                Show.Sign("g ?", 3.5f);
                Kit.Info($"treasure hidden at {_spot}, {_last:0} m walk");
            }

            internal override void Tick(float now)
            {
                if (!_givingUp && PlayerUtil.FlatDist(Them, _spot) < 1.2f && Mathf.Abs(Them.y - _spot.y) < 1.6f)
                {
                    _opened = true;
                    Net.Gift(2, _spot);
                    B.GivePrize(Who);
                    Won("they found it");
                    return;
                }
                if (_givingUp)
                {
                    // she shows where it was
                    if (B.Flat(_spot) > 1f && now < _until) { B.MoveTo(_spot, Cfg.RunSpeed.Value, 0.8f); return; }
                    B.Hold();
                    B.LookAt(_spot);
                    Show.Act("point", Emotes.Sweat, "sob");
                    Lost("never found it");
                    return;
                }
                if (now >= _until)
                {
                    _givingUp = true;
                    _until = now + 8f;
                    Show.Act("shake_head", Emotes.Sweat);
                    return;
                }

                if (Gap > 4f) B.MoveTo(Them, Gap > 8f ? Cfg.RunSpeed.Value : Cfg.FollowSpeed.Value, 2.5f);
                else Watch();
                if (now < _next) return;
                _next = now + 2.8f;
                Clue();
            }

            /// <summary>Warmer: claps and flames, more of them the closer. Colder: a shaken head and snow.</summary>
            private void Clue()
            {
                float d = B.WalkDistance(Them, _spot);
                string heat = d < 4f ? "fff" : d < 9f ? "ff" : "f";
                if (d < _last - 0.8f) Show.Act("clap", null, d < 4f ? "giggle" : "count_beep");
                else if (d > _last + 0.8f)
                {
                    Show.Act("shake_head", null, "hum");
                    heat = "s";
                }
                else
                {
                    Show.Once("head_tilt");
                    if (d > 16f) heat = "s";
                }
                Show.Sign(heat, 2.3f);
                _last = d;
            }

            internal override void Cleanup()
            {
                if (!_opened) Net.Gift(0, _spot);
            }
        }
    }
}
