using System;
using System.Collections.Generic;
using UnityEngine;

namespace YandereMod
{
    // yumi_skin.json as written by the Blender exporter (SPEC_V3.md): Unity space, rest rotations identity.
#pragma warning disable CS0649 // filled from JSON
    internal sealed class SkinJson { public int version; public BoneJson[] bones; public MeshJson[] meshes; public ClipJson[] clips; }
    internal sealed class BoneJson { public string name; public int parent; public float[] pos; }
    internal sealed class MeshJson { public string name; public float[] v, n, uv; public int[] tri, bi; public float[] bw; }
    internal sealed class ClipJson { public string name; public float fps, speed; public bool loop; public Dictionary<string, float[]> rot; public float[] rootPos; }
#pragma warning restore CS0649

    internal sealed class SkinBone
    {
        internal string Name;
        internal int Parent;
        internal Vector3 Local, Model;   // rest position relative to the parent / to the model origin
    }

    internal sealed class SkinMesh
    {
        internal string Name;
        internal Vector3[] Vertices, Normals;   // Normals null if the file has none
        internal Vector2[] Uv;
        internal int[] Triangles;
        internal BoneWeight[] Weights;
    }

    /// <summary>Local rotation of every bone plus the Root bone's local position.</summary>
    internal sealed class AnimPose
    {
        internal readonly Quaternion[] Rot;
        internal Vector3 Root;

        internal AnimPose(int bones)
        {
            Rot = new Quaternion[bones];
            for (int i = 0; i < bones; i++) Rot[i] = Quaternion.identity;
        }

        internal void CopyFrom(AnimPose other)
        {
            Array.Copy(other.Rot, Rot, Rot.Length);
            Root = other.Root;
        }

        /// <summary>Move this pose towards `other` by weight w, only for bones in `mask` (null = all).</summary>
        internal void Blend(AnimPose other, float w, bool[] mask = null)
        {
            if (w <= 0f) return;
            for (int i = 0; i < Rot.Length; i++)
                if (mask == null || mask[i]) Rot[i] = AnimMath.Slerp(Rot[i], other.Rot[i], w);
            if (mask == null || mask[0]) Root = Vector3.Lerp(Root, other.Root, Mathf.Clamp01(w));
        }
    }

    internal sealed class AnimClip
    {
        internal string Name;
        internal float Fps = 30f;
        internal float Speed;                // gaits: ground speed in m/s the clip was made for, 0 if not given
        internal bool Loop;
        internal int Frames;                 // distinct frames (a loop's repeated end frame is not counted)
        internal Quaternion[][] Rot;         // [bone][frame], null = rest
        internal Vector3[] Root;             // Root bone local position per frame, null = rest

        internal float Length => Loop ? Frames / Fps : Mathf.Max(1, Frames - 1) / Fps;

        internal void Sample(float time, Vector3 rootRest, AnimPose into)
        {
            float f = time * Fps;
            int i0, i1;
            float t;
            if (Loop)
            {
                f %= Frames;
                if (f < 0f) f += Frames;
                i0 = Mathf.Min((int)f, Frames - 1);
                i1 = (i0 + 1) % Frames;
            }
            else
            {
                f = Mathf.Clamp(f, 0f, Frames - 1);
                i0 = (int)f;
                i1 = Mathf.Min(i0 + 1, Frames - 1);
            }
            t = Mathf.Clamp01(f - i0);
            for (int b = 0; b < into.Rot.Length; b++)
            {
                Quaternion[] q = Rot[b];
                into.Rot[b] = q == null ? Quaternion.identity : AnimMath.Slerp(q[i0 % q.Length], q[i1 % q.Length], t);
            }
            into.Root = Root == null ? rootRest : Vector3.Lerp(Root[i0 % Root.Length], Root[i1 % Root.Length], t);
        }
    }

    /// <summary>The parsed and validated model: no Unity objects, so it can be checked outside the game.</summary>
    internal sealed class SkinData
    {
        internal SkinBone[] Bones;
        internal readonly List<SkinMesh> Meshes = new List<SkinMesh>();
        internal readonly Dictionary<string, AnimClip> Clips = new Dictionary<string, AnimClip>(StringComparer.OrdinalIgnoreCase);
        internal readonly List<string> Warnings = new List<string>();
        private readonly Dictionary<string, int> _index = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        internal int Index(string bone) => bone != null && _index.TryGetValue(bone, out int i) ? i : -1;

