using System;
using System.Collections;
using System.IO;
using System.Reflection;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Networking;

namespace WilsonMod
{
    [BepInPlugin(Guid, "Wilson Volleyball", "1.0.0")]
    public class WilsonPlugin : BaseUnityPlugin
    {
        public const string Guid = "com.owner.wilsonmod";

        internal static ManualLogSource Log;
        internal static string PluginDir;
        internal static AudioClip SorryWilsonClip;

        // Spawning
        internal static ConfigEntry<bool> GuaranteedSpawnPerLevel;
        internal static ConfigEntry<int> GuaranteedSpawnCount;
        internal static ConfigEntry<float> FirstSpawnDelay;
        internal static ConfigEntry<bool> InEnemyPool;
        internal static ConfigEntry<KeyCode> DebugSpawnKey;

        // Wilson physics & movement
        internal static ConfigEntry<float> BallDiameter;
        internal static ConfigEntry<float> RoamSpeed;
        internal static ConfigEntry<float> ChaseSpeed;
        internal static ConfigEntry<float> ChaseRange;
        internal static ConfigEntry<float> LoseSightMemory;
        internal static ConfigEntry<float> WanderOffSeconds;
        internal static ConfigEntry<float> TripRadius;
        internal static ConfigEntry<float> TripCooldown;
        internal static ConfigEntry<int> Health;

        // Launch & Explosion
        internal static ConfigEntry<float> LaunchForce;
        internal static ConfigEntry<float> LaunchUpRatio;
        internal static ConfigEntry<float> LaunchForwardRatio;
        internal static ConfigEntry<float> ExplosionSize;
        internal static ConfigEntry<float> ExplosionForce;
        internal static ConfigEntry<int> ExplosionSplashDamage;

        // Audio (3D echo + in-game 3D reverb)
        internal static ConfigEntry<float> SoundVolume;
        internal static ConfigEntry<float> SoundRange;
        internal static ConfigEntry<float> ReverbMix;
        internal static ConfigEntry<float> EchoDelayMs;
        internal static ConfigEntry<float> EchoDecay;
        internal static ConfigEntry<float> EchoWetMix;
        internal static ConfigEntry<bool> ExtraReverbFilter;

        private Harmony _harmony;

        private void Awake()
        {
            Log = Logger;
            PluginDir = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location);

            // Spawning
            GuaranteedSpawnPerLevel = Config.Bind("Spawning", "GuaranteedSpawnPerLevel", true, "Spawn Wilson automatically in every playable level.");
            GuaranteedSpawnCount = Config.Bind("Spawning", "GuaranteedSpawnCount", 1, "How many Wilsons spawn automatically per level when GuaranteedSpawnPerLevel is enabled.");
            FirstSpawnDelay = Config.Bind("Spawning", "FirstSpawnDelay", 6f, "Seconds after a level is ready before Wilson spawns.");
            InEnemyPool = Config.Bind("Spawning", "InEnemyPool", true, "Also add Wilson to the vanilla enemy spawn pool alongside Duck.");
            DebugSpawnKey = Config.Bind("Spawning", "DebugSpawnKey", KeyCode.F8, "Host hotkey to spawn Wilson nearby immediately (set to None to disable).");

            // Wilson
            BallDiameter = Config.Bind("Wilson", "BallDiameter", 0.55f, "Diameter of the 3D Wilson volleyball in metres.");
            RoamSpeed = Config.Bind("Wilson", "RoamSpeed", 2.8f, "Rolling roam speed (m/s) when wandering the map.");
            ChaseSpeed = Config.Bind("Wilson", "ChaseSpeed", 4.4f, "Rolling speed (m/s) when rolling toward a player in line of sight.");
            ChaseRange = Config.Bind("Wilson", "ChaseRange", 18f, "Line-of-sight distance (m) at which Wilson spots a player and rolls toward them.");
            LoseSightMemory = Config.Bind("Wilson", "LoseSightMemory", 3.0f, "Seconds Wilson keeps rolling toward a player's last seen spot after line of sight is broken.");
            WanderOffSeconds = Config.Bind("Wilson", "WanderOffSeconds", 25f, "Approximate seconds Wilson wanders off to another part of the map after knocking a player around.");
            TripRadius = Config.Bind("Wilson", "TripRadius", 0.85f, "Horizontal contact distance (m) at which walking into Wilson trips you.");
            TripCooldown = Config.Bind("Wilson", "TripCooldown", 8.0f, "Minimum seconds after tripping a player before Wilson can trip them again.");
            Health = Config.Bind("Wilson", "Health", 120, "Wilson's health if players fight back.");

