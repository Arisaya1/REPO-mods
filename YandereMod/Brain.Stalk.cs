using RepoModKit;
using UnityEngine;
using UnityEngine.AI;

namespace YandereMod
{
    /// <summary>
    /// How she follows. Sweet (0 strikes): near, not underfoot. 1-3 strikes: she stalks. Trail out of sight, hide behind
    /// corners and doorframes, peek, watch from afar, freeze and duck away when looked at, and now and then stand silently
    /// right behind her darling.
    /// </summary>
    internal sealed partial class Brain
    {
        // everything from Trail on counts as sneaking
        private enum Stalking { Off, Near, Trail, Watch, Hide, Peek, Freeze, Duck, Creep, Behind }

        private Stalking _stalk;
        private float _stalkAt, _stalkUntil, _visibleUntil, _closerUntil, _slinkUntil;
        private float _nextCreep, _nextPick, _nextLook, _nextAim, _nextStalkLog, _nextHug;
        private int _unlogged;
        private Vector3 _cover, _peek, _openSide;   // _peek: at the corner's edge, hidden until she leans towards _openSide
        private bool _hasGoal, _hasPeek, _watched, _peekRight, _spotted;
        private float _nextTilt, _nextWave;

        private static readonly float[] PeekSteps = { 0.8f, -0.8f, 1.3f, -1.3f };
        private static readonly float[] BehindAngles = { 0f, 30f, -30f, 55f, -55f };

        private bool Sneaking => _stalk >= Stalking.Trail;

        private void Follow(float now)
        {
            if (Mood.Strikes >= 4) { Go(S.Chase, "snapped"); return; }
            if (_her == null) { _stalk = Stalking.Off; Shy(now); return; }
            Vector3 p = PlayerUtil.Pos(_her);
            float d = PlayerUtil.FlatDist(transform.position, p);
            int s = Mood.Strikes;

            if (now < _reactUntil) Stare(_reactFace ?? p);   // let the gesture be seen
            else if (s == 0 || now < _visibleUntil) StayNear(p, d);
            else Stalk(now, d);
            if (_state != S.Follow) return;   // she went in for a hug

            GameDirector(now, d);
            if (_state != S.Follow) return;
            if (s >= 2) Mischief(now);
            else if (d < 14f && _stalk < Stalking.Peek) Errands(now);
        }

        private void StayNear(Vector3 p, float d)
        {
            // sweet: now and then, when their back is turned, she holds on from behind
            if (Mood.Strikes == 0 && d < 3.5f && Time.time >= _nextHug && !LooksToward(_her, transform.position) && TryHug()) return;
            SetStalk(Stalking.Near, "staying near");
            float near = Cfg.FollowDistance.Value;
            if (d > near || Mathf.Abs(p.y - transform.position.y) > 1.5f)
                MoveTo(p, d > near + 4f ? Cfg.RunSpeed.Value : Cfg.FollowSpeed.Value, near * 0.7f);
            else if (_agent.hasPath && _agent.remainingDistance <= _agent.stoppingDistance) _agent.ResetPath();
        }

