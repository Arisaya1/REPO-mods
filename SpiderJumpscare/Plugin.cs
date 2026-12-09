using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.Networking;
using UnityEngine.UI;

namespace SpiderJumpscare
{
    [BepInPlugin(Guid, "Spider Jumpscare", "1.0.0")]
    public class SpiderPlugin : BaseUnityPlugin
    {
        public const string Guid = "com.owner.spiderjumpscare";

        internal static ManualLogSource Log;

        internal static ConfigEntry<float> MinInterval;
        internal static ConfigEntry<float> MaxInterval;
        internal static ConfigEntry<float> FirstSpawnDelay;
        internal static ConfigEntry<float> Speed;
        internal static ConfigEntry<float> LifeSeconds;
        internal static ConfigEntry<float> SpiderHeight;
        internal static ConfigEntry<float> MinSpawnDistance;
        internal static ConfigEntry<float> MaxSpawnDistance;
        internal static ConfigEntry<float> JumpscareSeconds;
        internal static ConfigEntry<float> Volume;
        internal static ConfigEntry<KeyCode> DebugSpawnKey;
        internal static ConfigEntry<float> ThrowStrength;
        internal static ConfigEntry<int> WallBounces;
        internal static ConfigEntry<int> WallHitDamage;

        internal static Texture2D WorldTexture;
        internal static Texture2D FullTexture;
        internal static AudioClip Scream;

        private static string _dir;
        private static float _nextSpawn;
        private static float _waitStart, _wait, _retryAt;
        private static bool _wasInLevel;
        private static SpiderEnemy _spider;
        private static JumpscareOverlay _overlay;

        private void Awake()
        {
            Log = Logger;
            _dir = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location);

            MinInterval = Config.Bind("Spawning", "MinInterval", 300f, "Minimum seconds between spider appearances.");
            MaxInterval = Config.Bind("Spawning", "MaxInterval", 720f, "Maximum seconds between spider appearances.");
            FirstSpawnDelay = Config.Bind("Spawning", "FirstSpawnDelay", 180f, "Seconds after a level starts before the first spider can appear (plus up to 4 min random).");
            MinSpawnDistance = Config.Bind("Spawning", "MinSpawnDistance", 10f, "Spider spawns at least this far (metres) from you.");
            MaxSpawnDistance = Config.Bind("Spawning", "MaxSpawnDistance", 28f, "Spider spawns at most this far (metres) from you.");
            Speed = Config.Bind("Spider", "Speed", 7.5f, "Spider run speed (m/s). Walking is about 3-4, sprinting about 7.");
            LifeSeconds = Config.Bind("Spider", "LifeSeconds", 45f, "The spider gives up and vanishes after this long.");
            SpiderHeight = Config.Bind("Spider", "Height", 2.4f, "Height of the spider picture in metres.");
            JumpscareSeconds = Config.Bind("Jumpscare", "Seconds", 0f, "How long the fullscreen image stays. 0 = length of the sound.");
            Volume = Config.Bind("Sound", "Volume", 1f, "Spider scream volume.");
            DebugSpawnKey = Config.Bind("Debug", "SpawnKey", KeyCode.F10, "Press in a level to spawn a spider immediately.");
            ThrowStrength = Config.Bind("Jumpscare", "ThrowStrength", 40f, "How hard the spider throws you when it gets you. You tumble and fly away from it.");
            WallBounces = Config.Bind("Jumpscare", "WallBounces", 3, "After the first throw, how many more times you get slammed into the nearest wall.");
            WallHitDamage = Config.Bind("Jumpscare", "WallHitDamage", 0, "Damage per hard impact while being thrown around. 0 = scary but harmless.");

            WorldTexture = LoadTexture("spider_world.png");
            FullTexture = LoadTexture("spider_full.png");
            StartCoroutine(LoadClip("spider_scream.ogg"));

            Log.LogInfo("Spider Jumpscare loaded.");
        }