            // Launch & Explosion
            LaunchForce = Config.Bind("TripAndExplosion", "LaunchForce", 28f, "Impulse strength launching the tumbling player into the air.");
            LaunchUpRatio = Config.Bind("TripAndExplosion", "LaunchUpRatio", 0.95f, "Upward component of the trip launch vector.");
            LaunchForwardRatio = Config.Bind("TripAndExplosion", "LaunchForwardRatio", 0.75f, "Horizontal component of the trip launch vector.");
            ExplosionSize = Config.Bind("TripAndExplosion", "ExplosionSize", 1.5f, "Size multiplier of the ground-impact explosion.");
            ExplosionForce = Config.Bind("TripAndExplosion", "ExplosionForce", 1.6f, "Physics blast force multiplier of the explosion.");
            ExplosionSplashDamage = Config.Bind("TripAndExplosion", "ExplosionSplashDamage", 0, "Optional explosion damage to other nearby players/enemies (0 = only the tripped player dies).");

            // Audio
            SoundVolume = Config.Bind("Audio", "SoundVolume", 1.0f, "Volume of the 'I'm sorry Wilson!' sound.");
            SoundRange = Config.Bind("Audio", "SoundRange", 65f, "3D audible distance (m) for the echoing voice.");
            ReverbMix = Config.Bind("Audio", "ReverbMix", 1.1f, "Send level into R.E.P.O.'s native 3D ReverbDirector mixer (0..1.1).");
            EchoDelayMs = Config.Bind("Audio", "EchoDelayMs", 310f, "3D echo delay in milliseconds.");
            EchoDecay = Config.Bind("Audio", "EchoDecay", 0.45f, "Echo feedback decay ratio (0.05..0.9).");
            EchoWetMix = Config.Bind("Audio", "EchoWetMix", 0.55f, "Echo wet mix level (0..1).");
            ExtraReverbFilter = Config.Bind("Audio", "ExtraReverbFilter", true, "Layer a Unity Hallway AudioReverbFilter onto the 3D source alongside R.E.P.O.'s ReverbDirector.");

            _harmony = new Harmony(Guid);
            _harmony.PatchAll(Assembly.GetExecutingAssembly());

            StartCoroutine(LoadAudioClip("im_sorry_wilson.ogg"));

            Log.LogInfo($"Wilson Volleyball loaded from {PluginDir}.");
        }

        private IEnumerator LoadAudioClip(string filename)
        {
            string fullPath = Path.Combine(PluginDir, filename);
            if (!File.Exists(fullPath))
            {
                Log.LogError($"Audio file not found: {fullPath}");
                yield break;
            }

            string uri = new Uri(fullPath).AbsoluteUri;
            using (UnityWebRequest req = UnityWebRequestMultimedia.GetAudioClip(uri, AudioType.OGGVORBIS))
            {
                yield return req.SendWebRequest();
                if (req.result != UnityWebRequest.Result.Success)
                {
                    Log.LogError($"Failed to load {filename}: {req.error}");
                    yield break;
                }

                AudioClip clip = DownloadHandlerAudioClip.GetContent(req);
                if (clip == null || clip.length <= 0f)
                {
                    Log.LogError($"Decoded audio clip {filename} was null or empty.");
                    yield break;
                }

                clip.name = "ImSorryWilson";
                SorryWilsonClip = clip;
                Log.LogInfo($"Loaded audio {filename} ({clip.length:F2}s, {clip.channels}ch, {clip.frequency}Hz).");
            }
        }

        private void Update()
        {
            try
            {
                WilsonDirector.Update();
            }
            catch (Exception e)
            {
                Log.LogError("WilsonDirector.Update error:\n" + e);
            }
        }
    }
}
