using System;
using UnityEngine;

namespace PoopMod
{
    // Tiny runtime sound synthesiser so the mod has sound effects without shipping extra files.
    internal static class Synth
    {
        private const int SR = 44100;
        private static readonly System.Random Rng = new System.Random(1337);

        private static float Noise() { return (float)(Rng.NextDouble() * 2.0 - 1.0); }
        private static float Env(float t, float attack, float decay) { return Mathf.Clamp01(t / attack) * Mathf.Exp(-t * decay); }
        private static float Sin(float hz, float t) { return Mathf.Sin(2f * Mathf.PI * hz * t); }
        // phase of an exponentially falling/rising frequency sweep: f(t) = f0 * exp(-k t)
        private static float Chirp(float f0, float k, float t) { return Mathf.Sin(2f * Mathf.PI * f0 / k * (1f - Mathf.Exp(-k * t))); }

        private static AudioClip Make(string name, float dur, Func<float, float> f)
        {
            int n = Mathf.CeilToInt(dur * SR);
            var data = new float[n];
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)SR;
                float v = f(t);
                // short fade at the very end to avoid clicks
                float tail = Mathf.Clamp01((dur - t) / 0.01f);
                data[i] = Mathf.Clamp(v * tail, -1f, 1f);
            }
            var clip = AudioClip.Create(name, n, 1, SR, false);
            clip.SetData(data, 0);
            return clip;
        }

        // wet little "plop" of the nugget dropping out
        public static AudioClip Plop()
        {
            return Make("poop_plop", 0.28f, t =>
                0.85f * Chirp(620f, 16f, t) * Env(t, 0.004f, 13f)
                + 0.25f * Noise() * Env(t, 0.002f, 70f));
        }

        // gold clinking on the floor
        public static AudioClip Clink()
        {
            return Make("poop_clink", 0.5f, t =>
                0.30f * Sin(3100f, t) * Mathf.Exp(-t * 10f)
                + 0.22f * Sin(4650f, t) * Mathf.Exp(-t * 15f)
                + 0.16f * Sin(6130f, t) * Mathf.Exp(-t * 22f));
        }

        // something inside the robot goes wrong
        public static AudioClip Rupture()
        {
            float lp = 0f;
            return Make("poop_rupture", 1.1f, t =>
            {
                float thump = Sin(62f + 40f * Mathf.Exp(-t * 18f), t) * Mathf.Exp(-t * 7f) * 0.9f;
                float crack = Noise() * Mathf.Exp(-t * 38f) * 0.7f;
                float ring = Sin(780f, t) * Mathf.Exp(-t * 8f) * 0.22f + Sin(1170f, t) * Mathf.Exp(-t * 11f) * 0.14f;
                lp += (Noise() - lp) * 0.12f;
                float hiss = lp * Mathf.Clamp01((t - 0.08f) / 0.1f) * Mathf.Exp(-(t - 0.08f) * 2.6f) * 1.1f;
                return thump + crack + ring + hiss;
            });
        }

        // oil drip
        public static AudioClip Drip()
        {
            return Make("poop_drip", 0.18f, t => 0.55f * Chirp(1500f, 28f, t) * Env(t, 0.002f, 26f));
        }

        // damage tick: short electrical zap
        public static AudioClip Zap()
        {
            return Make("poop_zap", 0.24f, t =>
            {
                float buzz = Mathf.Sign(Sin(97f, t)) * 0.28f;
                float crackle = (Noise() > 0.55f ? Noise() : 0f) * 0.9f;
                float ping = Sin(2700f - 1500f * t, t) * 0.22f;
                return (buzz + crackle + ping) * Mathf.Exp(-t * 13f);
            });
        }

        // bandage locator beep
        public static AudioClip Beep()
        {
            return Make("poop_beep", 0.3f, t =>
            {
                float p1 = (t < 0.07f) ? 1f : 0f;
                float p2 = (t > 0.13f && t < 0.2f) ? 1f : 0f;
                return 0.45f * Sin(1320f, t) * (p1 + p2) * (0.5f + 0.5f * Mathf.Cos((t % 0.13f) * 20f));
            });
        }

        // velcro rip + happy chime
        public static AudioClip Patch()
        {
            float lp = 0f;
            return Make("poop_patch", 1.0f, t =>
            {
                lp += (Noise() - lp) * 0.35f;
                float rip = lp * (0.5f + 0.5f * Sin(95f, t)) * (t < 0.24f ? Mathf.Clamp01(t / 0.01f) * (1f - t / 0.24f) : 0f) * 1.2f;
                float chime = 0f;
                float[] hz = { 784f, 988f, 1319f };
                for (int i = 0; i < 3; i++)
                {
                    float ts = 0.26f + i * 0.1f;
                    if (t >= ts) chime += Sin(hz[i], t) * Mathf.Exp(-(t - ts) * 7f) * 0.3f;
                }
                return rip + chime;
            });
        }

        // fallback fart if the supplied clips are missing
        public static AudioClip Fart()
        {
            return Make("poop_fart", 0.8f, t =>
            {
                float hz = 78f + 28f * Mathf.Sin(t * 31f) - 22f * t;
                float saw = ((t * hz) % 1f) * 2f - 1f;
                float flutter = 0.55f + 0.45f * Sin(37f, t);
                return (saw * 0.6f + Noise() * 0.18f) * flutter * Env(t, 0.03f, 2.2f);
            });
        }
    }
}
