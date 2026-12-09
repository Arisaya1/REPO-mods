using System.Collections.Generic;
using UnityEngine;

namespace CondomMod
{
    /// <summary>
    /// Builds the condom mesh as a surface of revolution traced from the reference picture:
    /// rolled-up rim at the bottom, a tall body that is a touch wider near the top, a rounded
    /// shoulder, a narrow neck and the little reservoir tip. Glossy pink, with the picture's
    /// soft white highlights painted into a generated texture.
    /// </summary>
    internal static class CondomModel
    {
        // Silhouette from the picture, in its pixels: (radius, height above the bottom).
        private static readonly Vector2[] Profile =
        {
            new Vector2(0, 0), new Vector2(150, 0), new Vector2(232, 1),
            new Vector2(256, 7), new Vector2(268, 22), new Vector2(267, 40), new Vector2(254, 54), new Vector2(230, 61),
            new Vector2(206, 64), new Vector2(193, 74), new Vector2(190, 100),
            new Vector2(192, 250), new Vector2(198, 450), new Vector2(205, 650), new Vector2(209, 760), new Vector2(207, 810),
            new Vector2(202, 870), new Vector2(186, 935), new Vector2(162, 972), new Vector2(135, 998), new Vector2(105, 1013),
            new Vector2(83, 1022), new Vector2(70, 1032), new Vector2(63, 1048), new Vector2(61, 1072), new Vector2(58, 1110),
            new Vector2(50, 1128), new Vector2(36, 1140), new Vector2(18, 1145), new Vector2(0, 1146)
        };

        private const float PicturePixels = 1146f;
        /// <summary>Height in metres at scale 1.</summary>
        internal const float Height = 1.7f;
        internal const float PxToM = Height / PicturePixels;
        internal static float BodyRadius { get { return 210f * PxToM; } }
        internal static float RimRadius { get { return 268f * PxToM; } }

        private static Mesh _mesh;
        private static Material _material;

        internal static Mesh GetMesh()
        {
            if (_mesh == null)
                Build();
            return _mesh;
        }

        internal static Material GetMaterial()
        {
            if (_material == null)
                Build();
            return _material;
        }

        private static void Build()
        {
            // Smooth the silhouette with a Catmull-Rom spline.
            var pts = new List<Vector2>();
            for (int i = 0; i < Profile.Length - 1; i++)
            {
                Vector2 p0 = Profile[Mathf.Max(0, i - 1)], p1 = Profile[i], p2 = Profile[i + 1], p3 = Profile[Mathf.Min(Profile.Length - 1, i + 2)];
                int steps = Mathf.Clamp(Mathf.CeilToInt(Vector2.Distance(p1, p2) / 12f), 2, 24);
                for (int s = 0; s < steps; s++)
                {
                    float t = s / (float)steps;
                    pts.Add(CatmullRom(p0, p1, p2, p3, t));
                }
            }
            pts.Add(Profile[Profile.Length - 1]);

            int rings = pts.Count;
            const int Segments = 56;

            // Arc length -> v
            var v = new float[rings];
            for (int i = 1; i < rings; i++)
                v[i] = v[i - 1] + Vector2.Distance(pts[i], pts[i - 1]);
            float total = v[rings - 1];
            for (int i = 0; i < rings; i++)
                v[i] /= total;

            var verts = new Vector3[rings * (Segments + 1)];
            var normals = new Vector3[verts.Length];
            var uvs = new Vector2[verts.Length];
            for (int i = 0; i < rings; i++)
            {
                Vector2 tangent = pts[Mathf.Min(rings - 1, i + 1)] - pts[Mathf.Max(0, i - 1)];
                Vector2 n2 = new Vector2(tangent.y, -tangent.x).normalized; // outward (r, y)
                for (int j = 0; j <= Segments; j++)
                {
                    float a = j / (float)Segments * Mathf.PI * 2f;
                    float c = Mathf.Cos(a), s = Mathf.Sin(a);
                    int k = i * (Segments + 1) + j;
                    verts[k] = new Vector3(pts[i].x * c, pts[i].y, pts[i].x * s) * PxToM;
                    normals[k] = new Vector3(n2.x * c, n2.y, n2.x * s).normalized;
                    uvs[k] = new Vector2(j / (float)Segments, v[i]);
                }
            }

            var tris = new List<int>((rings - 1) * Segments * 6);
            for (int i = 0; i < rings - 1; i++)
            {
                for (int j = 0; j < Segments; j++)
                {
                    int a = i * (Segments + 1) + j;
                    int b = a + 1;
                    int c = a + Segments + 1;
                    int d = c + 1;
                    tris.Add(a); tris.Add(c); tris.Add(d);
                    tris.Add(a); tris.Add(d); tris.Add(b);
                }
            }

            _mesh = new Mesh { name = "CondomMesh" };
            _mesh.vertices = verts;
            _mesh.normals = normals;
            _mesh.uv = uvs;
            _mesh.SetTriangles(tris, 0);
            _mesh.RecalculateBounds();
            _mesh.RecalculateTangents();

            _material = CreateMaterial(BuildTexture(pts, v));
        }

