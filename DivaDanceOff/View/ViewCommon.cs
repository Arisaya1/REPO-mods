using System;
using RepoModKit;
using UnityEngine;

namespace DivaDanceOff
{
    internal static class ViewLook
    {
        private static Shader _shader;

        internal static Material Material(Color color, float emission, Texture tex, float gloss = 0.2f)
        {
            if (_shader == null)
                _shader = Shader.Find("Standard") ?? Shader.Find("Legacy Shaders/Diffuse") ?? Shader.Find("Sprites/Default");
            var m = new Material(_shader) { color = color, hideFlags = HideFlags.HideAndDontSave };
            if (tex != null) m.mainTexture = tex;
            if (m.HasProperty("_Glossiness")) m.SetFloat("_Glossiness", gloss);
            if (emission > 0f && m.HasProperty("_EmissionColor"))   // keeps dancers readable in dark rooms
            {
                m.EnableKeyword("_EMISSION");
                m.SetColor("_EmissionColor", color * emission);
                if (tex != null) m.SetTexture("_EmissionMap", tex);
            }
            return m;
        }

        /// <summary>A primitive without its collider.</summary>
        internal static GameObject Primitive(PrimitiveType type, Transform parent, Vector3 pos, Vector3 scale, Quaternion rot, Material m)
        {
            GameObject go = GameObject.CreatePrimitive(type);
            UnityEngine.Object.DestroyImmediate(go.GetComponent<Collider>());
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            go.transform.localRotation = rot;
            go.transform.localScale = scale;
            if (m != null) go.GetComponent<Renderer>().sharedMaterial = m;
            return go;
        }
    }

    /// <summary>Positional sound through the game's Sound class (walls, falloff, reverb), with a plain 3D fallback.</summary>
    internal static class ViewAudio
    {
        internal static AudioSource Play(AudioClip clip, Transform follow, Vector3 position, float volume, float range, float pitch = 1f, bool loop = false)
        {
            if (clip == null) return null;
            if (follow != null) position = follow.position;
            AudioManager am = AudioManager.instance;
            AudioSource def = am != null && am.AudioDefault != null ? am.AudioDefault.GetComponent<AudioSource>() : null;
            if (am != null)
            {
                try
                {
                    var sound = new Sound
                    {
                        Sounds = new[] { clip }, Type = AudioManager.AudioType.Default, Volume = volume, Pitch = pitch,
                        SpatialBlend = 1f, Doppler = 0f, ReverbMix = 1f,
                        FalloffMultiplier = Mathf.Max(0.05f, range / (def != null && def.maxDistance > 1f ? def.maxDistance : 30f)),
                        OffscreenVolume = 1f, OffscreenFalloff = 1f,
                        LowPassIgnoreColliders = new System.Collections.Generic.List<Collider>()
                    };
                    AudioSource played = follow != null ? sound.Play(follow, 1f, 1f, 1f, 1f) : sound.Play(position, 1f, 1f, 1f, 1f);
                    if (played != null)
                    {
                        played.loop = loop;
                        return played;
                    }
                }
                catch (Exception e) { Kit.Warn("Sound.Play failed, plain source instead: " + e.Message); }
            }

            var go = new GameObject("DivaSound");
            go.transform.position = position;
            if (follow != null) go.transform.SetParent(follow, true);
            AudioSource src = go.AddComponent<AudioSource>();
            src.clip = clip;
            src.volume = Mathf.Clamp01(volume);
            src.pitch = pitch;
            src.spatialBlend = 1f;
            src.loop = loop;
            src.maxDistance = range;
            if (def != null) src.outputAudioMixerGroup = def.outputAudioMixerGroup;
            src.Play();
            if (!loop) UnityEngine.Object.Destroy(go, clip.length / Mathf.Max(0.1f, pitch) + 0.5f);
            return src;
        }

        internal static void Stop(AudioSource source)
        {
            if (source == null) return;
            source.Stop();
            UnityEngine.Object.Destroy(source.gameObject);
        }
    }

