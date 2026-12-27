using System;
using BepInEx;
using HarmonyLib;
using RepoModKit;
using UnityEngine;

namespace DivaDanceOff
{
    [BepInPlugin("com.owner.divadanceoff", "DivaDanceOff", "1.0.0")]
    public class Plugin : BaseUnityPlugin
    {
        internal static Plugin Instance;

        private DebugKeys _keys;
        private float _nextPool, _nextError;
        private bool _wasRunning;

        private void Awake()
        {
            Instance = this;
            Kit.Init(Logger, "DivaDanceOff");
            Cfg.Bind(Config);

            try
            {
                EmoteLibrary.Load(Kit.PluginDir);
                Kit.Info("emotes: " + EmoteLibrary.Count);
                if (EmoteLibrary.Count < 25) Kit.Warn("fewer than 25 emotes: the grid will repeat some");
            }
            catch (Exception e) { Kit.Error("EmoteLibrary.Load failed: " + e); }

            Patches.Install(new Harmony("com.owner.divadanceoff"));
            Net.Register();

            LevelState.OnNewLevel += ResetLevel;
            LevelState.OnHostRoll += Spawner.Roll;

            _keys = new DebugKeys(Config, () => DivaEnemy.Ready, Spawner.ForceCycle);

            Kit.Info("loaded from " + Kit.PluginDir);
        }

        /// <summary>In a level and playing, or in its death sequence (so the dance over the body still plays).</summary>
        internal static bool Running()
        {
            if (!LevelState.InLevel() || GameDirector.instance == null) return false;
            GameDirector.gameState s = GameDirector.instance.currentState;
            return s == GameDirector.gameState.Main || s == GameDirector.gameState.Death;
        }

        private static void ResetLevel()
        {
            EncounterClient.Reset();
            EncounterHost.Reset();
            Spawner.Reset();
            Gore.Clear();
        }

        private void Update()
        {
            try
            {
                NetEvents.EnsureSubscribed();
                DivaEnemy.EnsureBuilt();
                if (Time.time >= _nextPool) { _nextPool = Time.time + 2f; EnemyClone.RegisterAllInPool(); }
                LevelState.Tick();
                bool running = Running();
                if (_wasRunning && !running) ResetLevel();   // level end, menu, shop
                _wasRunning = running;
                _keys.Tick();
                Spawner.Tick();
                EncounterHost.Tick();
                EncounterClient.Tick();
            }
            catch (Exception e)
            {
                if (Time.time >= _nextError) { _nextError = Time.time + 5f; Kit.Error("Update: " + e); }
            }
        }
    }
}
