using System;
using System.Collections.Generic;
using System.IO;
using RepoModKit;
using UnityEngine;

namespace ChibiClub
{
    /// <summary>
    /// Model folders live under BepInEx/plugins/ChibiClub/assets/. The views try SkinBody first;
    /// this class supplies the rigid OBJ/PNG/rig JSON fallback or a built-in placeholder.
    /// </summary>
    internal static class Models
    {
        // Girl first, then the three helper folders in variant order.
        internal static readonly string[] Names = { "girl", "chibi1", "chibi2", "chibi3" };
        internal const int Variants = 3;

        private static readonly Dictionary<string, Material> Materials = new Dictionary<string, Material>();
        // loaded once: copies share the meshes and texture instead of loading them again every level
        private static readonly Dictionary<string, GameObject> Loaded = new Dictionary<string, GameObject>();
        private static Transform _holder;

        internal static string Folder(string name) => Path.Combine(Kit.PluginDir, "assets", name);

        private static bool HasFiles(string name)
        {
            string dir = Folder(name);
            return File.Exists(Path.Combine(dir, name + ".obj")) && File.Exists(Path.Combine(dir, name + ".png")) &&
                   File.Exists(Path.Combine(dir, name + "_rig.json"));
        }

        internal static string Summary()
        {
            var parts = new List<string>();
            foreach (string n in Names)
                parts.Add(n + "=" + (File.Exists(SkinBody.FilePath(n)) ? "skinned" : HasFiles(n) ? "model" : "placeholder"));
            return "visuals: " + string.Join(", ", parts);
        }

        internal static GameObject BuildGirl(Transform parent) => Build("girl", parent, Cfg.GirlScale.Value, GirlPlaceholder);

        internal static GameObject BuildChibi(int variant, Transform parent)
        {
            int v = ((variant % Variants) + Variants) % Variants;
            return Build(Names[v + 1], parent, Cfg.ChibiScale.Value, root => ChibiPlaceholder(root, v));
        }

        private static GameObject Build(string name, Transform parent, float scale, Action<Transform> placeholder)
        {
            GameObject model = FromFiles(name, parent, scale);
            if (model != null) return model;
            var root = new GameObject(name + "Model");
            root.transform.SetParent(parent, false);
            root.transform.localScale = Vector3.one * scale;
            placeholder(root.transform);
            return root;
        }

        private static GameObject FromFiles(string name, Transform parent, float scale)
        {
            try
            {
                if (!Loaded.TryGetValue(name, out GameObject template) || template == null)
                {
                    if (!HasFiles(name)) return null;
                    if (_holder == null)
                    {
                        var holder = new GameObject("ChibiClubModels") { hideFlags = HideFlags.HideAndDontSave };
                        holder.SetActive(false);
                        UnityEngine.Object.DontDestroyOnLoad(holder);
                        _holder = holder.transform;
                    }
                    template = Loaded[name] = RigModel.Build(name, _holder, 1f, 0f, Folder(name));
                }
                GameObject copy = UnityEngine.Object.Instantiate(template, parent, false);
                copy.name = name + "Model";
                copy.transform.localScale = Vector3.one * scale;
                return copy;
            }
            catch (Exception e)
            {
                Kit.Warn("model '" + name + "' failed, using the placeholder: " + e.Message);
                return null;
            }
        }

        // ------------------------------------------------------------------ building blocks
        internal static Material Mat(Color color, float emission = 0f, float smooth = 0.25f)
        {
            string key = ColorUtility.ToHtmlStringRGB(color) + "/" + emission + "/" + smooth;
            if (Materials.TryGetValue(key, out Material m) && m != null) return m;
            Shader shader = Shader.Find("Standard");
            if (shader == null) shader = Shader.Find("Legacy Shaders/Diffuse");
            m = new Material(shader) { color = color, hideFlags = HideFlags.HideAndDontSave };
            if (m.HasProperty("_Glossiness")) m.SetFloat("_Glossiness", smooth);
            if (emission > 0f)
            {
                m.EnableKeyword("_EMISSION");
                m.SetColor("_EmissionColor", color * emission);
            }
            Materials[key] = m;
            return m;
        }

        internal static Transform Joint(string name, Transform parent, Vector3 pos)
        {
            var t = new GameObject(name).transform;
            t.SetParent(parent, false);
            t.localPosition = pos;
            return t;
        }

        /// <summary>A primitive with no collider: everything here is visual only.</summary>
        internal static Transform Shape(PrimitiveType type, Transform parent, Vector3 pos, Vector3 scale, Material m, Vector3 euler = default(Vector3))
        {
            GameObject go = GameObject.CreatePrimitive(type);
            Collider c = go.GetComponent<Collider>();
            if (c != null) UnityEngine.Object.DestroyImmediate(c);
            go.GetComponent<MeshRenderer>().sharedMaterial = m;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            go.transform.localScale = scale;
            go.transform.localRotation = Quaternion.Euler(euler);
            return go.transform;
        }

