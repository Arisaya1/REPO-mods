using System;
using System.Collections.Generic;
using UnityEngine;

namespace ChibiClub
{
    // <name>_skin.json as written by tools/convert.py: game space (metres, +Y up, +Z forward),
    // bone rest rotations identity, triangle winding already right. Nothing here calls into the engine,
    // so the file and the mixer can be checked outside the game.
#pragma warning disable CS0649 // filled from JSON
    internal sealed class SkinJson
    {
        public int version;
        public BoneJson[] bones;
        public float[] v, n, uv, bw;
        public int[] bi;
        public SubMeshJson[] submeshes;
        public ShapeJson[] shapes;
        public ClipJson[] clips;
    }
    internal sealed class BoneJson { public string name; public int parent; public float[] pos; }
    internal sealed class SubMeshJson { public string tex; public float[] color; public bool eye; public int[] tri; }
    internal sealed class ShapeJson { public string name; public int[] i; public float[] d; }
    internal sealed class ClipJson { public string name; public float fps, speed; public bool loop; public Dictionary<string, float[]> rot; public float[] pos; }
#pragma warning restore CS0649

    internal sealed class SubMesh
    {
        internal string Texture;   // file name beside the json, "" = plain colour
        internal Color Color;
        internal bool Eye;         // an iris: swapped for a glowing material
        internal int[] Triangles;
    }

    internal sealed class Shape
    {
        internal string Name;
        internal int[] Index;      // vertices that move
        internal Vector3[] Delta;
    }

    /// <summary>Local rotation of every bone plus where the hips (the root bone) are.</summary>
    internal sealed class SkinPose
    {
        internal readonly Quaternion[] Rot;
        internal Vector3 Hips;

        internal SkinPose(int bones, Vector3 rest)
        {
            Rot = new Quaternion[bones];
            for (int i = 0; i < bones; i++) Rot[i] = Quaternion.identity;
            Hips = rest;
        }

        internal void CopyFrom(SkinPose other)
        {
            Array.Copy(other.Rot, Rot, Rot.Length);
            Hips = other.Hips;
        }
    }

    internal sealed class SkinClip
    {
        internal string Name;
        internal float Fps, Speed;          // gaits: the ground speed (m/s at scale 1) the feet were made for
        internal bool Loop;
        internal int Frames;
        internal Quaternion[][] Rot;        // [bone][frame], null = at rest
        internal Vector3[] Hips;

        internal float Length => Loop ? Frames / Fps : Math.Max(1, Frames - 1) / Fps;

        internal void Sample(float time, SkinPose into)
        {
            float f = time * Fps;
            int a, b;
            if (Loop)
            {
                f %= Frames;
                if (f < 0f) f += Frames;
                a = Math.Min((int)f, Frames - 1);
                b = (a + 1) % Frames;
            }
            else
            {
                f = Mathf.Clamp(f, 0f, Frames - 1);
                a = (int)f;
                b = Math.Min(a + 1, Frames - 1);
            }
            float t = Mathf.Clamp01(f - a);
            for (int i = 0; i < into.Rot.Length; i++)
                into.Rot[i] = Rot[i] == null ? Quaternion.identity : Turn.Blend(Rot[i][a], Rot[i][b], t);
            into.Hips = Vector3.Lerp(Hips[a], Hips[b], t);
        }
    }

    /// <summary>The quaternion operations Unity only offers inside the engine.</summary>
    internal static class Turn
    {
        internal static Quaternion Normalize(Quaternion q)
        {
            float m = (float)Math.Sqrt(q.x * q.x + q.y * q.y + q.z * q.z + q.w * q.w);
            return m < 1e-6f ? Quaternion.identity : new Quaternion(q.x / m, q.y / m, q.z / m, q.w / m);
        }

        /// <summary>Shortest-way blend (normalised lerp: the steps here are small).</summary>
        internal static Quaternion Blend(Quaternion a, Quaternion b, float t)
        {
            float s = a.x * b.x + a.y * b.y + a.z * b.z + a.w * b.w < 0f ? -t : t;
            float u = 1f - t;
            return Normalize(new Quaternion(a.x * u + b.x * s, a.y * u + b.y * s, a.z * u + b.z * s, a.w * u + b.w * s));
        }

        internal static Quaternion Around(Vector3 axis, float degrees)
        {
            double half = degrees * Math.PI / 360.0;
            float s = (float)Math.Sin(half);
            return new Quaternion(axis.x * s, axis.y * s, axis.z * s, (float)Math.Cos(half));
        }
    }

    internal sealed class SkinData
    {
        internal string[] Names;
        internal int[] Parents;
        internal Vector3[] Local, Model;    // rest position: relative to the parent / to the model origin
        internal Vector3[] Vertices, Normals;
        internal Vector2[] Uv;
        internal BoneWeight[] Weights;
        internal SubMesh[] Subs;
        internal Shape[] Shapes;
        internal readonly Dictionary<string, SkinClip> Clips = new Dictionary<string, SkinClip>();
        private readonly Dictionary<string, int> _bones = new Dictionary<string, int>();

        internal int Bone(string name) => _bones.TryGetValue(name, out int i) ? i : -1;

        internal SkinClip Clip(string name) => name != null && Clips.TryGetValue(name, out SkinClip c) ? c : null;

        /// <summary>The bone and everything hanging from it.</summary>
        internal bool[] Under(string bone)
        {
            var mask = new bool[Names.Length];
            int top = Bone(bone);
            for (int i = 0; i < mask.Length; i++) mask[i] = i == top || (Parents[i] >= 0 && mask[Parents[i]]);
            return mask;
        }

