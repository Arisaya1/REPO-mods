using RepoModKit;
using UnityEngine;

namespace YandereMod
{
    /// <summary>
    /// Snapped: a real hunt. She only knows what she sees or hears. Sight: chase. Sight broken: go where she last saw or
    /// heard you, search around it, then lose you. After a while she comes to, apologises and offers help.
    /// </summary>
    internal sealed partial class Brain
    {
        private enum Hunt { Pursue, Trail, Search, Lost }

        private Hunt _hunt;
        private Vector3 _known;   // where she last saw or heard them
        private float _knownAt, _seenAt = -100f, _nextSense, _searchUntil, _lostSince, _nextFound, _nextSearchLine, _pointSince, _lingerUntil;
        private bool _lostThem, _hasPoint, _calledOut;
        private Vector3 _point;

        /// <summary>At the snap she knows where the offender is; from then on only what her senses tell her.</summary>
        private void StartHunt(float now)
        {
            _known = _offender != null ? PlayerUtil.Pos(_offender) : transform.position;
            _knownAt = now + 2.5f;   // the glare before she moves
            _seenAt = -100f;
            _hunt = Hunt.Trail;
            _lostThem = false;
            _calledOut = false;
            _hasPoint = false;
        }

        private void Chase(float now)
        {
            if (Mood.Strikes < 4) { Go(S.Follow, "no longer snapped"); return; }
            if (now >= _rageUntil) { ComeTo(now, "the rage has burnt out"); return; }
            if (!PlayerUtil.Alive(_offender))
            {
                _offender = PlayerUtil.NearestAlive(transform.position);
                if (_offender != null) Kit.Info("hunt target is now " + Director.Name(_offender));
                _known = transform.position;   // she has to find the new one
                _knownAt = now;
                _seenAt = -100f;
                BeginSearch(now);
            }
            if (_offender == null) { Hold(); return; }

            Sense(now);
            bool frenzy = now < _frenzyUntil;
            float speed = Cfg.ChaseSpeed.Value * (frenzy ? Cfg.FrenzySpeed.Value : 1f) * (now < _slowUntil ? 0.55f : 1f);
            bool inSight = now - _seenAt < 0.5f;

            switch (_hunt)
            {
                case Hunt.Pursue:
                    if (!inSight) { SetHunt(Hunt.Trail, "lost sight, heading to the last place"); break; }
                    Vector3 p = PlayerUtil.Pos(_offender);
                    MoveTo(p, speed, 0.9f);
                    if (now >= _nextSwing && PlayerUtil.FlatDist(transform.position, p) < SwingStartRange && Mathf.Abs(p.y - transform.position.y) < 1.6f
                        && Nav.Clear(transform.position + Vector3.up, p + Vector3.up))
                    {
                        _nextSwing = now + Cfg.SwingCooldown.Value * (frenzy ? 0.6f : 1f);
                        _swingResolved = false;
                        _swingHit = false;
                        Go(S.Swing, "in range");
                        Net.Swing(PlayerUtil.ActorOf(_offender));
                        if (Random.value < 0.35f) Show.Sound(Random.value < 0.5f ? "scream_laugh" : "growl");
                    }
                    break;

                case Hunt.Trail:
                    MoveTo(_known, speed * 0.9f, 0.6f);
                    if (Flat(_known) < 1.5f || now - _knownAt > 8f) BeginSearch(now);
                    break;

                case Hunt.Search:
                    if (now >= _searchUntil)
                    {
                        SetHunt(Hunt.Lost, "gave up on that spot");
                        _lostSince = now;
                        _hasPoint = false;
                        React(Feel.Lost);
                        break;
                    }
                    Poke(now, 2f, 7f, Cfg.FollowSpeed.Value);
                    break;

                case Hunt.Lost:
                    if (now - _lostSince > Cfg.LostSeconds.Value) { ComeTo(now, "lost them"); return; }
                    Poke(now, 6f, 16f, Cfg.FollowSpeed.Value * 0.75f);
                    break;
            }
        }