        private static Transform Limb(string name, Transform parent, Vector3 joint, float length, float width, Material m, Material tip = null)
        {
            Transform j = Joint(name, parent, joint);
            // a capsule is 2 units tall
            Shape(PrimitiveType.Capsule, j, new Vector3(0f, -length * 0.5f, 0f), new Vector3(width, length * 0.5f, width), m);
            if (tip != null) Shape(PrimitiveType.Sphere, j, new Vector3(0f, -length, 0.01f), Vector3.one * width * 1.3f, tip);
            return j;
        }

        // ------------------------------------------------------------------ placeholders
        internal static Color ChibiColor(int variant)
        {
            switch (((variant % Variants) + Variants) % Variants)
            {
                case 0: return new Color(1f, 0.55f, 0.72f);    // pink bunny
                case 1: return new Color(0.35f, 0.78f, 1f);    // blue box-head with antenna
                default: return new Color(1f, 0.82f, 0.2f);    // yellow mouse
            }
        }

        private static void ChibiPlaceholder(Transform root, int variant)
        {
            Material main = Mat(ChibiColor(variant), 0.12f);
            Material dark = Mat(new Color(0.05f, 0.04f, 0.06f), 0f, 0.8f);
            Material white = Mat(Color.white, 0.2f);
            Material belly = Mat(Color.Lerp(ChibiColor(variant), Color.white, 0.6f), 0.08f);

            Transform body = Joint("Body", root, new Vector3(0f, 0.16f, 0f));
            Shape(PrimitiveType.Sphere, body, new Vector3(0f, 0.06f, 0f), new Vector3(0.22f, 0.22f, 0.19f), main);
            Shape(PrimitiveType.Sphere, body, new Vector3(0f, 0.045f, 0.055f), new Vector3(0.14f, 0.15f, 0.1f), belly);
            Limb("LegL", body, new Vector3(-0.055f, -0.02f, 0f), 0.11f, 0.075f, main, main);
            Limb("LegR", body, new Vector3(0.055f, -0.02f, 0f), 0.11f, 0.075f, main, main);
            Limb("ArmL", body, new Vector3(-0.115f, 0.11f, 0f), 0.13f, 0.055f, main, belly);
            Limb("ArmR", body, new Vector3(0.115f, 0.11f, 0f), 0.13f, 0.055f, main, belly);

            Transform head = Joint("Head", body, new Vector3(0f, 0.15f, 0f));
            if (variant == 1) Shape(PrimitiveType.Cube, head, new Vector3(0f, 0.12f, 0f), new Vector3(0.26f, 0.23f, 0.23f), main);
            else Shape(PrimitiveType.Sphere, head, new Vector3(0f, 0.12f, 0f), new Vector3(0.29f, 0.27f, 0.26f), main);
            float face = variant == 1 ? 0.118f : 0.12f;
            for (int side = -1; side <= 1; side += 2)
            {
                Shape(PrimitiveType.Sphere, head, new Vector3(side * 0.06f, 0.125f, face), new Vector3(0.055f, 0.07f, 0.03f), dark);
                Shape(PrimitiveType.Sphere, head, new Vector3(side * 0.05f, 0.145f, face + 0.016f), Vector3.one * 0.018f, white);
                Shape(PrimitiveType.Sphere, head, new Vector3(side * 0.095f, 0.075f, face - 0.012f), new Vector3(0.045f, 0.022f, 0.02f), Mat(new Color(1f, 0.35f, 0.45f), 0.2f));
            }

            switch (variant)
            {
                case 0: // long bunny ears
                    for (int side = -1; side <= 1; side += 2)
                    {
                        Shape(PrimitiveType.Capsule, head, new Vector3(side * 0.07f, 0.33f, -0.01f), new Vector3(0.065f, 0.11f, 0.04f), main, new Vector3(0f, 0f, -side * 14f));
                        Shape(PrimitiveType.Capsule, head, new Vector3(side * 0.07f, 0.33f, 0.008f), new Vector3(0.032f, 0.085f, 0.015f), belly, new Vector3(0f, 0f, -side * 14f));
                    }
                    break;
                case 1: // antenna with a lamp
                    Shape(PrimitiveType.Cylinder, head, new Vector3(0f, 0.29f, 0f), new Vector3(0.018f, 0.06f, 0.018f), dark);
                    Shape(PrimitiveType.Sphere, head, new Vector3(0f, 0.37f, 0f), Vector3.one * 0.07f, Mat(new Color(1f, 0.9f, 0.3f), 1.2f));
                    break;
                case 2: // round mouse ears and a tail
                    for (int side = -1; side <= 1; side += 2)
                    {
                        Shape(PrimitiveType.Sphere, head, new Vector3(side * 0.14f, 0.25f, -0.01f), new Vector3(0.15f, 0.15f, 0.04f), main);
                        Shape(PrimitiveType.Sphere, head, new Vector3(side * 0.14f, 0.25f, 0.008f), new Vector3(0.09f, 0.09f, 0.025f), Mat(new Color(1f, 0.55f, 0.4f), 0.15f));
                    }
                    Shape(PrimitiveType.Capsule, body, new Vector3(0f, 0.04f, -0.14f), new Vector3(0.03f, 0.09f, 0.03f), main, new Vector3(-60f, 0f, 0f));
                    Shape(PrimitiveType.Sphere, body, new Vector3(0f, 0.09f, -0.21f), Vector3.one * 0.065f, dark);
                    break;
            }
        }

