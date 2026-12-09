using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using ExitGames.Client.Photon;
using Photon.Pun;
using Photon.Realtime;
using UnityEngine;
using UnityEngine.AI;

namespace WhoopeeCushions
{
    [BepInPlugin(Guid, "Whoopee Cushions", "1.0.0")]
    public class WhoopeePlugin : BaseUnityPlugin
    {
        public const string Guid = "com.owner.whoopeecushions";

        internal static ManualLogSource Log;

        internal static ConfigEntry<int> CushionCount;
        internal static ConfigEntry<float> TriggerRadius;
        internal static ConfigEntry<float> CushionSize;
        internal static ConfigEntry<float> AlertRange;
        internal static ConfigEntry<float> ClapperLureSeconds;
        internal static ConfigEntry<float> SoundVolume;

        private void Awake()
        {
            Log = Logger;

            CushionCount = Config.Bind("Cushions", "Count", 100, "How many whoopee cushions are hidden in each level.");
            TriggerRadius = Config.Bind("Cushions", "TriggerRadius", 0.55f, "How close (metres, horizontally) a player must step to set one off.");
            CushionSize = Config.Bind("Cushions", "Size", 0.9f, "Width of the cushion on the floor, in metres.");
            AlertRange = Config.Bind("Alert", "Range", 10000f, "Enemy alert range. The default is effectively the whole map.");
            ClapperLureSeconds = Config.Bind("Alert", "ClapperLureSeconds", 60f, "How long the Clapper (if installed) keeps walking toward a squeak.");
            SoundVolume = Config.Bind("Sound", "Volume", 1f, "Whoopee cushion volume.");

            WhoopeeManager.Init();
            Log.LogInfo("Whoopee Cushions loaded.");
        }

        private void Update()
        {
            try
            {
                WhoopeeManager.Tick();
            }
            catch (Exception e)
            {
                Log.LogError(e);
            }
        }
    }

    internal class Cushion
    {
        public int Id;
        public GameObject Object;
        public Vector3 Position;
        public bool StepSent;
        public bool Popped;
        public float PopTimer;
    }

    internal static class WhoopeeManager
    {
        private const byte EvSpawn = 177;
        private const byte EvStep = 178;

        private static readonly List<Cushion> Cushions = new List<Cushion>();
        private static readonly HashSet<int> Handled = new HashSet<int>();
        private static readonly List<KeyValuePair<float, Vector3>> PendingAlerts = new List<KeyValuePair<float, Vector3>>();

        private static LoadBalancingClient _subscribedClient;
        private static int _builtForLevel;
        private static bool _spawned;
        private static bool _builtChaos;
        private static bool _wasInLevel;
        private static int _token;

        private static float[] _pendingCoords;
        private static int _pendingToken;
        private static float _pendingTime;

        private static Texture2D _texture;
        private static Mesh _mesh;
        private static Material _material;
        private static AudioClip[] _clips;

        private static MethodInfo _clapperLure;
        private static bool _clapperSearched;

        internal static void Init()
        {
            BuildTexture();
            BuildMesh();
            BuildClips();
        }

