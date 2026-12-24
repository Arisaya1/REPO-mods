using System.Collections.Generic;
using RepoModKit;
using UnityEngine;

namespace YandereMod
{
    /// <summary>The running games: hide and seek, red light green light, tag and the hot potato heart.</summary>
    internal sealed partial class Brain
    {
        // ------------------------------------------------------------------ hide and seek
        /// <summary>Her eyes for hide and seek: what is in front of her, not behind walls, closer if you keep low.</summary>
        private bool Spots(PlayerAvatar p)
        {
            Vector3 feet = PlayerUtil.Pos(p), to = feet - transform.position;
            bool low = IsLow(p);
            if (to.magnitude > (low ? 6f : 13f) || Mathf.Abs(to.y) > 3f) return false;
            to.y = 0f;
            if (to.magnitude > 1.5f && Vector3.Angle(transform.forward, to) > 80f) return false;
            Vector3 eye = transform.position + Vector3.up * 1.36f * Cfg.ModelScale.Value;
            Vector3 head = p == SemiFunc.PlayerAvatarLocal() ? Nav.Head(p) : feet + Vector3.up * (low ? 0.5f : 1.4f);
            return Nav.Sight(eye, head) || (!low && Nav.Sight(eye, feet + Vector3.up * 0.8f));
        }

        private List<Vector3> SearchPlaces(Vector3 around)
        {
            var places = new List<Vector3>();
            if (LevelGenerator.Instance != null)
                foreach (LevelPoint lp in LevelGenerator.Instance.LevelPathPoints)
                {
                    if (lp == null) continue;
                    Vector3 at = lp.transform.position;
                    if (PlayerUtil.FlatDist(at, around) < 28f && Mathf.Abs(at.y - around.y) < 3f && Nav.Sample(_filter, at, 1.5f, out Vector3 p))
                        places.Add(p);
                }
            for (int i = 0; i < 6; i++)
                if (Nav.SpotNear(_filter, around, 4f, 18f, false, out Vector3 spot)) places.Add(spot);
            return places;
        }

        private sealed class HideSeek : MiniGame
        {
            private int _phase, _count = 10;
            private float _next, _until, _seekFrom, _foundAt, _seenFor, _linger, _walkSince, _nextHum;
            private Vector3 _spot, _goal, _theirStart;
            private bool _hasGoal;
            private List<Vector3> _places;

            internal override string Name => "hide and seek";
            internal override string Icon => "c ?";
            internal override float QuitDistance => 45f;
            internal override Vector3 Anchor => _spot;

            internal override void Begin(float now)
            {
                _spot = B.transform.position;
                _theirStart = Them;
                _next = now + 1.3f;
            }

            internal override void Tick(float now)
            {
                if (_phase == 0)
                {
                    // turned away with her hands over her eyes, counting down
                    B.Hold();
                    B.LookAt(B.transform.position * 2f - _theirStart);
                    B.Pose("count_eyes_covered");
                    if (now < _next) return;
                    _next = now + 1f;
                    if (_count > 0)
                    {
                        Show.Sound("count_beep");
                        Show.Sign("c\n" + _count--, 1.3f);
                        return;
                    }
                    _phase = 1;
                    _seekFrom = now;
                    _until = now + Cfg.SeekSeconds.Value;
                    _places = B.SearchPlaces(_spot);
                    Show.Act("head_tilt", Emotes.Exclaim, "giggle");
                    return;
                }
                if (_phase == 2) { Fetch(now); return; }

                if (now >= _next)
                {
                    _next = now + 1f;
                    Show.Sign("i\n" + Mathf.CeilToInt(Mathf.Max(0f, _until - now)), 1.3f);
                }
                if (now >= _until) { Won("they stayed hidden"); return; }
                if (now >= _nextHum) { _nextHum = now + Random.Range(5f, 8f); Show.Sound("hum"); }

                _seenFor = B.Spots(Who) ? _seenFor + Time.deltaTime : 0f;
                if (_seenFor > 0.35f)
                {
                    _phase = 2;
                    _foundAt = now;
                    Show.Act("point", Emotes.Exclaim, "giggle");
                    return;
                }
                if (B.Noisy(Who)) Head(Them, now);
                Search(now);
            }