        private static Vector3 V3(float[] a, int i) => new Vector3(a[i], a[i + 1], a[i + 2]);

        private static void Need(bool ok, string what)
        {
            if (!ok) throw new Exception("bad skin file: " + what);
        }

        internal static SkinData Parse(string json)
        {
            SkinJson j = Newtonsoft.Json.JsonConvert.DeserializeObject<SkinJson>(json);
            Need(j != null && j.version == 1, "version is not 1");
            Need(j.bones != null && j.bones.Length > 0, "no bones");
            Need(j.v != null && j.v.Length >= 9 && j.v.Length % 3 == 0, "no vertices");
            int count = j.v.Length / 3, bones = j.bones.Length;
            Need(j.n != null && j.n.Length == count * 3, "normals do not match the vertices");
            Need(j.uv != null && j.uv.Length == count * 2, "uvs do not match the vertices");
            Need(j.bi != null && j.bw != null && j.bi.Length == count * 4 && j.bw.Length == count * 4, "weights do not match the vertices");
            Need(j.submeshes != null && j.submeshes.Length > 0, "no submeshes");

            var d = new SkinData
            {
                Names = new string[bones], Parents = new int[bones], Local = new Vector3[bones], Model = new Vector3[bones],
                Vertices = new Vector3[count], Normals = new Vector3[count], Uv = new Vector2[count], Weights = new BoneWeight[count],
            };
            for (int i = 0; i < bones; i++)
            {
                BoneJson b = j.bones[i];
                Need(b.parent < i && (b.parent >= 0 || i == 0), "bones must have one root and list parents first");
                d.Names[i] = b.name;
                d.Parents[i] = b.parent;
                d.Local[i] = V3(b.pos, 0);
                d.Model[i] = b.parent < 0 ? d.Local[i] : d.Model[b.parent] + d.Local[i];
                d._bones[b.name] = i;
            }
            for (int i = 0; i < count; i++)
            {
                d.Vertices[i] = V3(j.v, i * 3);
                d.Normals[i] = V3(j.n, i * 3);
                d.Uv[i] = new Vector2(j.uv[i * 2], j.uv[i * 2 + 1]);
                for (int k = 0; k < 4; k++) Need(j.bi[i * 4 + k] >= 0 && j.bi[i * 4 + k] < bones, "weight on a missing bone");
                d.Weights[i] = new BoneWeight
                {
                    boneIndex0 = j.bi[i * 4], boneIndex1 = j.bi[i * 4 + 1], boneIndex2 = j.bi[i * 4 + 2], boneIndex3 = j.bi[i * 4 + 3],
                    weight0 = j.bw[i * 4], weight1 = j.bw[i * 4 + 1], weight2 = j.bw[i * 4 + 2], weight3 = j.bw[i * 4 + 3],
                };
            }
            d.Subs = new SubMesh[j.submeshes.Length];
            for (int s = 0; s < d.Subs.Length; s++)
            {
                SubMeshJson m = j.submeshes[s];
                Need(m.tri != null && m.tri.Length % 3 == 0, "submesh without triangles");
                foreach (int t in m.tri) Need(t >= 0 && t < count, "triangle index out of range");
                d.Subs[s] = new SubMesh
                {
                    Texture = m.tex ?? "", Eye = m.eye, Triangles = m.tri,
                    Color = m.color != null && m.color.Length >= 3 ? new Color(m.color[0], m.color[1], m.color[2], 1f) : Color.white,
                };
            }
            var shapes = new List<Shape>();
            foreach (ShapeJson s in j.shapes ?? new ShapeJson[0])
            {
                Need(s.i != null && s.d != null && s.d.Length == s.i.Length * 3, "shape '" + s.name + "' is inconsistent");
                var shape = new Shape { Name = s.name, Index = s.i, Delta = new Vector3[s.i.Length] };
                for (int i = 0; i < s.i.Length; i++)
                {
                    Need(s.i[i] >= 0 && s.i[i] < count, "shape vertex out of range");
                    shape.Delta[i] = V3(s.d, i * 3);
                }
                shapes.Add(shape);
            }
            d.Shapes = shapes.ToArray();

            foreach (ClipJson c in j.clips ?? new ClipJson[0])
            {
                Need(c.pos != null && c.pos.Length >= 3 && c.fps > 0f, "clip '" + c.name + "' has no frames");
                int frames = c.pos.Length / 3;
                var clip = new SkinClip
                {
                    Name = c.name, Fps = c.fps, Speed = c.speed, Loop = c.loop, Frames = frames,
                    Rot = new Quaternion[bones][], Hips = new Vector3[frames],
                };
                for (int f = 0; f < frames; f++) clip.Hips[f] = V3(c.pos, f * 3);
                foreach (KeyValuePair<string, float[]> kv in c.rot ?? new Dictionary<string, float[]>())
                {
                    int bone = d.Bone(kv.Key);
                    Need(bone >= 0 && kv.Value != null && kv.Value.Length == frames * 4, "clip '" + c.name + "' bone '" + kv.Key + "' is inconsistent");
                    var q = new Quaternion[frames];
                    for (int f = 0; f < frames; f++)
                        q[f] = Turn.Normalize(new Quaternion(kv.Value[f * 4], kv.Value[f * 4 + 1], kv.Value[f * 4 + 2], kv.Value[f * 4 + 3]));
                    clip.Rot[bone] = q;
                }
                d.Clips[c.name] = clip;
            }
            return d;
        }
    }
}