        // ------------------------------------------------------------------
        // Per-frame
        // ------------------------------------------------------------------
        internal static void Tick()
        {
            EnsureSubscribed();
            TickPendingAlerts();
            TickPopping();

            bool inLevel = IsInLevel();
            if (!inLevel)
            {
                if (_wasInLevel)
                {
                    ClearCushions();
                    _pendingCoords = null;
                }
                _wasInLevel = false;
                _builtForLevel = 0;
                _spawned = false;
                return;
            }

            _wasInLevel = true;

            int levelId = LevelGenerator.Instance.GetInstanceID();
            if (levelId != _builtForLevel)
            {
                ClearCushions();
                _builtForLevel = levelId;
                _spawned = false;
            }

            if (_spawned && !_builtChaos && ChaosLink.Active && SemiFunc.IsMasterClientOrSingleplayer())
                _spawned = false; // chaos kicked in after the first layout: rebuild with 20x cushions

            if (!_spawned)
            {
                if (SemiFunc.IsMasterClientOrSingleplayer())
                {
                    _builtChaos = ChaosLink.Active;
                    float[] coords = GeneratePositions();
                    _token = UnityEngine.Random.Range(1, int.MaxValue);
                    SpawnFromCoords(coords);
                    _spawned = true;

                    if (SemiFunc.IsMultiplayer())
                    {
                        PhotonNetwork.RaiseEvent(EvSpawn, new object[] { _token, coords },
                            new RaiseEventOptions { Receivers = ReceiverGroup.Others }, SendOptions.SendReliable);
                    }

                    WhoopeePlugin.Log.LogInfo($"Placed {coords.Length / 3} whoopee cushions.");
                }
                else if (_pendingCoords != null && Time.time - _pendingTime < 180f)
                {
                    _token = _pendingToken;
                    SpawnFromCoords(_pendingCoords);
                    _pendingCoords = null;
                    _spawned = true;
                }
            }

            CheckLocalStep();
        }

        private static bool IsInLevel()
        {
            if (LevelGenerator.Instance == null || !LevelGenerator.Instance.Generated)
                return false;
            if (GameDirector.instance == null || GameDirector.instance.currentState != GameDirector.gameState.Main)
                return false;
            if (!SemiFunc.RunIsLevel())
                return false;
            return true;
        }

        // ------------------------------------------------------------------
        // Placement (host only)
        // ------------------------------------------------------------------
        private static float[] GeneratePositions()
        {
            var result = new List<float>();
            var points = LevelGenerator.Instance.LevelPathPoints;
            if (points == null || points.Count == 0)
                return result.ToArray();

            var truck = new List<Vector3>();
            var candidates = new List<LevelPoint>();
            foreach (LevelPoint p in points)
            {
                if (p == null) continue;
                if (p.Truck) truck.Add(p.transform.position);
                else candidates.Add(p);
            }

            // Fisher-Yates shuffle.
            for (int i = candidates.Count - 1; i > 0; i--)
            {
                int j = UnityEngine.Random.Range(0, i + 1);
                LevelPoint tmp = candidates[i];
                candidates[i] = candidates[j];
                candidates[j] = tmp;
            }

            var placed = new List<Vector3>();
            float cm = ChaosLink.Multiplier;
            int wanted = Mathf.Max(0, Mathf.RoundToInt(WhoopeePlugin.CushionCount.Value * cm));
            float minGap = cm > 1f ? 1.5f : 3f;
            int passes = cm > 1f ? Mathf.CeilToInt(cm) : 1;

            for (int pass = 0; pass < passes && placed.Count < wanted; pass++)
            foreach (LevelPoint p in candidates)
            {
                if (placed.Count >= wanted)
                    break;

                Vector3 basePos = p.transform.position;

                bool nearTruck = false;
                foreach (Vector3 t in truck)
                    if ((t - basePos).sqrMagnitude < 12f * 12f) { nearTruck = true; break; }
                if (nearTruck) continue;

                Vector2 jitter = UnityEngine.Random.insideUnitCircle * 2.5f;
                Vector3 probe = basePos + new Vector3(jitter.x, 0f, jitter.y);
                if (NavMesh.SamplePosition(probe, out NavMeshHit nav, 2f, NavMesh.AllAreas))
                    probe = nav.position;
                else
                    probe = basePos;

                if (!Physics.Raycast(probe + Vector3.up * 0.8f, Vector3.down, out RaycastHit hit, 3f,
                        ~0, QueryTriggerInteraction.Ignore))
                    continue;
                if (hit.normal.y < 0.7f)
                    continue;

                Vector3 pos = hit.point;

                bool tooClose = false;
                foreach (Vector3 o in placed)
                    if ((o - pos).sqrMagnitude < minGap * minGap) { tooClose = true; break; }
                if (tooClose) continue;

                placed.Add(pos);
                result.Add(pos.x);
                result.Add(pos.y);
                result.Add(pos.z);
            }

            return result.ToArray();
        }

