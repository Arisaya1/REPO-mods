using System.Collections.Generic;
using RepoModKit;
using UnityEngine;

namespace YandereMod
{
    // Small client-side props built from primitives: no colliders, nothing for the game's physics or monsters to notice.

    internal static class PropParts
    {
        private static readonly Dictionary<Color, Material> Materials = new Dictionary<Color, Material>();

        internal static Transform Add(Transform parent, PrimitiveType type, Vector3 pos, Vector3 scale, Color colour)
        {
            GameObject g = GameObject.CreatePrimitive(type);
            Object.DestroyImmediate(g.GetComponent<Collider>());
            g.transform.SetParent(parent, false);
            g.transform.localPosition = pos;
            g.transform.localScale = scale;
            if (!Materials.TryGetValue(colour, out Material m) || m == null)
            {
                Shader shader = Shader.Find("Standard");
                m = shader != null ? new Material(shader) : new Material(g.GetComponent<Renderer>().sharedMaterial);
                m.color = colour;
                Materials[colour] = m;
            }
            g.GetComponent<Renderer>().sharedMaterial = m;
            return g.transform;
        }
    }

    /// <summary>The present she hides for the treasure hunt.</summary>
    internal sealed class GiftProp : MonoBehaviour
    {
        private Transform _lid;
        private float _opened = -1f;

        internal static GiftProp Create(Vector3 floor)
        {
            var go = new GameObject("YumiGift");
            go.transform.position = floor;
            GiftProp p = go.AddComponent<GiftProp>();
            var red = new Color(0.75f, 0.05f, 0.18f);
            var gold = new Color(1f, 0.78f, 0.15f);
            PropParts.Add(go.transform, PrimitiveType.Cube, new Vector3(0f, 0.13f, 0f), new Vector3(0.3f, 0.26f, 0.3f), red);
            PropParts.Add(go.transform, PrimitiveType.Cube, new Vector3(0f, 0.131f, 0f), new Vector3(0.31f, 0.262f, 0.06f), gold);
            p._lid = new GameObject("lid").transform;
            p._lid.SetParent(go.transform, false);
            p._lid.localPosition = new Vector3(0f, 0.29f, 0f);
            PropParts.Add(p._lid, PrimitiveType.Cube, Vector3.zero, new Vector3(0.34f, 0.07f, 0.34f), red);
            PropParts.Add(p._lid, PrimitiveType.Cube, new Vector3(0f, 0.002f, 0f), new Vector3(0.35f, 0.075f, 0.07f), gold);
            PropParts.Add(p._lid, PrimitiveType.Sphere, new Vector3(-0.05f, 0.08f, 0f), new Vector3(0.1f, 0.06f, 0.06f), gold);
            PropParts.Add(p._lid, PrimitiveType.Sphere, new Vector3(0.05f, 0.08f, 0f), new Vector3(0.1f, 0.06f, 0.06f), gold);
            return p;
        }

        internal void Open()
        {
            _opened = Time.time;
            Burst.Spawn(transform.position + Vector3.up * 0.4f, 1);
            Voice.PlaySfx("sparkle", null, transform.position + Vector3.up * 0.3f);
            Destroy(gameObject, 4f);
        }

        private void Update()
        {
            if (_opened < 0f || _lid == null) return;
            float t = Time.time - _opened;
            _lid.localPosition = new Vector3(0f, 0.29f + Mathf.Max(0f, t * 2.2f - t * t * 2.4f), -t * 0.4f);
            _lid.localRotation = Quaternion.Euler(-t * 200f, 0f, 0f);
            if (t > 1.2f) _lid.gameObject.SetActive(false);
        }
    }

    /// <summary>Hot potato: a heart that flies to a player, ticks faster and faster, and must be taken back to her.</summary>
    internal sealed class HeartProp : MonoBehaviour
    {
        private const float Flight = 0.6f;

        private int _actor;
        private float _born, _fuse, _nextTick, _returnedAt = -1f;
        private AudioSource _beat;
        private Vector3 _from;
        private Transform _back;
        private GameObject _quad;
        private Vector3 _scale;