        private static Texture2D LoadTexture(string file)
        {
            try
            {
                string path = Path.Combine(_dir, file);
                var tex = new Texture2D(2, 2, TextureFormat.RGBA32, true);
                tex.LoadImage(File.ReadAllBytes(path));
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
                AudioClip clip = DownloadHandlerAudioClip.GetContent(req);
                if (clip == null || clip.length <= 0f)
                {
                    Log.LogError("Sound " + file + " could not be decoded; the spider will be silent.");
                    yield break;
                }
                Scream = clip;
                Scream.name = "SpiderScream";
                Log.LogInfo("Loaded sound " + file + " (" + Scream.length.ToString("F1") + "s)");
            }
        }

        private static bool IsInLevel()
        {
            if (LevelGenerator.Instance == null || !LevelGenerator.Instance.Generated) return false;
            if (GameDirector.instance == null || GameDirector.instance.currentState != GameDirector.gameState.Main) return false;
            if (RunManager.instance != null && RunManager.instance.levelIsShop) return false;
            PlayerAvatar me = PlayerAvatar.instance;
            if (me == null || me.isDisabled) return false;
            return true;
        }

        private static void ScheduleNext(bool first)
        {
            float lo = Mathf.Max(1f, MinInterval.Value);
            float hi = Mathf.Max(lo, MaxInterval.Value);
            _waitStart = Time.time;
            _wait = first ? FirstSpawnDelay.Value + UnityEngine.Random.Range(0f, 240f) : UnityEngine.Random.Range(lo, hi);
        }

        private void Update()
        {
            try
            {
                bool inLevel = IsInLevel();

                if (inLevel && !_wasInLevel)
                    ScheduleNext(true);

                if (!inLevel)
                {
                    if (_spider != null) Destroy(_spider.gameObject);
                    _spider = null;
                    _wasInLevel = false;
                    return;
                }
                _wasInLevel = true;

                if (_overlay != null) return; // jumpscare in progress
                if (_spider != null) return;

                bool force = Input.GetKeyDown(DebugSpawnKey.Value);
                if ((force || (Time.time >= _waitStart + _wait / ChaosLink.Multiplier && Time.time >= _retryAt)) && WorldTexture != null)
                {
                    if (TrySpawn(force))
                        ScheduleNext(false);
                    else
                        _retryAt = Time.time + 1.5f; // retry shortly
                }
            }
            catch (Exception e)
            {
                Log.LogError(e);
            }
        }

        private bool TrySpawn(bool force)
        {
            PlayerAvatar me = PlayerAvatar.instance;
            Vector3 playerPos = me.playerTransform.position;
            Camera cam = Camera.main != null ? Camera.main : SemiFunc.MainCamera();
            var points = LevelGenerator.Instance.LevelPathPoints;
            if (points == null || points.Count == 0) return false;

            float minD = force ? 4f : MinSpawnDistance.Value;
            float maxD = force ? 80f : MaxSpawnDistance.Value;

            // The player's feet are not exactly on the navmesh; snap them to it or no path is ever found.
            Vector3 playerNav = playerPos;
            if (NavMesh.SamplePosition(playerPos, out NavMeshHit pHit, 3f, NavMesh.AllAreas)) playerNav = pHit.position;
            var order = new List<int>(points.Count);
            for (int i = 0; i < points.Count; i++) order.Add(i);
            for (int i = order.Count - 1; i > 0; i--)
            {
                int j = UnityEngine.Random.Range(0, i + 1);
                int t = order[i]; order[i] = order[j]; order[j] = t;
            }

            foreach (int idx in order)
            {
                LevelPoint lp = points[idx];
                if (lp == null || lp.Truck) continue;
                Vector3 p = lp.transform.position;
                float d = Vector3.Distance(p, playerPos);
                if (d < minD || d > maxD) continue;
                if (!NavMesh.SamplePosition(p, out NavMeshHit hit, 2f, NavMesh.AllAreas)) continue;

                // "out of nowhere": must be out of the player's view (or behind a wall)
                if (!force && cam != null && CanSee(cam, hit.position + Vector3.up * 1.2f)) continue;

                // Make sure it can actually reach the player.
                var path = new NavMeshPath();
                if (!NavMesh.CalculatePath(hit.position, playerNav, NavMesh.AllAreas, path) || path.status != NavMeshPathStatus.PathComplete)
                    continue;

                var go = new GameObject("SpiderEnemy");
                go.transform.position = hit.position;
                _spider = go.AddComponent<SpiderEnemy>();
                Log.LogInfo("Spider spawned " + d.ToString("F1") + "m away.");
                return true;
            }
            Log.LogDebug("No hidden, reachable spawn point found this time; retrying.");
            return false;
        }

