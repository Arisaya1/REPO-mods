using RepoModKit;
using UnityEngine;
using YandereMod.Logic;

namespace YandereMod
{
    /// <summary>Who her darling is, what is said to her, strikes, her two faces, and the gamble during a rage.</summary>
    internal sealed partial class Brain
    {
        private float _nextDevotion, _nextJealous;
        private int _jealousSeconds;

        // ------------------------------------------------------------------ her two faces
        private float _violentUntil;   // attacking: red eyes and red words below 4 strikes too
        private float _sweetUntil;     // apologising: sweet whatever the strikes say
        private bool _actSweet;        // faking it to lure them in

        private bool SweetAct => _actSweet || Time.time < _sweetUntil;

        internal bool Violent => Mood.Strikes >= 4 || Time.time < _violentUntil || (Mood.Strikes >= 3 && !SweetAct);

        // ------------------------------------------------------------------ imprinting
        private void Devotion(float now)
        {
            if (!ReferenceEquals(_her, null) && !PlayerUtil.Alive(_her))   // dead, or left (destroyed)
            {
                Kit.Info($"darling {Director.Name(_her)} is gone, she will imprint again");
                _her = null;
                _stalk = Stalking.Off;
                DropErrand("darling gone");
            }

            if (_her == null)
            {
                if (Mood.Strikes >= 4) return;
                PlayerAvatar p = PlayerUtil.NearestAlive(transform.position);
                if (p == null) return;
                Vector3 at = PlayerUtil.Pos(p);
                if (PlayerUtil.FlatDist(transform.position, at) > Cfg.ImprintRange.Value || Mathf.Abs(at.y - transform.position.y) > 2f ||
                    !Nav.Clear(transform.position + Vector3.up, at + Vector3.up)) return;
                Imprint(p, "came close");
                React(Feel.Greet);
                return;
            }

            // jealous of company: a remark, never a strike
            if (now < _nextDevotion) return;
            _nextDevotion = now + 1f;
            CheckStolen();
            PlayerAvatar other = null;
            Vector3 d = PlayerUtil.Pos(_her);
            if (Mood.Strikes < 4 && Vector3.Distance(d, transform.position) < 20f)
                foreach (PlayerAvatar p in SemiFunc.PlayerGetAll())
                    if (p != _her && PlayerUtil.Alive(p) && Vector3.Distance(PlayerUtil.Pos(p), d) < 3.5f) { other = p; break; }
            _jealousSeconds = other != null ? _jealousSeconds + 1 : 0;
            if (_jealousSeconds < 6 || now < _nextJealous) return;
            _nextJealous = now + Cfg.JealousCooldown.Value;
            _jealousSeconds = 0;
            Kit.Info($"jealous: darling {Director.Name(_her)} is hanging around {Director.Name(other)}");
            React(Feel.Jealous);
        }

        private void Imprint(PlayerAvatar p, string how)
        {
            _her = p;
            _visibleUntil = Time.time + Random.Range(8f, 15f);
            _nextMischief = Mathf.Max(_nextMischief, Time.time + 12f);
            _jealousSeconds = 0;
            _apart = 0f;
            Kit.Info($"IMPRINT: {Director.Name(p)} is her darling ({how})");
        }

        // ------------------------------------------------------------------ mood
        private void MoodTick(float now)
        {
            // nobody to be neglected by, or busy playing with them: the clock stands still
            if (_her == null || _game != null || (Cfg.NeglectPausesAway.Value && Vector3.Distance(PlayerUtil.Pos(_her), transform.position) > Cfg.HearRange.Value))
                Mood.Pause(Time.deltaTime);
            int before = Mood.Strikes;
            MoodResult r = Mood.Tick(now);
            if (r == MoodResult.NeglectWarn) { Kit.Info("neglect warning"); React(Feel.Ignored); }
            else if (r == MoodResult.Strike || r == MoodResult.Snap) Apply(r, before, _her, "neglect");
        }

