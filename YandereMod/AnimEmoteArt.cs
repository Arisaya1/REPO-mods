using System;
using UnityEngine;

namespace YandereMod
{
    /// <summary>The little floating marks, drawn in code (no texture files). Pure pixel maths.</summary>
    internal static class AnimEmoteArt
    {
        internal const int Size = 96;
        internal static readonly string[] Names = { "heart", "anger", "sweat", "question", "exclaim" };

        /// <summary>Size x Size pixels, bottom row first (Unity's order); null for an unknown name.</summary>
        internal static Color32[] Paint(string name)
        {
            switch (name)
            {
                case "heart": return Draw(Heart, new Color(1f, 0.3f, 0.55f), Color.white, 0.09f);
                case "anger": return Draw(Anger, new Color(0.95f, 0.08f, 0.08f), new Color(0.25f, 0f, 0f), 0.06f);
                case "sweat": return Draw(Sweat, new Color(0.55f, 0.82f, 1f), Color.white, 0.08f);
                case "question": return Draw(Question, new Color(1f, 0.93f, 0.55f), new Color(0.15f, 0.08f, 0.2f), 0.1f);
                case "exclaim": return Draw(Exclaim, new Color(1f, 0.78f, 0.1f), new Color(0.3f, 0.05f, 0f), 0.1f);
                default: return null;
            }
        }

        /// <summary>A soft round glow (for her eyes).</summary>
        internal static Color32[] Glow()
        {
            var px = new Color32[Size * Size];
            for (int y = 0; y < Size; y++)
                for (int x = 0; x < Size; x++)
                {
                    float u = (x + 0.5f) / Size * 2f - 1f, v = (y + 0.5f) / Size * 2f - 1f;
                    float a = Mathf.Clamp01(1f - Mathf.Sqrt(u * u + v * v));
                    px[y * Size + x] = new Color32(255, 255, 255, (byte)(a * a * 255f));
                }
            return px;
        }

        private static Color32[] Draw(Func<float, float, bool> inside, Color fill, Color edge, float outline)
        {
            const int Samples = 3;
            var px = new Color32[Size * Size];
            for (int y = 0; y < Size; y++)
                for (int x = 0; x < Size; x++)
                {
                    int body = 0, rim = 0;
                    for (int sy = 0; sy < Samples; sy++)
                        for (int sx = 0; sx < Samples; sx++)
                        {
                            float u = ((x + (sx + 0.5f) / Samples) / Size * 2f - 1f) * 1.12f;
                            float v = ((y + (sy + 0.5f) / Samples) / Size * 2f - 1f) * 1.12f;
                            if (inside(u, v)) { body++; continue; }
                            for (int k = 0; k < 8; k++)
                            {
                                float a = k * Mathf.PI / 4f;
                                if (!inside(u + Mathf.Cos(a) * outline, v + Mathf.Sin(a) * outline)) continue;
                                rim++;
                                break;
                            }
                        }
                    int hit = body + rim;
                    if (hit == 0) continue;
                    Color c = Color.Lerp(edge, fill, (float)body / hit);
                    c.a = (float)hit / (Samples * Samples);
                    px[y * Size + x] = c;
                }
            return px;
        }

        private static bool Circle(float u, float v, float cx, float cy, float r) => (u - cx) * (u - cx) + (v - cy) * (v - cy) <= r * r;

        private static bool Heart(float u, float v)
        {
            float x = u * 1.3f, y = v * 1.3f + 0.12f;
            float a = x * x + y * y - 1f;
            return a * a * a - x * x * y * y * y <= 0f;
        }

        // four arcs bulging towards the middle: the vein mark
        private static bool Anger(float u, float v)
        {
            float x = Mathf.Abs(u), y = Mathf.Abs(v);
            if (x > 0.86f || y > 0.86f) return false;
            float d = Mathf.Sqrt((x - 0.8f) * (x - 0.8f) + (y - 0.8f) * (y - 0.8f));
            return Mathf.Abs(d - 0.6f) <= 0.12f;
        }

        private static bool Sweat(float u, float v)
        {
            const float cy = -0.3f, r = 0.52f, tip = 0.85f;
            bool drop = Circle(u, v, 0f, cy, r);
            if (!drop && v > cy && v < tip)
            {
                // straight sides from the tip, tangent to the round end
                float join = cy + r * r / (tip - cy);
                float half = r * Mathf.Sqrt(Mathf.Max(0f, 1f - r * r / ((tip - cy) * (tip - cy))));
                drop = v >= join && Mathf.Abs(u) <= half * (tip - v) / (tip - join);
            }
            return drop && !Circle(u, v, -0.2f, -0.38f, 0.075f);   // highlight (smaller than the rim, so it fills white)
        }

        private static bool Question(float u, float v)
        {
            float x = u, y = v - 0.34f;
            float d = Mathf.Sqrt(x * x + y * y);
            bool hook = Mathf.Abs(d - 0.4f) <= 0.14f && !(x < 0f && y < 0f);
            bool stem = Mathf.Abs(u) <= 0.14f && v <= 0.0f && v >= -0.32f;
            return hook || stem || Circle(u, v, 0f, -0.72f, 0.17f);
        }

        private static bool Exclaim(float u, float v)
        {
            bool bar = v >= -0.3f && v <= 0.72f && Mathf.Abs(u) <= Mathf.Lerp(0.11f, 0.22f, (v + 0.3f) / 1.02f);
            return bar || Circle(u, v, 0f, 0.72f, 0.22f) || Circle(u, v, 0f, -0.68f, 0.18f);
        }
    }
}
