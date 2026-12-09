using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Networking;
using AudioType = UnityEngine.AudioType;

namespace CowMod
{
    /// <summary>
    /// A cow enemy, built on the game's Animal enemy, so it can be grabbed, slammed and shot like one.
    /// It grazes and runs from players. If no cow is killed within 10 minutes of the first one showing
    /// up, the rampage starts and a swarm of cows hunts everyone down.
    /// </summary>
    [BepInPlugin(Guid, "Cow", Version)]
    public class CowPlugin : BaseUnityPlugin
    {
        public const string Guid = "com.owner.cow";
        public const string Version = "1.0.0";

        internal static CowPlugin Instance;
        internal static ManualLogSource Log;
        internal static string PluginDir;

        // ---- Spawning ----------------------------------------------------
        internal static ConfigEntry<bool> InEnemyPool;
        internal static ConfigEntry<float> RampageSeconds;
        internal static ConfigEntry<int> SwarmPerPlayer;
        internal static ConfigEntry<bool> SwarmInvulnerable;

        // ---- Cow ---------------------------------------------------------
        internal static ConfigEntry<int> HealthPerPlayer;
        internal static ConfigEntry<float> ModelScale;
        internal static ConfigEntry<float> RoamSpeed;
        internal static ConfigEntry<float> FleeSpeed;
        internal static ConfigEntry<float> SpookRange;
        internal static ConfigEntry<float> RampageSpeed;
        internal static ConfigEntry<int> AttackDamage;
        internal static ConfigEntry<float> AttackCooldown;
        internal static ConfigEntry<float> AttackRange;

        // ---- Sound -------------------------------------------------------
        internal static ConfigEntry<float> SoundVolume;
        internal static ConfigEntry<float> SoundRange;
        internal static ConfigEntry<float> SoundPauseMin;
        internal static ConfigEntry<float> SoundPauseMax;
        internal static ConfigEntry<float> AltSoundChance;

        internal static readonly List<AudioClip> Moos = new List<AudioClip>();
        internal static readonly List<AudioClip> AltSounds = new List<AudioClip>();

        private Harmony _harmony;

        private void Awake()
        {
            Instance = this;
            Log = Logger;
            PluginDir = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location) ?? string.Empty;

            transform.parent = null;
            gameObject.hideFlags = HideFlags.HideAndDontSave;
            DontDestroyOnLoad(gameObject);

            InEnemyPool = Config.Bind("Spawning", "In enemy pool", true,
                "The cow is one of the enemies the game can pick for a level, at the normal rate (it sits next to the vanilla Animal). Off = only the debug menu spawns it.");
            RampageSeconds = Config.Bind("Spawning", "Rampage timer", 600f,
                new ConfigDescription("Seconds after the first cow shows up in a level before the swarm comes, unless a cow is killed first. 600 = 10 minutes.", new AcceptableValueRange<float>(10f, 7200f)));
            SwarmPerPlayer = Config.Bind("Spawning", "Swarm cows per player", 3,
                new ConfigDescription("Cows spawned per living player when the rampage starts (4 to 24 total).", new AcceptableValueRange<int>(1, 10)));
            SwarmInvulnerable = Config.Bind("Spawning", "Rampage cows are unkillable", false,
                "Once the rampage starts, every cow ignores damage. Off = fight the swarm.");

            HealthPerPlayer = Config.Bind("Cow", "Health per player", 120,
                new ConfigDescription("Cow health = this x number of living players when it spawns. Slams, weapons and thrown objects deal the game's normal enemy damage.", new AcceptableValueRange<int>(10, 5000)));
            ModelScale = Config.Bind("Cow", "Model scale", 0.65f,
                new ConfigDescription("Size multiplier. 1 = ~3.2 m long and ~1.8 m tall; smaller fits through doors better. Applied when the game starts.", new AcceptableValueRange<float>(0.3f, 2f)));
            RoamSpeed = Config.Bind("Cow", "Graze speed", 1.6f, new ConfigDescription("Metres per second while calmly wandering.", new AcceptableValueRange<float>(0.5f, 10f)));
            FleeSpeed = Config.Bind("Cow", "Flee speed", 4.2f, new ConfigDescription("Metres per second while running from players (before the rampage).", new AcceptableValueRange<float>(0.5f, 15f)));
            SpookRange = Config.Bind("Cow", "Spook range", 14f, new ConfigDescription("Metres at which a player spooks the cow into running away.", new AcceptableValueRange<float>(2f, 100f)));
            RampageSpeed = Config.Bind("Cow", "Rampage speed", 6f, new ConfigDescription("Metres per second once the rampage starts.", new AcceptableValueRange<float>(0.5f, 20f)));
            AttackDamage = Config.Bind("Cow", "Attack damage", 25, new ConfigDescription("Health taken per hit during the rampage (players have 100).", new AcceptableValueRange<int>(1, 200)));
            AttackCooldown = Config.Bind("Cow", "Attack cooldown", 1.2f, new ConfigDescription("Seconds between hits.", new AcceptableValueRange<float>(0.2f, 10f)));
            AttackRange = Config.Bind("Cow", "Attack range", 2.6f, new ConfigDescription("Metres from the player at which a rampaging cow hits.", new AcceptableValueRange<float>(1f, 8f)));

