using RepoModKit;
using UnityEngine;

namespace LimbLoss
{
    /// <summary>
    /// Bottom-right line-art body, like a car's "door open" display: outline of the player,
    /// missing parts filled and pulsing red. Shown only while you are missing something.
    /// </summary>
    internal static class Hud
    {
        private const int W = 160, H = 220;           // texture/design size in pixels (y down)
        private static readonly int[] Parts = { Rules.Torso, Rules.ArmL, Rules.ArmR, Rules.LegL, Rules.LegR };

        private static Texture2D _headLine, _headFill;
        private static readonly Texture2D[] _line = new Texture2D[5], _fill = new Texture2D[5];
        private static bool _built, _failed;
        private static float _alpha;
        private static int _lastMissing;

        private delegate float Sdf(float x, float y);

        // ---- shapes, design coords (y down). Left arm/leg drawn on the left, as seen from behind.
        private static float Head(float x, float y) => Mathf.Min(
            Box(x, y, 80, 48, 38, 32, 15),
            999f);
        private static float Eyes(float x, float y) => Mathf.Min(Circle(x, y, 66, 46, 8), Circle(x, y, 94, 46, 8));
        private static float Torso(float x, float y) => Box(x, y, 80, 118, 25, 30, 13);
        private static float ArmL(float x, float y) => Capsule(x, y, 44, 99, 31, 146, 8);
        private static float ArmR(float x, float y) => Capsule(x, y, 116, 99, 129, 146, 8);
        private static float LegL(float x, float y) => Capsule(x, y, 69, 162, 67, 204, 9);
        private static float LegR(float x, float y) => Capsule(x, y, 91, 162, 93, 204, 9);

        private static Sdf ShapeOf(int part)
        {
            switch (part)
            {
                case Rules.Torso: return Torso;
                case Rules.ArmL: return ArmL;
                case Rules.ArmR: return ArmR;
                case Rules.LegL: return LegL;
                default: return LegR;
            }
        }

        private static float Box(float x, float y, float cx, float cy, float hx, float hy, float r)
        {
            float qx = Mathf.Abs(x - cx) - hx + r, qy = Mathf.Abs(y - cy) - hy + r;
            float outside = new Vector2(Mathf.Max(qx, 0f), Mathf.Max(qy, 0f)).magnitude;
            return outside + Mathf.Min(Mathf.Max(qx, qy), 0f) - r;
        }

        private static float Circle(float x, float y, float cx, float cy, float r) =>
            new Vector2(x - cx, y - cy).magnitude - r;

        private static float Capsule(float x, float y, float ax, float ay, float bx, float by, float r)
        {
            var p = new Vector2(x - ax, y - ay);
            var ba = new Vector2(bx - ax, by - ay);
            float h = Mathf.Clamp01(Vector2.Dot(p, ba) / Vector2.Dot(ba, ba));
            return (p - ba * h).magnitude - r;
        }

        // ---- texture baking
        private static Texture2D Bake(Sdf f, bool fill)
        {
            var t = new Texture2D(W, H, TextureFormat.RGBA32, false) { filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
            var px = new Color32[W * H];
            for (int y = 0; y < H; y++)
                for (int x = 0; x < W; x++)
                {
                    float d = f(x + 0.5f, (H - 1 - y) + 0.5f);   // texture rows go bottom-up
                    float a = fill
                        ? Mathf.Clamp01(0.5f - d)                  // solid inside, 1px soft edge
                        : Mathf.Clamp01(1.6f - Mathf.Abs(d));      // ~3px line on the edge
                    px[y * W + x] = new Color32(255, 255, 255, (byte)(a * 255f));
                }
            t.SetPixels32(px);
            t.Apply(false, true);
            return t;
        }

        private static void Build()
        {
            _built = true;
            try
            {
                _headLine = Bake((x, y) => Mathf.Min(Mathf.Abs(Head(x, y)), Mathf.Abs(Eyes(x, y))), false);
                _headFill = Bake(Head, true);
                for (int i = 0; i < Parts.Length; i++)
                {
                    _line[i] = Bake(ShapeOf(Parts[i]), false);
                    _fill[i] = Bake(ShapeOf(Parts[i]), true);
                }
                Kit.Info("limb HUD textures built");
            }
            catch (System.Exception e) { _failed = true; Kit.Error("limb HUD build failed: " + e); }
        }

        internal static void Draw()
        {
            if (Event.current == null || Event.current.type != EventType.Repaint) return;
            int missing = 0;
            bool show = LevelState.Playable() && PlayerAvatar.instance != null && !PlayerAvatar.instance.isDisabled;
            if (show) missing = Rules.Missing(State.Of(State.LocalId()));
            if (missing != 0) _lastMissing = missing;

            float target = show && missing != 0 ? 1f : 0f;
            _alpha = Mathf.MoveTowards(_alpha, target, Time.unscaledDeltaTime * 4f);
            if (_alpha <= 0.001f) return;
            if (!_built) Build();
            if (_failed) return;

            int shown = missing != 0 ? missing : _lastMissing;   // keep the picture while fading out
            float scale = Mathf.Clamp(Screen.height / 1080f, 0.6f, 2f) * 0.85f;
            float w = W * scale, h = H * scale;
            float margin = 34f * scale;
            var rect = new Rect(Screen.width - w - margin, Screen.height - h - margin * 1.4f, w, h);

            Color old = GUI.color;
            float pulse = 0.55f + 0.45f * Mathf.Sin(Time.unscaledTime * 6f);
            var lineCol = new Color(0.86f, 0.9f, 0.92f);
            var red = new Color(1f, 0.16f, 0.12f);
            var shadow = new Rect(rect.x + 2f * scale, rect.y + 2f * scale, w, h);

            // faint dark body so the line art reads on bright rooms
            GUI.color = new Color(0f, 0f, 0f, 0.35f * _alpha);
            GUI.DrawTexture(rect, _headFill);
            for (int i = 0; i < Parts.Length; i++) if ((shown & Parts[i]) == 0) GUI.DrawTexture(rect, _fill[i]);

            // missing parts: glowing red fill
            for (int i = 0; i < Parts.Length; i++)
            {
                if ((shown & Parts[i]) == 0) continue;
                GUI.color = new Color(red.r, red.g, red.b, (0.35f + 0.5f * pulse) * _alpha);
                GUI.DrawTexture(rect, _fill[i]);
            }

            // outlines: drop shadow, then white (attached) or red (missing)
            GUI.color = new Color(0f, 0f, 0f, 0.6f * _alpha);
            GUI.DrawTexture(shadow, _headLine);
            for (int i = 0; i < Parts.Length; i++) GUI.DrawTexture(shadow, _line[i]);
            GUI.color = new Color(lineCol.r, lineCol.g, lineCol.b, 0.9f * _alpha);
            GUI.DrawTexture(rect, _headLine);
            for (int i = 0; i < Parts.Length; i++)
            {
                bool gone = (shown & Parts[i]) != 0;
                GUI.color = gone ? new Color(1f, 0.3f + 0.3f * pulse, 0.25f, _alpha) : new Color(lineCol.r, lineCol.g, lineCol.b, 0.9f * _alpha);
                GUI.DrawTexture(rect, _line[i]);
            }
            GUI.color = old;
        }
    }
}