        // ------------------------------------------------------------------
        // Spawning / clearing
        // ------------------------------------------------------------------
        private static void SpawnFromCoords(float[] coords)
        {
            ClearCushions();
            Handled.Clear();

            int count = coords.Length / 3;
            for (int i = 0; i < count; i++)
            {
                var pos = new Vector3(coords[i * 3], coords[i * 3 + 1], coords[i * 3 + 2]);
                Cushions.Add(MakeCushion(i, pos));
            }
        }

        private static Cushion MakeCushion(int id, Vector3 pos)
        {
            var go = new GameObject("WhoopeeCushion");
            go.transform.position = pos + Vector3.up * 0.03f;
            go.transform.rotation = Quaternion.Euler(0f, UnityEngine.Random.Range(0f, 360f), 0f);

            float size = Mathf.Max(0.2f, WhoopeePlugin.CushionSize.Value);
            go.transform.localScale = new Vector3(size, 1f, size);

            go.AddComponent<MeshFilter>().sharedMesh = _mesh;
            MeshRenderer mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = _material;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;

            return new Cushion { Id = id, Object = go, Position = pos };
        }

        private static void ClearCushions()
        {
            foreach (Cushion c in Cushions)
                if (c.Object != null)
                    UnityEngine.Object.Destroy(c.Object);
            Cushions.Clear();
            Handled.Clear();
        }

        // ------------------------------------------------------------------
        // Stepping
        // ------------------------------------------------------------------
        private static void CheckLocalStep()
        {
            PlayerAvatar me = PlayerAvatar.instance;
            if (me == null || me.isDisabled || me.playerTransform == null)
                return;
            if (me.playerHealth != null && me.playerHealth.health <= 0)
                return;

            Vector3 feet = me.playerTransform.position;
            float r2 = WhoopeePlugin.TriggerRadius.Value * WhoopeePlugin.TriggerRadius.Value;

            foreach (Cushion c in Cushions)
            {
                if (c.StepSent || c.Popped)
                    continue;

                float dx = feet.x - c.Position.x;
                float dz = feet.z - c.Position.z;
                float dy = feet.y - c.Position.y;
                if (dx * dx + dz * dz > r2 || dy < -0.6f || dy > 1.3f)
                    continue;

                c.StepSent = true;

                if (SemiFunc.IsMultiplayer())
                {
                    PhotonNetwork.RaiseEvent(EvStep, new object[] { _token, c.Id },
                        new RaiseEventOptions { Receivers = ReceiverGroup.All }, SendOptions.SendReliable);
                }
                else
                {
                    HandleStep(_token, c.Id);
                }
            }
        }

        private static void HandleStep(int token, int id)
        {
            if (token != _token || id < 0 || id >= Cushions.Count)
                return;
            if (!Handled.Add(id))
                return;

            Cushion c = Cushions[id];
            c.StepSent = true;
            c.Popped = true;
            c.PopTimer = 0f;

            PlaySqueak(c.Position);

            if (SemiFunc.IsMasterClientOrSingleplayer())
                Alert(c.Position);
        }

        private static void TickPopping()
        {
            for (int i = 0; i < Cushions.Count; i++)
            {
                Cushion c = Cushions[i];
                if (!c.Popped || c.Object == null)
                    continue;

                c.PopTimer += Time.deltaTime;
                float t = Mathf.Clamp01(c.PopTimer / 0.5f);
                float size = Mathf.Max(0.2f, WhoopeePlugin.CushionSize.Value);
                // Quick squash then deflate away.
                float s = size * Mathf.Lerp(1.15f, 0f, t * t);
                c.Object.transform.localScale = new Vector3(s, 1f, s);
                if (t >= 1f)
                {
                    UnityEngine.Object.Destroy(c.Object);
                    c.Object = null;
                }
            }
        }

