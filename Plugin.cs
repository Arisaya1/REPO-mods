using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using Photon.Pun;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.Networking;
using AudioType = UnityEngine.AudioType;

namespace YeahOkay
{
    /// <summary>
    /// Jason: a tiny guy who finds a player and follows them around saying "yeah, okay".
    /// He is one shared, networked enemy (built on the game's small Duck enemy), so everyone sees
    /// the same Jason, and he can be grabbed with the beam, thrown, slammed into walls and killed.
    /// Turns up in about 1 in 5 levels.
    /// </summary>
    [BepInPlugin(Guid, "Yeah Okay", "2.0.0")]
    public class YeahOkayPlugin : BaseUnityPlugin
    {
        public const string Guid = "com.owner.yeahokay";

        internal static ManualLogSource Log;

        internal static ConfigEntry<float> SpawnChance;
        internal static ConfigEntry<float> SpawnDelayMin;
        internal static ConfigEntry<float> SpawnDelayMax;
        internal static ConfigEntry<float> MinSpawnDistance;
        internal static ConfigEntry<int> Health;
        internal static ConfigEntry<float> Height;
        internal static ConfigEntry<float> WanderSpeed;
        internal static ConfigEntry<float> ChaseSpeed;
        internal static ConfigEntry<float> SpotRange;
        internal static ConfigEntry<float> NoticeRange;
        internal static ConfigEntry<float> FollowDistance;
        internal static ConfigEntry<float> CatchUpDistance;
        internal static ConfigEntry<float> MinSayInterval;
        internal static ConfigEntry<float> MaxSayInterval;
        internal static ConfigEntry<float> Volume;
        internal static ConfigEntry<float> SoundRange;

        internal static Texture2D Sprite;
        internal static readonly List<AudioClip> Clips = new List<AudioClip>();

        internal const string ResourcePath = "Enemies/Enemy - Jason (YeahOkay)";
        internal static readonly EnemyClone Clone = new EnemyClone(ResourcePath, "Jason", typeof(EnemyDuck), Customise);

        private static string _dir;
        private static LevelGenerator _lastLevel;
        private static bool _rolled;
        private static bool _spawnThisLevel;
        private static float _spawnAt;
        private static int _spawned;
        internal static bool Killed;

        private void Awake()
        {
            Log = Logger;
            _dir = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location);

            SpawnChance = Config.Bind("Spawning", "SpawnChance", 0.2f, new ConfigDescription("Chance he turns up in a level. 0.2 = about 1 in 5 levels.", new AcceptableValueRange<float>(0f, 1f)));
            SpawnDelayMin = Config.Bind("Spawning", "SpawnDelayMin", 120f, "Earliest he shows up, seconds into the level.");
            SpawnDelayMax = Config.Bind("Spawning", "SpawnDelayMax", 300f, "Latest he shows up, seconds into the level.");
            MinSpawnDistance = Config.Bind("Spawning", "MinSpawnDistance", 14f, "He spawns at least this far (metres) from every player.");
            Health = Config.Bind("Guy", "Health", 60, new ConfigDescription("How much damage kills him. Slams, throws and weapons do the game's normal enemy damage.", new AcceptableValueRange<int>(1, 2000)));
            Height = Config.Bind("Guy", "Height", 0.5f, "How tall he is, in metres. Really small.");
            WanderSpeed = Config.Bind("Guy", "WanderSpeed", 1.6f, "Speed while he hasn't found anyone yet.");
            ChaseSpeed = Config.Bind("Guy", "FollowSpeed", 4.2f, "Speed once he is following someone. Walking is about 3-4, sprinting about 7.");
            SpotRange = Config.Bind("Guy", "SpotRange", 16f, "He notices a player he can see within this many metres.");
            NoticeRange = Config.Bind("Guy", "NoticeRange", 3.5f, "He notices a player through walls this close.");
            FollowDistance = Config.Bind("Guy", "FollowDistance", 1.3f, "How close he stands next to the player he follows.");
            CatchUpDistance = Config.Bind("Guy", "CatchUpDistance", 45f, "If he falls this far behind he pops out of sight near them. 0 = never.");
            MinSayInterval = Config.Bind("Sound", "MinSayInterval", 3.5f, "Min seconds between 'yeah, okay' while following.");
            MaxSayInterval = Config.Bind("Sound", "MaxSayInterval", 8f, "Max seconds between 'yeah, okay' while following.");
            Volume = Config.Bind("Sound", "Volume", 1f, "Voice volume.");
            SoundRange = Config.Bind("Sound", "Range", 25f, "How far away (m) you can hear him. Fades with distance and is muffled by walls.");