        /// <summary>
        /// Speech or chat reaching the host. The keyword classifier decides; what it does not match does nothing at all.
        /// Either way a hunting Yumi hears where it came from.
        /// </summary>
        internal void Hear(PlayerAvatar sender, string text, string source)
        {
            if (!PlayerUtil.Alive(sender)) { Kit.Info($"{source} ignored (speaker not alive): \"{text}\""); return; }
            float dist = Vector3.Distance(PlayerUtil.Pos(sender), transform.position);
            HeardVoice(sender, dist);
            if (Mood.Strikes < 4 && dist > Cfg.HearRange.Value)
            {
                Kit.Info($"{source} from {Director.Name(sender)} ignored ({dist:0.0} m away): \"{text}\"");
                return;
            }
            Verdict v = Classifier.Classify(text, Cfg.RivalNames.Value.Split(new[] { ',' }, System.StringSplitOptions.RemoveEmptyEntries));
            Kit.Info($"heard ({source}) {Director.Name(sender)} at {dist:0.0} m: \"{text}\" -> {v}");
            if (v.Kind == SpeechKind.Neutral) return;

            if (_her == null && Mood.Strikes < 4) Imprint(sender, "first to talk to her");
            if (sender == _her) _closerUntil = Time.time + 12f;
            bool compliment = v.Kind == SpeechKind.Compliment;

            if (Mood.Strikes >= 4)
            {
                if (compliment) Gamble(sender);
                else { _offender = sender; HeardVoice(sender, dist); Kit.Info("hunt target is now " + Director.Name(sender)); }
                return;
            }

            bool returned = compliment && GiveBack(sender);
            int before = Mood.Strikes;
            MoodResult r = compliment ? Mood.Compliment(Time.time) : Mood.Insult(Time.time);
            string cause = compliment ? "compliment" : v.Kind == SpeechKind.Jealous ? "jealousy" : "insult";
            Apply(r, before, sender, cause, returned ? Feel.Give : (Feel?)null);
            if (r == MoodResult.Compliment && Mood.Strikes == 0 && !returned) Praised(sender, Time.time);
            if ((r == MoodResult.Compliment || r == MoodResult.Forgive) && sender == _her) GameAfterPraise();
        }

        /// <summary>One strike / forgiveness result, shown once. `feel` replaces the usual reaction.</summary>
        private void Apply(MoodResult r, int before, PlayerAvatar who, string cause, Feel? feel = null)
        {
            bool jealous = cause == "jealousy";
            switch (r)
            {
                case MoodResult.Strike:
                    _offender = who;
                    _sweetUntil = 0f;
                    Kit.Info($"STRIKE {Mood.Strikes} by {Director.Name(who)} ({cause})");
                    Net.Mood(Mood.Strikes, before, cause);
                    // a short glare in sight, then she slips away to watch
                    _visibleUntil = Time.time + Random.Range(4f, 8f);
                    if (Mood.Strikes >= 2)
                    {
                        if (_state != S.Prank) DropErrand("mood soured");   // a prank in progress carries on
                        _nextMischief = Mathf.Max(_nextMischief, Time.time + Random.Range(8f, 15f));
                    }
                    React(feel ?? (jealous ? Feel.Jealous : Mood.Strikes <= 1 ? Feel.Pouty : Mood.Strikes == 2 ? Feel.Angry : Feel.Furious));
                    break;
                case MoodResult.Snap:
                    _offender = who;
                    _sweetUntil = 0f;
                    Kit.Info($"STRIKE 4, SNAPPED at {Director.Name(who)} ({cause})");
                    DropErrand("snapped");
                    _rageUntil = Time.time + 2.5f + Cfg.RageSeconds.Value;
                    _frenzyUntil = 0f;
                    _nextGamble = Time.time + 3f;
                    Net.Mood(Mood.Strikes, before, cause);
                    React(Feel.Snap);
                    _nextSwing = Time.time + 1f;
                    StartHunt(Time.time);
                    Go(S.SnapPause, "4 strikes");
                    break;
                case MoodResult.Forgive:
                    Kit.Info($"forgiven, strikes {before} -> {Mood.Strikes}");
                    Net.Mood(Mood.Strikes, before, "forgive");
                    if (_state == S.FetchThrow || _state == S.Aim || _state == S.Nudge) DropErrand("forgiven");
                    _happyUntil = Time.time + 25f;
                    React(feel ?? Feel.Forgive);
                    Net.Sound("sparkle", transform.position + Vector3.up, 25f);
                    break;
                case MoodResult.Compliment:
                    Kit.Info($"compliment (praise {Mood.Praise}/{Mood.ComplimentsPerForgive})");
                    _happyUntil = Time.time + 20f;
                    React(feel ?? Feel.Praised);
                    break;
                case MoodResult.Cooldown:
                    Kit.Info($"{cause} on cooldown, not counted");
                    break;
                case MoodResult.Ignored:
                    Kit.Info($"{cause} changes nothing, she has snapped");
                    if (cause != "compliment") _offender = who;
                    break;
            }
        }

