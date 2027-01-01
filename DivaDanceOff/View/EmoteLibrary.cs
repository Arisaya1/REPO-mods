using System;
using System.Collections.Generic;
using System.IO;
using RepoModKit;
using UnityEngine;

namespace DivaDanceOff
{
    /// <summary>A user clip (&lt;name&gt;.emote.json, format in ASSETS.md).</summary>
    internal sealed class EmoteClip
    {
        internal string Name;
        internal float Fps = 30f;
        internal bool Loop = true;
        /// <summary>Ground speed one playback covers, for the walk clip.</summary>
        internal float Speed = 1.2f;
        internal int Frames;
        private readonly Quaternion[][] _rot = new Quaternion[Humanoid.Count][];
        private Vector3[] _hips;

        internal float Length => Frames / Fps;

        internal static EmoteClip Parse(Dictionary<string, object> j, string fallbackName)
        {
            var c = new EmoteClip
            {
                Name = ViewJson.Str(j, "name", fallbackName),
                Fps = Mathf.Clamp(ViewJson.Num(j, "fps", 30f), 1f, 120f),
                Loop = ViewJson.Bool(j, "loop", true),
                Speed = Mathf.Max(0.1f, ViewJson.Num(j, "speed", 1.2f))
            };
            List<object> bones = ViewJson.List(j, "bones"), rot = ViewJson.List(j, "rot");
            if (bones == null || rot == null || bones.Count != rot.Count) throw new Exception("'bones' and 'rot' must be arrays of equal length");
            for (int i = 0; i < bones.Count; i++)
            {
                if (!(rot[i] is float[] f) || f.Length < 4) continue;
                if (!(bones[i] is string name) || !Humanoid.TryParse(name, out HBone bone)) continue;
                var q = new Quaternion[f.Length / 4];
                for (int k = 0; k < q.Length; k++)
                    q[k] = new Quaternion(f[k * 4], f[k * 4 + 1], f[k * 4 + 2], f[k * 4 + 3]).normalized;
                c._rot[(int)bone] = q;
                c.Frames = Mathf.Max(c.Frames, q.Length);
            }
            float[] h = ViewJson.Floats(j, "hips");
            if (h != null && h.Length >= 3)
            {
                c._hips = new Vector3[h.Length / 3];
                for (int k = 0; k < c._hips.Length; k++) c._hips[k] = new Vector3(h[k * 3], h[k * 3 + 1], h[k * 3 + 2]);
            }
            if (c.Frames == 0) throw new Exception("no frames on any known bone");
            return c;
        }

        internal void Sample(float time, bool loop, HumanPose pose)
        {
            float f = Mathf.Max(0f, time) * Fps;
            f = loop ? f % Frames : Mathf.Min(f, Frames - 1);
            int a = Mathf.Min((int)f, Frames - 1);
            int b = loop ? (a + 1) % Frames : Mathf.Min(a + 1, Frames - 1);
            float k = f - a;
            for (int i = 0; i < Humanoid.Count; i++)
            {
                Quaternion[] q = _rot[i];
                if (q != null) pose.Rot[i] = Quaternion.Slerp(q[a % q.Length], q[b % q.Length], k);
                else pose.Rot[i] = i == 0 ? Quaternion.identity : pose.Rot[Humanoid.Parent[i]];   // unlisted bone follows parent
            }
            pose.Hips = _hips != null ? Vector3.Lerp(_hips[a % _hips.Length], _hips[b % _hips.Length], k) : Vector3.zero;
        }
    }

    /// <summary>
    /// The emote list. Ids are indices: user clips sorted by file name, then built-in placeholders while there
    /// are fewer than 25 clips. Every player needs the same files for ids to match.
    /// </summary>
    public static class EmoteLibrary
    {
        private const int GridSize = 25;

        private sealed class Emote
        {
            internal string Name;
            internal float Length;
            internal EmoteClip Clip;
            internal ProceduralEmotes.Def Proc;
            internal AudioClip Sound;
            internal Texture2D Sheet, Icon;
            internal int Cols = 1, Rows = 1, SheetFrames = 1;
            internal float SheetFps = 10f;
        }

        private static readonly List<Emote> Emotes = new List<Emote>();
        private static readonly PoseBuilder Builder = new PoseBuilder();
        private static EmoteClip _idle, _walk, _kill;

        /// <summary>Hash of the emote list; differs between players whose asset files differ.</summary>
        public static string Signature { get; private set; } = "builtin";

        static EmoteLibrary()
        {
            foreach (ProceduralEmotes.Def d in ProceduralEmotes.All) Emotes.Add(FromProcedural(d));
        }

        private static Emote FromProcedural(ProceduralEmotes.Def d) => new Emote { Name = d.Name, Length = d.Length, Proc = d };

        public static int Count => Emotes.Count;

        public static string Name(int id) => Valid(id) ? Emotes[id].Name : "?";

        public static float Length(int id) => Valid(id) ? Emotes[id].Length : 2f;

