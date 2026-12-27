using System;
using UnityEngine;

namespace DivaDanceOff
{
    /// <summary>Draws a pose as a front-view stick figure into a texture (used when an emote has no sprite sheet).
    /// The character faces the viewer; her right arm and leg are orange, her left ones blue.</summary>
    internal static class EmotePreview
    {
        internal const int Width = 112, Height = 112;

        private struct Seg
        {
            internal Vector2 A, B;
            internal float Radius, Depth;
            internal Color32 Color;
        }

        private static readonly Color32 Body = new Color32(235, 235, 245, 255), Left = new Color32(80, 170, 255, 255),
            Right = new Color32(255, 165, 60, 255), Face = new Color32(60, 40, 70, 255), Floor = new Color32(255, 255, 255, 60);

        private static readonly HumanPose Pose = new HumanPose();
        private static readonly Vector3[] Joint = new Vector3[Humanoid.Count];
        private static readonly Color32[] Pixels = new Color32[Width * Height];
        private static readonly Seg[] Segs = new Seg[32];
        private static int _count;
        private static Quaternion _view;
        private const float Scale = Height / 2.45f;

        internal static Texture2D NewTexture() => new Texture2D(Width, Height, TextureFormat.RGBA32, false)
        {
            wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave
        };

        internal static void Draw(int emoteId, float time, Texture2D tex)
        {
            if (tex == null) return;
            EmoteLibrary.Sample(emoteId, time, Pose);
            Pose.Joints(Joint);
            _view = Quaternion.Euler(-6f, 22f, 0f);
            _count = 0;
            Array.Clear(Pixels, 0, Pixels.Length);

            Bone(HBone.Hips, HBone.UpperChest, 0.085f, Body);
            Bone(HBone.UpperChest, HBone.Neck, 0.06f, Body);
            Bone(HBone.UpperArmL, HBone.UpperArmR, 0.05f, Body);
            Bone(HBone.UpperLegL, HBone.UpperLegR, 0.05f, Body);
            Limb(HBone.UpperArmL, Left, 0.045f);
            Limb(HBone.UpperArmR, Right, 0.045f);
            Limb(HBone.UpperLegL, Left, 0.06f);
            Limb(HBone.UpperLegR, Right, 0.06f);

            // hands, feet, head
            Vector3 handL = Joint[(int)HBone.HandL] + Pose.Rot[(int)HBone.HandL] * new Vector3(-0.07f, 0f, 0f);
            Vector3 handR = Joint[(int)HBone.HandR] + Pose.Rot[(int)HBone.HandR] * new Vector3(0.07f, 0f, 0f);
            Add(handL, handL, 0.06f, Left);
            Add(handR, handR, 0.06f, Right);
            Bone(HBone.FootL, HBone.ToesL, 0.045f, Left);
            Bone(HBone.FootR, HBone.ToesR, 0.045f, Right);
            Quaternion head = Pose.Rot[(int)HBone.Head];
            Vector3 centre = Joint[(int)HBone.Head] + head * new Vector3(0f, 0.11f, 0f);
            Add(centre, centre, 0.135f, Body);
            for (int s = -1; s <= 1; s += 2)
            {
                Vector3 eye = centre + head * new Vector3(0.05f * s, 0.01f, 0.13f);
                Add(eye, eye, 0.022f, Face);
            }

            Line(new Vector2(Width * 0.2f, 7f), new Vector2(Width * 0.8f, 7f), 0.8f, Floor);
            Sort();
            for (int i = 0; i < _count; i++) Line(Segs[i].A, Segs[i].B, Segs[i].Radius, Segs[i].Color);
            tex.SetPixels32(Pixels);
            tex.Apply(false);
        }

        private static void Limb(HBone root, Color32 color, float radius)
        {
            Bone(root, root + 1, radius, color);
            Bone(root + 1, root + 2, radius * 0.85f, color);
        }

        private static void Bone(HBone a, HBone b, float radius, Color32 color) => Add(Joint[(int)a], Joint[(int)b], radius, color);

        private static void Add(Vector3 a, Vector3 b, float radius, Color32 color)
        {
            Vector3 va = _view * a, vb = _view * b;
            Segs[_count++] = new Seg
            {
                A = Screen2(va), B = Screen2(vb), Radius = radius * Scale,
                Depth = (va.z + vb.z) * 0.5f, Color = color
            };
        }

        // she faces +Z towards the viewer, so her right (+X) is on the viewer's left
        private static Vector2 Screen2(Vector3 v) => new Vector2(Width * 0.5f - v.x * Scale, 9f + v.y * Scale);

        private static void Sort()
        {
            for (int i = 1; i < _count; i++)
            {
                Seg s = Segs[i];
                int j = i - 1;
                for (; j >= 0 && Segs[j].Depth > s.Depth; j--) Segs[j + 1] = Segs[j];
                Segs[j + 1] = s;
            }
        }

        private static void Line(Vector2 a, Vector2 b, float r, Color32 c)
        {
            int x0 = Mathf.Max(0, (int)(Mathf.Min(a.x, b.x) - r - 1f)), x1 = Mathf.Min(Width - 1, (int)(Mathf.Max(a.x, b.x) + r + 1f));
            int y0 = Mathf.Max(0, (int)(Mathf.Min(a.y, b.y) - r - 1f)), y1 = Mathf.Min(Height - 1, (int)(Mathf.Max(a.y, b.y) + r + 1f));
            Vector2 d = b - a;
            float len = d.sqrMagnitude;
            for (int y = y0; y <= y1; y++)
                for (int x = x0; x <= x1; x++)
                {
                    float px = x + 0.5f - a.x, py = y + 0.5f - a.y;
                    float t = len > 1e-4f ? Mathf.Clamp01((px * d.x + py * d.y) / len) : 0f;
                    float ex = px - d.x * t, ey = py - d.y * t;
                    float cover = Mathf.Clamp01(r + 0.5f - Mathf.Sqrt(ex * ex + ey * ey));
                    if (cover <= 0f) continue;
                    float alpha = cover * c.a / 255f;
                    Color32 under = Pixels[y * Width + x];
                    Pixels[y * Width + x] = new Color32(
                        (byte)Mathf.Lerp(under.a == 0 ? c.r : under.r, c.r, alpha),
                        (byte)Mathf.Lerp(under.a == 0 ? c.g : under.g, c.g, alpha),
                        (byte)Mathf.Lerp(under.a == 0 ? c.b : under.b, c.b, alpha),
                        (byte)Mathf.Min(255f, alpha * 255f + under.a * (1f - alpha)));
                }
        }
    }
}
