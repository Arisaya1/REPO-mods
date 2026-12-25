using System;
using BepInEx;
using BepInEx.Configuration;
using HarmonyLib;
using RepoModKit;
using UnityEngine;

namespace SemiBotCurves
{
    [BepInPlugin(Guid, "SemiBotCurves", Version)]
    public class Plugin : BaseUnityPlugin
    {
        internal const string Guid = "com.arisaya.semibotcurves";
        internal const string Version = "1.0.0";
        private const float SaveDelay = 0.6f;

        internal static ConfigEntry<float> ChestSize, ButtSize, ChestFirmness, ButtFirmness;
        private static ConfigEntry<KeyCode> _toggleKey;
        private static ConfigFile _config;
        private static float _saveAt = -1f;

        private readonly SettingsWindow _window = new SettingsWindow();
        private float _nextErrorLog;

        internal static CurveSettings LocalSettings =>
            CurveSettings.Create(ChestSize.Value, ButtSize.Value, ChestFirmness.Value, ButtFirmness.Value);

        /// <summary>The window toggle. F8 is reserved for the user's capture software.</summary>
        internal static KeyCode Key => _toggleKey.Value == KeyCode.F8 ? KeyCode.F6 : _toggleKey.Value;

        private void Awake()
        {
            // the game can destroy the BepInEx manager object, which would stop Update
            transform.parent = null;
            gameObject.hideFlags = HideFlags.HideAndDontSave;

            Kit.Init(Logger, "SemiBotCurves");

            ChestSize = Slider("Shape", "ChestSize", CurveSettings.ChestSizeDefault, CurveSettings.SizeMax,
                "Chest size in percent. 0 hides the chest pair.");
            ButtSize = Slider("Shape", "ButtSize", CurveSettings.ButtSizeDefault, CurveSettings.SizeMax,
                "Butt size in percent. 0 hides the butt pair.");
            ChestFirmness = Slider("Physics", "ChestFirmness", CurveSettings.ChestFirmnessDefault, CurveSettings.FirmnessMax,
                "Chest firmness in percent: low is soft and bouncy, high barely moves.");
            ButtFirmness = Slider("Physics", "ButtFirmness", CurveSettings.ButtFirmnessDefault, CurveSettings.FirmnessMax,
                "Butt firmness in percent: low is soft and bouncy, high barely moves.");
            _toggleKey = Config.Bind("UI", "ToggleKey", KeyCode.F6, "Opens the slider window. F8 is not allowed (falls back to F6).");
            if (_toggleKey.Value == KeyCode.F8) Kit.Warn("ToggleKey F8 is reserved, using F6");

            // dragging a slider would rewrite the file every frame: save shortly after the last change instead
            _config = Config;
            Config.SaveOnConfigSet = false;
            Config.Save();
            Config.SettingChanged += OnSettingChanged;

            CurveSync.Install();
            var patcher = new SafePatcher(new Harmony(Guid));
            Patches.Install(patcher);
            patcher.Done();

            Kit.Info($"v{Version} loaded from {Kit.PluginDir}; {Key} opens the sliders ({LocalSettings})");
        }

        private ConfigEntry<float> Slider(string section, string key, float value, float max, string text) =>
            Config.Bind(section, key, value, new ConfigDescription(text, new AcceptableValueRange<float>(0f, max)));

        private static void OnSettingChanged(object sender, SettingChangedEventArgs e)
        {
            _saveAt = Time.unscaledTime + SaveDelay;
            CurveSync.SettingsChanged();
        }

        internal static void ResetSliders()
        {
            ChestSize.Value = CurveSettings.ChestSizeDefault;
            ButtSize.Value = CurveSettings.ButtSizeDefault;
            ChestFirmness.Value = CurveSettings.ChestFirmnessDefault;
            ButtFirmness.Value = CurveSettings.ButtFirmnessDefault;
        }

        internal static void SaveNow()
        {
            if (_saveAt < 0f) return;
            _saveAt = -1f;
            try { _config.Save(); }
            catch (Exception e) { Kit.Warn("config save failed: " + e.Message); }
        }

        private void Update()
        {
            try
            {
                NetEvents.EnsureSubscribed();
                _window.Tick();
                CurveSync.Tick();
                if (_saveAt >= 0f && Time.unscaledTime >= _saveAt) SaveNow();
            }
            catch (Exception e)
            {
                if (Time.unscaledTime < _nextErrorLog) return;
                _nextErrorLog = Time.unscaledTime + 5f;
                Kit.Error("Update: " + e);
            }
        }

        private void LateUpdate() => _window.LateTick();

        private void OnGUI() => _window.Draw();

        private void OnApplicationQuit() => SaveNow();
    }
}