        private void Stalk(float now, float d)
        {
            Vector3 p = PlayerUtil.Pos(_her);
            float closer = Mood.Strikes >= 3 ? 0.8f : 1f;
            float min = Cfg.StalkMin.Value * closer, max = Mathf.Max(min + 3f, Cfg.StalkMax.Value * closer);
            if (now < _slinkUntil) { min = 12f; max = 20f; }
            if (now < _closerUntil) { min = 3.5f; max = 8f; }   // spoken to: stay within earshot

            if (!Sneaking) SetStalk(Stalking.Trail, "slipping out of sight");
            if (now >= _nextLook)
            {
                _nextLook = now + 0.1f;
                _watched = Sees(_her, transform.position);
                // caught leaning round the corner: a moment to see her, then she is gone
                if (_stalk == Stalking.Peek && !_spotted && Flat(_peek) < 0.6f && PeekSeen())
                {
                    _spotted = true;
                    _stalkUntil = Mathf.Min(_stalkUntil, now + 0.8f);
                    Show.Act(null, Emotes.Exclaim, "gasp");
                }
            }

            if (_watched && _stalk != Stalking.Freeze && _stalk != Stalking.Duck)
            {
                bool close = d < 4f;
                SetStalk(Stalking.Freeze, close ? "caught right behind you" : "looked at",
                    close ? Random.Range(1f, 1.6f) : Random.Range(0.4f, 1.1f));
                if (close) Show.Act("head_tilt", null, "giggle");
            }

            bool lurking = _stalk == Stalking.Trail || _stalk == Stalking.Watch || _stalk == Stalking.Hide || _stalk == Stalking.Peek;
            if (lurking && now >= _nextCreep && now >= _slinkUntil && d < 18f && !_her.isTumbling && !LooksToward(_her, transform.position))
            {
                TryCreep(now);
                d = PlayerUtil.FlatDist(transform.position, p);   // she may just have moved behind them
            }

            switch (_stalk)
            {
                case Stalking.Freeze:
                    Stare(p);
                    if (now < _stalkUntil) return;
                    if (!_watched) SetStalk(Stalking.Trail, "you looked away");
                    else if (PickCover(transform.position, 1.5f, 8f, Mathf.Max(d, min), 14f, out _cover, out _peek, out _hasPeek))
                        SetStalk(Stalking.Duck, "ducking out of sight", 6f);
                    else _stalkUntil = now + 1f;   // nowhere to go: she stares back
                    return;

                case Stalking.Duck:
                    MoveTo(_cover, Cfg.RunSpeed.Value, 0.2f);
                    if (Flat(_cover) < 0.5f || now > _stalkUntil) SetStalk(Stalking.Hide, "in cover", Random.Range(2f, 5f));
                    return;

                case Stalking.Hide:
                    Stare(p);
                    if (d > max + 2f || d < min - 3f) SetStalk(Stalking.Trail, "you moved");
                    else if (now >= _stalkUntil)
                    {
                        if (_hasPeek && !LooksToward(_her, transform.position)) SetStalk(Stalking.Peek, "peeking", Random.Range(3f, 7f));
                        else SetStalk(Stalking.Trail, "finding a new spot");
                    }
                    break;

                case Stalking.Peek:
                    // (if she cannot get quite there, she leans from where she is rather than never facing them)
                    if (Flat(_peek) > 0.15f && now - _stalkAt < 2.5f) MoveTo(_peek, SneakPace, 0.05f);
                    else
                    {
                        Stare(p);
                        if (now >= _nextPeekGiggle && Flat(_peek) < 0.6f) { _nextPeekGiggle = now + Random.Range(35f, 60f); Show.Sound("giggle"); }
                    }
                    if (d > max + 3f) SetStalk(Stalking.Trail, "you moved");
                    else if (now >= _stalkUntil) { _hasPeek = false; SetStalk(Stalking.Duck, "drawing back", 3f); }
                    break;

                case Stalking.Watch:
                    Stare(p);
                    if (d > max || d < min - 2f || now >= _stalkUntil) SetStalk(Stalking.Trail, "following");
                    break;

                case Stalking.Trail:
                    TrailTick(now, p, d, min, max);
                    break;

                case Stalking.Creep:
                    if (now >= _nextAim) { _nextAim = now + 0.3f; if (BehindSpot(out Vector3 aim)) _cover = aim; }
                    MoveTo(_cover, Cfg.FollowSpeed.Value, 0.1f);
                    if (d < 2.6f && !LooksToward(_her, transform.position))
                        SetStalk(Stalking.Behind, "right behind you", Random.Range(6f, 12f));
                    else if (now > _stalkUntil) SetStalk(Stalking.Trail, "gave up creeping");
                    break;

                case Stalking.Behind:
                    if (d <= 2.4f && now >= _nextTilt) { _nextTilt = now + Random.Range(4f, 7f); Show.Once("head_tilt"); }
                    if (d <= 2.4f) Stare(p);
                    else if (BehindSpot(out Vector3 back)) MoveTo(back, Cfg.FollowSpeed.Value, 0.3f);
                    else MoveTo(p, Cfg.FollowSpeed.Value, 1.8f);
                    if (now - _stalkAt > 2f && d <= 2.4f && !_watched && now >= _nextHug && TryHug()) return;
                    if (d > 7f || now >= _stalkUntil) SetStalk(Stalking.Trail, "melting away");
                    break;
            }
        }

        private bool TryHug()
        {
            _nextHug = Time.time + Cfg.HugEvery.Value * Random.Range(0.8f, 1.3f);
            return Random.value < 0.6f && BackHug();
        }

