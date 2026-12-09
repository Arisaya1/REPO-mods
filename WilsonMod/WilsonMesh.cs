using System.IO;
using UnityEngine;

namespace WilsonMod
{
    /// <summary>
    /// Builds the 3D Wilson Cast Away volleyball mesh (with physical 18-panel seam grooves and clean
    /// spherical UVs + tangents) and loads the albedo + normal textures from the plugin folder.
    /// Front face (+Z) carries the bloody handprint decal un-mirrored.
    /// </summary>
    internal static class WilsonMesh
    {
        private static Mesh _cachedMesh;
        private static Material _cachedMaterial;

        internal static Mesh GetMesh(float radius)
        {
            if (_cachedMesh != null)
                return _cachedMesh;

            const int segsU = 56;
            const int segsV = 36;

            int vertCount = (segsU + 1) * (segsV + 1);
            var vertices = new Vector3[vertCount];
            var uvs = new Vector2[vertCount];

            int idx = 0;
            for (int iv = 0; iv <= segsV; iv++)
            {
                float vFrac = iv / (float)segsV; // 0 = north pole (+Y), 1 = south pole (-Y)
                float theta = vFrac * Mathf.PI;
                float sinT = Mathf.Sin(theta);
                float cosT = Mathf.Cos(theta);

                for (int iu = 0; iu <= segsU; iu++)
                {
                    float uFrac = iu / (float)segsU; // 0.5 = front (+Z)
                    float phi = (uFrac - 0.5f) * 2f * Mathf.PI;

                    // Negate X so that when viewing the +Z front face in Unity's left-handed coords
                    // (camera at +Z looking toward origin, screen-right = -X), u > 0.5 sits on screen-right
                    // and Wilson's face matches the photo un-mirrored.
                    float nx = -sinT * Mathf.Sin(phi);
                    float ny = cosT;
                    float nz = sinT * Mathf.Cos(phi);

                    float groove = PanelHeight(nx, ny, nz);
                    float r = radius * (1f - 0.015f * (1f - groove));

                    vertices[idx] = new Vector3(nx * r, ny * r, nz * r);
                    uvs[idx] = new Vector2(uFrac, 1f - vFrac);
                    idx++;
                }
            }

            int stride = segsU + 1;
            var tris = new int[segsU * segsV * 6];
            int t = 0;
            for (int iv = 0; iv < segsV; iv++)
            {
                for (int iu = 0; iu < segsU; iu++)
                {
                    int a = iv * stride + iu;
                    int b = a + 1;
                    int c = (iv + 1) * stride + iu;
                    int d = c + 1;

                    // Outward clockwise winding in Unity left-handed space: Cross(b-a, c-a) points outward (+N)
                    if (iv != 0)
                    {
                        tris[t++] = a;
                        tris[t++] = b;
                        tris[t++] = c;
                    }
                    if (iv != segsV - 1)
                    {
                        tris[t++] = b;
                        tris[t++] = d;
                        tris[t++] = c;
                    }
                }
            }

            if (t < tris.Length)
                System.Array.Resize(ref tris, t);

            var mesh = new Mesh { name = "WilsonVolleyballMesh" };
            mesh.vertices = vertices;
            mesh.uv = uvs;
            mesh.triangles = tris;
            mesh.RecalculateNormals();
            mesh.RecalculateTangents();
            mesh.RecalculateBounds();
            mesh.hideFlags = HideFlags.HideAndDontSave;

            _cachedMesh = mesh;
            WilsonPlugin.Log.LogInfo($"Built 3D Wilson volleyball mesh ({vertCount} verts, {t / 3} tris, radius={radius:F3}m).");
            return _cachedMesh;
        }

