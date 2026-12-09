using UnityEngine;

namespace CondomMod
{
    /// <summary>Built-in sounds, generated at startup so the mod needs no audio files.</summary>
    internal static class SynthAudio
    {
        private const int Rate = 44100;

        private static AudioClip Make(string name, float[] data)
        {
            // Normalise to a safe peak.
            float peak = 0.0001f;
            for (int i = 0; i < data.Length; i++)
                peak = Mathf.Max(peak, Mathf.Abs(data[i]));
            float gain = 0.9f / peak;
            for (int i = 0; i < data.Length; i++)
                data[i] *= gain;

            AudioClip clip = AudioClip.Create(name, data.Length, 1, Rate, false);
            clip.SetData(data, 0);
            return clip;
        }

        /// <summary>Stretched-rubber squeak: a wobbly upward sweep with buzzy harmonics.</summary>
        internal static AudioClip Squeak(string name, float pitch)
        {
            var rnd = new System.Random(name.GetHashCode());
            int n = (int)(Rate * 0.42f);
            var d = new float[n];
            double phase = 0;
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)Rate;
                float u = t / 0.42f;
                float f = pitch * (380f + 520f * Mathf.Sin(u * Mathf.PI * 0.9f)) * (1f + 0.04f * Mathf.Sin(t * 2f * Mathf.PI * 23f));
                phase += 2.0 * Mathf.PI * f / Rate;
                float s = (float)(System.Math.Sin(phase) + 0.45 * System.Math.Sin(2 * phase) + 0.25 * System.Math.Sin(3 * phase + 0.4));
                // rubbery buzz
                s += 0.15f * (float)(rnd.NextDouble() * 2 - 1);
                float env = Mathf.Clamp01(u * 12f) * Mathf.Pow(1f - u, 1.4f);
                d[i] = s * env;
            }
            return Make(name, d);
        }

        /// <summary>Balloon pop: sharp crack + low thump.</summary>
        internal static AudioClip Pop(string name)
        {
            var rnd = new System.Random(7);
            int n = (int)(Rate * 0.7f);
            var d = new float[n];
            float lp = 0f;
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)Rate;
                float noise = (float)(rnd.NextDouble() * 2 - 1);
                lp += (noise - lp) * 0.35f;
                float crack = noise * Mathf.Exp(-t * 90f) * 1.2f + lp * Mathf.Exp(-t * 18f) * 0.8f;
                float thump = Mathf.Sin(2f * Mathf.PI * (70f + 60f * Mathf.Exp(-t * 25f)) * t) * Mathf.Exp(-t * 9f) * 0.9f;
                d[i] = crack + thump;
            }
            return Make(name, d);
        }

        /// <summary>Wet splash: low-passed noise in a few gloopy bursts.</summary>
        internal static AudioClip Splat(string name)
        {
            var rnd = new System.Random(11);
            int n = (int)(Rate * 1.1f);
            var d = new float[n];
            float lp1 = 0f, lp2 = 0f;
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)Rate;
                float noise = (float)(rnd.NextDouble() * 2 - 1);
                lp1 += (noise - lp1) * 0.12f;
                lp2 += (lp1 - lp2) * 0.12f;
                float env = Mathf.Exp(-t * 4.5f) * (0.6f + 0.4f * Mathf.Abs(Mathf.Sin(t * 2f * Mathf.PI * 7f)));
                float gloop = Mathf.Sin(2f * Mathf.PI * (180f - 90f * t) * t) * Mathf.Exp(-t * 6f) * 0.25f;
                d[i] = lp2 * 4f * env + gloop;
            }
            return Make(name, d);
        }

        /// <summary>Short sticky footstep when walking into goo.</summary>
        internal static AudioClip Squelch(string name)
        {
            var rnd = new System.Random(23);
            int n = (int)(Rate * 0.35f);
            var d = new float[n];
            float lp = 0f;
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)Rate;
                float noise = (float)(rnd.NextDouble() * 2 - 1);
                lp += (noise - lp) * 0.2f;
                float bubble = Mathf.Sin(2f * Mathf.PI * (260f + 400f * t) * t) * 0.4f;
                float env = Mathf.Clamp01(t * 60f) * Mathf.Exp(-t * 11f);
                d[i] = (lp * 2.5f + bubble) * env;
            }
            return Make(name, d);
        }

        /// <summary>Over-inflating: rising rubber strain and hiss, building up to the pop.</summary>
        internal static AudioClip Swell(string name, float seconds)
        {
            var rnd = new System.Random(5);
            int n = (int)(Rate * seconds);
            var d = new float[n];
            double phase = 0;
            float hp = 0f, last = 0f;
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)Rate;
                float u = t / seconds;
                float f = 220f + 900f * u * u;
                f *= 1f + 0.06f * Mathf.Sin(t * 2f * Mathf.PI * (8f + 20f * u));
                phase += 2.0 * Mathf.PI * f / Rate;
                float tone = (float)(System.Math.Sin(phase) + 0.5 * System.Math.Sin(2 * phase));
                float noise = (float)(rnd.NextDouble() * 2 - 1);
                hp = 0.9f * (hp + noise - last);
                last = noise;
                d[i] = (tone * 0.7f + hp * 0.35f * u) * Mathf.Clamp01(u * 4f) * (0.4f + 0.6f * u);
            }
            return Make(name, d);
        }
    }
}
