using System;
using System.Collections.Generic;
using System.IO;
using RepoModKit;
using UnityEngine;

namespace HelpingFromBehind
{
    /// <summary>A clap synthesised in code. Any clap*.ogg next to the DLL replaces it (picked at random).</summary>
    internal static class ClapSound
    {
        private static AudioClip _synth;
        private static readonly List<AudioClip> Files = new List<AudioClip>();

        internal static void Init(MonoBehaviour host)
        {
            _synth = Synthesize();
            foreach (string path in Directory.GetFiles(Kit.PluginDir, "clap*.ogg"))
                host.StartCoroutine(ModAudio.LoadClip(Path.GetFileName(path), c => { if (c != null) Files.Add(c); }));
        }

        internal static void Play(Vector3 position, float intensity)
        {
            AudioClip clip = Files.Count > 0 ? Files[UnityEngine.Random.Range(0, Files.Count)] : _synth;
            ModAudio.Play(clip, null, position, Plugin.Volume.Value * Mathf.Lerp(0.7f, 1f, intensity),
                Plugin.Range.Value, UnityEngine.Random.Range(0.93f, 1.08f));
        }

        /// <summary>Band-passed noise: three tiny transients a few ms apart, then a short tail.</summary>
        private static AudioClip Synthesize()
        {
            const int rate = 44100;
            var data = new float[(int)(rate * 0.12f)];
            var rng = new System.Random(1234);

            // biquad band-pass around 1.5 kHz
            double w = 2.0 * Math.PI * 1500.0 / rate, alpha = Math.Sin(w) / (2.0 * 0.8);
            double b0 = alpha, a0 = 1.0 + alpha, a1 = -2.0 * Math.Cos(w), a2 = 1.0 - alpha;
            double x1 = 0, x2 = 0, y1 = 0, y2 = 0;
            float peak = 0.001f;

            for (int i = 0; i < data.Length; i++)
            {
                float t = (float)i / rate;
                float env = Burst(t, 0f, 0.0025f) * 0.7f + Burst(t, 0.008f, 0.0025f) * 0.8f + Burst(t, 0.016f, 0.022f);
                double x = (rng.NextDouble() * 2.0 - 1.0) * env;
                double y = (b0 * x - b0 * x2 - a1 * y1 - a2 * y2) / a0;
                x2 = x1; x1 = x; y2 = y1; y1 = y;
                float fade = Mathf.Clamp01((data.Length - 1 - i) / (rate * 0.008f));
                data[i] = (float)(y + x * 0.12) * fade;
                peak = Mathf.Max(peak, Mathf.Abs(data[i]));
            }
            for (int i = 0; i < data.Length; i++) data[i] *= 0.9f / peak;

            AudioClip clip = AudioClip.Create("hfb_clap", data.Length, 1, rate, false);
            clip.SetData(data, 0);
            clip.hideFlags = HideFlags.HideAndDontSave;
            return clip;
        }

        private static float Burst(float t, float start, float decay) =>
            t < start ? 0f : Mathf.Exp(-(t - start) / decay);
    }
}