        internal Vector3 RootRest => Bones[0].Local;

        internal AnimClip Clip(string name) => name != null && Clips.TryGetValue(name, out AnimClip c) ? c : null;

        internal static SkinData Parse(string json)
        {
            SkinJson j = Newtonsoft.Json.JsonConvert.DeserializeObject<SkinJson>(json);
            if (j == null || j.bones == null || j.bones.Length == 0) throw new Exception("no bones in skin json");
            if (j.meshes == null || j.meshes.Length == 0) throw new Exception("no meshes in skin json");
            var d = new SkinData();
            if (j.version != 1) d.Warnings.Add("unexpected skin version " + j.version);
            d.ReadBones(j.bones);
            foreach (MeshJson m in j.meshes) d.ReadMesh(m);
            if (d.Meshes.Count == 0) throw new Exception("no usable mesh in skin json");
            d.ReadClips(j.clips ?? new ClipJson[0]);
            return d;
        }

        private static Vector3 V3(float[] a, int i) => new Vector3(a[i], a[i + 1], a[i + 2]);

        private void ReadBones(BoneJson[] bones)
        {
            Bones = new SkinBone[bones.Length];
            for (int i = 0; i < bones.Length; i++)
            {
                BoneJson b = bones[i];
                if (b.parent >= i || (b.parent < 0 && i > 0))
                    throw new Exception($"bone {i} '{b.name}' has parent {b.parent}: one root first, parents before children");
                Vector3 local = b.pos != null && b.pos.Length >= 3 ? V3(b.pos, 0) : Vector3.zero;
                Bones[i] = new SkinBone
                {
                    Name = b.name, Parent = i == 0 ? -1 : b.parent, Local = local,
                    Model = i == 0 ? local : Bones[b.parent].Model + local
                };
                _index[b.name] = i;
            }
        }

        private void ReadMesh(MeshJson m)
        {
            if (m.v == null || m.v.Length < 9 || m.tri == null || m.tri.Length < 3) { Warnings.Add("empty mesh " + m.name); return; }
            int n = m.v.Length / 3;
            var mesh = new SkinMesh { Name = m.name, Vertices = new Vector3[n], Uv = new Vector2[n], Weights = new BoneWeight[n] };
            for (int i = 0; i < n; i++) mesh.Vertices[i] = V3(m.v, i * 3);
            if (m.n != null && m.n.Length == n * 3)
            {
                mesh.Normals = new Vector3[n];
                for (int i = 0; i < n; i++) mesh.Normals[i] = V3(m.n, i * 3);
            }
            if (m.uv != null && m.uv.Length == n * 2)
                for (int i = 0; i < n; i++) mesh.Uv[i] = new Vector2(m.uv[i * 2], m.uv[i * 2 + 1]);
            else Warnings.Add("mesh " + m.name + " has no matching uv");

            foreach (int t in m.tri)
                if (t < 0 || t >= n) throw new Exception($"mesh {m.name}: triangle index {t} out of range ({n} verts)");
            mesh.Triangles = m.tri.Length % 3 == 0 ? m.tri : new List<int>(m.tri).GetRange(0, m.tri.Length / 3 * 3).ToArray();

            bool weighted = m.bi != null && m.bw != null && m.bi.Length == n * 4 && m.bw.Length == n * 4;
            if (!weighted) Warnings.Add("mesh " + m.name + " has no 4-bone weights, bound to the root");
            var bone = new int[4];
            var w = new float[4];
            int clamped = 0;
            for (int i = 0; i < n; i++)
            {
                for (int k = 0; k < 4; k++)
                {
                    bone[k] = weighted ? m.bi[i * 4 + k] : 0;
                    w[k] = weighted ? Mathf.Max(0f, m.bw[i * 4 + k]) : (k == 0 ? 1f : 0f);
                    if (bone[k] < 0 || bone[k] >= Bones.Length) { if (w[k] > 0f) clamped++; bone[k] = 0; w[k] = 0f; }
                }
                // Unity wants the largest weight first and a total of one
                for (int a = 1; a < 4; a++)
                    for (int b = a; b > 0 && w[b] > w[b - 1]; b--)
                    {
                        (w[b], w[b - 1]) = (w[b - 1], w[b]);
                        (bone[b], bone[b - 1]) = (bone[b - 1], bone[b]);
                    }
                float sum = w[0] + w[1] + w[2] + w[3];
                if (sum < 1e-5f) { bone[0] = 0; w[0] = sum = 1f; }
                mesh.Weights[i] = new BoneWeight
                {
                    boneIndex0 = bone[0], boneIndex1 = bone[1], boneIndex2 = bone[2], boneIndex3 = bone[3],
                    weight0 = w[0] / sum, weight1 = w[1] / sum, weight2 = w[2] / sum, weight3 = w[3] / sum
                };
            }
            if (clamped > 0) Warnings.Add($"mesh {m.name}: {clamped} weights point at missing bones");
            Meshes.Add(mesh);
        }

