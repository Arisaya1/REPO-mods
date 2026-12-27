using RepoModKit;
using UnityEngine;

namespace DivaDanceOff
{
    /// <summary>
    /// Every client: plays what the host decides (dances, third-person emote, gore). On the victim's own client it
    /// also shows the grid, holds the player (timed overrides only) and applies the death.
    /// </summary>
    internal static class EncounterClient
    {
        private const float ImpactDelay = DivaBody.KillHitTime, Hold = 0.2f;

        private static bool _active, _mine, _ackPending, _gridPending, _gridShown, _impactPending, _pickPending;
        private static int _id, _actor, _mask, _round, _pickRound, _pickEmote;
        private static float _expireAt, _gridAt, _gridSeconds, _mimicUntil, _impactAt, _verifyAt;
        private static int[] _grid;
        private static string _prompt;
        private static Vector3 _killPos, _killDir;
        private static DivaBrain _killer;
        private static PlayerAvatar _posed;

        internal static void Reset()
        {
            Cleanup();
            _verifyAt = 0f;
        }

        // ------------------------------------------------------------------ events
        internal static void OnStart(object[] d)
        {
            Cleanup();
            _id = NetEvents.I(d, 0);
            _actor = NetEvents.I(d, 1);
            _mask = NetEvents.I(d, 2);
            _expireAt = Time.time + NetEvents.F(d, 3) + 6f;
            _active = true;
            _round = -1;
            _mimicUntil = 0f;
            _mine = _actor == PlayerUtil.LocalActor() && PlayerUtil.Alive(SemiFunc.PlayerAvatarLocal());
            _ackPending = _mine;
            foreach (DivaBrain b in DivaBrain.All)
                if (In(b)) { b.StopDance(); b.FacePoint = null; b.FaceActor = _actor; }
            Kit.Info($"dance-off {_id} started, victim actor {_actor}{(_mine ? " (you)" : "")}");
            if (NetEvents.S(d, 4) != EmoteLibrary.Signature)
                Kit.Warn($"your emote files differ from the host's ({EmoteLibrary.Signature} vs {NetEvents.S(d, 4)}): emotes will not match");
        }

        internal static void OnRound(object[] d)
        {
            if (!Matches(d)) return;
            _round = NetEvents.I(d, 2);
            float lead = NetEvents.F(d, 3);
            float seconds = NetEvents.F(d, 4);
            int miku = NetEvents.I(d, 5), teto = NetEvents.I(d, 6);
            var asked = (DivaId)NetEvents.I(d, 7);
            var grid = d.Length > 8 ? d[8] as int[] : null;

            StopPose();
            _mimicUntil = 0f;
            HideGrid();
            foreach (DivaBrain b in DivaBrain.All)
            {
                if (!In(b)) continue;
                int emote = b.who == DivaId.Miku ? miku : teto;
                if (emote >= 0) b.Dance(emote, 600f);
            }
            _expireAt = Time.time + lead + seconds + 15f;

            if (!_mine || grid == null) return;
            _grid = grid;
            _gridSeconds = seconds;
            _gridAt = Time.time + lead;
            _prompt = $"Copy {asked.ToString().ToUpperInvariant()}  ({_round + 1}/3)";
            _gridPending = true;
        }

        internal static void OnMimic(object[] d)
        {
            if (!Matches(d)) return;
            int emote = NetEvents.I(d, 2);
            float seconds = NetEvents.F(d, 3);
            if (_mine) HideGrid();
            _expireAt = Time.time + seconds + 12f;
            PlayerAvatar victim = Sight.Find(_actor);
            if (victim == null) return;
            _posed = victim;
            _mimicUntil = Time.time + seconds;
            PlayerEmoteView.Play(victim, emote, seconds, _mine);
        }

        internal static void OnKill(object[] d)
        {
            if (!Matches(d)) return;
            var who = (DivaId)NetEvents.I(d, 2);
            _killPos = new Vector3(NetEvents.F(d, 3), NetEvents.F(d, 4), NetEvents.F(d, 5));
            _killDir = new Vector3(NetEvents.F(d, 6), NetEvents.F(d, 7), NetEvents.F(d, 8));
            HideGrid();
            StopPose();
            _mimicUntil = 0f;
            _killer = null;
            foreach (DivaBrain b in DivaBrain.All)
            {
                if (!In(b)) continue;
                b.FaceActor = 0;
                b.FacePoint = _killPos;
                if (b.who == who) { _killer = b; b.KillAnim(_killPos); }
                else b.StopDance();
            }
            _impactPending = true;
            _impactAt = Time.time + ImpactDelay;
            _expireAt = Time.time + 20f;
        }

        internal static void OnDance(object[] d)
        {
            if (!_active) return;
            DivaBrain b = DivaBrain.Get((DivaId)NetEvents.I(d, 0));
            if (b == null) return;
            float seconds = NetEvents.F(d, 2);
            _expireAt = Time.time + seconds + 10f;
            b.Dance(NetEvents.I(d, 1), seconds);
        }