        /// <summary>Keep pace from cover to cover; with no cover about, watch from a distance.</summary>
        private void TrailTick(float now, Vector3 p, float d, float min, float max)
        {
            if (_hasGoal)
            {
                float away = PlayerUtil.FlatDist(_cover, p);
                if (away > max + 3f || away < min - 3f || now - _stalkAt > 12f) { _hasGoal = false; _stalkAt = now; }
            }
            if (!_hasGoal && now >= _nextPick)
            {
                _nextPick = now + 1.2f;
                _hasGoal = PickCover(p, min, max, (min + max) * 0.5f, 30f, out _cover, out _peek, out _hasPeek);
            }

            if (_hasGoal)
            {
                MoveTo(_cover, d > max + 5f ? Cfg.RunSpeed.Value : Cfg.FollowSpeed.Value, 0.2f);
                if (Flat(_cover) < 0.5f) SetStalk(Stalking.Hide, "behind cover", Random.Range(3f, 7f));
            }
            else if (d > max) MoveTo(p, d > max + 5f ? Cfg.RunSpeed.Value : Cfg.FollowSpeed.Value, max * 0.8f);
            else if (d >= min - 2f) SetStalk(Stalking.Watch, "watching from a distance", Random.Range(3f, 6f));
            else Stare(p);   // too close and nowhere to hide
        }

        /// <summary>Walk up behind, or if that is a long way round simply be there when nobody is looking.</summary>
        private void TryCreep(float now)
        {
            if (!BehindSpot(out Vector3 spot)) { _nextCreep = now + 5f; return; }
            _nextCreep = now + Cfg.CreepEvery.Value * (Mood.Strikes >= 3 ? 0.7f : 1f) * Random.Range(0.7f, 1.3f);
            if (Nav.Sample(_filter, transform.position, 2f, out Vector3 from) && Walk(from, spot, out float length) && length <= 12f)
            {
                _cover = spot;
                SetStalk(Stalking.Creep, "creeping up behind you", 8f);
            }
            else if (!Nav.Seen(spot) && !Nav.Seen(transform.position))
            {
                TeleportTo(spot, "appearing behind her darling");
                SetStalk(Stalking.Behind, "right behind you", Random.Range(6f, 12f));
            }
        }

        private void Stare(Vector3 at)
        {
            Hold();
            LookAt(at);
        }

        // ------------------------------------------------------------------ sight and spots
        /// <summary>No line of sight from the player's eyes to a body standing there, wherever they look.</summary>
        private static bool Covered(PlayerAvatar p, Vector3 floor)
        {
            Vector3 head = Nav.Head(p);
            return !Nav.Sight(head, floor + Vector3.up * 1.4f) && !Nav.Sight(head, floor + Vector3.up * 0.6f);
        }

        private static bool Sees(PlayerAvatar p, Vector3 floor)
        {
            Vector3 to = floor + Vector3.up * 1.1f - Nav.Head(p);
            return to.magnitude < 30f && Vector3.Angle(Nav.LookDir(p), to) < 52f && !Covered(p, floor);
        }

        /// <summary>Roughly facing that way, walls or not: turning your back is her chance to move.</summary>
        private static bool LooksToward(PlayerAvatar p, Vector3 at)
        {
            Vector3 to = at - PlayerUtil.Pos(p); to.y = 0f;
            return Vector3.Dot(Nav.ViewForward(p), to.normalized) > 0.25f;
        }

        private bool Walk(Vector3 from, Vector3 to, out float length)
        {
            length = 0f;
            if (!NavMesh.CalculatePath(from, to, _filter, _path) || _path.status != NavMeshPathStatus.PathComplete) return false;
            Vector3[] c = _path.corners;
            for (int i = 1; i < c.Length; i++) length += Vector3.Distance(c[i - 1], c[i]);
            return true;
        }

