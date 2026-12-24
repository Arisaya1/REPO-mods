using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using RepoModKit;
using UnityEngine;
using UnityEngine.Networking;

namespace YandereMod
{
    /// <summary>
    /// Her only voice: non-verbal sounds and effects from assets/sfx. "giggle_01.ogg", "giggle_02.ogg" are variants of
    /// "giggle". Every file is optional.
    /// </summary>
    internal static class Voice
    {
        private static readonly Dictionary<string, List<AudioClip>> Bank = new Dictionary<string, List<AudioClip>>();
        private static readonly Dictionary<string, int> Last = new Dictionary<string, int>();
        private static readonly Regex Variant = new Regex(@"^(.*?)_(\d+)$");

        private static readonly string[] Expected =
        {
            "giggle", "hum", "gasp", "sob", "growl", "scream_laugh", "footsteps_skip", "music_box", "count_beep", "heartbeat",
            "knife_swing", "knife_hit", "bonk", "cloth_rip", "splat", "heartbeat_loop", "chase_music_loop", "sparkle", "strike_sting"
        };

        internal static IEnumerator Load()
        {
            string dir = Path.Combine(Kit.PluginDir, "assets", "sfx");
            var files = new List<string>(Directory.Exists(dir) ? Directory.GetFiles(dir, "*.ogg") : new string[0]);
            files.Sort(StringComparer.OrdinalIgnoreCase);
            int ok = 0;
            foreach (string path in files)
            {
                string name = Path.GetFileNameWithoutExtension(path);
                Match m = Variant.Match(name);
                if (m.Success) name = m.Groups[1].Value;
                yield return LoadClip(path, clip =>
                {
                    if (clip == null) return;
                    if (!Bank.TryGetValue(name, out List<AudioClip> list)) Bank[name] = list = new List<AudioClip>();
                    list.Add(clip);
                    ok++;
                });
            }
            var missing = new List<string>();
            foreach (string n in Expected) if (Find(n) == null) missing.Add(n);
            Kit.Info($"sounds loaded: {ok} clips, {Bank.Count} names" + (missing.Count > 0 ? "; missing: " + string.Join(", ", missing) : ""));
        }

        private static IEnumerator LoadClip(string path, Action<AudioClip> done)
        {
            using (UnityWebRequest req = UnityWebRequestMultimedia.GetAudioClip(new Uri(path).AbsoluteUri, AudioType.OGGVORBIS))
            {
                yield return req.SendWebRequest();
                AudioClip clip = null;
                if (req.result == UnityWebRequest.Result.Success) clip = DownloadHandlerAudioClip.GetContent(req);
                if (clip == null) Kit.Warn("audio failed: " + path + " (" + req.error + ")");
                else clip.name = Path.GetFileNameWithoutExtension(path);
                done(clip);
            }
        }

        private static List<AudioClip> Find(string name)
        {
            if (name == null) return null;
            if (Bank.TryGetValue(name, out List<AudioClip> list)) return list;
            // the heartbeat may be delivered under either name
            string other = name == "heartbeat" ? "heartbeat_loop" : name == "heartbeat_loop" ? "heartbeat" : null;
            return other != null && Bank.TryGetValue(other, out list) ? list : null;
        }

        internal static bool Has(string name) => Find(name) != null;

        /// <summary>A variant of this sound, never the same one twice running. -1 when there is none.</summary>
        internal static int Pick(string name)
        {
            List<AudioClip> list = Find(name);
            if (list == null) return -1;
            int i = UnityEngine.Random.Range(0, list.Count);
            if (list.Count > 1 && Last.TryGetValue(name, out int prev) && i == prev)
                i = (i + 1 + UnityEngine.Random.Range(0, list.Count - 1)) % list.Count;
            Last[name] = i;
            return i;
        }

        internal static AudioClip Clip(string name, int variant = -1)
        {
            List<AudioClip> list = Find(name);
            if (list == null) return null;
            return list[variant >= 0 ? variant % list.Count : 0];
        }

        /// <summary>Plays on this client only. `variant` from <see cref="Pick"/> keeps clients in step.</summary>
        internal static void PlaySfx(string name, Transform follow, Vector3 position, float volume = 1f, float range = 25f, int variant = -1)
        {
            AudioClip c = Clip(name, variant >= 0 ? variant : Pick(name));
            if (c != null) ModAudio.Play(c, follow, position, volume, range);
        }
    }
}
