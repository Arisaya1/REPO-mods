using System.Collections.Generic;
using RepoModKit;
using UnityEngine;

namespace YandereMod
{
    /// <summary>Unlit textured quads: her floating emotes and the halo on her eyes.</summary>
    internal static class AnimSprites
    {
        private static readonly Dictionary<string, Material> Materials = new Dictionary<string, Material>();
        private static Mesh _quad;

        /// <summary>Shared material for an emote name or "glow"; null if unknown or no shader is in the build.</summary>
        internal static Material Material(string name)
        {
            if (Materials.TryGetValue(name, out Material m) && m != null) return m;
            Color32[] px = name == "glow" ? AnimEmoteArt.Glow() : AnimEmoteArt.Paint(name);
            if (px == null) return null;
            Shader shader = null;
            foreach (string s in new[] { "Sprites/Default", "UI/Default", "Unlit/Transparent" })
                if ((shader = Shader.Find(s)) != null) break;
            if (shader == null) { Kit.Warn("no sprite shader in this build, emotes are off"); return null; }
            var tex = new Texture2D(AnimEmoteArt.Size, AnimEmoteArt.Size, TextureFormat.RGBA32, true)
            {
                wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave
            };
            tex.SetPixels32(px);
            tex.Apply(true);
            m = new Material(shader) { mainTexture = tex, hideFlags = HideFlags.HideAndDontSave };
            Materials[name] = m;
            return m;
        }

        internal static Renderer Quad(string name, Transform parent, Material material)
        {
            if (_quad == null)
            {
                _quad = new Mesh { name = "yumiQuad", hideFlags = HideFlags.HideAndDontSave };
                _quad.vertices = new[] { new Vector3(-0.5f, -0.5f), new Vector3(-0.5f, 0.5f), new Vector3(0.5f, 0.5f), new Vector3(0.5f, -0.5f) };
                _quad.uv = new[] { new Vector2(0f, 0f), new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(1f, 0f) };
                _quad.colors = new[] { Color.white, Color.white, Color.white, Color.white };
                _quad.triangles = new[] { 0, 1, 2, 0, 2, 3, 0, 2, 1, 0, 3, 2 };   // both sides
                _quad.RecalculateBounds();
            }
            var g = new GameObject(name);
            g.transform.SetParent(parent, false);
            g.AddComponent<MeshFilter>().sharedMesh = _quad;
            MeshRenderer r = g.AddComponent<MeshRenderer>();
            r.sharedMaterial = material;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            return r;
        }
    }

    /// <summary>One emote mark floating by her head; turns to the camera, animates and removes itself.</summary>
    internal sealed class AnimEmote : MonoBehaviour
    {
        private Transform _anchor;
        private Vector3 _fallback;   // anchor-less position above her feet
        private Transform _root;
        private Renderer _quad;
        private Material _own;
        private string _kind;
        private float _age, _life, _delay, _sway;

        internal static void Spawn(string kind, Transform her, Transform head)
        {
            Material shared = AnimSprites.Material(kind);
            if (shared == null) return;
            int copies = kind == "heart" ? 3 : 1;
            for (int i = 0; i < copies; i++)
            {
                Renderer r = AnimSprites.Quad("emote " + kind, her, shared);
                AnimEmote e = r.gameObject.AddComponent<AnimEmote>();
                e._kind = kind;
                e._root = her;
                e._anchor = head;
                e._fallback = Vector3.up * 1.36f;
                e._quad = r;
                e._own = new Material(shared);
                r.sharedMaterial = e._own;
                e._delay = i * 0.22f;
                e._sway = i == 0 ? 0f : i == 1 ? -1f : 1f;
                e._life = kind == "exclaim" ? 1.2f : kind == "sweat" ? 1.4f : 1.6f;
                r.enabled = false;
            }
        }

        private void LateUpdate()
        {
            _age += Time.deltaTime;
            float t = _age - _delay;
            if (t < 0f) return;
            if (t >= _life) { Destroy(gameObject); return; }
            Camera cam = SemiFunc.MainCamera();
            if (cam == null) return;
            _quad.enabled = true;

            // pop in with a little overshoot, fade over the last third
            float p = Mathf.Clamp01(t / 0.22f);
            float pop = 1f + 2.7f * Mathf.Pow(p - 1f, 3f) + 1.7f * (p - 1f) * (p - 1f);
            float fade = Mathf.Clamp01((_life - t) / (_life * 0.33f));
            float side = 0f, up = 0.34f, size = 0.17f, roll = 0f;
            switch (_kind)
            {
                case "heart":
                    side = _sway * 0.14f + Mathf.Sin(t * 5f + _sway * 2f) * 0.035f;
                    up = 0.2f + t * 0.27f;
                    size = 0.11f;
                    break;
                case "anger":
                    side = 0.14f; up = 0.2f;
                    size = 0.13f * (1f + 0.22f * Mathf.Max(0f, Mathf.Sin(t * 16f)));
                    break;
                case "sweat":
                    side = -0.17f; up = 0.14f - 0.09f * AnimMath.Smooth(t / _life);
                    size = 0.11f;
                    break;
                case "question":
                    up = 0.36f + Mathf.Sin(t * 4f) * 0.015f;
                    roll = Mathf.Sin(t * 5f) * 14f;
                    break;
                case "exclaim":
                    up = 0.36f + Mathf.Abs(Mathf.Sin(t * 9f)) * 0.07f * Mathf.Clamp01(1f - t * 1.6f);
                    size = 0.19f;
                    break;
            }

            // beside her head as the viewer sees it, a touch towards them so hair never hides it
            float scale = Cfg.ModelScale.Value;
            Vector3 head = _anchor != null ? _anchor.position : _root.position + _fallback * scale;
            Transform view = cam.transform;
            Vector3 at = head + Vector3.up * (up * scale) + view.right * (side * scale) + (view.position - head).normalized * 0.14f;
            transform.SetPositionAndRotation(at, view.rotation * Quaternion.Euler(0f, 0f, roll));
            transform.localScale = Vector3.one * Mathf.Max(0.001f, size * scale * pop);
            _own.color = new Color(1f, 1f, 1f, fade);
        }

