using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.Networking;

namespace MattMod
{
    public static class ModAudio
    {
        public static AudioClip NiceShotClip { get; private set; }
        public static AudioClip BatCrackClip { get; private set; }
        public static AudioClip RicochetBoingClip { get; private set; }
        public static AudioClip ImpactSlamClip { get; private set; }

        private static bool _loadingStarted;
        private static bool _synthBuilt;

        public static void EnsureInitialized(MonoBehaviour runner, string pluginDir)
        {
            if (!_synthBuilt)
            {
                _synthBuilt = true;
                BatCrackClip = BuildBatCrackClip();
                RicochetBoingClip = BuildRicochetBoingClip();
                ImpactSlamClip = BuildImpactSlamClip();
                Plugin.Log.LogInfo($"[ModAudio] Synthesized SFX clips: BatCrack ({BatCrackClip.length:F2}s), Boing ({RicochetBoingClip.length:F2}s), Slam ({ImpactSlamClip.length:F2}s)");
            }

            if (!_loadingStarted && runner != null)
            {
                _loadingStarted = true;
                string oggPath = Path.Combine(pluginDir, "nice_shot.ogg");
                runner.StartCoroutine(LoadOggCoroutine(oggPath));
            }
        }

        private static IEnumerator LoadOggCoroutine(string path)
        {
            if (!File.Exists(path))
            {
                Plugin.Log.LogError($"[ModAudio] Audio file not found: {path}");
                yield break;
            }

            string uri = new Uri(path).AbsoluteUri;
            using (var req = UnityWebRequestMultimedia.GetAudioClip(uri, AudioType.OGGVORBIS))
            {
                yield return req.SendWebRequest();
                if (req.result != UnityWebRequest.Result.Success)
                {
                    Plugin.Log.LogError($"[ModAudio] Failed loading '{path}': {req.error}");
                    yield break;
                }

                var clip = DownloadHandlerAudioClip.GetContent(req);
                if (clip == null)
                {
                    Plugin.Log.LogError($"[ModAudio] DownloadHandlerAudioClip returned null for '{path}'");
                    yield break;
                }

                clip.name = "Matt_NiceShot";
                clip.hideFlags = HideFlags.HideAndDontSave;
                NiceShotClip = clip;
                Plugin.Log.LogInfo($"[ModAudio] Loaded 'nice_shot.ogg' successfully: duration={clip.length:F2}s, channels={clip.channels}, freq={clip.frequency}");
            }
        }