        internal static HeartProp Create(Vector3 from, int actor, float fuse)
        {
            var go = new GameObject("YumiHeart");
            go.transform.position = from;
            HeartProp h = go.AddComponent<HeartProp>();
            h._actor = actor;
            h._fuse = fuse;
            h._from = from;
            h._born = Time.time;
            h._quad = Signs.Make(go.transform, 'H', 0.22f, out _);
            if (h._quad != null) h._scale = h._quad.transform.localScale;
            var light = go.AddComponent<Light>();
            light.type = LightType.Point;
            light.color = new Color(1f, 0.2f, 0.45f);
            light.range = 1.6f;
            light.intensity = 1.4f;
            light.shadows = LightShadows.None;
            AudioClip clip = Voice.Clip("heartbeat_loop");
            if (clip != null)
            {
                h._beat = go.AddComponent<AudioSource>();
                h._beat.clip = clip;
                h._beat.loop = true;
                h._beat.spatialBlend = 0.7f;
                h._beat.dopplerLevel = 0f;
                h._beat.rolloffMode = AudioRolloffMode.Linear;
                h._beat.minDistance = 2f;
                h._beat.maxDistance = 16f;
                h._beat.volume = Mathf.Clamp01(Cfg.Volume.Value);
                if (AudioManager.instance != null) h._beat.outputAudioMixerGroup = AudioManager.instance.SoundMasterGroup;
                h._beat.Play();
            }
            return h;
        }

        internal void Return(Transform to)
        {
            _back = to;
            _returnedAt = Time.time;
            _from = transform.position;
        }

        /// <summary>Just in front of the holder's chest; the holder sees it low in their own view.</summary>
        private Vector3 Held()
        {
            Camera cam = SemiFunc.MainCamera();
            if (_actor == PlayerUtil.LocalActor() && cam != null)
                return cam.transform.position + cam.transform.forward * 0.8f - cam.transform.up * 0.2f + cam.transform.right * 0.18f;
            PlayerAvatar p = Director.ByActor(_actor);
            return p != null ? PlayerUtil.Pos(p) + Vector3.up * 1.9f : _from;
        }

        private void LateUpdate()
        {
            float now = Time.time;
            if (_returnedAt >= 0f)
            {
                float k = Mathf.Clamp01((now - _returnedAt) / 0.4f);
                if (k >= 1f || _back == null) { Destroy(gameObject); return; }
                transform.position = Vector3.Lerp(_from, _back.position, k) + Vector3.up * Mathf.Sin(k * Mathf.PI) * 0.4f;
            }
            else
            {
                float k = Mathf.Clamp01((now - _born) / Flight);
                transform.position = k < 1f ? Vector3.Lerp(_from, Held(), k) + Vector3.up * Mathf.Sin(k * Mathf.PI) * 0.8f : Held();
                // the beat races as the time runs out
                float left = Mathf.Clamp01(1f - (now - _born - Flight) / Mathf.Max(1f, _fuse));
                if (_beat != null) _beat.pitch = Mathf.Lerp(2.1f, 1f, left);
                if (now >= _nextTick) _nextTick = now + Mathf.Lerp(0.22f, 1f, left);
                // it swells with every beat
                float beat = Mathf.Clamp01((_nextTick - now) / 0.22f);
                if (_quad != null) _quad.transform.localScale = _scale * (1f + 0.35f * beat);
                if (now - _born > _fuse + 5f) { Destroy(gameObject); return; }   // the pop never came
            }
            Camera view = SemiFunc.MainCamera();
            if (view != null && _quad != null) _quad.transform.rotation = view.transform.rotation;
        }
    }

    /// <summary>A puff of confetti (0) or little hearts (1).</summary>
    internal sealed class Burst : MonoBehaviour
    {
        private readonly List<(Transform t, Vector3 v, Vector3 spin)> _bits = new List<(Transform, Vector3, Vector3)>();
        private float _born;