            private void Head(Vector3 to, float now)
            {
                _goal = to;
                _hasGoal = true;
                _linger = 0f;
                _walkSince = now;
            }

            private void Search(float now)
            {
                if (!_hasGoal)
                {
                    if (_places.Count == 0) _places = B.SearchPlaces(_spot);
                    if (_places.Count == 0) { B.Hold(); return; }
                    // somewhere near, not always the nearest
                    int best = 0;
                    float score = float.MaxValue;
                    for (int i = 0; i < _places.Count; i++)
                    {
                        float s = PlayerUtil.FlatDist(_places[i], B.transform.position) + Random.Range(0f, 9f);
                        if (s < score) { score = s; best = i; }
                    }
                    Head(_places[best], now);
                    _places.RemoveAt(best);
                }
                if (_linger <= 0f)
                {
                    B.MoveTo(_goal, Cfg.FollowSpeed.Value * 0.85f, 0.4f);
                    if (B.Flat(_goal) < 0.8f || now - _walkSince > 10f)
                    {
                        _linger = now + 2.2f;
                        Show.Act("head_tilt", Emotes.Question);
                    }
                    return;
                }
                B.Hold();
                float yaw = _linger - now > 1.1f ? 80f : -80f;
                B.LookAt(B.transform.position + Quaternion.AngleAxis(yaw, Vector3.up) * B.transform.forward * 3f);
                if (now >= _linger) _hasGoal = false;
            }

            private void Fetch(float now)
            {
                if (!InReach(1.6f) && now < _foundAt + 10f) { B.MoveTo(Them, Cfg.RunSpeed.Value, 1.2f); return; }
                Watch();
                if (_foundAt - _seekFrom < 4f && PlayerUtil.FlatDist(Them, _theirStart) < 2f) Lost("they did not even hide");
                else Won("she found her darling");
            }
        }

        // ------------------------------------------------------------------ red light, green light
        private sealed class RedLight : MiniGame
        {
            private enum Phase { Placing, Green, Turning, Red, Caught }

            private Phase _phase;
            private Vector3 _stand, _theyWere;
            private float _until, _deadline, _grace;
            private int _lives = 3;
            private bool _armed;

            internal override string Name => "red light, green light";
            internal override string Icon => "R G";

            internal override void Begin(float now)
            {
                _deadline = now + 100f;
                Place(now);
            }

            private void Place(float now)
            {
                _stand = B.transform.position;
                for (int i = 0; i < 12; i++)
                {
                    if (!Nav.SpotNear(B._filter, Them, 7f, 11f, false, out Vector3 spot) ||
                        !Nav.Clear(spot + Vector3.up, Them + Vector3.up)) continue;
                    _stand = spot;
                    break;
                }
                _phase = Phase.Placing;
                _until = now + 6f;
            }

            private string Board(char light) => light + "\n" + new string('H', Mathf.Max(0, _lives)) + new string('h', 3 - Mathf.Max(0, _lives));

            /// <summary>Behind her back, from them.</summary>
            private Vector3 Away()
            {
                Vector3 d = B.transform.position - Them;
                d.y = 0f;
                return B.transform.position + d.normalized * 3f;
            }

            private void Green(float now)
            {
                _phase = Phase.Green;
                _until = now + Random.Range(2.2f, 4.5f);
                Net.Music(true);
                Show.Sign(Board('G'), 8f);
            }

