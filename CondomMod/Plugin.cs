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

namespace CondomMod
{
    /// <summary>
    /// A giant pink condom enemy, built on the game's Animal enemy (so it can be grabbed, slammed
    /// and hit like one). It waddles around the level. Every hit - from players, thrown objects,
    /// slams or other enemies - inflates it. After enough hits it swells up and pops, spraying a
    /// white goo puddle. Anything standing in the goo (players and enemies) moves at half speed.
    /// </summary>
    [BepInPlugin(Guid, "Condom", Version)]
    public class CondomPlugin : BaseUnityPlugin
    {
        public const string Guid = "com.owner.condom";
        public const string Version = "1.0.0";

        internal static CondomPlugin Instance;
        internal static ManualLogSource Log;
        internal static string PluginDir;

        // ---- Spawning ----
        internal static ConfigEntry<bool> InEnemyPool;

        // ---- Condom ----
        internal static ConfigEntry<float> ModelScale;
        internal static ConfigEntry<float> WalkSpeed;
        internal static ConfigEntry<int> HitsToBurst;
        internal static ConfigEntry<float> GrowthPerHit;
        internal static ConfigEntry<float> BurstDelay;
        internal static ConfigEntry<bool> EnemiesHitIt;
        internal static ConfigEntry<bool> AttractEnemies;
        internal static ConfigEntry<float> AttractInterval;

        // ---- Goo ----
        internal static ConfigEntry<float> GooRadius;
        internal static ConfigEntry<float> GooSlow;
        internal static ConfigEntry<float> GooLifetime;
        internal static ConfigEntry<bool> ScreenSplat;

        // ---- Audio ----
        internal static ConfigEntry<float> SoundVolume;
        internal static ConfigEntry<float> SoundRange;

        // Sounds: built in (synthesised) unless matching .ogg files sit next to the DLL.
        internal static readonly List<AudioClip> Squeaks = new List<AudioClip>();
        internal static readonly List<AudioClip> Pops = new List<AudioClip>();
        internal static readonly List<AudioClip> Splats = new List<AudioClip>();
        internal static readonly List<AudioClip> Squelches = new List<AudioClip>();
        internal static AudioClip Swell;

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
                "The condom is one of the enemies the game can pick for a level, at the normal rate (it sits next to the vanilla Animal). Off = only the debug menu spawns it.");

            ModelScale = Config.Bind("Condom", "Model scale", 1f,
                new ConfigDescription("Size multiplier. 1 = about 1.7 m tall before it inflates. Applied when the game starts.", new AcceptableValueRange<float>(0.3f, 3f)));
            WalkSpeed = Config.Bind("Condom", "Walk speed", 1.8f,
                new ConfigDescription("Metres per second while waddling around.", new AcceptableValueRange<float>(0.3f, 10f)));
            HitsToBurst = Config.Bind("Condom", "Hits to burst", 6,
                new ConfigDescription("How many hits it takes before it pops.", new AcceptableValueRange<int>(1, 50)));
            GrowthPerHit = Config.Bind("Condom", "Growth per hit", 0.22f,
                new ConfigDescription("How much bigger each hit makes it (0.22 = +22% of its starting size per hit).", new AcceptableValueRange<float>(0.02f, 1f)));
            BurstDelay = Config.Bind("Condom", "Burst delay", 1.4f,
                new ConfigDescription("Seconds it spends swelling up and shaking after the last hit before it pops.", new AcceptableValueRange<float>(0f, 10f)));
            EnemiesHitIt = Config.Bind("Condom", "Enemies can hit it", true,
                "Other enemies that bump into it or attack it count as hits.");
            AttractEnemies = Config.Bind("Condom", "Attracts enemies", true,
                "Every so often it squeaks loud enough that nearby enemies come over to investigate (and bump into it).");
            AttractInterval = Config.Bind("Condom", "Attract interval", 12f,
                new ConfigDescription("Seconds between those squeaks.", new AcceptableValueRange<float>(2f, 120f)));