        private static void GirlPlaceholder(Transform root)
        {
            Material skin = Mat(new Color(1f, 0.83f, 0.74f), 0.08f);
            Material dress = Mat(new Color(0.09f, 0.07f, 0.11f), 0f);
            Material trim = Mat(new Color(0.65f, 0.03f, 0.12f), 0.1f);
            Material hair = Mat(new Color(0.2f, 0.05f, 0.24f), 0.05f, 0.55f);
            Material dark = Mat(new Color(0.04f, 0.03f, 0.05f), 0f, 0.7f);

            Transform body = Joint("Body", root, new Vector3(0f, 0.74f, 0f));
            Shape(PrimitiveType.Capsule, body, new Vector3(0f, 0.24f, 0f), new Vector3(0.27f, 0.27f, 0.19f), dress);
            Shape(PrimitiveType.Cylinder, body, new Vector3(0f, 0.02f, 0f), new Vector3(0.36f, 0.07f, 0.31f), dress);
            Shape(PrimitiveType.Cylinder, body, new Vector3(0f, -0.11f, 0f), new Vector3(0.45f, 0.07f, 0.4f), dress);
            Shape(PrimitiveType.Cylinder, body, new Vector3(0f, -0.19f, 0f), new Vector3(0.47f, 0.015f, 0.42f), trim);
            Shape(PrimitiveType.Cube, body, new Vector3(0f, 0.39f, 0.1f), new Vector3(0.11f, 0.06f, 0.03f), trim);
            Limb("LegL", body, new Vector3(-0.085f, -0.04f, 0f), 0.68f, 0.1f, skin, dark);
            Limb("LegR", body, new Vector3(0.085f, -0.04f, 0f), 0.68f, 0.1f, skin, dark);
            Limb("ArmL", body, new Vector3(-0.19f, 0.43f, 0f), 0.53f, 0.075f, dress, skin);
            Limb("ArmR", body, new Vector3(0.19f, 0.43f, 0f), 0.53f, 0.075f, dress, skin);

            Transform head = Joint("Head", body, new Vector3(0f, 0.52f, 0f));
            Shape(PrimitiveType.Sphere, head, new Vector3(0f, 0.15f, 0f), new Vector3(0.28f, 0.3f, 0.27f), skin);
            Shape(PrimitiveType.Sphere, head, new Vector3(0f, 0.19f, -0.035f), new Vector3(0.33f, 0.32f, 0.3f), hair);
            Shape(PrimitiveType.Sphere, head, new Vector3(0f, 0.255f, 0.075f), new Vector3(0.28f, 0.11f, 0.17f), hair);
            for (int side = -1; side <= 1; side += 2)
            {
                Shape(PrimitiveType.Sphere, head, new Vector3(side * 0.18f, 0.22f, -0.04f), Vector3.one * 0.08f, trim);
                Shape(PrimitiveType.Capsule, head, new Vector3(side * 0.24f, 0.04f, -0.05f), new Vector3(0.09f, 0.2f, 0.09f), hair, new Vector3(0f, 0f, side * 16f));
                Shape(PrimitiveType.Sphere, head, new Vector3(side * 0.058f, 0.14f, 0.128f), new Vector3(0.052f, 0.042f, 0.025f), Mat(Color.white, 0.1f));
                // EyeL / EyeR are the parts that glow
                Shape(PrimitiveType.Sphere, head, new Vector3(side * 0.058f, 0.14f, 0.14f), new Vector3(0.03f, 0.036f, 0.014f), trim).name = side < 0 ? "EyeL" : "EyeR";
            }
            Shape(PrimitiveType.Cube, head, new Vector3(0f, 0.07f, 0.128f), new Vector3(0.05f, 0.008f, 0.01f), trim);
        }
    }
}
