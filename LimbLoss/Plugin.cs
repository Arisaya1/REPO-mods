using System;
using BepInEx;
using BepInEx.Configuration;
using HarmonyLib;
using RepoModKit;
using UnityEngine;

namespace LimbLoss
{
    [BepInPlugin("com.owner.limbloss", "LimbLoss", "1.0.0")]
    public class Plugin : BaseUnityPlugin
    {
        internal static ConfigEntry<float> ChanceMultiplier, ReattachDistance;
        internal static ConfigEntry<bool> DebugEnabled;
        internal static ConfigEntry<KeyCode> DetachKey, RestoreKey;

        private void Awake()
        {
            Kit.Init(Logger, "LimbLoss");
            ChanceMultiplier = Config.Bind("Game", "ChanceMultiplier", 1f,
                "Multiplies the chance of losing a part when hurt (base: 10 dmg 10%, 30 dmg 40%, 60+ dmg 80%).");
            ReattachDistance = Config.Bind("Game", "ReattachDistance", 1.5f,
                "How close (metres) a held limb must be to its owner's body to be reattached.");
            DebugEnabled = Config.Bind("DebugKeys", "Enabled", true,
                "Enable the debug keys: detach a random part from yourself / restore all your parts.");
            DetachKey = Config.Bind("DebugKeys", "DetachKey", KeyCode.F6, "Detach a random part from yourself (F8 is not allowed).");
            RestoreKey = Config.Bind("DebugKeys", "RestoreKey", KeyCode.F4, "Restore all your parts (F8 is not allowed).");

            var patcher = new SafePatcher(new Harmony("com.owner.limbloss"));
            Patches.Install(patcher);
            patcher.Done();
            State.Init();

            LevelState.OnNewLevel += () => Reset("new level");
            LevelState.OnLeftLevel += () => Reset("left the level");

            // our own object: the BepInEx one may not survive the game's scene loads
            var go = new GameObject("LimbLossRunner");
            DontDestroyOnLoad(go);
            go.hideFlags = HideFlags.HideAndDontSave;
            go.AddComponent<Runner>();

            Kit.Info($"loaded (multiplier {ChanceMultiplier.Value}, reattach {ReattachDistance.Value} m, " +
                     $"debug keys {(DebugEnabled.Value ? DetachKey.Value + "/" + RestoreKey.Value : "off")})");
        }

        private static void Reset(string why)
        {
            LimbProps.DestroyAll(why);
            State.ClearAll(why);
            Effects.Clear();
            Visuals.RestoreAll();
        }
    }

    internal sealed class Runner : MonoBehaviour
    {
        private float _nextError, _nextRoster;
        private bool _keysBroken;

        private void Update()
        {
            Run("events", NetEvents.EnsureSubscribed);
            Run("level", LevelState.Tick);
            Run("state", State.Tick);
            Run("health", Patches.WatchHealth);
            Run("limbs", LimbProps.Tick);
            Run("effects", Effects.Tick);
            Run("reattach", Reattach.Tick);
            Run("keys", Keys);
            Run("roster", Roster);
        }

        private void OnGUI() { Run("hud", Hud.Draw); Run("prompt", Reattach.Draw); }

        private void Run(string what, Action action)
        {
            try { action(); }
            catch (Exception e)
            {
                if (Time.unscaledTime < _nextError) return;
                _nextError = Time.unscaledTime + 3f;
                Kit.Error(what + " failed: " + e);
            }
        }

        private void Keys()
        {
            if (_keysBroken || !Plugin.DebugEnabled.Value) return;
            bool detach, restore;
            try
            {
                detach = Plugin.DetachKey.Value != KeyCode.F8 && Input.GetKeyDown(Plugin.DetachKey.Value);
                restore = Plugin.RestoreKey.Value != KeyCode.F8 && Input.GetKeyDown(Plugin.RestoreKey.Value);
            }
            catch (Exception e) { _keysBroken = true; Kit.Warn("hotkeys unavailable: " + e.Message); return; }
            if (!detach && !restore) return;
            if (ChatManager.instance != null && ChatManager.instance.StateIsActive()) return;
            if (!LevelState.Playable()) { Kit.Info("debug key ignored: not in a playable level"); return; }

            if (restore)
            {
                Kit.Info("DEBUG " + Plugin.RestoreKey.Value + ": restore all");
                State.ResetLocal("debug restore");
                return;
            }
            int part = Rules.Pick(State.Local, UnityEngine.Random.value);
            Kit.Info("DEBUG " + Plugin.DetachKey.Value + ": detach " + (part == 0 ? "(nothing left)" : Rules.Name(part)));
            if (part != 0) State.DetachLocal(part, "debug");
        }

        /// <summary>Once per level: the actor numbers everything is keyed on.</summary>
        private void Roster()
        {
            if (!LevelState.Playable()) { _nextRoster = 0f; return; }
            if (_nextRoster != 0f) return;
            _nextRoster = 1f;
            var all = SemiFunc.PlayerGetAll();
            if (all == null) return;
            foreach (PlayerAvatar p in all)
                if (p != null)
                    Kit.Info($"player actor {PlayerUtil.ActorOf(p)}: {State.NameOf(p)}{(p == PlayerAvatar.instance ? " (you)" : "")}");
        }
    }
}