    /// <summary>Raycasts against level geometry only (no players, enemies, loot, dancers or triggers).</summary>
    internal static class ViewPhysics
    {
        private static readonly RaycastHit[] Hits = new RaycastHit[32];
        private static int _mask;

        private static int Mask => _mask != 0 ? _mask : _mask = LayerMask.GetMask("Default", "StaticGrabObject");

        internal static bool Ray(Vector3 origin, Vector3 dir, float dist, out RaycastHit best)
        {
            int n = Physics.RaycastNonAlloc(origin, dir.normalized, Hits, dist, Mask, QueryTriggerInteraction.Ignore);
            return Nearest(n, out best);
        }

        internal static bool Sphere(Vector3 origin, float radius, Vector3 dir, float dist, out RaycastHit best)
        {
            int n = Physics.SphereCastNonAlloc(origin, radius, dir.normalized, Hits, dist, Mask, QueryTriggerInteraction.Ignore);
            return Nearest(n, out best);
        }

        private static bool Nearest(int n, out RaycastHit best)
        {
            best = default(RaycastHit);
            float near = float.MaxValue;
            for (int i = 0; i < n; i++)
            {
                RaycastHit h = Hits[i];
                Collider c = h.collider;
                if (c == null || h.distance >= near || h.distance <= 0f) continue;
                if (c.attachedRigidbody != null && !c.attachedRigidbody.isKinematic) continue;
                if (c.GetComponentInParent<PlayerAvatar>() != null || c.GetComponentInParent<PlayerController>() != null ||
                    c.GetComponentInParent<PlayerTumble>() != null || c.GetComponentInParent<PhysGrabObject>() != null ||
                    c.GetComponentInParent<EnemyParent>() != null || c.GetComponentInParent<DivaBody>() != null) continue;
                near = h.distance;
                best = h;
            }
            return near < float.MaxValue;
        }

        internal static Vector3 Floor(Vector3 p, float up = 0.6f, float dist = 4f) =>
            Ray(p + Vector3.up * up, Vector3.down, dist, out RaycastHit h) ? h.point : p;
    }

    /// <summary>One hidden object that ticks the grid, the player emotes and the gore.</summary>
    internal sealed class ViewDriver : MonoBehaviour
    {
        private static ViewDriver _instance;
        private int _level;
        private string _lastError;

        internal static void Ensure()
        {
            if (_instance != null) return;
            var go = new GameObject("DivaDanceOff View") { hideFlags = HideFlags.HideAndDontSave };
            DontDestroyOnLoad(go);
            _instance = go.AddComponent<ViewDriver>();
        }

        private void Awake()
        {
            Camera.onPreCull += PlayerEmoteView.PreCull;
            Camera.onPostRender += PlayerEmoteView.PostRender;
            _level = LevelId();
        }

        private void OnDestroy()
        {
            Camera.onPreCull -= PlayerEmoteView.PreCull;
            Camera.onPostRender -= PlayerEmoteView.PostRender;
        }

        private static int LevelId()
        {
            LevelGenerator lg = LevelGenerator.Instance;
            return lg != null && lg.Generated ? lg.GetInstanceID() : 0;
        }

        private void Update()
        {
            int level = LevelId();
            if (level != _level)
            {
                if (_level != 0)
                {
                    Safe(GridUI.Hide, "grid");
                    Safe(PlayerEmoteView.StopAll, "player emote");
                    Safe(Gore.Clear, "gore");
                }
                _level = level;
            }
            Safe(GridUI.Tick, "grid");
            Safe(PlayerEmoteView.Tick, "player emote");
            Safe(Gore.Tick, "gore");
        }

        private void LateUpdate()
        {
            Safe(GridUI.LateTick, "grid");
            Safe(PlayerEmoteView.LateTick, "player emote");
        }

        private void OnGUI() => Safe(GridUI.Draw, "grid");

        private void Safe(Action a, string what)
        {
            try { a(); }
            catch (Exception e)
            {
                string msg = what + ": " + e;
                if (msg != _lastError) Kit.Error(msg);   // once, not every frame
                _lastError = msg;
            }
        }
    }
}