        private void BeginSearch(float now)
        {
            SetHunt(Hunt.Search, "searching");
            _searchUntil = now + Cfg.SearchSeconds.Value;
            _lostThem = true;
            _hasPoint = false;
            if (now >= _nextSearchLine) { React(Feel.Searching); _nextSearchLine = now + 15f; }
        }

        private void SetHunt(Hunt next, string why)
        {
            if (next == _hunt) return;
            _hunt = next;
            Kit.Info($"hunt: {next} ({why})");
        }

        private void HuntStuck(float now)
        {
            _hasPoint = false;
            if (_hunt == Hunt.Pursue || _hunt == Hunt.Trail) BeginSearch(now);
            else if (!Nav.Seen(transform.position) && Nav.SpotNear(_filter, _known, 2f, 6f, true, out Vector3 spot))
                TeleportTo(spot, "stuck while searching");
        }

        /// <summary>Walk to a spot around the last known position, stop, look one way and the other, pick the next.</summary>
        private void Poke(float now, float minR, float maxR, float speed)
        {
            if (!_hasPoint)
            {
                if (!Nav.SpotNear(_filter, _known, minR, maxR, false, out _point)) { Hold(); return; }
                _hasPoint = true;
                _pointSince = now;
                _lingerUntil = 0f;
            }
            if (_lingerUntil <= 0f)
            {
                MoveTo(_point, speed, 0.3f);
                if (Flat(_point) < 0.8f || now - _pointSince > 6f) _lingerUntil = now + 2f;
                return;
            }
            Hold();
            float yaw = _lingerUntil - now > 1f ? 80f : -80f;
            LookAt(transform.position + Quaternion.AngleAxis(yaw, Vector3.up) * transform.forward * 3f);
            if (now >= _lingerUntil) _hasPoint = false;
        }

        // ------------------------------------------------------------------ senses
        private static bool IsLow(PlayerAvatar p)
        {
            if (p.isTumbling) return true;
            PlayerController pc = p == SemiFunc.PlayerAvatarLocal() ? PlayerController.instance : null;
            return pc != null ? pc.Crouching || pc.Crawling : p.isCrouching || p.isCrawling;
        }

        /// <summary>Eyes: in range, in front of her (or very close), and not behind level geometry or a door.</summary>
        private bool CanSee(PlayerAvatar p)
        {
            Vector3 feet = PlayerUtil.Pos(p), to = feet - transform.position;
            bool low = IsLow(p);
            float d = to.magnitude;
            if (d > Cfg.SightRange.Value * (low ? 0.4f : 1f)) return false;
            to.y = 0f;
            if (d > (low ? 1.2f : 3f) && Vector3.Angle(transform.forward, to) > 100f) return false;
            Vector3 eye = transform.position + Vector3.up * 1.36f * Cfg.ModelScale.Value;
            bool local = p == SemiFunc.PlayerAvatarLocal();
            Vector3 head = local ? Nav.Head(p) : feet + Vector3.up * (low ? 0.5f : 1.4f);
            return Nav.Sight(eye, head) || (!low && Nav.Sight(eye, feet + Vector3.up * 0.8f));
        }

        /// <summary>Running carries; walking upright only when close; crouched and crawling are silent.</summary>
        private bool Noisy(PlayerAvatar p)
        {
            float d = Vector3.Distance(transform.position, PlayerUtil.Pos(p));
            PlayerController pc = p == SemiFunc.PlayerAvatarLocal() ? PlayerController.instance : null;
            bool sprinting = pc != null ? pc.sprinting : p.isSprinting;
            bool moving = Walking(p);
            return (sprinting && d < 14f) || (moving && !IsLow(p) && d < 5f);
        }

