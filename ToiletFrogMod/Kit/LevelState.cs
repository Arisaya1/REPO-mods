using System;
using UnityEngine;

namespace RepoModKit
{
    /// <summary>
    /// Level detection + per-level lifecycle. Call LevelState.Tick() every frame from your plugin Update.
    ///   OnNewLevel  : fires once per new level (all clients)            -> reset per-level state here
    ///   OnLeftLevel : fires when leaving a level (menu, lobby, shop)    -> despawn / clear here
    ///   OnHostRoll  : fires once per level on the host, after RollDelay and LevelGenDone (capped at
    ///                 GenDoneTimeout so the roll can never wait forever)
    /// </summary>
    internal static class LevelState
    {
        internal static event Action OnNewLevel, OnLeftLevel, OnHostRoll;
        internal static float RollDelay = 5f;
        internal static float GenDoneTimeout = 15f;

        private static bool _was, _rolled, _warned;
        private static int _key = int.MinValue;
        private static float _readyAt;

        /// <summary>Generated run level, not the shop/lobby/menu. Use to gate network events.</summary>
        internal static bool InLevel()
        {
            try
            {
                LevelGenerator lg = LevelGenerator.Instance;
                if (lg == null || !lg.Generated) return false;
                if (!SemiFunc.RunIsLevel()) return false;
                if (RunManager.instance == null || RunManager.instance.levelIsShop) return false;
                return true;
            }
            catch { return false; }
        }

        /// <summary>InLevel and the game is in its Main state (players can move).</summary>
        internal static bool Playable()
        {
            if (!InLevel()) return false;
            GameDirector gd = GameDirector.instance;
            return gd != null && gd.currentState == GameDirector.gameState.Main;
        }

        internal static bool IsHost => SemiFunc.IsMasterClientOrSingleplayer();

        internal static void Tick()
        {
            if (!Playable())
            {
                if (_was) { _was = false; _key = int.MinValue; Safe(OnLeftLevel, "OnLeftLevel"); }
                return;
            }

            int key = LevelGenerator.Instance.GetInstanceID();
            if (!_was || key != _key)
            {
                _was = true; _key = key; _rolled = false; _warned = false;
                _readyAt = Time.time + Mathf.Max(0f, RollDelay);
                Kit.Info("new level (instance " + key + ")");
                Safe(OnNewLevel, "OnNewLevel");
            }

            if (_rolled || !IsHost || Time.time < _readyAt) return;

            bool genDone;
            try { genDone = SemiFunc.LevelGenDone(); } catch { genDone = true; }
            if (!genDone && Time.time < _readyAt + GenDoneTimeout)
            {
                if (!_warned) { _warned = true; Kit.Info("waiting for LevelGenDone before rolling"); }
                return;
            }
            if (!genDone) Kit.Warn("LevelGenDone still false after " + GenDoneTimeout + "s, rolling anyway");
            _rolled = true;
            Safe(OnHostRoll, "OnHostRoll");
        }

        /// <summary>Roll helper: logs the roll so LogOutput.log shows why an event did or didn't happen.</summary>
        internal static bool Roll(float chance, bool force, string what)
        {
            float r = UnityEngine.Random.value;
            bool hit = force || r < Mathf.Clamp01(chance);
            Kit.Info($"roll {what}: chance {chance:0.000}, rolled {r:0.000}, force {force} -> {(hit ? "YES" : "no")}");
            return hit;
        }

        private static void Safe(Action a, string n)
        {
            if (a == null) return;
            foreach (Action d in a.GetInvocationList())
            {
                try { d(); } catch (Exception e) { Kit.Error(n + " handler failed: " + e); }
            }
        }
    }
}