            Sprite = LoadTexture("yeah.png");
            for (int i = 1; i <= 4; i++) StartCoroutine(LoadClip("yeah" + i + ".ogg"));

            new Harmony(Guid).PatchAll(typeof(YeahOkayPlugin).Assembly);
            Log.LogInfo("Yeah Okay loaded.");
        }

        private static Texture2D LoadTexture(string file)
        {
            try
            {
                var tex = new Texture2D(2, 2, TextureFormat.RGBA32, true);
                tex.LoadImage(File.ReadAllBytes(Path.Combine(_dir, file)));
                tex.wrapMode = TextureWrapMode.Clamp;
                tex.filterMode = FilterMode.Bilinear;
                return tex;
            }
            catch (Exception e)
            {
                Log.LogError("Failed to load " + file + ": " + e);
                return null;
            }
        }

        private IEnumerator LoadClip(string file)
        {
            string uri = new Uri(Path.Combine(_dir, file)).AbsoluteUri;
            using (UnityWebRequest req = UnityWebRequestMultimedia.GetAudioClip(uri, AudioType.OGGVORBIS))
            {
                yield return req.SendWebRequest();
                if (req.result != UnityWebRequest.Result.Success)
                {
                    Log.LogError("Failed to load " + file + ": " + req.error);
                    yield break;
                }
                AudioClip c = DownloadHandlerAudioClip.GetContent(req);
                c.name = file;
                Clips.Add(c);
            }
        }

        // ------------------------------------------------------------------
        // Enemy template: vanilla Duck, invisible, with Jason's sprite and brain.
        // ------------------------------------------------------------------
        private static void Customise(GameObject template)
        {
            EnemyClone.HideVanillaVisuals(template, typeof(EnemyDuckAnim));

            EnemyDuck duck = template.GetComponentInChildren<EnemyDuck>(true);
            EnemyRigidbody body = template.GetComponentInChildren<EnemyRigidbody>(true);
            if (duck == null || body == null)
                throw new Exception("Duck enemy is missing EnemyDuck or EnemyRigidbody.");

            PhotonView view = duck.GetComponent<PhotonView>() ?? duck.GetComponentInParent<PhotonView>();
            (view != null ? view.gameObject : duck.gameObject).AddComponent<JasonBrain>();

            float h = Height.Value;
            float w = Sprite != null ? h * Sprite.width / (float)Sprite.height : h * 0.6f;
            Vector3 floor = EnemyClone.ReplaceBodyCollider(body, new Vector3(w * 0.8f, h * 0.95f, 0.3f), out BoxCollider _);

            var quad = GameObject.CreatePrimitive(PrimitiveType.Quad);
            UnityEngine.Object.DestroyImmediate(quad.GetComponent<Collider>());
            quad.name = "JasonSprite";
            quad.transform.SetParent(body.transform, false);
            quad.transform.localPosition = floor + new Vector3(0f, h * 0.5f, 0f);
            quad.transform.localScale = new Vector3(w, h, 1f);
            var rend = quad.GetComponent<Renderer>();
            var mat = new Material(Shader.Find("Sprites/Default")) { mainTexture = Sprite };
            rend.sharedMaterial = mat;
            rend.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            rend.receiveShadows = false;

            EnemyHealth health = template.GetComponentInChildren<EnemyHealth>(true);
            if (health != null)
                health.health = Health.Value;
        }