            internal override void Tick(float now)
            {
                if (now > _deadline) { Lost("too slow"); return; }
                // while she looks, only someone who has stopped moving gets to touch her
                if ((_phase == Phase.Green || _phase == Phase.Turning) && InReach(1.7f)) { Won("they reached her"); return; }

                switch (_phase)
                {
                    case Phase.Placing:
                        B.Skip();
                        B.MoveTo(_stand, Cfg.RunSpeed.Value, 0.2f);
                        if (B.Flat(_stand) > 0.6f && now < _until) return;
                        if (B.Flat(_stand) > 3f && !Nav.Seen(_stand)) B.TeleportTo(_stand, "red light, green light");
                        Green(now);
                        break;

                    case Phase.Green:
                        B.Hold();
                        B.LookAt(Away());
                        if (now < _until) return;
                        // the music stops: she is about to look
                        _phase = Phase.Turning;
                        _until = now + 0.7f;
                        Net.Music(false);
                        Show.Act("head_tilt", null, "count_beep");
                        break;

                    case Phase.Turning:
                        B.Hold();
                        B.LookAt(now > _until - 0.35f ? Them : Away());
                        if (now < _until) return;
                        _phase = Phase.Red;
                        _until = now + Random.Range(1.8f, 3.2f);
                        _grace = now + 0.45f;
                        _armed = false;
                        Show.Sign(Board('R'), 8f);
                        break;

                    case Phase.Red:
                        Watch();
                        if (now >= _grace)
                        {
                            if (!_armed) { _armed = true; _theyWere = Them; }
                            else if (Vector3.Distance(Them, _theyWere) > 0.35f) { Caught(now); return; }
                            if (InReach(1.7f)) { Won("they reached her"); return; }
                        }
                        if (now >= _until) Green(now);
                        break;

                    default:
                        Watch();
                        if (now < _until) return;
                        if (_lives <= 0) Lost("caught three times");
                        else Place(now);
                        break;
                }
            }

            private void Caught(float now)
            {
                _lives--;
                _phase = Phase.Caught;
                _until = now + 1.8f;
                Show.Act("point", Emotes.Exclaim, "gasp");
                Show.Sign("x\n" + new string('H', _lives) + new string('h', 3 - _lives), 2f);
                Kit.Info($"red light: caught moving, {_lives} lives left");
            }

            internal override void Cleanup() => Net.Music(false);
        }

        // ------------------------------------------------------------------ tag
        private Vector3 FleeSpot(Vector3 from)
        {
            Vector3 best = transform.position;
            if (!Nav.Sample(_filter, transform.position, 2f, out Vector3 me)) return best;
            float score = float.MinValue, gap = PlayerUtil.FlatDist(me, from);
            Vector3 away = me - from;
            away.y = 0f;
            for (int i = 0; i < 18; i++)
            {
                Vector2 r = Random.insideUnitCircle.normalized * Random.Range(4f, 10f);
                if (!Nav.Sample(_filter, me + new Vector3(r.x, 0f, r.y), 1.5f, out Vector3 c) || !Walk(me, c, out float length) ||
                    length > 18f) continue;
                Vector3 to = c - me;
                to.y = 0f;
                float s = PlayerUtil.FlatDist(c, from) - length * 0.3f + Vector3.Dot(to.normalized, away.normalized) * 4f + Random.value;
                if (PlayerUtil.FlatDist(c, from) < gap - 1f) s -= 4f;   // not back past them
                if (s <= score) continue;
                score = s;
                best = c;
            }
            return best;
        }

        private sealed class Tag : MiniGame
        {
            private bool _fleeing, _hasGoal;
            private float _until, _since, _pauseUntil, _nextPause, _repick, _nextSign, _nextWave;
            private Vector3 _goal;

            internal override string Name => "tag";
            internal override string Icon => "n !";
            internal override float QuitDistance => 35f;

