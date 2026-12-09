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

namespace Clapper
{
    /// <summary>
    /// Turns the game's own "Hidden" enemy (the invisible one that grabs and carries players)
    /// into The Clapper: carries the victim a short way, holds them in the air, plays a sound and
    /// shakes them to the audio spikes until another player looks at it.
    /// </summary>
    [BepInPlugin(Guid, "The Clapper", "2.0.0")]
    public class ClapperPlugin : BaseUnityPlugin
    {
        public const string Guid = "com.owner.clapper";
        public const string Version = "2.0.0";

        internal static ClapperPlugin Instance;
        internal static ManualLogSource Log;

        internal static AudioClip CornerClip;
        internal static float[] Envelope;
        internal const float EnvelopeStep = 0.02f;

        // ---- Config -----------------------------------------------------
        internal static ConfigEntry<float> CarryDistance;
        internal static ConfigEntry<float> VisionRange;
        internal static ConfigEntry<float> SoundVolume;
        internal static ConfigEntry<float> ShakeStrength;
        internal static ConfigEntry<float> SoloReleaseSeconds;
        internal static ConfigEntry<int> SpikeDamage;
        internal static ConfigEntry<int> LateSpikeDamage;
        internal static ConfigEntry<float> LateDamageAfter;
        internal static ConfigEntry<float> SprayInterval;
        internal static ConfigEntry<float> SprayLifetime;
        internal static ConfigEntry<float> HiddenPickChance;
        internal static ConfigEntry<float> HiddenRespawnDivisor;

        private Harmony _harmony;
        private string _debugStatus = string.Empty;
        private float _debugStatusUntil;

        private void Awake()
        {
            Instance = this;
            Log = Logger;

            transform.parent = null;
            gameObject.hideFlags = HideFlags.HideAndDontSave;
            DontDestroyOnLoad(gameObject);

            CarryDistance = Config.Bind("Carry", "Carry distance", 100f,
                new ConfigDescription("Straight-line metres from the pickup spot at which it stops, holds the player in the air and plays the sound.", new AcceptableValueRange<float>(10f, 1000f)));

            VisionRange = Config.Bind("Detection", "Rescue line of sight range", 90f,
                new ConfigDescription("Max distance from another player at which the Clapper can be spotted and banished.", new AcceptableValueRange<float>(5f, 500f)));

            SoundVolume = Config.Bind("Audio", "Sound volume", 1f,
                new ConfigDescription("Volume of the in-the-corner sound.", new AcceptableValueRange<float>(0f, 1f)));

            ShakeStrength = Config.Bind("Audio", "Shake strength", 1.2f,
                new ConfigDescription("How hard the held player is jerked up and down on each audio spike.", new AcceptableValueRange<float>(0f, 4f)));

            SoloReleaseSeconds = Config.Bind("Safety", "Solo release delay", 20f,
                new ConfigDescription("If nobody else is alive to spot it, it lets the victim go after this many seconds of sound. 0 = never.", new AcceptableValueRange<float>(0f, 300f)));

            SpikeDamage = Config.Bind("Damage", "Damage per clap", 1,
                new ConfigDescription("Health the held player loses on every spike in the sound. 0 = no damage (and the solo release delay applies again).", new AcceptableValueRange<int>(0, 100)));

            LateSpikeDamage = Config.Bind("Damage", "Damage per clap after delay", 10,
                new ConfigDescription("Health lost per spike once the player has been held for the delay below.", new AcceptableValueRange<int>(0, 100)));

            LateDamageAfter = Config.Bind("Damage", "Heavy damage delay", 30f,
                new ConfigDescription("Seconds of being shaken before each clap does the heavy damage.", new AcceptableValueRange<float>(0f, 300f)));

            SprayInterval = Config.Bind("Spray", "Spray interval", 15f,
                new ConfigDescription("While shaking someone, it sprays a white splat on a nearby surface this often (seconds). 0 = off.", new AcceptableValueRange<float>(0f, 120f)));

            SprayLifetime = Config.Bind("Spray", "Spray lifetime", 5f,
                new ConfigDescription("Seconds before each splat fades away.", new AcceptableValueRange<float>(0.5f, 120f)));

            HiddenPickChance = Config.Bind("Spawning", "Spawn chance per level", 1f / 15f,
                new ConfigDescription("Chance (0-1) that a level gets a Clapper (one enemy pick is swapped for it, max one at a time). 0.0667 = 1 in 15. 0 = vanilla.",new AcceptableValueRange<float>(0f, 1f)));

            HiddenRespawnDivisor = Config.Bind("Spawning", "Respawn speed-up", 3f,
                new ConfigDescription("Divides the time before The Clapper comes back after despawning. 3 = three times sooner. 1 = vanilla.", new AcceptableValueRange<float>(1f, 20f)));

            _harmony = new Harmony(Guid);
            _harmony.PatchAll(typeof(ClapperPlugin).Assembly);

            StartCoroutine(LoadSound());

            Log.LogInfo($"The Clapper v{Version} loaded (using the game's Hidden enemy).");
        }

