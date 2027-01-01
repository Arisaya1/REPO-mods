using System;
using BepInEx.Configuration;
using UnityEngine;

namespace RepoModKit
{
    /// <summary>
    /// Force-start key (ON by default via its own config entry so the user can test without editing the cfg).
    /// Host-only, in-level. If `isReady()` is false the press is queued and fires once ready (never dropped).
    /// Extra debug keys go behind DebugKeys = false via AddDebugKey.
    /// Call Tick() every frame.
    /// </summary>
    internal sealed class DebugKeys
    {
        private readonly ConfigEntry<bool> _on, _debug;
        private readonly ConfigEntry<KeyCode> _key;
        private readonly Func<bool> _isReady;
        private readonly Action _start;
        private bool _pending, _broken;
        private readonly System.Collections.Generic.List<(KeyCode key, string what, Action act)> _extra =
            new System.Collections.Generic.List<(KeyCode, string, Action)>();

        /// <param name="key">Default force-start key. Never F8 (user's capture key). Mods sharing a key fire
        /// together, so it is a config entry the user can change per mod.</param>
        /// <param name="keyName">Config key name: change it when the default changes, or the saved value sticks.</param>
        internal DebugKeys(ConfigFile cfg, Func<bool> isReady, Action forceStart, KeyCode key = KeyCode.F9, string keyName = "ForceStartKey")
        {
            if (key == KeyCode.F8) key = KeyCode.F9;
            _on = cfg.Bind("Debug", "ForceStart", true, "Host: press the force-start key in a level to start the event now.");
            _key = cfg.Bind("Debug", keyName, key, "Key for force-start (avoid F8). Give each mod a different key if several are installed.");
            _debug = cfg.Bind("Debug", "DebugKeys", false, "Enable extra debug hotkeys.");
            _isReady = isReady; _start = forceStart;
        }

        internal void AddDebugKey(KeyCode key, string what, Action act) { _extra.Add((key, what, act)); }

        internal void Tick()
        {
            if (!LevelState.Playable() || !LevelState.IsHost) { _pending = false; return; }
            if (_pending && Ready()) { _pending = false; Kit.Info("force start: ready, starting the queued event"); Run(_start); }
            if (_broken) return;

            try
            {
                if (_on.Value && Input.GetKeyDown(_key.Value))
                {
                    if (Ready()) { Kit.Info(_key.Value + ": force start"); Run(_start); }
                    else { _pending = true; Kit.Info(_key.Value + ": not ready yet, queued"); }
                }
                if (_debug.Value)
                    foreach (var k in _extra)
                        if (Input.GetKeyDown(k.key)) { Kit.Info("DEBUG " + k.key + ": " + k.what); Run(k.act); }
            }
            catch (Exception e) { _broken = true; Kit.Warn("hotkeys unavailable: " + e.Message); }
        }

        private bool Ready() { try { return _isReady == null || _isReady(); } catch { return false; } }
        private static void Run(Action a) { try { a?.Invoke(); } catch (Exception e) { Kit.Error("hotkey action failed: " + e); } }
    }
}