        private void Sense(float now)
        {
            if (now < _nextSense) return;
            _nextSense = now + 0.15f;
            if (CanSee(_offender))
            {
                if (_lostThem && now >= _nextFound)
                {
                    _nextFound = now + 8f;
                    React(Feel.Found);
                }
                // one laugh when the chase itself begins
                else if (!_calledOut && !_lostThem) { _calledOut = true; Show.Sound("scream_laugh"); }
                _lostThem = false;
                SetHunt(Hunt.Pursue, "sees them");
                _known = PlayerUtil.Pos(_offender);
                _knownAt = _seenAt = now;
            }
            else if (Noisy(_offender)) Heard(PlayerUtil.Pos(_offender), "footsteps");
        }

        private void Heard(Vector3 at, string what)
        {
            _known = at;
            _knownAt = Time.time;
            _hasPoint = false;
            if (_hunt != Hunt.Pursue) SetHunt(Hunt.Trail, "heard " + what);
        }

        private bool Hunting => _state == S.Chase || _state == S.Swing || _state == S.Recover;

        /// <summary>One of the game's noises. It counts when it comes from right by the one she is after.</summary>
        internal void HeardSound(Vector3 at, float reach)
        {
            if (!Hunting || !PlayerUtil.Alive(_offender) || PlayerUtil.FlatDist(at, PlayerUtil.Pos(_offender)) > 5f ||
                Vector3.Distance(at, transform.position) > Mathf.Max(16f, reach)) return;
            Heard(at, "a noise");
        }

        private void HeardVoice(PlayerAvatar who, float dist)
        {
            if (Hunting && who == _offender && dist < 22f) Heard(PlayerUtil.Pos(who), "their voice");
        }

        // ------------------------------------------------------------------ coming to
        private void ComeTo(float now, string why)
        {
            Kit.Info($"she comes to ({why})");
            PlayerAvatar who = PlayerUtil.Alive(_offender) ? _offender : _her;
            Calm(now, "came to");
            _sweetUntil = now + 35f;
            _cryUntil = now + 4f;
            _tiredUntil = now + 9f;
            React(Feel.Sorry);
            if (!PlayerUtil.Alive(who)) return;
            if (_her == null) Imprint(who, "apologising");
            Offer(who);
        }

        /// <summary>She comes over to make it up to them: a small heal, now and then a fake that hurts.</summary>
        private void Offer(PlayerAvatar who)
        {
            float until = Time.time + 30f, done = 0f, cried = Time.time + 3f;
            bool fake = Random.value < Cfg.FakeHelpChance.Value;
            StartJob("offering help", now =>
            {
                if (!PlayerUtil.Alive(who)) return true;
                Vector3 p = PlayerUtil.Pos(who);
                if (done > 0f) { Hold(); LookAt(p); return now > done; }
                if (now < cried) { Hold(); LookAt(p); return false; }   // in tears first
                if (Flat(p) > 1.8f || Mathf.Abs(p.y - transform.position.y) > 1.6f || !Nav.Clear(transform.position + Vector3.up, p + Vector3.up))
                {
                    MoveTo(p, Cfg.FollowSpeed.Value, 1.3f);
                    return now > until;
                }
                Hold();
                LookAt(p);
                Arms(0.9f);
                int actor = PlayerUtil.ActorOf(who);
                if (fake)
                {
                    _sweetUntil = 0f;
                    _violentUntil = now + 5f;
                    Net.Help(actor, -Cfg.FakeHelpDamage.Value);
                    Net.Sound("knife_hit", p + Vector3.up, 25f);
                    Show.Act(null, Emotes.Anger, "scream_laugh");
                }
                else
                {
                    Net.Help(actor, Cfg.HealAmount.Value);
                    Net.Sound("sparkle", p + Vector3.up, 25f);
                    Show.Act("blush", Emotes.Heart);
                }
                Kit.Info($"offered help to {Director.Name(who)}: {(fake ? "a FAKE that hurts" : "a small heal")}");
                done = now + (fake ? 4f : 2f);
                return false;
            }, true);
            // afterwards she keeps her distance for a while
            _job.End = () => { _slinkUntil = Time.time + Random.Range(20f, 40f); _visibleUntil = 0f; };
        }
    }
}