        // ------------------------------------------------------------------
        // Alerting enemies (master / singleplayer only)
        // ------------------------------------------------------------------
        private static void Alert(Vector3 position)
        {
            WhoopeePlugin.Log.LogInfo($"Whoopee! Alerting every enemy to {position}.");

            // Repeat a few times so enemies that were busy still pick it up.
            PendingAlerts.Add(new KeyValuePair<float, Vector3>(Time.time, position));
            PendingAlerts.Add(new KeyValuePair<float, Vector3>(Time.time + 2f, position));
            PendingAlerts.Add(new KeyValuePair<float, Vector3>(Time.time + 5f, position));

            LureClapper(position);
        }

        private static void TickPendingAlerts()
        {
            for (int i = PendingAlerts.Count - 1; i >= 0; i--)
            {
                if (Time.time < PendingAlerts[i].Key)
                    continue;

                Vector3 pos = PendingAlerts[i].Value;
                PendingAlerts.RemoveAt(i);

                try
                {
                    SemiFunc.EnemyInvestigate(pos, WhoopeePlugin.AlertRange.Value, false);
                }
                catch (Exception e)
                {
                    WhoopeePlugin.Log.LogWarning("EnemyInvestigate failed: " + e.Message);
                }
            }
        }

        private static void LureClapper(Vector3 position)
        {
            if (!_clapperSearched)
            {
                _clapperSearched = true;
                foreach (Assembly asm in AppDomain.CurrentDomain.GetAssemblies())
                {
                    Type t = null;
                    try { t = asm.GetType("Clapper.ClapperMonster", false); } catch { }
                    if (t == null) continue;
                    _clapperLure = t.GetMethod("Lure", BindingFlags.Public | BindingFlags.Static);
                    break;
                }
                WhoopeePlugin.Log.LogInfo(_clapperLure != null ? "Found the Clapper - it will answer squeaks." : "Clapper not installed.");
            }

            if (_clapperLure == null)
                return;

            try
            {
                _clapperLure.Invoke(null, new object[] { position, WhoopeePlugin.ClapperLureSeconds.Value });
            }
            catch (Exception e)
            {
                WhoopeePlugin.Log.LogWarning("Clapper lure failed: " + e.Message);
            }
        }

        // ------------------------------------------------------------------
        // Photon events
        // ------------------------------------------------------------------
        private static void EnsureSubscribed()
        {
            LoadBalancingClient client = PhotonNetwork.NetworkingClient;
            if (client == null || client == _subscribedClient)
                return;

            if (_subscribedClient != null)
                _subscribedClient.EventReceived -= OnEvent;

            client.EventReceived += OnEvent;
            _subscribedClient = client;
        }

        private static void OnEvent(EventData data)
        {
            try
            {
                if (data.Code == EvSpawn)
                {
                    var arr = (object[])data.CustomData;
                    _pendingToken = (int)arr[0];
                    _pendingCoords = (float[])arr[1];
                    _pendingTime = Time.time;
                    // A fresh layout from the host always replaces whatever we built before.
                    _spawned = false;
                    ClearCushions();
                }
                else if (data.Code == EvStep)
                {
                    var arr = (object[])data.CustomData;
                    HandleStep((int)arr[0], (int)arr[1]);
                }
            }
            catch (Exception e)
            {
                WhoopeePlugin.Log.LogWarning("Event error: " + e.Message);
            }
        }

        // ------------------------------------------------------------------
        // Assets
        // ------------------------------------------------------------------
        private static void BuildTexture()
        {
            _texture = new Texture2D(2, 2, TextureFormat.RGBA32, true);
            using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream("whoopee.png"))
            {
                if (s == null)
                {
                    WhoopeePlugin.Log.LogError("Embedded whoopee.png not found.");
                }
                else
                {
                    var bytes = new byte[s.Length];
                    s.Read(bytes, 0, bytes.Length);
                    _texture.LoadImage(bytes);
                }
            }
            _texture.wrapMode = TextureWrapMode.Clamp;
            _texture.filterMode = FilterMode.Bilinear;
            _texture.anisoLevel = 4;