        // ------------------------------------------------------------------
        // Spawning (host): 1 in 5 levels, a few minutes in. Once killed he stays dead.
        // ------------------------------------------------------------------
        private void Update()
        {
            try
            {
                Clone.EnsureBuilt();

                LevelGenerator level = LevelGenerator.Instance;
                if (level == null)
                {
                    _lastLevel = null;
                    return;
                }

                if (level != _lastLevel)
                {
                    _lastLevel = level;
                    _rolled = false;
                    _spawned = 0;
                    Killed = false;
                }

                if (!SemiFunc.IsMasterClientOrSingleplayer() || !IsInLevel() || !Clone.Ready)
                    return;

                if (!_rolled)
                {
                    _rolled = true;
                    _spawnThisLevel = UnityEngine.Random.value < SpawnChance.Value || ChaosLink.Active;
                    float lo = Mathf.Max(0f, SpawnDelayMin.Value), hi = Mathf.Max(lo, SpawnDelayMax.Value);
                    _spawnAt = Time.time + UnityEngine.Random.Range(lo, hi) / ChaosLink.Multiplier;
                    Log.LogInfo(_spawnThisLevel ? $"Jason will show up in {_spawnAt - Time.time:0}s." : "No Jason this level.");
                }

                if (!_spawnThisLevel || Killed || Time.time < _spawnAt)
                    return;

                // Chaos: (multiplier - 1) extra Jasons.
                int wanted = ChaosLink.Active ? Mathf.Max(1, Mathf.RoundToInt(ChaosLink.Multiplier)) : 1;
                if (_spawned < wanted)
                {
                    if (TrySpawn(MinSpawnDistance.Value))
                        _spawned++;
                    else
                        _spawnAt = Time.time + 2f;
                }
            }
            catch (Exception e)
            {
                Log.LogError(e);
            }
        }

        // Not requiring a living player: if you die he just waits around until the level ends.
        private static bool IsInLevel()
        {
            if (LevelGenerator.Instance == null || !LevelGenerator.Instance.Generated) return false;
            if (GameDirector.instance == null || GameDirector.instance.currentState != GameDirector.gameState.Main) return false;
            if (RunManager.instance != null && RunManager.instance.levelIsShop) return false;
            return PlayerAvatar.instance != null;
        }

        private static bool TrySpawn(float minDistance)
        {
            var points = LevelGenerator.Instance.LevelPathPoints;
            if (points == null || points.Count == 0) return false;

            for (int tries = 0; tries < 30; tries++)
            {
                LevelPoint lp = points[UnityEngine.Random.Range(0, points.Count)];
                if (lp == null || lp.Truck) continue;
                if (!NavMesh.SamplePosition(lp.transform.position, out NavMeshHit hit, 2f, NavMesh.AllAreas)) continue;

                bool tooClose = false;
                foreach (PlayerAvatar p in SemiFunc.PlayerGetAll())
                    if (p != null && Vector3.Distance(p.transform.position, hit.position) < minDistance) { tooClose = true; break; }
                if (tooClose) continue;

                LevelGenerator.Instance.EnemySpawn(Clone.Setup, hit.position);
                Log.LogInfo("Jason spawned.");
                return true;
            }
            return false;
        }

        internal static void OnKilled()
        {
            if (Killed) return;
            Killed = true;
            Log.LogInfo("Jason was killed. He stays dead for the rest of the level.");
        }

        // ------------------------------------------------------------------
        // Debug menu hooks
        // ------------------------------------------------------------------
        internal static string DebugSpawn()
        {
            if (!IsInLevel()) return "Not in a level.";
            if (!SemiFunc.IsMasterClientOrSingleplayer()) return "Only the host can spawn him.";
            if (!Clone.EnsureBuilt()) return "Jason not built yet (vanilla Duck not loaded?). See log.";
            Killed = false;
            return TrySpawn(6f) ? "Jason spawning (takes a few seconds)." : "No spawn point found, try again.";
        }

        internal static string DebugKill()
        {
            if (!SemiFunc.IsMasterClientOrSingleplayer()) return "Only the host can kill him.";
            int n = 0;
            foreach (JasonBrain j in JasonBrain.All)
                if (j != null && j.Alive) { j.health.Hurt(100000, Vector3.up); n++; }
            return n > 0 ? "Killed Jason." : "He is not out.";
        }