        private static bool CanSee(Camera cam, Vector3 point)
        {
            Vector3 vp = cam.WorldToViewportPoint(point);
            if (vp.z <= 0f || vp.x < -0.1f || vp.x > 1.1f || vp.y < -0.1f || vp.y > 1.1f) return false;
            Vector3 dir = point - cam.transform.position;
            float dist = dir.magnitude;
            // Anything solid (other than players) between the camera and the point hides it.
            foreach (RaycastHit h in Physics.RaycastAll(cam.transform.position, dir / dist, dist - 0.3f, ~0, QueryTriggerInteraction.Ignore))
            {
                if (h.collider.GetComponentInParent<PlayerAvatar>() == null) return false;
            }
            return true;
        }

        internal static void TriggerJumpscare()
        {
            TriggerJumpscare(_spider != null ? _spider.transform.position : (Vector3?)null);
        }

        internal static void TriggerJumpscare(Vector3? spiderPosition)
        {
            if (_overlay != null) return;
            SpiderFling.Begin(spiderPosition);
            if (_spider != null) Destroy(_spider.gameObject);
            _spider = null;
            var go = new GameObject("SpiderJumpscareOverlay");
            DontDestroyOnLoad(go);
            _overlay = go.AddComponent<JumpscareOverlay>();
            ScheduleNext(false);
        }