            Shader shader = Shader.Find("Sprites/Default");
            bool sprite = shader != null;
            if (!sprite)
                shader = Shader.Find("Standard");

            _material = new Material(shader);
            _material.mainTexture = _texture;
            _material.color = new Color(0.8f, 0.8f, 0.8f, 1f);

            if (!sprite)
            {
                // Standard shader in cutout mode.
                _material.SetFloat("_Mode", 1f);
                _material.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.One);
                _material.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.Zero);
                _material.SetInt("_ZWrite", 1);
                _material.EnableKeyword("_ALPHATEST_ON");
                _material.renderQueue = 2450;
                _material.SetFloat("_Cutoff", 0.5f);
                _material.SetFloat("_Glossiness", 0f);
            }
        }

        private static void BuildMesh()
        {
            float aspect = _texture != null && _texture.width > 0 ? (float)_texture.height / _texture.width : 1.125f;
            float w = 0.5f;
            float h = 0.5f * aspect;

            _mesh = new Mesh { name = "WhoopeeQuad" };
            _mesh.vertices = new[]
            {
                new Vector3(-w, 0f, -h),
                new Vector3(-w, 0f, h),
                new Vector3(w, 0f, h),
                new Vector3(w, 0f, -h)
            };
            _mesh.uv = new[]
            {
                new Vector2(0f, 0f),
                new Vector2(0f, 1f),
                new Vector2(1f, 1f),
                new Vector2(1f, 0f)
            };
            _mesh.normals = new[] { Vector3.up, Vector3.up, Vector3.up, Vector3.up };
            // Both windings so it is visible whatever the shader's culling.
            _mesh.triangles = new[] { 0, 1, 2, 0, 2, 3, 0, 2, 1, 0, 3, 2 };
            _mesh.RecalculateBounds();
        }

        private static void BuildClips()
        {
            _clips = new AudioClip[3];
            _clips[0] = MakeFart("whoopee1", 0.85f, 1.00f, 11);
            _clips[1] = MakeFart("whoopee2", 1.10f, 1.25f, 23);
            _clips[2] = MakeFart("whoopee3", 0.65f, 0.80f, 37);
        }

        private static AudioClip MakeFart(string name, float duration, float pitch, int seed)
        {
            const int sr = 44100;
            int n = (int)(sr * duration);
            var data = new float[n];
            var rng = new System.Random(seed);
            double phase = 0;
            float lp = 0f;

            for (int i = 0; i < n; i++)
            {
                float t = (float)i / sr;
                float f = (60f + 150f * Mathf.Exp(-t * 2.2f)) * pitch;
                // Wobble in pitch gives the "brrrap".
                f *= 1f + 0.18f * Mathf.Sin(2f * Mathf.PI * (24f + 9f * Mathf.Sin(t * 6f)) * t);
                phase += 2.0 * Math.PI * f / sr;

                float saw = (float)((phase / (2.0 * Math.PI)) % 1.0) * 2f - 1f;
                float noise = (float)(rng.NextDouble() * 2.0 - 1.0);
                float flutter = 0.55f + 0.45f * Mathf.Sign(Mathf.Sin(2f * Mathf.PI * (30f + 12f * Mathf.Sin(t * 5f)) * t));

                float raw = (saw * 0.7f + noise * 0.3f) * flutter;
                lp += 0.35f * (raw - lp);

                float env = Mathf.Clamp01(t / 0.025f) * Mathf.Clamp01((duration - t) / 0.3f);
                data[i] = lp * env * 0.9f;
            }

            AudioClip clip = AudioClip.Create(name, n, 1, sr, false);
            clip.SetData(data, 0);
            return clip;
        }

        private static void PlaySqueak(Vector3 position)
        {
            if (_clips == null)
                return;

            AudioClip clip = _clips[UnityEngine.Random.Range(0, _clips.Length)];
            ModAudio.Play(clip, null, position + Vector3.up * 0.2f, Mathf.Clamp01(WhoopeePlugin.SoundVolume.Value), 40f);
        }
    }
}
