using System.IO;
using RepoModKit;
using UnityEngine;

namespace YandereMod
{
    /// <summary>
    /// Builds her skinned model at runtime from assets/model/yumi_skin.json + yumi.png (no AssetBundle). Parsed once;
    /// every level gets a clone of the inactive template, sharing meshes and material.
    /// </summary>
    internal static class AnimSkin
    {
        private static GameObject _template;
        private static SkinData _data;

        internal static string FilePath => Path.Combine(Kit.PluginDir, "assets", "model", "yumi_skin.json");

        /// <summary>A new model under `parent`, or null if there is no skin file. Throws if the file is broken.</summary>
        internal static GameObject Create(Transform parent, float scale, float yaw, out SkinData data)
        {
            data = null;
            if (_template == null)
            {
                if (!File.Exists(FilePath)) return null;
                Build();
            }
            GameObject model = Object.Instantiate(_template, parent, false);
            model.name = "yumiSkin";
            model.transform.localRotation = Quaternion.Euler(0f, yaw, 0f);
            model.transform.localScale = Vector3.one * Mathf.Max(0.05f, scale);
            data = _data;
            return model;
        }

        private static void Build()
        {
            SkinData data = SkinData.Parse(File.ReadAllText(FilePath));
            foreach (string w in data.Warnings) Kit.Warn("skin: " + w);
            Material mat = ObjLoader.CreateTexturedMaterial(
                ObjLoader.LoadPng(Path.Combine(Path.GetDirectoryName(FilePath), "yumi.png"), "yumi"), "yumiSkinMat", 0.22f);

            var holder = new GameObject("YumiSkinTemplate");
            holder.SetActive(false);
            holder.hideFlags = HideFlags.HideAndDontSave;
            Object.DontDestroyOnLoad(holder);
            var root = new GameObject("yumiSkin");
            root.transform.SetParent(holder.transform, false);

            // rest rotations are identity, so a bind pose is just "minus the bone's rest position"
            var bones = new Transform[data.Bones.Length];
            var bind = new Matrix4x4[data.Bones.Length];
            for (int i = 0; i < bones.Length; i++)
            {
                SkinBone b = data.Bones[i];
                bones[i] = new GameObject(b.Name).transform;
                bones[i].SetParent(b.Parent < 0 ? root.transform : bones[b.Parent], false);
                bones[i].localPosition = b.Local;
                bind[i] = Matrix4x4.Translate(-b.Model);
            }

            // generous and fixed: clips and springs must never get her culled while part of her is on screen
            var bounds = new Bounds(new Vector3(0f, 0.85f, 0f) - data.Bones[0].Model, new Vector3(2.6f, 2.6f, 2.6f));
            int verts = 0;
            foreach (SkinMesh s in data.Meshes)
            {
                var mesh = new Mesh { name = s.Name, hideFlags = HideFlags.HideAndDontSave };
                if (s.Vertices.Length > 65535) mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
                mesh.vertices = s.Vertices;
                mesh.uv = s.Uv;
                mesh.triangles = s.Triangles;
                if (s.Normals != null) mesh.normals = s.Normals; else mesh.RecalculateNormals();
                mesh.boneWeights = s.Weights;
                mesh.bindposes = bind;
                mesh.RecalculateBounds();

                var go = new GameObject(s.Name);
                go.transform.SetParent(root.transform, false);
                var r = go.AddComponent<SkinnedMeshRenderer>();
                r.sharedMesh = mesh;
                r.bones = bones;
                r.rootBone = bones[0];
                r.localBounds = bounds;
                r.quality = SkinQuality.Bone4;
                r.sharedMaterial = mat;
                verts += s.Vertices.Length;
            }

            _data = data;
            _template = root;
            Kit.Info($"skinned model built: {data.Bones.Length} bones, {data.Meshes.Count} meshes, {verts} verts, " +
                     $"{data.Clips.Count} clips ({string.Join(",", data.Clips.Keys)})");
        }

        /// <summary>The posed shape of a skinned renderer as a static mesh in world space around `origin`
        /// (for a ripped-off layer). Done by hand so scale is never applied twice.</summary>
        internal static Mesh Bake(SkinnedMeshRenderer r, out Vector3 origin)
        {
            Mesh source = r.sharedMesh;
            Transform[] bones = r.bones;
            Matrix4x4[] bind = source.bindposes;
            var m = new Matrix4x4[bones.Length];
            for (int i = 0; i < bones.Length; i++) m[i] = bones[i].localToWorldMatrix * bind[i];

            Vector3[] v = source.vertices, n = source.normals;
            BoneWeight[] w = source.boneWeights;
            var sum = Vector3.zero;
            for (int i = 0; i < v.Length; i++)
            {
                BoneWeight b = w[i];
                Vector3 p = v[i], q = n[i];
                v[i] = m[b.boneIndex0].MultiplyPoint3x4(p) * b.weight0 + m[b.boneIndex1].MultiplyPoint3x4(p) * b.weight1 +
                       m[b.boneIndex2].MultiplyPoint3x4(p) * b.weight2 + m[b.boneIndex3].MultiplyPoint3x4(p) * b.weight3;
                n[i] = (m[b.boneIndex0].MultiplyVector(q) * b.weight0 + m[b.boneIndex1].MultiplyVector(q) * b.weight1 +
                        m[b.boneIndex2].MultiplyVector(q) * b.weight2 + m[b.boneIndex3].MultiplyVector(q) * b.weight3).normalized;
                sum += v[i];
            }
            origin = sum / Mathf.Max(1, v.Length);
            for (int i = 0; i < v.Length; i++) v[i] -= origin;

            var mesh = new Mesh { name = source.name + " baked", indexFormat = source.indexFormat };
            mesh.vertices = v;
            mesh.normals = n;
            mesh.uv = source.uv;
            mesh.triangles = source.triangles;
            mesh.RecalculateBounds();
            return mesh;
        }
    }
}