        internal static void SpiderGone(SpiderEnemy s)
        {
            if (_spider == s) _spider = null;
        }
    }

    internal class SpiderEnemy : MonoBehaviour
    {
        private Transform _visual;
        private NavMeshAgent _agent;
        private AudioSource _audio;
        private float _born;
        private float _repath;
        private float _scale;
        private float _baseWidth, _baseHeight;

        private void Start()
        {
            _born = Time.time;

            float h = SpiderPlugin.SpiderHeight.Value;
            float aspect = SpiderPlugin.WorldTexture.width / (float)SpiderPlugin.WorldTexture.height;
            _baseHeight = h;
            _baseWidth = h * aspect * 0.9f;

            var quad = GameObject.CreatePrimitive(PrimitiveType.Quad);
            Destroy(quad.GetComponent<Collider>());
            quad.transform.SetParent(transform, false);
            _visual = quad.transform;
            var rend = quad.GetComponent<Renderer>();
            var mat = new Material(Shader.Find("Sprites/Default"));
            mat.mainTexture = SpiderPlugin.WorldTexture;
            rend.material = mat;
            rend.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            rend.receiveShadows = false;
            _visual.localScale = Vector3.zero;

            _agent = gameObject.AddComponent<NavMeshAgent>();
            _agent.speed = SpiderPlugin.Speed.Value;
            _agent.acceleration = 40f;
            _agent.angularSpeed = 0f;
            _agent.radius = 0.4f;
            _agent.height = 1f;
            _agent.updateRotation = false;
            _agent.autoBraking = false;
            _agent.obstacleAvoidanceType = ObstacleAvoidanceType.LowQualityObstacleAvoidance;

            // Scream comes from the spider itself, fading with distance and muffled through walls.
            _audio = ModAudio.Play(SpiderPlugin.Scream, transform, transform.position, SpiderPlugin.Volume.Value, 40f);
        }

        private void Update()
        {
            PlayerAvatar me = PlayerAvatar.instance;
            if (me == null || me.isDisabled || !_agent.isOnNavMesh && Time.time - _born > 2f)
            {
                Destroy(gameObject);
                return;
            }

            float age = Time.time - _born;
            float life = SpiderPlugin.LifeSeconds.Value;
            if (age > life) { Destroy(gameObject); return; }

            // Pop in quickly, shrink away at the end.
            float grow = Mathf.Clamp01(age / 0.25f);
            float fade = Mathf.Clamp01((life - age) / 1f);
            _scale = Mathf.Min(grow, fade);

            Vector3 playerPos = me.playerTransform.position;

            if (_agent.isOnNavMesh && Time.time >= _repath)
            {
                _repath = Time.time + 0.2f;
                Vector3 target = playerPos;
                if (NavMesh.SamplePosition(playerPos, out NavMeshHit hit, 3f, NavMesh.AllAreas)) target = hit.position;
                _agent.SetDestination(target);
            }

            // Touch check.
            Vector3 flat = transform.position - playerPos;
            float dy = Mathf.Abs(flat.y);
            flat.y = 0f;
            if (flat.magnitude < 1.4f && dy < 2.5f)
            {
                SpiderPlugin.TriggerJumpscare();
                return;
            }

            // Billboard (yaw only) with a scuttling bob.
            Camera cam = Camera.main != null ? Camera.main : SemiFunc.MainCamera();
            if (cam != null)
            {
                Vector3 away = transform.position - cam.transform.position;
                away.y = 0f;
                if (away.sqrMagnitude > 0.001f)
                    _visual.rotation = Quaternion.LookRotation(away);
            }
            float bob = Mathf.Abs(Mathf.Sin(Time.time * 14f)) * 0.12f;
            _visual.localPosition = new Vector3(0f, _baseHeight * 0.5f * _scale + bob, 0f);
            _visual.localScale = new Vector3(_baseWidth * _scale, _baseHeight * _scale, 1f);
        }

        private void OnDestroy()
        {
            SpiderPlugin.SpiderGone(this);
        }
    }

    internal class JumpscareOverlay : MonoBehaviour
    {
        private float _end;

        private void Start()
        {
            var canvasGo = new GameObject("Canvas");
            canvasGo.transform.SetParent(transform, false);
            var canvas = canvasGo.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = short.MaxValue;

            var imgGo = new GameObject("Image");
            imgGo.transform.SetParent(canvasGo.transform, false);
            var raw = imgGo.AddComponent<RawImage>();
            raw.texture = SpiderPlugin.FullTexture;
            raw.raycastTarget = false;
            var rt = raw.rectTransform;
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = rt.offsetMax = Vector2.zero;

            // Cover the whole screen without stretching the picture: crop the overflow.
            if (SpiderPlugin.FullTexture != null)
            {
                float screenAspect = Screen.width / (float)Screen.height;
                float texAspect = SpiderPlugin.FullTexture.width / (float)SpiderPlugin.FullTexture.height;
                if (screenAspect > texAspect)
                {
                    float vh = texAspect / screenAspect;
                    raw.uvRect = new Rect(0f, (1f - vh) * 0.5f, 1f, vh);
                }
                else
                {
                    float vw = screenAspect / texAspect;
                    raw.uvRect = new Rect((1f - vw) * 0.5f, 0f, vw, 1f);
                }
            }

            var src = gameObject.AddComponent<AudioSource>();
            src.spatialBlend = 0f;
            src.volume = SpiderPlugin.Volume.Value;
            src.ignoreListenerPause = true;
            float length = 2.5f;
            if (SpiderPlugin.Scream != null)
            {
                src.clip = SpiderPlugin.Scream;
                src.Play();
                length = SpiderPlugin.Scream.length;
            }
            if (SpiderPlugin.JumpscareSeconds.Value > 0f) length = SpiderPlugin.JumpscareSeconds.Value;
            _end = Time.unscaledTime + length;

            try { SemiFunc.CameraShake(6f, 0.6f); } catch { }
        }

        private void Update()
        {
            if (Time.unscaledTime >= _end) Destroy(gameObject);
        }
    }
}

namespace SpiderJumpscare
{
    /// <summary>
    /// When the spider gets you: you tumble (the game's own ragdoll-ball state), get launched away
    /// from it, then slammed into the nearest walls a few more times. Real physics, so you bounce.
    /// Runs on the victim's own client (only it may move its player).
    /// </summary>
    internal class SpiderFling : MonoBehaviour
    {
        private Vector3? _from;