        /// <summary>
        /// A reachable spot around `around` that her darling cannot see into, best a corner or doorframe edge (`peek` is
        /// the short step that brings the darling back into view), and best behind their back.
        /// </summary>
        private bool PickCover(Vector3 around, float minR, float maxR, float ideal, float maxWalk,
            out Vector3 cover, out Vector3 peek, out bool hasPeek)
        {
            cover = peek = transform.position;
            hasPeek = false;
            if (!Nav.Sample(_filter, transform.position, 2f, out Vector3 from)) return false;
            Vector3 her = PlayerUtil.Pos(_her), view = Nav.ViewForward(_her);
            float mine = PlayerUtil.FlatDist(transform.position, her);
            float best = float.MinValue;

            for (int i = 0; i < 28; i++)
            {
                Vector2 r = Random.insideUnitCircle.normalized * Random.Range(minR, maxR);
                if (!Nav.Sample(_filter, around + new Vector3(r.x, 0f, r.y), 1.2f, out Vector3 c) || Mathf.Abs(c.y - her.y) > 2.5f) continue;
                float away = PlayerUtil.FlatDist(c, her);
                if (away < 2.5f || !Covered(_her, c) || !Walk(from, c, out float length) || length > maxWalk) continue;

                Vector3 to = c - her; to.y = 0f;
                float score = Random.value - length / 10f - Mathf.Abs(away - ideal) / 6f - Vector3.Dot(view, to.normalized) * 1.5f;
                if (away < mine - 2f && mine < ideal) score -= 2f;   // hiding must not take her towards them

                Vector3 side = Vector3.Cross(Vector3.up, to.normalized), edge = c;
                bool corner = false;
                foreach (float step in PeekSteps)
                {
                    if (!Nav.Sample(_filter, c + side * step, 0.3f, out Vector3 q) || Covered(_her, q) ||
                        !Nav.Clear(c + Vector3.up, q + Vector3.up)) continue;
                    corner = true;
                    edge = q;
                    break;
                }
                if (corner) score += 2.5f;
                if (score <= best) continue;
                best = score;
                cover = c;
                peek = edge;
                hasPeek = corner;
            }
            if (hasPeek) peek = Lean(cover, peek);
            return best > float.MinValue;
        }

        /// <summary>From cover towards the open side: the last spot that is still hidden, where only a lean shows her.</summary>
        private Vector3 Lean(Vector3 cover, Vector3 open)
        {
            Vector3 hidden = cover, seen = open;
            for (int i = 0; i < 4; i++)
            {
                Vector3 mid = (hidden + seen) * 0.5f;
                if (Covered(_her, mid)) hidden = mid;
                else seen = mid;
            }
            _openSide = open - cover;
            _openSide.y = 0f;
            _openSide = _openSide.normalized;
            return hidden;
        }

        /// <summary>Is her darling looking at where her head pokes out?</summary>
        private bool PeekSeen()
        {
            // where the peek_left / peek_right clips put her head
            Vector3 head = transform.position + (Vector3.up * 1.2f + _openSide * 0.27f) * Cfg.ModelScale.Value;
            Vector3 eye = Nav.Head(_her), to = head - eye;
            return to.magnitude < 25f && Vector3.Angle(Nav.LookDir(_her), to) < 30f && Nav.Sight(eye, head);
        }

        /// <summary>Floor just behind her darling.</summary>
        private bool BehindSpot(out Vector3 spot)
        {
            Vector3 p = PlayerUtil.Pos(_her), back = -Nav.ViewForward(_her);
            foreach (float angle in BehindAngles)
            {
                if (!Nav.Sample(_filter, p + Quaternion.AngleAxis(angle, Vector3.up) * back * 1.7f, 0.6f, out spot)) continue;
                if (Mathf.Abs(spot.y - p.y) < 0.8f && PlayerUtil.FlatDist(spot, p) > 1.1f && Nav.Clear(p + Vector3.up, spot + Vector3.up))
                    return true;
            }
            spot = p;
            return false;
        }

        private void SetStalk(Stalking next, string why, float seconds = 0f)
        {
            _stalkUntil = Time.time + seconds;
            if (next == _stalk) return;
            bool quiet = next == Stalking.Near && _stalk == Stalking.Off;   // back from an errand, nothing changed
            _stalk = next;
            _stalkAt = Time.time;
            if (next == Stalking.Trail) _hasGoal = false;
            if (next == Stalking.Peek && _her != null)
            {
                // which shoulder to lean past: the open side as seen from her, facing her darling
                Vector3 facing = PlayerUtil.Pos(_her) - _peek;
                facing.y = 0f;
                _peekRight = Vector3.Dot(_openSide, Vector3.Cross(Vector3.up, facing.normalized)) > 0f;
                _spotted = false;
            }
            if (quiet) return;
            // one line every few seconds is enough; standing behind you always shows
            if (Time.time < _nextStalkLog && next != Stalking.Behind) { _unlogged++; return; }
            _nextStalkLog = Time.time + 4f;
            float d = _her != null ? PlayerUtil.FlatDist(transform.position, PlayerUtil.Pos(_her)) : -1f;
            Kit.Info($"stalk: {next} ({why}), {d:0.0} m from her darling{(_unlogged > 0 ? $", {_unlogged} changes unlogged" : "")}");
            _unlogged = 0;
        }
    }
}