            SoundVolume = Config.Bind("Audio", "Sound volume", 1f, new ConfigDescription("Moo volume.", new AcceptableValueRange<float>(0f, 1f)));
            SoundRange = Config.Bind("Audio", "Sound range", 40f, new ConfigDescription("How far away (m) you can hear a moo. Fades with distance and is muffled by walls.", new AcceptableValueRange<float>(5f, 200f)));
            SoundPauseMin = Config.Bind("Audio", "Pause between sounds min", 4f, new ConfigDescription("Minimum silence (s) between moos.", new AcceptableValueRange<float>(0f, 120f)));
            SoundPauseMax = Config.Bind("Audio", "Pause between sounds max", 14f, new ConfigDescription("Maximum silence (s) between moos.", new AcceptableValueRange<float>(0f, 120f)));
            AltSoundChance = Config.Bind("Audio", "Alternative sound chance", 0.25f, new ConfigDescription("Chance (0-1) that a cow makes its alternative sound (cow_alt*.ogg) instead of a moo.", new AcceptableValueRange<float>(0f, 1f)));

            _harmony = new Harmony(Guid);
            _harmony.PatchAll(typeof(CowPlugin).Assembly);

            // Every moo*.ogg next to the DLL is a moo; one is picked at random (with a little pitch variation).
            foreach (string file in Directory.GetFiles(PluginDir, "moo*.ogg"))
                StartCoroutine(LoadMoo(Path.GetFileName(file), Moos));
            // Every cow_alt*.ogg is an alternative sound that sometimes plays instead.
            foreach (string file in Directory.GetFiles(PluginDir, "cow_alt*.ogg"))
                StartCoroutine(LoadMoo(Path.GetFileName(file), AltSounds));

            Log.LogInfo($"Cow v{Version} loaded.");
        }

        private void Update()
        {
            try
            {
                CowDirector.Update();
            }
            catch (Exception e)
            {
                Log.LogError(e);
            }

        }

        private void OnGUI()
        {
            // Rampage banner, shown on every client.
            if (Time.time < CowDirector.BannerUntil)
            {
                var style = new GUIStyle(GUI.skin.label)
                {
                    alignment = TextAnchor.MiddleCenter,
                    fontSize = 56,
                    fontStyle = FontStyle.Bold
                };
                style.normal.textColor = new Color(0.9f, 0.05f, 0.05f);
                GUI.Label(new Rect(0f, Screen.height * 0.12f, Screen.width, 90f), "THE COWS HAVE COME", style);
            }

        }

        private IEnumerator LoadMoo(string file, List<AudioClip> into)
        {
            string path = Path.Combine(PluginDir, file);
            if (!File.Exists(path))
            {
                Log.LogError($"Sound file not found: {path}");
                yield break;
            }

            using (UnityWebRequest request = UnityWebRequestMultimedia.GetAudioClip(new Uri(path).AbsoluteUri, AudioType.OGGVORBIS))
            {
                yield return request.SendWebRequest();
                if (request.result != UnityWebRequest.Result.Success)
                {
                    Log.LogError($"Failed to load {file}: {request.error}");
                    yield break;
                }

                AudioClip clip = DownloadHandlerAudioClip.GetContent(request);
                clip.name = Path.GetFileNameWithoutExtension(file);
                clip.LoadAudioData();
                into.Add(clip);
            }
        }
    }
}