        public static void Load(string pluginDir)
        {
            ViewFiles.Dir = pluginDir;
            _idle = _walk = _kill = null;
            var user = new List<Emote>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string path in ViewFiles.FindAll("*.emote.json"))
            {
                string file = Path.GetFileName(path);
                if (!seen.Add(file)) continue;
                string stem = file.Substring(0, file.Length - ".emote.json".Length);
                Dictionary<string, object> j = ViewFiles.Json(path);
                if (j == null) continue;
                try
                {
                    EmoteClip clip = EmoteClip.Parse(j, stem);
                    if (stem.StartsWith("_"))
                    {
                        if (stem.Equals("_idle", StringComparison.OrdinalIgnoreCase)) _idle = clip;
                        else if (stem.Equals("_walk", StringComparison.OrdinalIgnoreCase)) _walk = clip;
                        else if (stem.Equals("_kill", StringComparison.OrdinalIgnoreCase)) _kill = clip;
                        continue;
                    }
                    var e = new Emote { Name = clip.Name, Length = Mathf.Max(0.2f, clip.Length), Clip = clip };
                    string stemPath = path.Substring(0, path.Length - ".json".Length);
                    e.Sound = ViewFiles.Wav(stemPath + ".wav");
                    e.Sheet = ViewFiles.Png(stemPath + ".png");
                    e.Icon = ViewFiles.Png(stemPath + ".thumb.png");
                    if (e.Sheet != null)
                    {
                        e.Sheet.wrapMode = TextureWrapMode.Clamp;
                        var pv = j.TryGetValue("preview", out object o) ? o as Dictionary<string, object> : null;
                        e.Cols = Mathf.Max(1, (int)ViewJson.Num(pv, "cols", 1f));
                        e.Rows = Mathf.Max(1, (int)ViewJson.Num(pv, "rows", 1f));
                        e.SheetFrames = Mathf.Clamp((int)ViewJson.Num(pv, "frames", e.Cols * e.Rows), 1, e.Cols * e.Rows);
                        e.SheetFps = Mathf.Max(1f, ViewJson.Num(pv, "fps", 10f));
                    }
                    user.Add(e);
                }
                catch (Exception ex) { Kit.Warn("emote " + file + " skipped: " + ex.Message); }
            }

            Emotes.Clear();
            Emotes.AddRange(user);
            if (user.Count < GridSize)
                for (int i = 0; i < ProceduralEmotes.All.Length && Emotes.Count < ProceduralEmotes.All.Length; i++)
                    Emotes.Add(FromProcedural(ProceduralEmotes.All[i]));

            uint hash = 2166136261u;
            foreach (Emote e in Emotes)
                foreach (char c in e.Name + "|")
                    hash = unchecked((hash ^ c) * 16777619u);
            Signature = Emotes.Count + ":" + hash.ToString("x8");
            Kit.Info($"emotes: {Emotes.Count} ({user.Count} from files), signature {Signature}");
        }

        private static bool Valid(int id) => id >= 0 && id < Emotes.Count;

        internal static AudioClip Sound(int id) => Valid(id) ? Emotes[id].Sound : null;

        /// <summary>Pose of emote `id` at `time` seconds (loops).</summary>
        internal static void Sample(int id, float time, HumanPose pose)
        {
            if (!Valid(id)) { pose.Reset(); return; }
            Emote e = Emotes[id];
            if (e.Clip != null) { e.Clip.Sample(time, e.Clip.Loop, pose); return; }
            Builder.Reset();
            e.Proc.Pose(Builder, Mathf.Repeat(time, e.Length));
            Builder.Build(pose);
        }

        internal static void SampleIdle(float time, HumanPose pose)
        {
            if (_idle != null) { _idle.Sample(time, true, pose); return; }
            Builder.Reset();
            ProceduralEmotes.Idle(Builder, time);
            Builder.Build(pose);
        }

        /// <summary>Stride length of one walk cycle in metres.</summary>
        internal static float WalkStride => _walk != null ? _walk.Speed * _walk.Length : 1.35f;

        internal static void SampleWalk(float phase, float amount, HumanPose pose)
        {
            if (_walk != null) { _walk.Sample(Mathf.Repeat(phase, 1f) * _walk.Length, true, pose); return; }
            Builder.Reset();
            ProceduralEmotes.Walk(Builder, phase, amount);
            Builder.Build(pose);
        }

        internal static float KillLength => _kill != null ? _kill.Length : 1.9f;

        internal static void SampleKill(float time, HumanPose pose)
        {
            if (_kill != null) { _kill.Sample(time, false, pose); return; }
            Builder.Reset();
            ProceduralEmotes.Kill(Builder, time);
            Builder.Build(pose);
        }

        /// <summary>The user's preview sprite sheet for an emote, if there is one.</summary>
        internal static Texture2D Icon(int id) => Valid(id) ? Emotes[id].Icon : null;

        internal static bool Sheet(int id, float time, out Texture tex, out Rect uv)
        {
            tex = null;
            uv = default(Rect);
            if (!Valid(id) || Emotes[id].Sheet == null) return false;
            Emote e = Emotes[id];
            int frame = (int)(Mathf.Max(0f, time) * e.SheetFps) % e.SheetFrames;
            float w = 1f / e.Cols, h = 1f / e.Rows;
            tex = e.Sheet;
            uv = new Rect((frame % e.Cols) * w, 1f - (frame / e.Cols + 1) * h, w, h);   // frame 0 is top-left
            return true;
        }
    }
}