            GooRadius = Config.Bind("Goo", "Puddle radius", 3.2f,
                new ConfigDescription("Radius (m) of the main white puddle. Droplets fly a bit further.", new AcceptableValueRange<float>(0.5f, 15f)));
            GooSlow = Config.Bind("Goo", "Speed multiplier in goo", 0.5f,
                new ConfigDescription("Players and enemies standing in the goo move at this fraction of their speed (0.5 = half speed).", new AcceptableValueRange<float>(0.05f, 1f)));
            GooLifetime = Config.Bind("Goo", "Puddle lifetime", 0f,
                new ConfigDescription("Seconds the goo stays before drying up. 0 = until the level ends.", new AcceptableValueRange<float>(0f, 3600f)));
            ScreenSplat = Config.Bind("Goo", "Splatter on screen", true,
                "If you are close when it pops, white splatter covers your screen for a few seconds.");

            SoundVolume = Config.Bind("Audio", "Sound volume", 1f, new ConfigDescription("Volume of the squeaks, pop and splash.", new AcceptableValueRange<float>(0f, 1f)));
            SoundRange = Config.Bind("Audio", "Sound range", 35f, new ConfigDescription("How far away (m) its sounds can be heard.", new AcceptableValueRange<float>(5f, 200f)));

            _harmony = new Harmony(Guid);
            _harmony.PatchAll(typeof(CondomPlugin).Assembly);

            BuildSounds();
            LoadOverride("squeak*.ogg", Squeaks);
            LoadOverride("pop*.ogg", Pops);
            LoadOverride("splat*.ogg", Splats);
            LoadOverride("squelch*.ogg", Squelches);

            Log.LogInfo($"Condom v{Version} loaded.");
        }

        private void Update()
        {
            try { CondomDirector.Update(); }
            catch (Exception e) { Log.LogError(e); }

            try { Goo.UpdateLocalPlayer(); }
            catch (Exception e) { Log.LogError(e); }
        }

        private void OnGUI()
        {
            Goo.DrawScreenSplat();
        }

        // ------------------------------------------------------------------
        // Sounds
        // ------------------------------------------------------------------
        private static void BuildSounds()
        {
            Squeaks.Add(SynthAudio.Squeak("condom_squeak1", 1f));
            Squeaks.Add(SynthAudio.Squeak("condom_squeak2", 1.25f));
            Squeaks.Add(SynthAudio.Squeak("condom_squeak3", 0.85f));
            Pops.Add(SynthAudio.Pop("condom_pop"));
            Splats.Add(SynthAudio.Splat("condom_splat"));
            Squelches.Add(SynthAudio.Squelch("condom_squelch"));
            Swell = SynthAudio.Swell("condom_swell", 1.4f);
        }

        /// <summary>Drop e.g. pop1.ogg next to the DLL to replace the built-in pop.</summary>
        private void LoadOverride(string pattern, List<AudioClip> into)
        {
            string[] files;
            try { files = Directory.GetFiles(PluginDir, pattern); }
            catch { return; }
            if (files.Length == 0)
                return;
            into.Clear();
            foreach (string file in files)
                StartCoroutine(LoadOgg(file, into));
        }

        private IEnumerator LoadOgg(string path, List<AudioClip> into)
        {
            using (UnityWebRequest request = UnityWebRequestMultimedia.GetAudioClip(new Uri(path).AbsoluteUri, AudioType.OGGVORBIS))
            {
                yield return request.SendWebRequest();
                if (request.result != UnityWebRequest.Result.Success)
                {
                    Log.LogError($"Failed to load {path}: {request.error}");
                    yield break;
                }
                AudioClip clip = DownloadHandlerAudioClip.GetContent(request);
                clip.name = Path.GetFileNameWithoutExtension(path);
                clip.LoadAudioData();
                into.Add(clip);
            }
        }

        internal static AudioClip Pick(List<AudioClip> clips, int index)
        {
            if (clips.Count == 0)
                return null;
            return clips[((index % clips.Count) + clips.Count) % clips.Count];
        }
    }
}