        private void ReadClips(ClipJson[] clips)
        {
            // rootPos is the Root bone's local position. An exporter that wrote the hips' position instead would make
            // her float a hip-height up, so detect that (values sit near hip height) and convert.
            int hips = Index("Hips");
            float hipY = hips >= 0 ? Bones[hips].Model.y - Bones[0].Model.y : 0f;
            var heights = new List<float>();
            foreach (ClipJson c in clips)
                if (c.rootPos != null && c.rootPos.Length >= 3) heights.Add(c.rootPos[1] - RootRest.y);
            heights.Sort();
            bool asHips = hipY > 0.3f && heights.Count > 0 && heights[heights.Count / 2] > hipY * 0.6f;
            Vector3 shift = asHips ? RootRest - (Bones[hips].Model - Bones[0].Model + RootRest) : Vector3.zero;
            if (asHips) Warnings.Add("rootPos looks like the hips position; converted to the Root bone");

            var unknown = new HashSet<string>();
            foreach (ClipJson c in clips)
            {
                if (string.IsNullOrEmpty(c.name)) continue;
                var clip = new AnimClip { Name = c.name, Fps = c.fps > 0f ? c.fps : 30f, Speed = c.speed, Loop = c.loop, Rot = new Quaternion[Bones.Length][] };
                int frames = 0;
                if (c.rot != null)
                    foreach (KeyValuePair<string, float[]> kv in c.rot)
                    {
                        int b = Index(kv.Key);
                        if (b < 0) { unknown.Add(kv.Key); continue; }
                        if (kv.Value == null || kv.Value.Length < 4) continue;
                        var q = new Quaternion[kv.Value.Length / 4];
                        for (int i = 0; i < q.Length; i++)
                            q[i] = AnimMath.Normalize(new Quaternion(kv.Value[i * 4], kv.Value[i * 4 + 1], kv.Value[i * 4 + 2], kv.Value[i * 4 + 3]));
                        clip.Rot[b] = q;
                        frames = Mathf.Max(frames, q.Length);
                    }
                if (c.rootPos != null && c.rootPos.Length >= 3)
                {
                    clip.Root = new Vector3[c.rootPos.Length / 3];
                    for (int i = 0; i < clip.Root.Length; i++) clip.Root[i] = V3(c.rootPos, i * 3) + shift;
                    frames = Mathf.Max(frames, clip.Root.Length);
                }
                if (frames == 0) { Warnings.Add("clip " + c.name + " has no frames"); continue; }
                clip.Frames = frames > 2 && clip.Loop && EndRepeatsStart(clip, frames) ? frames - 1 : frames;
                Clips[c.name] = clip;
            }
            if (unknown.Count > 0) Warnings.Add("clips rotate unknown bones: " + string.Join(",", unknown));
        }

        private static bool EndRepeatsStart(AnimClip c, int frames)
        {
            foreach (Quaternion[] q in c.Rot)
                if (q != null && (q.Length != frames || Mathf.Abs(AnimMath.Dot(q[0], q[frames - 1])) < 0.999999f)) return false;
            return c.Root == null || (c.Root.Length == frames && (c.Root[0] - c.Root[frames - 1]).sqrMagnitude < 1e-7f);
        }

        /// <summary>Forward kinematics in model space, for gait measuring and for tests.</summary>
        internal void Solve(AnimPose pose, Vector3[] pos, Quaternion[] rot)
        {
            for (int i = 0; i < Bones.Length; i++)
            {
                int p = Bones[i].Parent;
                if (p < 0) { pos[i] = pose.Root; rot[i] = pose.Rot[i]; continue; }
                pos[i] = pos[p] + rot[p] * Bones[i].Local;
                rot[i] = rot[p] * pose.Rot[i];
            }
        }
    }
}