        internal static bool CanSee(Camera cam, Vector3 point)
        {
            Vector3 vp = cam.WorldToViewportPoint(point);
            if (vp.z <= 0f || vp.x < -0.1f || vp.x > 1.1f || vp.y < -0.1f || vp.y > 1.1f) return false;
            Vector3 dir = point - cam.transform.position;
            float dist = dir.magnitude;
            if (Physics.Raycast(cam.transform.position, dir / dist, out RaycastHit h, dist - 0.3f, ~0, QueryTriggerInteraction.Ignore))
                if (h.collider.GetComponentInParent<PlayerAvatar>() == null) return false;
            return true;
        }
    }

    /// <summary>
    /// Jason's brain on top of the vanilla Duck. Host: wanders until he spots a player, then follows
    /// them and talks. Everyone: billboard sprite, hears him from where he is, stays invisible as a duck.
    /// </summary>
    public class JasonBrain : MonoBehaviour
    {
        internal static readonly List<JasonBrain> All = new List<JasonBrain>();
        internal static readonly HashSet<EnemyDuck> Ducks = new HashSet<EnemyDuck>();

        internal EnemyParent parent;
        internal EnemyHealth health;
        private Enemy _enemy;
        private EnemyRigidbody _body;
        private EnemyNavMeshAgent _agent;
        private EnemyDuck _duck;
        private PhotonView _view;
        private Transform _sprite;
        private Vector3 _spriteBase;
        private Vector3 _spriteScale;
        private Material _material;
        private readonly List<Renderer> _vanillaRenderers = new List<Renderer>();

        private PlayerAvatar _target;
        private float _nextLook, _repath, _wanderWait, _nextSay, _stuckTimer, _flash;
        private Vector3 _lastPos, _lastVisualPos;
        private bool _wasDead;
        private int _lastHealth = -1;
        private float _spawnedAt;
        private bool _wasSpawned;

        internal bool Alive { get { return parent != null && parent.Spawned && health != null && !health.dead; } }
        private Vector3 Position { get { return _body != null ? _body.transform.position : transform.position; } }

        private void Awake()
        {
            parent = GetComponentInParent<EnemyParent>();
            GameObject root = parent != null ? parent.gameObject : gameObject;
            _enemy = root.GetComponentInChildren<Enemy>(true);
            health = root.GetComponentInChildren<EnemyHealth>(true);
            _body = root.GetComponentInChildren<EnemyRigidbody>(true);
            _duck = root.GetComponentInChildren<EnemyDuck>(true);
            _view = GetComponent<PhotonView>();

            foreach (Renderer r in root.GetComponentsInChildren<Renderer>(true))
            {
                if (r.gameObject.name == "JasonSprite")
                {
                    _sprite = r.transform;
                    _spriteBase = _sprite.localPosition;
                    _spriteScale = _sprite.localScale;
                    _material = r.material;
                }
                else if (r is MeshRenderer || r is SkinnedMeshRenderer)
                    _vanillaRenderers.Add(r);
            }

            if (_duck != null) Ducks.Add(_duck);
            All.Add(this);
        }

        private void OnDestroy()
        {
            All.Remove(this);
            if (_duck != null) Ducks.Remove(_duck);
        }

        private void Update()
        {
            if (parent == null || health == null)
                return;
            if (_agent == null && _enemy != null)
                _agent = _enemy.NavMeshAgent;

            bool spawned = parent.Spawned;
            if (spawned && !_wasSpawned)
            {
                _spawnedAt = Time.time;
                _target = null;
                health.health = YeahOkayPlugin.Health.Value;
                health.healthCurrent = YeahOkayPlugin.Health.Value;
            }
            _wasSpawned = spawned;

            if (_lastHealth >= 0 && health.healthCurrent < _lastHealth)
                _flash = 0.2f;
            _lastHealth = health.healthCurrent;

            bool host = SemiFunc.IsMasterClientOrSingleplayer();
            bool dead = health.dead;
            if (dead && !_wasDead && host)
                YeahOkayPlugin.OnKilled();
            _wasDead = dead;

            if (host)
            {
                // Dead: never come back this level. Alive: never wander off to despawn.
                if (YeahOkayPlugin.Killed)
                    parent.DespawnedTimer = Mathf.Max(parent.DespawnedTimer, 99999f);
                else if (spawned)
                    parent.SpawnedTimer = Mathf.Max(parent.SpawnedTimer, 60f);
            }

            if (!spawned || dead || !host || _agent == null)
                return;
            if ((_body != null && _body.grabbed) || (_enemy != null && _enemy.IsStunned()))
                return;

            if (_target != null && (_target.isDisabled || (_target.playerHealth != null && _target.playerHealth.health <= 0)))
                _target = null;

            if (_target == null)
                UpdateIdle();
            else
                UpdateFollow();
        }

        private void UpdateIdle()
        {
            _agent.OverrideAgent(YeahOkayPlugin.WanderSpeed.Value, 30f, 0.3f);

            if (Time.time >= _nextLook)
            {
                _nextLook = Time.time + 0.2f;
                foreach (PlayerAvatar p in SemiFunc.PlayerGetAll())
                {
                    if (p == null || p.isDisabled || !CanSpot(p)) continue;
                    _target = p;
                    Say();
                    YeahOkayPlugin.Log.LogInfo("Jason found " + p.playerName + ".");
                    return;
                }
            }

            if (!_agent.HasPath() && Time.time >= _wanderWait)
            {
                var pts = LevelGenerator.Instance != null ? LevelGenerator.Instance.LevelPathPoints : null;
                if (pts != null && pts.Count > 0)
                {
                    LevelPoint lp = pts[UnityEngine.Random.Range(0, pts.Count)];
                    if (lp != null && !lp.Truck && NavMesh.SamplePosition(lp.transform.position, out NavMeshHit hit, 2f, NavMesh.AllAreas))
                        _agent.SetDestination(hit.position);
                }
                _wanderWait = Time.time + UnityEngine.Random.Range(0.5f, 3f);
            }
        }

        private void UpdateFollow()
        {
            _agent.OverrideAgent(YeahOkayPlugin.ChaseSpeed.Value, 30f, 0.3f);
            Vector3 playerPos = _target.playerTransform != null ? _target.playerTransform.position : _target.transform.position;
            Vector3 flat = Position - playerPos;
            flat.y = 0f;
            float dist = flat.magnitude;

            if (dist <= YeahOkayPlugin.FollowDistance.Value)
                _agent.ResetPath();
            else if (Time.time >= _repath)
            {
                _repath = Time.time + 0.2f;
                Vector3 dest = NavMesh.SamplePosition(playerPos, out NavMeshHit hit, 4f, NavMesh.AllAreas) ? hit.position : playerPos;
                _agent.SetDestination(dest);
            }

            // Catch up if hopelessly behind or stuck.
            bool wantsToMove = dist > YeahOkayPlugin.FollowDistance.Value + 1f;
            if (wantsToMove && (Position - _lastPos).sqrMagnitude < 0.0004f * Time.deltaTime * 60f)
                _stuckTimer += Time.deltaTime;
            else
                _stuckTimer = 0f;
            _lastPos = Position;

            float far = YeahOkayPlugin.CatchUpDistance.Value;
            if (far > 0f && (dist > far || _stuckTimer > 6f) && TryCatchUp(playerPos))
                _stuckTimer = 0f;

            if (Time.time >= _nextSay)
                Say();
        }

        private bool CanSpot(PlayerAvatar p)
        {
            Vector3 eye = Position + Vector3.up * (YeahOkayPlugin.Height.Value * 0.8f);
            Vector3 target = p.playerTransform.position + Vector3.up * 1.2f;
            Vector3 d = target - eye;
            float dist = d.magnitude;
            if (dist <= YeahOkayPlugin.NoticeRange.Value) return true;
            if (dist > YeahOkayPlugin.SpotRange.Value) return false;
            foreach (var h in Physics.RaycastAll(eye, d / dist, dist, ~0, QueryTriggerInteraction.Ignore))
            {
                if (h.collider.GetComponentInParent<EnemyParent>() == parent) continue;
                if (h.collider.GetComponentInParent<PlayerAvatar>() != null) continue;
                return false;
            }
            return true;
        }

        private bool TryCatchUp(Vector3 center)
        {
            Camera cam = SemiFunc.MainCamera();
            for (int i = 0; i < 12; i++)
            {
                Vector2 c = UnityEngine.Random.insideUnitCircle.normalized * UnityEngine.Random.Range(8f, 16f);
                if (!NavMesh.SamplePosition(center + new Vector3(c.x, 0f, c.y), out NavMeshHit hit, 3f, NavMesh.AllAreas)) continue;
                if (cam != null && YeahOkayPlugin.CanSee(cam, hit.position + Vector3.up * 0.3f)) continue;
                _agent.Warp(hit.position, true);
                _enemy.EnemyTeleported(hit.position);
                return true;
            }
            return false;
        }

        // Host picks the line; everyone hears it from Jason.
        private void Say()
        {
            var clips = YeahOkayPlugin.Clips;
            float lo = Mathf.Max(0.5f, YeahOkayPlugin.MinSayInterval.Value);
            float hi = Mathf.Max(lo, YeahOkayPlugin.MaxSayInterval.Value);
            if (clips.Count == 0)
            {
                _nextSay = Time.time + hi;
                return;
            }

            int index = UnityEngine.Random.Range(0, clips.Count);
            _nextSay = Time.time + clips[index].length + UnityEngine.Random.Range(lo, hi);
            PlayLine(index);
            if (SemiFunc.IsMultiplayer() && _view != null && _view.ViewID != 0)
                _view.RPC(nameof(JasonSayRPC), RpcTarget.Others, index);
        }

        [PunRPC]
        public void JasonSayRPC(int index)
        {
            PlayLine(index);
        }

        private void PlayLine(int index)
        {
            if (index < 0 || index >= YeahOkayPlugin.Clips.Count) return;
            Transform from = _body != null ? _body.transform : transform;
            ModAudio.Play(YeahOkayPlugin.Clips[index], from, from.position, YeahOkayPlugin.Volume.Value, YeahOkayPlugin.SoundRange.Value);
        }

        private void LateUpdate()
        {
            for (int i = 0; i < _vanillaRenderers.Count; i++)
            {
                Renderer r = _vanillaRenderers[i];
                if (r != null && r.enabled) r.enabled = false;
            }

            if (_sprite == null) return;

            // Billboard (yaw only) with a waddle while moving and a pop-in on spawn.
            Camera cam = SemiFunc.MainCamera();
            if (cam == null) cam = Camera.main;
            if (cam != null)
            {
                Vector3 away = _sprite.position - cam.transform.position;
                away.y = 0f;
                if (away.sqrMagnitude > 0.001f)
                    _sprite.rotation = Quaternion.LookRotation(away);
            }

            Vector3 pos = Position;
            float speed = Time.deltaTime > 0f ? new Vector2(pos.x - _lastVisualPos.x, pos.z - _lastVisualPos.z).magnitude / Time.deltaTime : 0f;
            _lastVisualPos = pos;
            float h = _spriteScale.y;
            float bob = speed > 0.3f ? Mathf.Abs(Mathf.Sin(Time.time * 12f)) * h * 0.15f : 0f;
            float pop = Mathf.Clamp01((Time.time - _spawnedAt) / 0.3f);
            _sprite.localPosition = _spriteBase + new Vector3(0f, -h * 0.5f * (1f - pop) + bob, 0f);
            _sprite.localScale = new Vector3(_spriteScale.x * pop, _spriteScale.y * pop, 1f);

            if (_material != null)
            {
                _flash = Mathf.Max(0f, _flash - Time.deltaTime);
                _material.color = Color.Lerp(Color.white, new Color(1f, 0.3f, 0.3f), _flash / 0.2f);
            }
        }
    }

    /// <summary>Keep the vanilla Duck's own AI (and its transformation into the big attack form) out of Jason.</summary>
    [HarmonyPatch]
    internal static class DuckPatches
    {
        private static readonly string[] Skip = { "Update", "FixedUpdate", "OnVision", "OnInvestigate", "OnHurt", "OnGrabbed", "OnObjectHurt", "TargetPositionLogic", "IdleBreakerSet" };

        private static IEnumerable<MethodBase> TargetMethods()
        {
            foreach (string name in Skip)
            {
                MethodInfo m = AccessTools.DeclaredMethod(typeof(EnemyDuck), name);
                if (m != null) yield return m;
            }
        }

        private static bool Prefix(EnemyDuck __instance)
        {
            return !JasonBrain.Ducks.Contains(__instance);
        }
    }
}
