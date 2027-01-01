using System;
using System.Collections.Generic;
using RepoModKit;
using UnityEngine;

namespace ChibiClub
{
    /// <summary>Sound ids. They travel over the network, so only ever add at the end.</summary>
    internal enum Snd
    {
        Chirp, Question, Excited, Alarm, Happy, Scared, Death, Splat,
        Hm, Huff, Growl, Rage, Stomp
    }

    /// <summary>
    /// All noises are synthesised here at runtime: squeaks for the chibis, wordless grunts for her.
    /// They play through the game's own Sound system (positional, muffled by walls).
    /// </summary>
    internal static class Sfx
    {
        private const int Rate = 44100;
        private static readonly Dictionary<Snd, AudioClip> Clips = new Dictionary<Snd, AudioClip>();
        private static System.Random _noise = new System.Random(7);

        internal static void Play(Snd id, Vector3 at, float pitch = 1f, Transform follow = null)
        {
            try
            {
                if (!Clips.TryGetValue(id, out AudioClip clip) || clip == null) Clips[id] = clip = Make(id);
                float volume = 0.6f, range = 22f;
                switch (id)
                {
                    case Snd.Chirp: volume = 0.35f; range = 14f; break;
                    case Snd.Alarm: volume = 0.75f; range = 28f; break;
                    case Snd.Death: volume = 0.8f; range = 35f; break;
                    case Snd.Splat: volume = 0.9f; range = 28f; break;
                    case Snd.Rage: volume = 0.9f; range = 45f; break;
                    case Snd.Growl: volume = 0.7f; range = 20f; break;
                    case Snd.Stomp: volume = 0.7f; range = 20f; break;
                }
                ModAudio.Play(clip, follow, at, volume, range, pitch);
            }
            catch (Exception e) { Kit.Warn("sound " + id + " failed: " + e.Message); }
        }

        private static AudioClip Make(Snd id)
        {
            float[] d;
            switch (id)
            {
                case Snd.Chirp: d = Squeak(0.13f, 900f, 1500f, 0f); break;
                case Snd.Question: d = Join(Squeak(0.1f, 800f, 850f, 0f), Silence(0.04f), Squeak(0.2f, 850f, 1700f, 0.02f)); break;
                case Snd.Excited: d = Join(Squeak(0.09f, 1100f, 1800f, 0f), Silence(0.03f), Squeak(0.09f, 1200f, 2000f, 0f), Silence(0.03f), Squeak(0.18f, 1400f, 2200f, 0.05f)); break;
                case Snd.Alarm: d = Join(Squeak(0.14f, 1500f, 2300f, 0.06f), Silence(0.03f), Squeak(0.14f, 1500f, 2300f, 0.06f), Silence(0.03f), Squeak(0.26f, 1700f, 2500f, 0.1f)); break;
                case Snd.Happy: d = Join(Squeak(0.12f, 900f, 1200f, 0.04f), Squeak(0.12f, 1200f, 1500f, 0.04f), Squeak(0.24f, 1500f, 1900f, 0.08f)); break;
                case Snd.Scared: d = Squeak(0.45f, 1900f, 1100f, 0.14f); break;
                case Snd.Death: d = Join(Squeak(0.12f, 1200f, 2600f, 0f), Squeak(0.6f, 2600f, 350f, 0.2f)); break;
                case Snd.Splat: d = Mix(Noise(0.35f, 0.22f, 9f), Thump(0.3f, 140f, 45f)); break;
                case Snd.Hm: d = Voice(0.45f, 270f, 235f, 0.01f, 0.05f, 0.11f); break;
                case Snd.Huff: d = Join(Breath(0.22f), Silence(0.09f), Breath(0.34f)); break;
                case Snd.Growl: d = Voice(0.9f, 105f, 80f, 0.18f, 0.35f, 0.09f); break;
                case Snd.Rage: d = Join(Voice(0.25f, 160f, 240f, 0.04f, 0.2f, 0.16f), Voice(1.1f, 260f, 430f, 0.09f, 0.3f, 0.2f)); break;
                default: d = Thump(0.25f, 110f, 35f); break;
            }
            var clip = AudioClip.Create("chibiclub_" + id, d.Length, 1, Rate, false);
            clip.SetData(d, 0);
            clip.hideFlags = HideFlags.HideAndDontSave;
            return clip;
        }

