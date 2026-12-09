using System.Collections.Generic;
using UnityEngine;

namespace WilsonMod
{
    /// <summary>
    /// Plays positional 3D audio through R.E.P.O.'s own Sound system so it gets distance falloff,
    /// wall low-pass occlusion (AudioLowPassLogic), and the game's live 3D room reverb (ReverbDirector).
    /// Also supports layering an AudioEchoFilter + AudioReverbFilter on the spawned 3D AudioSource
    /// for a pronounced echoing reverb tail in 3D space.
    /// </summary>
    internal static class ModAudio
    {
        private static float _defaultRange = -1f;

        private static float DefaultRange()
        {
            if (_defaultRange > 0f)
                return _defaultRange;

            AudioManager am = AudioManager.instance;
            AudioSource s = am != null && am.AudioDefault != null ? am.AudioDefault.GetComponent<AudioSource>() : null;
            if (s != null && s.maxDistance > 1f)
                _defaultRange = s.maxDistance;
            return _defaultRange > 0f ? _defaultRange : 30f;
        }

        internal static AudioSource PlayEchoReverb(AudioClip clip, Vector3 position, float volume, float range, float pitch = 1f)
        {
            if (clip == null)
                return null;

            AudioSource src = PlayViaGameSound(clip, position, volume, range, pitch);
            if (src == null)
                src = Fallback(clip, position, volume, range, pitch);

            if (src != null)
            {
                try
                {
                    // Full send into R.E.P.O.'s native ReverbDirector 3D mixer + reverb zones.
                    src.reverbZoneMix = Mathf.Clamp(WilsonPlugin.ReverbMix.Value, 0f, 1.1f);
                    src.spatialBlend = 1f;

                    // Add a 3D echo filter directly on this positional AudioSource so
                    // "I'm sorry Wilson!" physically echoes through the map alongside in-game 3D reverb.
                    if (WilsonPlugin.EchoWetMix.Value > 0.01f)
                    {
                        AudioEchoFilter echo = src.gameObject.GetComponent<AudioEchoFilter>() ?? src.gameObject.AddComponent<AudioEchoFilter>();
                        echo.delay = Mathf.Clamp(WilsonPlugin.EchoDelayMs.Value, 10f, 5000f);
                        echo.decayRatio = Mathf.Clamp(WilsonPlugin.EchoDecay.Value, 0.05f, 0.9f);
                        echo.dryMix = 1f;
                        echo.wetMix = Mathf.Clamp01(WilsonPlugin.EchoWetMix.Value);
                    }

                    // Layer subtle in-world cavern/hall reverb filter in addition to ReverbDirector
                    // so even small rooms carry a rich echoing tail.
                    if (WilsonPlugin.ExtraReverbFilter.Value)
                    {
                        AudioReverbFilter rev = src.gameObject.GetComponent<AudioReverbFilter>() ?? src.gameObject.AddComponent<AudioReverbFilter>();
                        rev.reverbPreset = AudioReverbPreset.Hallway;
                        rev.decayTime = 2.4f;
                        rev.reverbLevel = 450f;
                        rev.dryLevel = 0f;
                    }
                }
                catch (System.Exception e)
                {
                    WilsonPlugin.Log.LogWarning("[ModAudio] Could not attach echo/reverb filters: " + e.Message);
                }
            }

            return src;
        }

        private static AudioSource PlayViaGameSound(AudioClip clip, Vector3 position, float volume, float range, float pitch)
        {
            AudioManager am = AudioManager.instance;
            if (am == null)
                return null;

            try
            {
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
                    ReverbMix = Mathf.Clamp(WilsonPlugin.ReverbMix.Value, 0f, 1.1f),
                    FalloffMultiplier = Mathf.Max(0.1f, range / DefaultRange()),
                    OffscreenVolume = 1f,
                    OffscreenFalloff = 1f,
                    LowPassIgnoreColliders = new List<Collider>()
                };

                return sound.Play(position, 1f, 1f, 1f, 1f);
            }
            catch (System.Exception e)
            {
                WilsonPlugin.Log.LogWarning("[ModAudio] Sound.Play failed, using fallback: " + e.Message);
                return null;
            }
        }

        private static AudioSource Fallback(AudioClip clip, Vector3 position, float volume, float range, float pitch)
        {
            var go = new GameObject("WilsonSound_" + clip.name);
            go.transform.position = position;

            AudioSource src = go.AddComponent<AudioSource>();
            src.clip = clip;
            src.volume = volume;
            src.pitch = pitch;
            src.spatialBlend = 1f;
            src.dopplerLevel = 0f;
            src.reverbZoneMix = Mathf.Clamp(WilsonPlugin.ReverbMix.Value, 0f, 1.1f);
            src.rolloffMode = AudioRolloffMode.Logarithmic;
            src.minDistance = Mathf.Max(1.5f, range * 0.08f);
            src.maxDistance = range;

            AudioManager am = AudioManager.instance;
            if (am != null)
            {
                AudioSource def = am.AudioDefault != null ? am.AudioDefault.GetComponent<AudioSource>() : null;
                src.outputAudioMixerGroup = def != null && def.outputAudioMixerGroup != null ? def.outputAudioMixerGroup : am.SoundMasterGroup;
            }

            src.Play();
            Object.Destroy(go, clip.length / Mathf.Max(0.1f, pitch) + 1.5f);
            return src;
        }
    }
}
