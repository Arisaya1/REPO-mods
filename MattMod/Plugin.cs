using System.IO;
using System.Reflection;
using BepInEx;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine;

namespace MattMod
{
    [BepInPlugin(PluginGuid, PluginName, PluginVersion)]
    public class Plugin : BaseUnityPlugin
    {
        public const string PluginGuid = "com.mattmod.repo";
        public const string PluginName = "MattMod";
        public const string PluginVersion = "1.0.1";

        public static ManualLogSource Log { get; private set; }
        public static string PluginDir { get; private set; }

        private Harmony _harmony;
        private float _buildRetryTimer;
        private int _lastLevelId = -1;

        private void Awake()
        {
            Log = Logger;
            PluginDir = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location);

            MattConfig.Bind(Config);

            _harmony = new Harmony(PluginGuid);
            _harmony.PatchAll(Assembly.GetExecutingAssembly());

            ModAudio.EnsureInitialized(this, PluginDir);
            MattNetwork.EnsureRegistered();

            Log.LogInfo($"{PluginName} v{PluginVersion} loaded from '{PluginDir}'.");
        }

        private void Update()
        {
            float dt = Time.deltaTime;

            // Keep Photon event hook alive
            MattNetwork.EnsureRegistered();

            // Tick local player pinball invincibility/grace timers
            MattPinballManager.TickTimers(dt);

            // Detect level change to clean up pinball state
            var lg = LevelGenerator.Instance;
            int curLevelId = lg != null ? lg.GetInstanceID() : -1;
            if (curLevelId != _lastLevelId)
            {
                _lastLevelId = curLevelId;
                MattPinballManager.ResetOnLevelChange();
            }

            // Lazily build Matt template once vanilla EnemySetups exist (retries every 2s on every client)
            if (!MattEnemy.IsBuilt)
            {
                _buildRetryTimer += dt;
                if (_buildRetryTimer >= 2.0f)
                {
                    _buildRetryTimer = 0f;
                    MattEnemy.TryBuildTemplate(PluginDir);
                }
            }
            else
            {
                MattEnemy.EnsureInjectedForCurrentLevel();
            }

            // Optional debug spawn hotkey (host/singleplayer only, off by default)
            KeyCode spawnKey = MattConfig.DebugSpawnKey.Value;
            if (spawnKey != KeyCode.None && Input.GetKeyDown(spawnKey))
            {
                MattEnemy.DebugSpawnNearLocalPlayer();
            }
        }
    }
}