        public static void PlayPositional(AudioClip clip, Vector3 position, float volume, float rangeMetres, float pitch = 1.0f, Transform follow = null)
        {
            if (clip == null) return;

            try
            {
                var am = AudioManager.instance;
                if (am != null && am.AudioDefault != null)
                {
                    float defaultRange = 18f;
                    var defaultSrc = am.AudioDefault.GetComponent<AudioSource>();
                    if (defaultSrc != null && defaultSrc.maxDistance > 0.1f)
                        defaultRange = defaultSrc.maxDistance;

                    var sound = new Sound
                    {
                        Sounds = new[] { clip },
                        Type = AudioManager.AudioType.Default,
                        Volume = volume,
                        VolumeRandom = 0f,
                        Pitch = pitch,
                        PitchRandom = 0f,
                        SpatialBlend = 1f,
                        Doppler = 0f,
                        ReverbMix = 1f,
                        FalloffMultiplier = Mathf.Clamp(rangeMetres / defaultRange, 0.25f, 4.0f),
                        OffscreenVolume = 1f,
                        OffscreenFalloff = 1f,
                        LowPassIgnoreColliders = new List<Collider>()
                    };

                    if (follow != null)
                        sound.Play(follow, 1f, 1f, 1f, 1f);
                    else
                        sound.Play(position, 1f, 1f, 1f, 1f);
                    return;
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning($"[ModAudio] Native Sound.Play failed, using 3D AudioSource fallback: {ex.Message}");
            }

            PlayFallback3D(clip, position, volume, rangeMetres, pitch);
        }

        private static void PlayFallback3D(AudioClip clip, Vector3 position, float volume, float rangeMetres, float pitch)
        {
            var go = new GameObject("MattMod_AudioFallback");
            go.transform.position = position;
            var src = go.AddComponent<AudioSource>();
            src.clip = clip;
            src.volume = volume;
            src.pitch = pitch;
            src.spatialBlend = 1f;
            src.minDistance = 2f;
            src.maxDistance = Mathf.Max(5f, rangeMetres);
            src.rolloffMode = AudioRolloffMode.Logarithmic;
            if (AudioManager.instance != null && AudioManager.instance.SoundMasterGroup != null)
                src.outputAudioMixerGroup = AudioManager.instance.SoundMasterGroup;
            src.Play();
            UnityEngine.Object.Destroy(go, (clip.length / Mathf.Max(0.1f, Mathf.Abs(pitch))) + 0.25f);
        }

        /// <summary>Crisp wooden baseball bat CRACK + home-run sub-thump.</summary>
        private static AudioClip BuildBatCrackClip()
        {
            const int sr = 44100;
            const float dur = 0.42f;
            int count = (int)(sr * dur);
            float[] data = new float[count];
            var rng = new System.Random(1337);

            for (int i = 0; i < count; i++)
            {
                float t = i / (float)sr;
                float noise = (float)(rng.NextDouble() * 2.0 - 1.0);

                // Sharp wooden crack transient (0 - 30ms)
                float crackEnv = Mathf.Exp(-t * 75f);
                float woodRing = (Mathf.Sin(2f * Mathf.PI * 1680f * t) * 0.55f
                                + Mathf.Sin(2f * Mathf.PI * 2840f * t) * 0.35f
                                + noise * 0.55f) * crackEnv;

                // Punchy bass impact thump (drops 180Hz -> 55Hz)
                float punchFreq = 55f + 135f * Mathf.Exp(-t * 28f);
                float punchEnv = Mathf.Exp(-t * 14f);
                float punch = Mathf.Sin(2f * Mathf.PI * punchFreq * t) * punchEnv * 0.9f;

                // Slight air-launch whoosh tail
                float whooshEnv = Mathf.Clamp01(t / 0.03f) * Mathf.Exp(-t * 9.5f);
                float whoosh = (Mathf.Sin(2f * Mathf.PI * (420f + 350f * t) * t) * 0.2f + noise * 0.12f) * whooshEnv;

                data[i] = Mathf.Clamp((woodRing + punch + whoosh) * 0.95f, -0.98f, 0.98f);
            }

            var clip = AudioClip.Create("Matt_BatCrack", count, 1, sr, false);
            clip.SetData(data, 0);
            clip.hideFlags = HideFlags.HideAndDontSave;
            return clip;
        }

        /// <summary>Comical high-energy pinball/rubber ricochet BOING-THWACK.</summary>
        private static AudioClip BuildRicochetBoingClip()
        {
            const int sr = 44100;
            const float dur = 0.24f;
            int count = (int)(sr * dur);
            float[] data = new float[count];
            var rng = new System.Random(4242);
            float phase = 0f;

            for (int i = 0; i < count; i++)
            {
                float t = i / (float)sr;
                float noise = (float)(rng.NextDouble() * 2.0 - 1.0);

                // Upward springy boing pitch sweep with wobble
                float freq = 220f + 440f * (1f - Mathf.Exp(-t * 22f)) + 35f * Mathf.Sin(2f * Mathf.PI * 38f * t);
                phase += 2f * Mathf.PI * freq / sr;
                float boing = Mathf.Sin(phase) * Mathf.Exp(-t * 13f) * 0.65f;

                // Slap transient
                float slap = noise * Mathf.Exp(-t * 110f) * 0.55f;

                data[i] = Mathf.Clamp(boing + slap, -0.95f, 0.95f);
            }

            var clip = AudioClip.Create("Matt_RicochetBoing", count, 1, sr, false);
            clip.SetData(data, 0);
            clip.hideFlags = HideFlags.HideAndDontSave;
            return clip;
        }

        /// <summary>Heavy bowling-pin / body-slam crunch when slamming into an enemy or teammate.</summary>
        private static AudioClip BuildImpactSlamClip()
        {
            const int sr = 44100;
            const float dur = 0.32f;
            int count = (int)(sr * dur);
            float[] data = new float[count];
            var rng = new System.Random(9001);

            for (int i = 0; i < count; i++)
            {
                float t = i / (float)sr;
                float noise = (float)(rng.NextDouble() * 2.0 - 1.0);

                float sub = Mathf.Sin(2f * Mathf.PI * (48f + 95f * Mathf.Exp(-t * 24f)) * t) * Mathf.Exp(-t * 11f) * 0.9f;
                float crunch = (noise * 0.6f + Mathf.Sin(2f * Mathf.PI * 920f * t) * 0.3f) * Mathf.Exp(-t * 36f);
                data[i] = Mathf.Clamp((sub + crunch) * 0.95f, -0.98f, 0.98f);
            }

            var clip = AudioClip.Create("Matt_ImpactSlam", count, 1, sr, false);
            clip.SetData(data, 0);
            clip.hideFlags = HideFlags.HideAndDontSave;
            return clip;
        }
    }
}
