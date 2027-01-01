using System.Collections.Generic;
using UnityEngine;

namespace RepoModKit
{
    /// <summary>
    /// Plays a clip through the game's own Sound system, so it behaves like a vanilla sound:
    /// it comes from a point in the world, fades with distance, picks up the level's reverb and
    /// is muffled through walls (AudioLowPassLogic). Falls back to a plain 3D AudioSource on the
    /// game's world mixer group if the game's audio manager is not up yet.
    /// </summary>
    internal static class ModAudio
    {
        private static float _defaultRange = -1f;

        /// <summary>Range (m) of the game's default world sound prefab.</summary>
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

        /// <param name="follow">Transform the sound follows (null = stays at <paramref name="position"/>).</param>
        /// <param name="range">How far away (m) it can still be heard.</param>
        internal static AudioSource Play(AudioClip clip, Transform follow, Vector3 position, float volume, float range, float pitch = 1f, float reverbMix = 1f, bool loop = false)
        {
            if (clip == null)
                return null;

            if (follow != null)
                position = follow.position;

            volume *= Kit.Volume();

            AudioManager am = AudioManager.instance;
            if (am != null)
            {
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
                        ReverbMix = reverbMix,
                        FalloffMultiplier = Mathf.Max(0.05f, range / DefaultRange()),
                        OffscreenVolume = 1f,
                        OffscreenFalloff = 1f,
                        LowPassIgnoreColliders = new List<Collider>()
                    };

                    AudioSource played = follow != null
                        ? sound.Play(follow, 1f, 1f, 1f, 1f)
                        : sound.Play(position, 1f, 1f, 1f, 1f);
                    if (played != null)
                    {
                        played.loop = loop;
                        return played;
                    }
                }
                catch (System.Exception e)
                {
                    Kit.Warn("game Sound.Play failed, using fallback: " + e.Message);
                }
            }

            return Fallback(clip, follow, position, volume, range, pitch, reverbMix, loop);
        }

        private static AudioSource Fallback(AudioClip clip, Transform follow, Vector3 position, float volume, float range, float pitch, float reverbMix, bool loop)
        {
            var go = new GameObject("ModSound_" + clip.name);
            go.transform.position = position;
            if (follow != null)
                go.transform.SetParent(follow, true);

            AudioSource src = go.AddComponent<AudioSource>();
            src.clip = clip;
            src.volume = Mathf.Clamp01(volume);
            src.pitch = pitch;
            src.spatialBlend = 1f;
            src.dopplerLevel = 0f;
            src.reverbZoneMix = reverbMix;
            src.loop = loop;
            src.rolloffMode = AudioRolloffMode.Logarithmic;
            src.minDistance = Mathf.Max(1f, range * 0.08f);
            src.maxDistance = range;

            AudioManager am = AudioManager.instance;
            if (am != null)
            {
                AudioSource def = am.AudioDefault != null ? am.AudioDefault.GetComponent<AudioSource>() : null;
                src.outputAudioMixerGroup = def != null && def.outputAudioMixerGroup != null ? def.outputAudioMixerGroup : am.SoundMasterGroup;
            }

            src.Play();
            if (!loop)
                Object.Destroy(go, clip.length / Mathf.Max(0.1f, pitch) + 0.5f);
            return src;
        }

        /// <summary>
        /// Loads an audio file next to the DLL (start in Awake so the first play isn't late). Calls done(null) and
        /// logs instead of throwing on a missing/bad file. Convert MP3s with `ffmpeg -vn` first: cover art becomes
        /// a video stream and FMOD fails with "Couldn't perform seek operation". No try/catch around yield (CS1626).
        /// </summary>
        internal static System.Collections.IEnumerator LoadClip(string fileName, System.Action<AudioClip> done)
        {
            string path = System.IO.Path.Combine(Kit.PluginDir, fileName);
            if (!System.IO.File.Exists(path)) { Kit.Warn("audio missing: " + fileName); done?.Invoke(null); yield break; }
            string ext = System.IO.Path.GetExtension(path).ToLowerInvariant();
            UnityEngine.AudioType type = ext == ".wav" ? UnityEngine.AudioType.WAV : ext == ".mp3" ? UnityEngine.AudioType.MPEG : UnityEngine.AudioType.OGGVORBIS;
            using (var req = UnityEngine.Networking.UnityWebRequestMultimedia.GetAudioClip(new System.Uri(path).AbsoluteUri, type))
            {
                yield return req.SendWebRequest();
                AudioClip clip = null;
                if (req.result == UnityEngine.Networking.UnityWebRequest.Result.Success)
                    clip = UnityEngine.Networking.DownloadHandlerAudioClip.GetContent(req);
                if (clip == null) Kit.Warn("audio failed: " + fileName + " (" + req.error + ")");
                else { clip.name = System.IO.Path.GetFileNameWithoutExtension(fileName); Kit.Info($"audio '{fileName}': {clip.length:0.00}s"); }
                done?.Invoke(clip);
            }
        }

        /// <summary>Stops a sound started with <see cref="Play"/> early.</summary>
        internal static void Stop(AudioSource source)
        {
            if (source == null)
                return;
            source.Stop();
            Object.Destroy(source.gameObject);
        }
    }
}