        internal static void Begin(Vector3? spiderPosition)
        {
            if (SpiderPlugin.ThrowStrength.Value <= 0f || PlayerAvatar.instance == null || PlayerAvatar.instance.tumble == null)
                return;
            var go = new GameObject("SpiderFling");
            DontDestroyOnLoad(go);
            go.AddComponent<SpiderFling>()._from = spiderPosition;
        }

        private IEnumerator Start()
        {
            PlayerAvatar me = PlayerAvatar.instance;
            PlayerTumble tumble = me != null ? me.tumble : null;
            if (tumble == null) { Destroy(gameObject); yield break; }

            int bounces = Mathf.Max(0, SpiderPlugin.WallBounces.Value);
            float strength = SpiderPlugin.ThrowStrength.Value;
            float total = 1.2f + bounces * 0.55f;

            tumble.TumbleRequest(true, false);
            tumble.TumbleOverrideTime(total + 1f);
            if (SpiderPlugin.WallHitDamage.Value > 0)
                tumble.ImpactHurtSet(total + 0.5f, SpiderPlugin.WallHitDamage.Value);

            // Wait (briefly) for the tumble to actually start before pushing.
            for (float t = 0f; t < 0.5f && !tumble.isTumbling; t += Time.deltaTime)
                yield return null;
            yield return new WaitForFixedUpdate();

            Vector3 pos = Body(tumble, me);
            Camera cam = SemiFunc.MainCamera();
            Vector3 away = _from.HasValue ? pos - _from.Value : (cam != null ? -cam.transform.forward : Vector3.back);
            away.y = 0f;
            if (away.sqrMagnitude < 0.01f) away = UnityEngine.Random.insideUnitSphere;
            away.y = 0f;
            Kick(tumble, away.normalized + Vector3.up * 0.45f, strength);

            Vector3 last = away.normalized;
            for (int i = 0; i < bounces; i++)
            {
                yield return new WaitForSeconds(UnityEngine.Random.Range(0.45f, 0.65f));
                if (me == null || me.isDisabled) break;
                Vector3 dir = TowardsNearestWall(Body(tumble, me), last);
                last = dir;
                Kick(tumble, dir + Vector3.up * 0.25f, strength * UnityEngine.Random.Range(0.7f, 0.95f));
            }

            yield return new WaitForSeconds(1.5f);
            Destroy(gameObject);
        }

        private static Vector3 Body(PlayerTumble tumble, PlayerAvatar me)
        {
            return tumble.rb != null ? tumble.rb.position : me.transform.position + Vector3.up;
        }

        private static void Kick(PlayerTumble tumble, Vector3 direction, float strength)
        {
            tumble.TumbleForce(direction.normalized * strength);
            tumble.TumbleTorque(UnityEngine.Random.onUnitSphere * strength * 0.6f);
            try { SemiFunc.CameraShake(3f, 0.3f); } catch { }
        }

        /// <summary>Direction to the closest wall within 8 m, preferring not to go straight back.</summary>
        private static Vector3 TowardsNearestWall(Vector3 from, Vector3 last)
        {
            Vector3 best = UnityEngine.Random.insideUnitSphere;
            best.y = 0f;
            float bestScore = float.MaxValue;
            float offset = UnityEngine.Random.Range(0f, 360f);
            for (int i = 0; i < 16; i++)
            {
                Vector3 dir = Quaternion.Euler(0f, offset + i * 22.5f, 0f) * Vector3.forward;
                if (!Physics.Raycast(from, dir, out RaycastHit hit, 8f, ~0, QueryTriggerInteraction.Ignore)) continue;
                if (hit.collider.GetComponentInParent<PlayerAvatar>() != null || hit.rigidbody != null) continue;
                float score = hit.distance + (Vector3.Dot(dir, -last) > 0.7f ? 3f : 0f);
                if (score < bestScore) { bestScore = score; best = dir; }
            }
            return best.sqrMagnitude > 0.01f ? best.normalized : Vector3.forward;
        }
    }
}