        private static float Env(int i, int n, float attack = 0.008f, float release = 0.03f)
        {
            float t = i / (float)Rate, left = (n - i) / (float)Rate;
            return Mathf.Clamp01(t / attack) * Mathf.Clamp01(left / release);
        }

        /// <summary>A rubbery sine chirp sweeping from f0 to f1.</summary>
        private static float[] Squeak(float seconds, float f0, float f1, float vibrato)
        {
            int n = (int)(seconds * Rate);
            var d = new float[n];
            double phase = 0;
            for (int i = 0; i < n; i++)
            {
                float u = i / (float)n;
                float f = Mathf.Lerp(f0, f1, u * u) * (1f + vibrato * Mathf.Sin(i / (float)Rate * 2f * Mathf.PI * 28f));
                phase += 2.0 * Math.PI * f / Rate;
                d[i] = (float)(Math.Sin(phase) * 0.7 + Math.Sin(phase * 2) * 0.2 + Math.Sin(phase * 3) * 0.08) * Env(i, n) * 0.6f;
            }
            return d;
        }

        /// <summary>A closed-mouth grunt: a buzzy low tone through a soft filter, with some throat rattle.</summary>
        private static float[] Voice(float seconds, float f0, float f1, float vibrato, float rough, float open)
        {
            int n = (int)(seconds * Rate);
            var d = new float[n];
            double phase = 0;
            float low = 0f;
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)Rate, u = i / (float)n;
                float f = Mathf.Lerp(f0, f1, u) * (1f + vibrato * Mathf.Sin(t * 2f * Mathf.PI * 7f));
                phase += f / Rate;
                float saw = (float)(phase - Math.Floor(phase)) * 2f - 1f;
                float rattle = 1f - rough * (0.5f + 0.5f * Mathf.Sin(t * 2f * Mathf.PI * 31f));
                low += (saw * rattle + (Rand() - 0.5f) * rough - low) * open;
                d[i] = Mathf.Clamp(low * 1.6f, -1f, 1f) * Env(i, n, 0.03f, 0.09f) * 0.7f;
            }
            return d;
        }

        private static float[] Breath(float seconds)
        {
            int n = (int)(seconds * Rate);
            var d = new float[n];
            float low = 0f, lower = 0f;
            for (int i = 0; i < n; i++)
            {
                float w = Rand() * 2f - 1f;
                low += (w - low) * 0.16f;
                lower += (low - lower) * 0.03f;
                d[i] = (low - lower) * Env(i, n, seconds * 0.3f, seconds * 0.6f) * 1.3f;
            }
            return d;
        }

        private static float[] Noise(float seconds, float open, float decay)
        {
            int n = (int)(seconds * Rate);
            var d = new float[n];
            float low = 0f;
            for (int i = 0; i < n; i++)
            {
                low += (Rand() * 2f - 1f - low) * open;
                float wet = 0.6f + 0.4f * Mathf.Sin(i / (float)Rate * 2f * Mathf.PI * 46f);
                d[i] = low * wet * Mathf.Exp(-decay * i / Rate) * Env(i, n) * 1.4f;
            }
            return d;
        }

        private static float[] Thump(float seconds, float f0, float f1)
        {
            int n = (int)(seconds * Rate);
            var d = new float[n];
            double phase = 0;
            for (int i = 0; i < n; i++)
            {
                float u = i / (float)n;
                phase += 2.0 * Math.PI * Mathf.Lerp(f0, f1, u) / Rate;
                d[i] = (float)Math.Sin(phase) * Mathf.Exp(-12f * i / Rate) * Env(i, n) * 0.8f;
            }
            return d;
        }

        private static float Rand() => (float)_noise.NextDouble();
        private static float[] Silence(float seconds) => new float[(int)(seconds * Rate)];

        private static float[] Join(params float[][] parts)
        {
            var all = new List<float>();
            foreach (float[] p in parts) all.AddRange(p);
            return all.ToArray();
        }

        private static float[] Mix(float[] a, float[] b)
        {
            var d = new float[Math.Max(a.Length, b.Length)];
            for (int i = 0; i < d.Length; i++)
                d[i] = Mathf.Clamp((i < a.Length ? a[i] : 0f) + (i < b.Length ? b[i] : 0f), -1f, 1f);
            return d;
        }
    }
}