        private static Vector2 CatmullRom(Vector2 p0, Vector2 p1, Vector2 p2, Vector2 p3, float t)
        {
            float t2 = t * t, t3 = t2 * t;
            return 0.5f * (2f * p1 + (-p0 + p2) * t + (2f * p0 - 5f * p1 + 4f * p2 - p3) * t2 + (-p0 + 3f * p1 - 3f * p2 + p3) * t3);
        }

        // ------------------------------------------------------------------
        // Texture: colours by height like the picture, plus painted highlights
        // ------------------------------------------------------------------
        private static Color Hex(int rgb)
        {
            return new Color(((rgb >> 16) & 255) / 255f, ((rgb >> 8) & 255) / 255f, (rgb & 255) / 255f, 1f);
        }

        private static Color BaseColour(float y, float r)
        {
            Color rimLow = Hex(0xDC86C1), rimTop = Hex(0xE79BCF);
            Color bodyLow = Hex(0xEDA2D6), bodyMid = Hex(0xF2B3DE), bodyTop = Hex(0xF5B9E2);
            Color neck = Hex(0xE7A1CE), tip = Hex(0xF4D0E3);

            if (y < 66f)
                return Color.Lerp(rimLow, rimTop, Mathf.InverseLerp(0f, 60f, y) * Mathf.InverseLerp(150f, 268f, r));
            if (y < 500f)
                return Color.Lerp(bodyLow, bodyMid, Mathf.InverseLerp(66f, 500f, y));
            if (y < 960f)
                return Color.Lerp(bodyMid, bodyTop, Mathf.InverseLerp(500f, 960f, y));
            if (y < 1030f)
                return Color.Lerp(bodyTop, neck, Mathf.InverseLerp(960f, 1030f, y));
            return Color.Lerp(neck, tip, Mathf.InverseLerp(1030f, 1075f, y));
        }

        private static Texture2D BuildTexture(List<Vector2> pts, float[] v)
        {
            const int W = 256, H = 512;
            var tex = new Texture2D(W, H, TextureFormat.RGBA32, true) { name = "condom_texture", wrapMode = TextureWrapMode.Repeat };
            var px = new Color[W * H];

            int seg = 0;
            for (int row = 0; row < H; row++)
            {
                float vv = (row + 0.5f) / H;
                while (seg < v.Length - 2 && v[seg + 1] < vv)
                    seg++;
                float f = Mathf.InverseLerp(v[seg], v[seg + 1], vv);
                Vector2 p = Vector2.Lerp(pts[seg], pts[seg + 1], f);
                Color baseCol = BaseColour(p.y, p.x);

                for (int col = 0; col < W; col++)
                {
                    float u = (col + 0.5f) / W;
                    float hl = Highlight(u, p.y, p.x);
                    px[row * W + col] = Color.Lerp(baseCol, Hex(0xFDE6F3), hl);
                }
            }

            tex.SetPixels(px);
            tex.Apply(true);
            return tex;
        }

        /// <summary>Soft white shine marks, placed front-left like in the picture (u 0.25 = the front).</summary>
        private static float Highlight(float u, float y, float r)
        {
            float h = 0f;
            // Big oval on the upper body.
            h = Mathf.Max(h, Ellipse(u, y, 0.175f, 830f, 0.028f, 115f));
            // Thin streak lower down.
            h = Mathf.Max(h, Ellipse(u, y, 0.18f, 560f, 0.009f, 120f));
            // Little shine on the tip.
            h = Mathf.Max(h, Ellipse(u, y, 0.21f, 1095f, 0.03f, 22f) * 0.8f);
            // Shine on the rolled rim: one on the left, a long one along the front.
            if (y < 66f && r > 200f)
            {
                h = Mathf.Max(h, Ellipse(u, y, 0.13f, 42f, 0.02f, 14f));
                h = Mathf.Max(h, Ellipse(u, y, 0.3f, 50f, 0.055f, 9f) * 0.85f);
            }
            return h * 0.85f;
        }

        private static float Ellipse(float u, float y, float cu, float cy, float ru, float ry)
        {
            float du = Mathf.DeltaAngle(u * 360f, cu * 360f) / 360f / ru;
            float dy = (y - cy) / ry;
            float d = du * du + dy * dy;
            return Mathf.Clamp01((1f - d) * 2.5f);
        }

        private static Material CreateMaterial(Texture2D texture)
        {
            Shader shader = null;
            foreach (string name in new[] { "Standard", "Legacy Shaders/Diffuse", "Unlit/Texture" })
            {
                shader = Shader.Find(name);
                if (shader != null && shader.isSupported)
                    break;
            }

            var material = new Material(shader) { name = "CondomMaterial" };
            material.mainTexture = texture;
            if (material.HasProperty("_Glossiness")) material.SetFloat("_Glossiness", 0.86f);
            if (material.HasProperty("_Metallic")) material.SetFloat("_Metallic", 0f);
            if (material.HasProperty("_EmissionColor"))
            {
                // A faint glow of its own colour so it still reads as pink in the game's dark levels.
                material.EnableKeyword("_EMISSION");
                material.SetTexture("_EmissionMap", texture);
                material.SetColor("_EmissionColor", new Color(0.22f, 0.16f, 0.2f));
                material.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
            }
            return material;
        }
    }
}