        private void OnDestroy()
        {
            if (_own != null) Destroy(_own);
        }
    }

    /// <summary>Red eyes: two bright dots with a soft halo and a small light on her face. Level 0 = off, 1 = full.</summary>
    internal sealed class AnimEyes : MonoBehaviour
    {
        internal float Level;

        private readonly List<Transform> _dots = new List<Transform>(), _halos = new List<Transform>();
        private Light _light;
        private Material _halo;
        private float _shown = -1f;

        private static readonly Vector3 DotScale = new Vector3(0.022f, 0.017f, 0.006f);

        /// <summary>`left` and `right` are the eye surface points in `head` space.</summary>
        internal static AnimEyes Add(Transform head, Vector3 left, Vector3 right)
        {
            var go = new GameObject("EyeGlow");
            go.transform.SetParent(head, false);
            AnimEyes e = go.AddComponent<AnimEyes>();
            e.Build(left, right);
            return e;
        }

        private void Build(Vector3 left, Vector3 right)
        {
            Shader shader = null;
            foreach (string n in new[] { "Unlit/Color", "Sprites/Default", "Standard" })
                if ((shader = Shader.Find(n)) != null) break;
            Material dot = null;
            if (shader != null)
            {
                dot = new Material(shader) { color = new Color(2.6f, 0.06f, 0.03f) };
                dot.EnableKeyword("_EMISSION");
                if (dot.HasProperty("_EmissionColor")) dot.SetColor("_EmissionColor", new Color(3f, 0.05f, 0.02f));
                Kit.Info("eye glow shader: " + shader.name);
            }
            Material soft = AnimSprites.Material("glow");
            if (soft != null) _halo = new Material(soft);

            foreach (Vector3 at in new[] { left, right })
            {
                GameObject d = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                DestroyImmediate(d.GetComponent<Collider>());
                d.transform.SetParent(transform, false);
                d.transform.localPosition = at;
                if (dot != null) d.GetComponent<Renderer>().sharedMaterial = dot;
                _dots.Add(d.transform);
                if (_halo == null) continue;
                Renderer h = AnimSprites.Quad("halo", transform, _halo);
                h.transform.localPosition = at + new Vector3(0f, 0f, 0.008f);
                _halos.Add(h.transform);
            }

            var glow = new GameObject("EyeLight");
            glow.transform.SetParent(transform, false);
            glow.transform.localPosition = (left + right) * 0.5f + new Vector3(0f, 0f, 0.07f);
            _light = glow.AddComponent<Light>();
            _light.type = LightType.Point;
            _light.color = new Color(1f, 0.05f, 0.02f);
            _light.range = 1.1f;
            _light.shadows = LightShadows.None;
        }

        private void Update()
        {
            _shown = _shown < 0f ? Level : Mathf.MoveTowards(_shown, Level, Time.deltaTime * 2.5f);
            float pulse = 1f + 0.12f * Mathf.Sin(Time.time * 4.3f) + 0.06f * Mathf.Sin(Time.time * 11.7f);
            bool on = _shown > 0.01f;
            foreach (Transform d in _dots)
            {
                if (d.gameObject.activeSelf != on) d.gameObject.SetActive(on);
                d.localScale = DotScale * Mathf.Lerp(0.55f, 1f, _shown);
            }
            foreach (Transform h in _halos)
            {
                if (h.gameObject.activeSelf != on) h.gameObject.SetActive(on);
                h.localScale = new Vector3(0.075f, 0.05f, 1f) * pulse;
            }
            if (_halo != null) _halo.color = new Color(1f, 0.08f, 0.05f, 0.75f * _shown);
            _light.enabled = on;
            _light.intensity = 2.2f * _shown * _shown * pulse;
        }

        private void OnDestroy()
        {
            if (_halo != null) Destroy(_halo);
        }
    }
}
