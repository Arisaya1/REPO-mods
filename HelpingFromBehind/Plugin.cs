using System;
using BepInEx;
using BepInEx.Configuration;
using HarmonyLib;
using RepoModKit;
using UnityEngine;

namespace HelpingFromBehind
{
    [BepInPlugin("com.owner.helpingfrombehind", "HelpingFromBehind", "1.0.0")]
    public class Plugin : BaseUnityPlugin
    {
        internal static ConfigEntry<bool> AllowOnMe, PreviewEnabled;
        internal static ConfigEntry<KeyCode> PreviewKey;
        internal static ConfigEntry<float> MinHz, MaxHz, BehindDistance, RockDistance, RockTilt, TargetPitch,
            CameraBob, MaxSessionSeconds, Volume, Range;

        /// <summary>The plugin's own object: owner id for the game's timed camera overrides.</summary>
        internal static GameObject Host;

        private float _nextErrorLog;

        private void Awake()
        {
            // the game can destroy the BepInEx manager object, which would stop Update
            transform.parent = null;
            gameObject.hideFlags = HideFlags.HideAndDontSave;
            Host = gameObject;

            Kit.Init(Logger, "HelpingFromBehind");

            AllowOnMe = Config.Bind("General", "AllowOnMe", true,
                "Let players who have the mod play the gag on you. Off = being healed stays completely vanilla for you.");
            MinHz = Bind("Animation", "MinHz", 1.2f, "Rocks per second when the healed player's health is near empty.", 0.3f, 10f);
            MaxHz = Bind("Animation", "MaxHz", 5f, "Rocks per second when the healed player's health is near full.", 0.3f, 10f);
            BehindDistance = Bind("Animation", "BehindDistance", 0.65f, "How far behind the healed player the healer stands (m).", 0.3f, 1.5f);
            RockDistance = Bind("Animation", "RockDistance", 0.22f, "Forward/back travel of the healer's body (m).", 0f, 0.5f);
            RockTilt = Bind("Animation", "RockTiltDegrees", 14f, "Forward lean of the healer's body at the peak (degrees).", 0f, 35f);
            TargetPitch = Bind("Animation", "TargetPitchDegrees", 45f, "How far down the healed player's camera points (degrees).", 0f, 80f);
            CameraBob = Bind("Animation", "CameraBob", 1f, "Healer's camera bob strength (0 = off).", 0f, 2f);
            MaxSessionSeconds = Bind("Safety", "MaxSessionSeconds", 30f, "A session always ends after this long.", 5f, 120f);
            Volume = Bind("Audio", "Volume", 0.8f, "Clap volume.", 0f, 1.5f);
            Range = Bind("Audio", "Range", 18f, "How far away the clap can be heard (m).", 3f, 60f);
            PreviewEnabled = Config.Bind("Debug", "PreviewEnabled", false,
                "Enable the preview key, which plays the animation and clap on yourself (solo test).");
            PreviewKey = Config.Bind("Debug", "PreviewKey", KeyCode.F7, "Preview on/off key, used only when PreviewEnabled is true.");

            try { ClapSound.Init(this); }
            catch (Exception e) { Kit.Error("clap sound setup failed: " + e); }

            var patcher = new SafePatcher(new Harmony("com.owner.helpingfrombehind"));
            Effects.Install(patcher);
            patcher.Done();

            NetEvents.Register(Sessions.EventCode, Sessions.OnNet, anyTime: true);

            Kit.Info("loaded from " + Kit.PluginDir);
        }

        private ConfigEntry<float> Bind(string section, string key, float value, string text, float min, float max) =>
            Config.Bind(section, key, value, new ConfigDescription(text, new AcceptableValueRange<float>(min, max)));

        private void Update()
        {
            try
            {
                NetEvents.EnsureSubscribed();
                Effects.BeginFrame();
                Sessions.Advertise();
                Sessions.Tick();
                if (PreviewEnabled.Value && Input.GetKeyDown(PreviewKey.Value)) Sessions.TogglePreview();
            }
            catch (Exception e)
            {
                if (Time.unscaledTime < _nextErrorLog) return;
                _nextErrorLog = Time.unscaledTime + 5f;
                Kit.Error("Update: " + e);
            }
        }
    }
}