            internal override void Tick(float now)
            {
                if (!_fleeing)
                {
                    if (!InReach(1.4f))
                    {
                        B.Sneak();
                        B.MoveTo(Them, Gap > 5f ? Cfg.RunSpeed.Value : Cfg.FollowSpeed.Value, 0.8f);
                        if (now > Started + 20f) Cancel("could not reach them");
                        return;
                    }
                    _fleeing = true;
                    _since = now;
                    _until = now + Cfg.TagSeconds.Value;
                    _nextPause = now + Random.Range(6f, 9f);
                    Show.Act("point", Emotes.Heart, "giggle");
                    Net.Tap(Actor);
                    return;
                }

                if (now >= _nextSign)
                {
                    _nextSign = now + 1f;
                    Show.Sign("n !\n" + Mathf.CeilToInt(Mathf.Max(0f, _until - now)), 1.3f);
                }
                if (now > _since + 1.5f && InReach(1.35f))
                {
                    Show.Act("blush", Emotes.Heart, "giggle");
                    Won("they caught her");
                    return;
                }
                if (now >= _until) { Lost("she got away"); return; }

                if (now < _pauseUntil) { Watch(); return; }
                if (Gap > 13f)
                {
                    // waits for them to catch up
                    Watch();
                    if (now >= _nextWave) { _nextWave = now + 3f; Show.Act("wave", null, "giggle"); }
                    return;
                }
                if (now >= _nextPause)
                {
                    _pauseUntil = now + 1.8f;
                    _nextPause = now + Random.Range(6f, 9f);
                    _hasGoal = false;
                    Show.Act("wave", null, "giggle");
                    return;
                }
                if (!_hasGoal || B.Flat(_goal) < 1f || now >= _repick)
                {
                    _goal = B.FleeSpot(Them);
                    _hasGoal = true;
                    _repick = now + 1.6f;
                }
                B.Skip();
                B.MoveTo(_goal, Cfg.TagSpeed.Value, 0.3f);
            }
        }

        // ------------------------------------------------------------------ hot potato heart
        private sealed class HotPotato : MiniGame
        {
            private static readonly float[] Fuses = { 11f, 9f, 7.5f };

            private int _phase, _catches;
            private float _until, _fuse, _nextSign;
            private Vector3 _spot;

            internal override string Name => "hot potato heart";
            internal override string Icon => "H !";

            internal override void Begin(float now) => Place(now);

            private void Place(float now)
            {
                _spot = B.transform.position;
                for (int i = 0; i < 12; i++)
                {
                    if (!Nav.SpotNear(B._filter, Them, 5f, 8f, false, out Vector3 spot) ||
                        !Nav.Clear(spot + Vector3.up, Them + Vector3.up)) continue;
                    _spot = spot;
                    break;
                }
                _phase = 0;
                _until = now + 4f;
            }

            internal override void Tick(float now)
            {
                if (_phase == 0)
                {
                    B.Skip();
                    B.MoveTo(_spot, Cfg.RunSpeed.Value, 0.3f);
                    if (B.Flat(_spot) > 0.7f && now < _until) return;
                    _phase = 1;
                    _until = now + 0.45f;
                    Show.Act("toss", null, "giggle");
                    return;
                }
                Watch();
                if (_phase == 1)
                {
                    if (now < _until) return;
                    _fuse = Fuses[_catches];
                    _until = now + 0.6f + _fuse;
                    _nextSign = now;
                    _phase = 2;
                    Net.Heart(1, Actor, _fuse, B.HandPosition("HandR"));
                    return;
                }

                if (now >= _nextSign)
                {
                    _nextSign = now + 1f;
                    Show.Sign("H\n" + Mathf.CeilToInt(Mathf.Max(0f, _until - now)), 1.3f);
                }
                if (now > _until - _fuse && InReach(1.8f))
                {
                    Net.Heart(2, Actor, 0f, Them);
                    if (++_catches >= Fuses.Length) { Won("they always brought it back"); return; }
                    Show.Act("clap", Emotes.Heart, "giggle");
                    Place(now);
                    return;
                }
                if (now < _until) return;
                Net.Heart(3, Actor, 0f, Them);
                Net.Prank(Actor, Vector3.up * 3.5f, 0, 1.1f, 3f, Them + Vector3.up);
                Show.Act("point", Emotes.Exclaim, "scream_laugh");
                Lost("it popped");
            }

            internal override void Cleanup() => Net.Heart(0, Actor, 0f, Vector3.zero);
        }
    }
}