        internal static void Spawn(Vector3 at, int kind)
        {
            var go = new GameObject("YumiBurst");
            go.transform.position = at;
            Burst b = go.AddComponent<Burst>();
            b._born = Time.time;
            for (int i = 0; i < (kind == 1 ? 10 : 36); i++)
            {
                Transform t;
                if (kind == 1)
                {
                    GameObject heart = Signs.Make(go.transform, 'H', 0.09f, out _);
                    if (heart == null) break;
                    t = heart.transform;
                }
                else
                    t = PropParts.Add(go.transform, PrimitiveType.Cube, Vector3.zero, new Vector3(0.04f, 0.004f, 0.025f),
                        Color.HSVToRGB((i % 6) / 6f, 0.85f, 1f));
                Vector3 v = Random.insideUnitSphere * 1.6f + Vector3.up * 1.6f;
                b._bits.Add((t, v, Random.onUnitSphere * 500f));
            }
        }

        private void Update()
        {
            float dt = Time.deltaTime;
            Camera cam = SemiFunc.MainCamera();
            for (int i = 0; i < _bits.Count; i++)
            {
                var b = _bits[i];
                if (b.t == null) continue;
                Vector3 v = b.v + Vector3.down * 3.5f * dt;
                v *= 1f - 0.8f * dt;
                b.t.position += v * dt;
                if (b.t.name.StartsWith("sign") && cam != null) b.t.rotation = cam.transform.rotation;
                else b.t.Rotate(b.spin * dt, Space.World);
                _bits[i] = (b.t, v, b.spin);
            }
            if (Time.time - _born > 2.2f) Destroy(gameObject);
        }
    }

    /// <summary>A heart balloon she ties to someone: it bobs behind their head, and everyone can see who is hers.</summary>
    internal sealed class Balloon : MonoBehaviour
    {
        private static readonly List<Balloon> All = new List<Balloon>();

        private PlayerAvatar _on;
        private float _until;
        private Vector3 _at;
        private Transform _string, _ball;

        internal static void Tie(PlayerAvatar on, float seconds)
        {
            if (on == null) return;
            var go = new GameObject("YumiBalloon");
            Balloon b = go.AddComponent<Balloon>();
            All.Add(b);
            b._on = on;
            b._until = Time.time + seconds;
            b._at = PlayerUtil.Pos(on) + Vector3.up * 2.3f;
            var pink = new Color(0.95f, 0.1f, 0.35f);
            b._ball = new GameObject("balloon").transform;
            b._ball.SetParent(go.transform, false);
            PropParts.Add(b._ball, PrimitiveType.Sphere, new Vector3(-0.07f, 0.04f, 0f), new Vector3(0.22f, 0.22f, 0.18f), pink);
            PropParts.Add(b._ball, PrimitiveType.Sphere, new Vector3(0.07f, 0.04f, 0f), new Vector3(0.22f, 0.22f, 0.18f), pink);
            PropParts.Add(b._ball, PrimitiveType.Sphere, new Vector3(0f, -0.05f, 0f), new Vector3(0.2f, 0.22f, 0.16f), pink);
            b._string = PropParts.Add(go.transform, PrimitiveType.Cylinder, Vector3.zero, new Vector3(0.008f, 0.3f, 0.008f), Color.white);
        }

        /// <summary>Player objects outlive a level, so their balloons are popped by hand.</summary>
        internal static void Clear()
        {
            foreach (Balloon b in All) if (b != null) Destroy(b.gameObject);
            All.Clear();
        }

        private void OnDestroy() => All.Remove(this);

        private void LateUpdate()
        {
            if (_on == null || Time.time >= _until || !PlayerUtil.Alive(_on)) { Destroy(gameObject); return; }
            Vector3 head = Nav.Head(_on);
            Vector3 back = -Nav.ViewForward(_on);
            Vector3 want = head + back * 0.3f + Vector3.up * (0.55f + Mathf.Sin(Time.time * 2.2f) * 0.04f);
            _at = Vector3.Distance(_at, want) > 3f ? want : Vector3.Lerp(_at, want, 1f - Mathf.Exp(-5f * Time.deltaTime));
            _ball.position = _at;
            Vector3 knot = head + back * 0.2f - Vector3.up * 0.25f;
            Vector3 line = _at - Vector3.up * 0.14f - knot;
            _string.position = knot + line * 0.5f;
            _string.up = line.normalized;
            _string.localScale = new Vector3(0.008f, line.magnitude * 0.5f, 0.008f);
        }
    }
}
