using System.Collections.Generic;
using RepoModKit;
using UnityEngine;

namespace YandereMod
{
    /// <summary>What she is feeling, shown with a gesture, a floating mark and a sound.</summary>
    internal enum Feel
    {
        Greet, Praised, Forgive, Pouty, Angry, Furious, Snap, Jealous, Ignored, Used, CalmOk, CalmFail, Proud, Sorry, Gloat,
        Miss, Laugh, Found, Lost, Searching, Give, Beckon, Win, Lose, Worried
    }

    /// <summary>
    /// She never speaks. Everything she means goes through here: gestures, marks and sounds for her feelings, the resting
    /// pose for whatever she is doing, and silent monster warnings (she points and gasps).
    /// </summary>
    internal sealed partial class Brain
    {
        private static readonly Dictionary<Feel, (string emote, string sfx, string[] clips)> Moods =
            new Dictionary<Feel, (string, string, string[])>
            {
                { Feel.Greet, (Emotes.Heart, "giggle", new[] { "wave" }) },
                { Feel.Praised, (Emotes.Heart, "giggle", new[] { "blush", "giggle", "head_tilt", "clap" }) },
                { Feel.Forgive, (Emotes.Heart, "giggle", new[] { "clap", "celebrate" }) },
                { Feel.Pouty, (Emotes.Sweat, "gasp", new[] { "cross_arms", "head_tilt" }) },
                { Feel.Angry, (Emotes.Anger, "growl", new[] { "stomp", "cross_arms" }) },
                { Feel.Furious, (Emotes.Anger, "growl", new[] { "stomp" }) },
                { Feel.Snap, (Emotes.Anger, "scream_laugh", new[] { "stomp" }) },
                { Feel.Jealous, (Emotes.Anger, "growl", new[] { "cross_arms", "point" }) },
                { Feel.Ignored, (Emotes.Sweat, "sob", new[] { "head_tilt", "cross_arms" }) },
                { Feel.Used, (Emotes.Sweat, "sob", new[] { "shake_head", "cross_arms" }) },
                { Feel.CalmOk, (Emotes.Heart, "sob", new[] { "blush" }) },
                { Feel.CalmFail, (Emotes.Anger, "scream_laugh", new[] { "stomp", "shake_head" }) },
                { Feel.Proud, (Emotes.Heart, "giggle", new[] { "celebrate" }) },
                { Feel.Sorry, (Emotes.Sweat, "sob", new string[0]) },
                { Feel.Gloat, (null, "giggle", new[] { "giggle", "head_tilt", "clap" }) },
                { Feel.Miss, (Emotes.Sweat, "hum", new[] { "stomp", "shake_head" }) },
                { Feel.Laugh, (null, "scream_laugh", new[] { "giggle" }) },
                { Feel.Found, (Emotes.Exclaim, "scream_laugh", new[] { "point" }) },
                { Feel.Lost, (Emotes.Question, "sob", new[] { "head_tilt" }) },
                { Feel.Searching, (Emotes.Question, "hum", new[] { "head_tilt" }) },
                { Feel.Give, (Emotes.Heart, "giggle", new[] { "beckon", "point" }) },
                { Feel.Beckon, (Emotes.Exclaim, "giggle", new[] { "beckon" }) },
                { Feel.Win, (Emotes.Heart, "giggle", new[] { "celebrate", "clap" }) },
                { Feel.Lose, (null, "giggle", new[] { "giggle", "point" }) },
                { Feel.Worried, (Emotes.Sweat, "gasp", new[] { "gasp" }) }
            };

        private readonly Dictionary<Feel, string> _lastGesture = new Dictionary<Feel, string>();
        private readonly Dictionary<Feel, float> _felt = new Dictionary<Feel, float>();
        private readonly HashSet<EnemyParent> _warnedNow = new HashSet<EnemyParent>();   // warned, and still around

        private float _reactUntil, _sneakUntil, _skipUntil, _poseUntil, _cryUntil, _tiredUntil, _happyUntil, _stillSince;
        private float _nextHum, _nextPeekGiggle;
        private string _pose;
        private bool _skipping, _wasMoving;
        private Vector3? _reactFace;   // what she turns to while a gesture holds her still; null = her darling

        /// <summary>Show a feeling. While following she stops for a moment so the gesture reads.</summary>
        internal void React(Feel feel)
        {
            if (_felt.TryGetValue(feel, out float at) && Time.time - at < 1.5f) return;
            _felt[feel] = Time.time;
            var m = Moods[feel];
            string clip = null;
            if (m.clips.Length > 0)
            {
                int i = Random.Range(0, m.clips.Length);
                if (m.clips.Length > 1 && _lastGesture.TryGetValue(feel, out string last) && m.clips[i] == last) i = (i + 1) % m.clips.Length;
                clip = _lastGesture[feel] = m.clips[i];
            }
            Kit.Info($"she shows: {feel} ({clip ?? "no gesture"})");
            Show.Act(clip, m.emote, m.sfx);
            if (clip == null || _state != S.Follow) return;
            _reactUntil = Time.time + Mathf.Clamp(Stage.LastDuration, 0.8f, 2.2f);
            _reactFace = null;
        }

        /// <summary>Hold a resting pose; call every tick for as long as it should last.</summary>
        private void Pose(string clip)
        {
            _pose = clip;
            _poseUntil = Time.time + 0.25f;
        }

