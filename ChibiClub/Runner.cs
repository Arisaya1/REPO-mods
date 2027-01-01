using System;
using BepInEx.Configuration;
using RepoModKit;
using UnityEngine;

namespace ChibiClub
{
    /// <summary>
    /// Our own persistent object (the BepInEx one may not survive the game's scene loads). It asks to run early
    /// so that, if someone gives it the same key as YandereMod, the club claims the level before she looks.
    /// </summary>
    [DefaultExecutionOrder(-500)]
    internal sealed class Runner : MonoBehaviour
    {
        private DebugKeys _keys;
        private float _nextError;

        internal void Init(ConfigFile config)
        {
            LevelState.RollDelay = Cfg.SpawnDelay.Value;
            LevelState.OnNewLevel += Director.NewLevel;
            LevelState.OnLeftLevel += Director.LeftLevel;
            LevelState.OnHostRoll += Director.HostRoll;

            // ready is always true: a refused press must log right away, and Director queues a spawn itself.
            // End, not F9: other mods in the profile already answer to F9.
            _keys = new DebugKeys(config, null, Director.ForceStart, KeyCode.End, "ClubForceKey");
            _keys.AddDebugKey(KeyCode.PageUp, "max out her jealousy", Director.DebugSnap);
            _keys.AddDebugKey(KeyCode.PageDown, "calm her down", Director.DebugCalm);
        }

        private void Update()
        {
            try
            {
                NetEvents.EnsureSubscribed();
                LevelState.Tick();
                _keys.Tick();
                Director.Tick();
            }
            catch (Exception e)
            {
                if (Time.unscaledTime < _nextError) return;
                _nextError = Time.unscaledTime + 2f;
                Kit.Error("Update: " + e);
            }
        }
    }
}