        // ------------------------------------------------------------------ during a rage
        /// <summary>A compliment during a rage is a gamble: it calms her or winds her up.</summary>
        private void Gamble(PlayerAvatar sender)
        {
            float now = Time.time;
            if (now < _nextGamble) { Kit.Info($"compliment during rage on cooldown ({_nextGamble - now:0} s)"); return; }
            _nextGamble = now + Cfg.GambleCooldown.Value;
            float roll = Random.value;
            if (roll < Cfg.CalmChance.Value)
            {
                Kit.Info($"rage gamble: {roll:0.00} -> calmed by {Director.Name(sender)}");
                GiveBack(sender);
                Calm(now, "calm_ok");
                _visibleUntil = now + Random.Range(12f, 20f);
                React(Feel.CalmOk);
                if (Random.value < Cfg.LockAfterCalmChance.Value) Later(8f, LockInAfterRage);
                return;
            }
            _frenzyUntil = now + Cfg.FrenzySeconds.Value;
            _rageUntil = Mathf.Max(_rageUntil, now) + Cfg.RageExtend.Value;
            _offender = sender;
            _nextSwing = Mathf.Min(_nextSwing, now + 1f);
            Kit.Info($"rage gamble: {roll:0.00} -> PROVOKED, faster for {Cfg.FrenzySeconds.Value:0} s, rage ends in {_rageUntil - now:0} s");
            React(Feel.CalmFail);
        }

        /// <summary>The rage is over: back to 2 or 3 strikes.</summary>
        private void Calm(float now, string cause)
        {
            int before = Mood.Strikes;
            Mood.Calm(Random.Range(2, 4), now, Cfg.CalmSeconds.Value);
            _frenzyUntil = 0f;
            _violentUntil = 0f;
            _slinkUntil = 0f;
            Kit.Info($"calmed down, strikes {before} -> {Mood.Strikes}; neglect counts again in {Cfg.CalmSeconds.Value:0} s");
            Net.Mood(Mood.Strikes, before, cause);
            Go(S.Follow, cause);
            _nextMischief = now + Random.Range(30f, 45f);
        }

        internal void DebugStrike(bool add)
        {
            PlayerAvatar me = SemiFunc.PlayerAvatarLocal();
            if (_her == null) Imprint(me, "debug key");
            int before = Mood.Strikes;
            if (add) Apply(Mood.ForceStrike(), before, me, "debug");
            else if (before >= 4) ComeTo(Time.time, "debug key");
            else if (Mood.ForceRemove(Time.time))
            {
                Kit.Info($"debug: strikes {before} -> {Mood.Strikes}");
                _violentUntil = 0f;
                Net.Mood(Mood.Strikes, before, "debug");
                DropErrand("debug");
            }
        }
    }
}