        private static float PanelHeight(float nx, float ny, float nz)
        {
            float ax = Mathf.Abs(nx);
            float ay = Mathf.Abs(ny);
            float az = Mathf.Abs(nz);

            const float invPi4 = 4f / Mathf.PI;
            float uF, vF;
            if (az >= ax && az >= ay)
            {
                float d = Mathf.Max(az, 1e-5f);
                uF = Mathf.Atan2(nx, d) * invPi4;
                vF = Mathf.Atan2(ny, d) * invPi4;
            }
            else if (ax >= ay)
            {
                float d = Mathf.Max(ax, 1e-5f);
                uF = Mathf.Atan2(ny, d) * invPi4;
                vF = Mathf.Atan2(nz, d) * invPi4;
            }
            else
            {
                float d = Mathf.Max(ay, 1e-5f);
                uF = Mathf.Atan2(nz, d) * invPi4;
                vF = Mathf.Atan2(nx, d) * invPi4;
            }

            float dBorder = Mathf.Min(1f - Mathf.Abs(uF), 1f - Mathf.Abs(vF));
            float dStrip = Mathf.Min(Mathf.Abs(vF - (1f / 3f)), Mathf.Abs(vF + (1f / 3f)));
            float dRad = Mathf.Min(dBorder, dStrip) * (Mathf.PI * 0.25f);

            float g = Mathf.Clamp01(dRad / 0.022f);
            return g * g * (3f - 2f * g);
        }

        internal static Material GetMaterial()
        {
            if (_cachedMaterial != null)
                return _cachedMaterial;

            Texture2D albedo = LoadTexture("wilson_albedo.png", linear: false);
            Texture2D normal = LoadTexture("wilson_normal.png", linear: true);

            Shader shader = null;
            string foundName = "none";
            foreach (string name in new[] { "Standard", "Legacy Shaders/Bumped Diffuse", "Legacy Shaders/Diffuse", "Unlit/Texture" })
            {
                shader = Shader.Find(name);
                if (shader != null && shader.isSupported)
                {
                    foundName = name;
                    break;
                }
            }

            var mat = new Material(shader)
            {
                name = "WilsonVolleyballMaterial",
                hideFlags = HideFlags.HideAndDontSave
            };

            if (albedo != null)
                mat.mainTexture = albedo;

            if (normal != null && mat.HasProperty("_BumpMap"))
            {
                mat.SetTexture("_BumpMap", normal);
                if (mat.HasProperty("_BumpScale"))
                    mat.SetFloat("_BumpScale", 0.9f);
                mat.EnableKeyword("_NORMALMAP");
            }

            if (mat.HasProperty("_Glossiness"))
                mat.SetFloat("_Glossiness", 0.28f);
            if (mat.HasProperty("_Metallic"))
                mat.SetFloat("_Metallic", 0.0f);

            WilsonPlugin.Log.LogInfo($"Created Wilson material using shader '{foundName}' (albedo={(albedo != null ? albedo.width + "x" + albedo.height : "null")}, normal={(normal != null ? "ok" : "null")}).");
            _cachedMaterial = mat;
            return _cachedMaterial;
        }

        private static Texture2D LoadTexture(string filename, bool linear)
        {
            string path = Path.Combine(WilsonPlugin.PluginDir, filename);
            if (!File.Exists(path))
            {
                WilsonPlugin.Log.LogError($"Missing texture file: {path}");
                return null;
            }

            try
            {
                var tex = new Texture2D(2, 2, TextureFormat.RGBA32, true, linear);
                if (!ImageConversion.LoadImage(tex, File.ReadAllBytes(path)))
                {
                    WilsonPlugin.Log.LogError($"Failed to decode PNG: {path}");
                    return null;
                }

                tex.name = Path.GetFileNameWithoutExtension(filename);
                tex.wrapModeU = TextureWrapMode.Repeat;
                tex.wrapModeV = TextureWrapMode.Clamp;
                tex.filterMode = FilterMode.Trilinear;
                tex.anisoLevel = 8;
                tex.hideFlags = HideFlags.HideAndDontSave;
                return tex;
            }
            catch (System.Exception e)
            {
                WilsonPlugin.Log.LogError($"Error loading texture {filename}: {e}");
                return null;
            }
        }
    }
}