        private float _chaosSpawnAt;

        private void Update()
        {
            // Chaos level: the host keeps adding extra Clappers (up to 20 alive).
            if (ChaosLink.Active && Time.time >= _chaosSpawnAt && LevelGenerator.Instance != null
                && LevelGenerator.Instance.Generated && SemiFunc.IsMasterClientOrSingleplayer())
            {
                _chaosSpawnAt = Time.time + 6f;
                try { ChaosSpawn(); } catch (Exception e) { Log.LogWarning("Chaos spawn: " + e.Message); }
            }
        }

        private static void ChaosSpawn()
        {
            if (UnityEngine.Object.FindObjectsOfType<EnemyHidden>().Length >= 20) return;
            EnemySetup setup = ClapperDebug.FindHiddenSetup();
            var pts = LevelGenerator.Instance.LevelPathPoints;
            if (setup == null || pts == null || pts.Count == 0 || PlayerAvatar.instance == null) return;
            for (int i = 0; i < 20; i++)
            {
                LevelPoint p = pts[UnityEngine.Random.Range(0, pts.Count)];
                if (p == null || p.Truck) continue;
                if ((p.transform.position - PlayerAvatar.instance.transform.position).sqrMagnitude < 20f * 20f) continue;
                if (!UnityEngine.AI.NavMesh.SamplePosition(p.transform.position, out UnityEngine.AI.NavMeshHit hit, 3f, UnityEngine.AI.NavMesh.AllAreas)) continue;
                LevelGenerator.Instance.EnemySpawn(setup, hit.position);
                Log.LogInfo("Chaos: extra Clapper spawned.");
                return;
            }
        }

        internal static float EnvelopeAt(float time)
        {
            if (Envelope == null || Envelope.Length == 0)
                return 0f;
            int i = Mathf.Clamp((int)(time / EnvelopeStep), 0, Envelope.Length - 1);
            return Envelope[i];
        }

        private static void BuildEnvelope(AudioClip clip)
        {
            int channels = clip.channels;
            var data = new float[clip.samples * channels];
            if (!clip.GetData(data, 0))
                return;

            int window = Mathf.Max(1, (int)(clip.frequency * EnvelopeStep));
            int count = clip.samples / window + 1;
            var env = new float[count];
            float max = 0.0001f;

            for (int w = 0; w < count; w++)
            {
                float peak = 0f;
                int start = w * window;
                int end = Mathf.Min(clip.samples, start + window);
                for (int n = start; n < end; n++)
                    for (int c = 0; c < channels; c++)
                        peak = Mathf.Max(peak, Mathf.Abs(data[n * channels + c]));
                env[w] = peak;
                max = Mathf.Max(max, peak);
            }

            // Normalise, then fast attack / short release so each spike reads as a punch.
            float prev = 0f;
            for (int w = 0; w < count; w++)
            {
                float v = env[w] / max;
                prev = v > prev ? v : Mathf.Lerp(v, prev, 0.55f);
                env[w] = prev;
            }

            Envelope = env;

            // Clap times: rising past the high mark counts once, must drop below the low mark to re-arm.
            var spikes = new System.Collections.Generic.List<float>();
            bool armed = true;
            float lastSpike = -10f;
            for (int w = 0; w < count; w++)
            {
                float t = w * EnvelopeStep;
                if (armed && env[w] >= 0.5f && t - lastSpike >= 0.12f)
                {
                    spikes.Add(t);
                    lastSpike = t;
                    armed = false;
                }
                else if (env[w] < 0.3f)
                {
                    armed = true;
                }
            }
            SpikeTimes = spikes.ToArray();
        }

        internal static float[] SpikeTimes;

        /// <summary>Number of claps in the sound between two playback times (from exclusive, to inclusive).</summary>
        internal static int SpikesBetween(float from, float to)
        {
            if (SpikeTimes == null)
                return 0;
            int n = 0;
            foreach (float t in SpikeTimes)
                if (t > from && t <= to)
                    n++;
            return n;
        }

        private IEnumerator LoadSound()
        {
            string dir = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location) ?? string.Empty;
            string path = Path.Combine(dir, "in_corner.ogg");

            if (!File.Exists(path))
            {
                Log.LogError($"Sound file not found: {path}");
                yield break;
            }

            string uri = new Uri(path).AbsoluteUri;
            using (UnityWebRequest request = UnityWebRequestMultimedia.GetAudioClip(uri, AudioType.OGGVORBIS))
            {
                yield return request.SendWebRequest();

                if (request.result != UnityWebRequest.Result.Success)
                {
                    Log.LogError($"Failed to load sound: {request.error}");
                    yield break;
                }

                CornerClip = DownloadHandlerAudioClip.GetContent(request);
                CornerClip.name = "in_corner";
                CornerClip.LoadAudioData();
                BuildEnvelope(CornerClip);
                Log.LogInfo($"Loaded sound: {path} ({CornerClip.length:0.0}s)");
            }
        }
    }
}