        /// <summary>Tiptoe while moving; call every tick.</summary>
        private void Sneak() => _sneakUntil = Time.time + 0.3f;

        /// <summary>Skip while moving (with skipping footsteps); call every tick.</summary>
        private void Skip() => _skipUntil = Time.time + 0.3f;

        /// <summary>The loop she rests in this frame; null lets the animation choose (mood idle, walk or run).</summary>
        private string Resting(float now)
        {
            bool moving = Moving;
            if (moving)
            {
                // now and then a happy walk is a skip, decided once per walk
                if (!_wasMoving && now - _stillSince > 1f)
                    _skipping = Mood.Strikes == 0 && (now < _happyUntil || Random.value < 0.25f);
                _stillSince = now;
            }
            _wasMoving = moving;

            if (!moving && now < _poseUntil) return _pose;
            bool tiptoe = _agent.velocity.magnitude < Cfg.FollowSpeed.Value + 0.6f;
            if (moving && now < _sneakUntil) return tiptoe ? "sneak" : null;
            if (moving && now < _skipUntil) return "skip";
            if (_dragged != null) return "carry";

            switch (_state)
            {
                case S.Chase:
                    return moving ? null : _hunt == Hunt.Lost ? "tired" : "idle_angry";
                case S.Swing:
                case S.Recover:
                case S.SnapPause:
                    return moving ? null : "idle_angry";
                case S.Aim:
                    return "carry";
                case S.Follow:
                    if (!Sneaking) break;
                    if (moving) return tiptoe ? "sneak" : null;
                    if (_stalk == Stalking.Hide) return "hide_crouch";
                    if (_stalk == Stalking.Peek && Flat(_peek) < 0.6f) return _peekRight ? "peek_right" : "peek_left";
                    break;
            }

            if (moving) return _skipping && _state == S.Follow ? "skip" : null;
            if (now < _cryUntil) return "cry";
            if (now < _tiredUntil) return "tired";
            if (Violent) return "idle_angry";
            if (SweetAct || Mood.Strikes == 0) return "idle_sweet";
            return Mood.Strikes >= 3 ? "idle_angry" : "idle_pout";
        }

        /// <summary>Little things nobody asked for: humming while sweet, and at 2 strikes a rare fake warning.</summary>
        private void Expression(float now)
        {
            if (_her == null || _state != S.Follow) return;
            if (now >= _nextHum)
            {
                _nextHum = now + Random.Range(45f, 90f);
                if (Mood.Strikes == 0) Show.Act(Random.value < 0.4f ? "head_tilt" : null, null, "hum");
            }
            if (Mood.Strikes != 2 || now < _nextFake) return;
            _nextFake = now + Cfg.FakeWarnEvery.Value * Random.Range(0.8f, 1.4f);
            Vector3 me = PlayerUtil.Pos(_her);
            if (Vector3.Distance(transform.position, me) > 15f) return;
            // she points at nothing behind them
            Alarm(me - Nav.ViewForward(_her) * 5f);
            Kit.Info("fake warning");
        }

        private void Alarm(Vector3 at)
        {
            LookAt(at);
            Vector3 to = at - transform.position; to.y = 0f;
            if (to.sqrMagnitude > 0.1f) transform.rotation = Quaternion.LookRotation(to);
            _reactUntil = Time.time + 1.6f;
            _reactFace = at;
            _lookUntil = Time.time + 1.6f;
            Show.Act("point", Emotes.Exclaim, "gasp");
        }

        /// <summary>Monster warnings, once for each monster while it is around: she turns, points and gasps.</summary>
        private void Warnings(float now)
        {
            if (now < _nextWarnScan) return;
            _nextWarnScan = now + 0.5f;
            if (EnemyDirector.instance == null) return;
            _warnedNow.RemoveWhere(e => e == null || !e.Spawned);
            if (Mood.Strikes > 2 || _her == null || now < _nextWarnAt || (_state != S.Follow && _state != S.CarryLoot)) return;
            Vector3 me = PlayerUtil.Pos(_her);
            if (Vector3.Distance(transform.position, me) > 20f) return;

            foreach (EnemyParent ep in EnemyDirector.instance.enemiesSpawned)
            {
                if (ep == null || !ep.Spawned || ep.Enemy == null || _warnedNow.Contains(ep)) continue;
                Enemy e = ep.Enemy;
                if (e.CurrentState == EnemyState.Despawn || (e.HasHealth && e.Health != null && e.Health.dead)) continue;
                Vector3 at = EnemyPos(e);
                if (Vector3.Distance(at, me) > Cfg.WarnRange.Value) continue;
                if (_warned.TryGetValue(ep, out float until) && now < until) continue;

                if (Mood.Strikes == 2 && Random.value < 0.5f) Kit.Info($"forgot to warn about {ep.enemyName}");
                else
                {
                    Alarm(at);
                    Kit.Info($"warned: {ep.enemyName} ({Vector3.Distance(at, me):0.0} m from her darling)");
                }
                _warnedNow.Add(ep);
                _warned[ep] = now + Cfg.WarnCooldown.Value;
                _nextWarnAt = now + 8f;
                return;
            }
        }

        private static Vector3 EnemyPos(Enemy e) => e.HasRigidbody && e.Rigidbody != null ? e.Rigidbody.transform.position
            : e.CenterTransform != null ? e.CenterTransform.position : e.transform.position;
    }
}