        internal static void OnEnd(object[] d)
        {
            if (!_active || NetEvents.I(d, 0) != _id) return;
            int reason = NetEvents.I(d, 2);
            Kit.Info($"dance-off {_id} over ({(reason == 1 ? "released" : reason == 2 ? "after a kill" : "aborted")})");
            Cleanup();
        }

        // ------------------------------------------------------------------ per frame
        internal static void Tick()
        {
            if (_verifyAt > 0f && Time.time >= _verifyAt)
            {
                _verifyAt = 0f;
                PlayerAvatar me = SemiFunc.PlayerAvatarLocal();
                if (PlayerUtil.Alive(me))
                {
                    Kit.Warn("damage did not kill, forcing death");
                    me.PlayerDeath(-1);
                }
            }
            if (!_active) return;
            if (!Plugin.Running()) { Cleanup(); return; }

            // sent from here, never from inside an event handler or a GridUI callback
            if (_ackPending) { _ackPending = false; NetEvents.SendToHost(Net.Ack, _id, _actor); }
            if (_pickPending) { _pickPending = false; NetEvents.SendToHost(Net.Pick, _id, _actor, _pickRound, _pickEmote); }
            if (!_active) return;   // singleplayer: the host's answer may already have ended it

            if (_impactPending && Time.time >= _impactAt) Impact();

            if (Time.time > _expireAt)
            {
                Kit.Warn("no word from the host, releasing");
                Cleanup();
                return;
            }

            if (!_mine) return;
            if (!PlayerUtil.Alive(SemiFunc.PlayerAvatarLocal()) && !_impactPending)
            {
                // died of something else
                HideGrid();
                StopPose();
                _mine = false;
                return;
            }
            if (_gridPending && Time.time >= _gridAt) ShowGrid();
            LockPlayer();
        }

        private static void ShowGrid()
        {
            _gridPending = false;
            int encounter = _id, round = _round;
            _gridShown = true;
            GridUI.Show(_grid, _gridSeconds, _prompt, choice =>
            {
                if (!_active || !_mine || encounter != _id || round != _round) return;
                _pickRound = round;
                _pickEmote = choice;
                _pickPending = true;
            });
        }

        // every override is a short timer, so the lock lapses by itself if anything here stops running
        private static void LockPlayer()
        {
            InputManager input = InputManager.instance;
            if (input != null)
            {
                input.DisableMovement(Hold);
                input.DisableAiming(Hold);
            }
            if (PlayerController.instance != null) PlayerController.instance.InputDisable(Hold);
            if (PhysGrabber.instance != null) PhysGrabber.instance.OverrideGrabDisable(Hold);

            // aim at the dancers (not while the third-person camera is up)
            if (Time.time < _mimicUntil || CameraAim.Instance == null || Plugin.Instance == null) return;
            Vector3 focus = Vector3.zero;
            int count = 0;
            if (_killer != null) { focus = _killer.Head; count = 1; }
            else
                foreach (DivaBrain b in DivaBrain.All)
                    if (In(b)) { focus += b.Head; count++; }
            if (count > 0)
                CameraAim.Instance.AimTargetSet(focus / count - Vector3.up * 0.3f, Hold, 6f, Plugin.Instance.gameObject, 90);
        }

        private static void Impact()
        {
            _impactPending = false;
            Gore.Kill(_killPos, _killDir);
            if (!_mine) return;
            _mine = false;   // released: the death camera takes over
            PlayerAvatar me = SemiFunc.PlayerAvatarLocal();
            if (!PlayerUtil.Alive(me) || me.playerHealth == null) return;
            me.playerHealth.invincibleTimer = 0f;
            me.playerHealth.Hurt(me.playerHealth.health + 1000, false, -1, false);
            _verifyAt = Time.time + 0.6f;
            Kit.Info("you were killed by the dance-off");
        }

        // ------------------------------------------------------------------ helpers
        private static bool In(DivaBrain b) => b != null && (_mask & (1 << (int)b.who)) != 0;

        private static bool Matches(object[] d) => _active && NetEvents.I(d, 0) == _id && NetEvents.I(d, 1) == _actor;

        private static void HideGrid()
        {
            _gridPending = false;
            _pickPending = false;
            if (!_gridShown) return;
            _gridShown = false;
            GridUI.Hide();
        }

        private static void StopPose()
        {
            if (_posed != null) PlayerEmoteView.Stop(_posed);
            _posed = null;
        }

        private static void Cleanup()
        {
            if (!_active) return;
            _active = false;   // first: an exception below must not leave the player locked
            _mine = false;
            _ackPending = _impactPending = false;
            _killer = null;
            foreach (DivaBrain b in DivaBrain.All)
                if (In(b)) { b.StopDance(); b.FaceActor = 0; b.FacePoint = null; }
            HideGrid();
            StopPose();
        }
    }
}
