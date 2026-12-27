using System;
using System.Collections.Generic;
using System.IO;
using RepoModKit;
using UnityEngine;

namespace DivaDanceOff
{
    /// <summary>
    /// Any humanoid model posed by HumanPose: the user's skinned model (miku.model.json / teto.model.json)
    /// or a primitive-built placeholder.
    /// </summary>
    internal sealed class DivaRig
    {
        internal Transform Root;                       // model root: faces +Z, feet at origin
        internal bool Placeholder;
        private readonly Transform[] _bones = new Transform[Humanoid.Count];
        private readonly Quaternion[] _rest = new Quaternion[Humanoid.Count];
        private readonly Quaternion[] _fix = new Quaternion[Humanoid.Count];
        private Vector3 _hipsRest;

        internal static DivaRig Build(DivaId who, Transform parent)
        {
            DivaRig rig = null;
            try { rig = BuildModel(who, parent); }
            catch (Exception e) { Kit.Warn($"{who} model failed, using the placeholder: {e.Message}"); }
            return rig ?? BuildPlaceholder(who, parent);
        }

        internal void Apply(HumanPose pose)
        {
            Quaternion root = Root.rotation;
            Transform hips = _bones[0];
            if (hips != null) hips.position = Root.TransformPoint(_hipsRest + pose.Hips * _hipsRest.y);
            for (int i = 0; i < Humanoid.Count; i++)   // parents first
                if (_bones[i] != null) _bones[i].rotation = root * pose.Rot[i] * _fix[i] * _rest[i];
        }

        /// <summary>Records rest orientations and the swing that takes this rig's rest limbs (e.g. A-pose)
        /// onto the canonical T-pose directions.</summary>
        private void Bind()
        {
            var at = new Vector3[Humanoid.Count];
            for (int i = 0; i < Humanoid.Count; i++)
            {
                _fix[i] = Quaternion.identity;
                _rest[i] = Quaternion.identity;
                if (_bones[i] == null) continue;
                _rest[i] = Quaternion.Inverse(Root.rotation) * _bones[i].rotation;
                at[i] = Root.InverseTransformPoint(_bones[i].position);
            }
            if (_bones[0] != null) _hipsRest = at[0];
            Fix(at, HBone.UpperArmL, HBone.LowerArmL, Vector3.left);
            Fix(at, HBone.LowerArmL, HBone.HandL, Vector3.left);
            Fix(at, HBone.UpperArmR, HBone.LowerArmR, Vector3.right);
            Fix(at, HBone.LowerArmR, HBone.HandR, Vector3.right);
            Fix(at, HBone.UpperLegL, HBone.LowerLegL, Vector3.down);
            Fix(at, HBone.LowerLegL, HBone.FootL, Vector3.down);
            Fix(at, HBone.UpperLegR, HBone.LowerLegR, Vector3.down);
            Fix(at, HBone.LowerLegR, HBone.FootR, Vector3.down);
            _fix[(int)HBone.HandL] = _fix[(int)HBone.LowerArmL];
            _fix[(int)HBone.HandR] = _fix[(int)HBone.LowerArmR];
        }

        private void Fix(Vector3[] at, HBone bone, HBone child, Vector3 canonical)
        {
            if (_bones[(int)bone] == null || _bones[(int)child] == null) return;
            Vector3 d = at[(int)child] - at[(int)bone];
            if (d.sqrMagnitude > 1e-6f) _fix[(int)bone] = Quaternion.FromToRotation(d.normalized, canonical);
        }

        // ---- user model -------------------------------------------------------------------------------

        private sealed class ModelData
        {
            internal string[] Names;
            internal int[] Parents;
            internal Vector3[] Positions;
            internal readonly List<Mesh> Meshes = new List<Mesh>();
            internal readonly List<Material> Materials = new List<Material>();
        }

        private static readonly Dictionary<DivaId, ModelData> Models = new Dictionary<DivaId, ModelData>();
        private static readonly HBone[] Required =
        {
            HBone.Hips, HBone.Head, HBone.UpperArmL, HBone.LowerArmL, HBone.UpperArmR, HBone.LowerArmR,
            HBone.UpperLegL, HBone.LowerLegL, HBone.UpperLegR, HBone.LowerLegR
        };

        private static DivaRig BuildModel(DivaId who, Transform parent)
        {
            if (!Models.TryGetValue(who, out ModelData data))
            {
                string path = ViewFiles.Find(who.ToString().ToLowerInvariant() + ".model.json");
                if (path == null) return null;          // not cached: the file may appear before the next spawn
                data = Models[who] = LoadModel(path);
                Kit.Info($"{who} model: {data.Names.Length} bones, {data.Meshes.Count} meshes");
            }
            if (data == null) return null;

            var rig = new DivaRig { Root = new GameObject(who + " Model").transform };
            rig.Root.SetParent(parent, false);
            var bones = new Transform[data.Names.Length];
            var bind = new Matrix4x4[bones.Length];
            for (int i = 0; i < bones.Length; i++)
            {
                bones[i] = new GameObject(data.Names[i]).transform;
                bones[i].SetParent(data.Parents[i] < 0 ? rig.Root : bones[data.Parents[i]], false);
                bones[i].position = rig.Root.TransformPoint(data.Positions[i]);
                bones[i].rotation = rig.Root.rotation;
                bind[i] = Matrix4x4.Translate(-data.Positions[i]);
                if (Humanoid.TryParse(data.Names[i], out HBone h)) rig._bones[(int)h] = bones[i];
            }
            for (int m = 0; m < data.Meshes.Count; m++)
            {
                Mesh mesh = data.Meshes[m];
                mesh.bindposes = bind;
                var go = new GameObject(mesh.name);
                go.transform.SetParent(rig.Root, false);
                var r = go.AddComponent<SkinnedMeshRenderer>();
                r.sharedMesh = mesh;
                r.bones = bones;
                r.sharedMaterial = data.Materials[m];
                r.quality = SkinQuality.Bone4;
                r.updateWhenOffscreen = true;           // emotes move far from the rest bounds
            }
            rig.Bind();
            return rig;
        }

        private static ModelData LoadModel(string path)
        {
            Dictionary<string, object> j = ViewFiles.Json(path);
            if (j == null) throw new Exception("unreadable json");
            float scale = Mathf.Max(0.001f, ViewJson.Num(j, "scale", 1f));
            string folder = Path.GetDirectoryName(path);
            List<object> bones = ViewJson.List(j, "bones"), meshes = ViewJson.List(j, "meshes");
            if (bones == null || meshes == null || meshes.Count == 0) throw new Exception("needs 'bones' and 'meshes'");

            var data = new ModelData
            {
                Names = new string[bones.Count], Parents = new int[bones.Count], Positions = new Vector3[bones.Count]
            };
            var mapped = new HashSet<HBone>();
            for (int i = 0; i < bones.Count; i++)
            {
                var b = bones[i] as Dictionary<string, object> ?? throw new Exception("bad bone " + i);
                data.Names[i] = ViewJson.Str(b, "name", "bone" + i);
                data.Parents[i] = (int)ViewJson.Num(b, "parent", -1f);
                if (data.Parents[i] >= i) throw new Exception("bones must be listed parent first: " + data.Names[i]);
                float[] p = ViewJson.Floats(b, "pos");
                if (p == null || p.Length < 3) throw new Exception("bone without pos: " + data.Names[i]);
                data.Positions[i] = new Vector3(p[0], p[1], p[2]) * scale;
                if (Humanoid.TryParse(data.Names[i], out HBone h)) mapped.Add(h);
            }
            foreach (HBone h in Required)
                if (!mapped.Contains(h)) throw new Exception("missing bone " + h);

            string fallbackTexture = ViewJson.Str(j, "texture", null);
            foreach (object o in meshes)
            {
                var m = o as Dictionary<string, object> ?? throw new Exception("bad mesh");
                float[] v = ViewJson.Floats(m, "verts"), n = ViewJson.Floats(m, "normals"), uv = ViewJson.Floats(m, "uvs"),
                    tri = ViewJson.Floats(m, "tris"), bi = ViewJson.Floats(m, "bi"), bw = ViewJson.Floats(m, "bw");
                if (v == null || tri == null || bi == null || bw == null) throw new Exception("mesh needs verts, tris, bi, bw");
                int count = v.Length / 3;
                if (bi.Length != count * 4 || bw.Length != count * 4) throw new Exception("bi/bw must be 4 per vertex");

                var verts = new Vector3[count];
                var weights = new BoneWeight[count];
                for (int i = 0; i < count; i++)
                {
                    verts[i] = new Vector3(v[i * 3], v[i * 3 + 1], v[i * 3 + 2]) * scale;
                    float sum = bw[i * 4] + bw[i * 4 + 1] + bw[i * 4 + 2] + bw[i * 4 + 3];
                    if (sum <= 0f) sum = 1f;
                    weights[i] = new BoneWeight
                    {
                        boneIndex0 = Index(bi[i * 4], bones.Count), weight0 = bw[i * 4] / sum,
                        boneIndex1 = Index(bi[i * 4 + 1], bones.Count), weight1 = bw[i * 4 + 1] / sum,
                        boneIndex2 = Index(bi[i * 4 + 2], bones.Count), weight2 = bw[i * 4 + 2] / sum,
                        boneIndex3 = Index(bi[i * 4 + 3], bones.Count), weight3 = bw[i * 4 + 3] / sum
                    };
                }
                var mesh = new Mesh { name = ViewJson.Str(m, "name", "mesh"), hideFlags = HideFlags.HideAndDontSave };
                if (count > 65535) mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
                mesh.vertices = verts;
                if (uv != null && uv.Length == count * 2)
                {
                    var uvs = new Vector2[count];
                    for (int i = 0; i < count; i++) uvs[i] = new Vector2(uv[i * 2], uv[i * 2 + 1]);
                    mesh.uv = uvs;
                }
                var tris = new int[tri.Length / 3 * 3];
                for (int i = 0; i < tris.Length; i++) tris[i] = Index(tri[i], count);
                mesh.triangles = tris;
                if (n != null && n.Length == v.Length)
                {
                    var normals = new Vector3[count];
                    for (int i = 0; i < count; i++) normals[i] = new Vector3(n[i * 3], n[i * 3 + 1], n[i * 3 + 2]);
                    mesh.normals = normals;
                }
                else mesh.RecalculateNormals();
                mesh.boneWeights = weights;
                mesh.RecalculateBounds();

                string texName = ViewJson.Str(m, "texture", fallbackTexture);
                Texture2D tex = texName != null ? ViewFiles.Png(Path.Combine(folder, texName)) ?? ViewFiles.Png(ViewFiles.Find(texName)) : null;
                if (texName != null && tex == null) Kit.Warn("model texture missing: " + texName);
                data.Meshes.Add(mesh);
                data.Materials.Add(ViewLook.Material(Color.white, 0.12f, tex));
            }
            return data;
        }

        private static int Index(float value, int count)
        {
            int i = (int)value;
            if (i < 0 || i >= count) throw new Exception("index out of range: " + i);
            return i;
        }

        // ---- placeholder ------------------------------------------------------------------------------

        private static readonly Dictionary<Color, Material> Paints = new Dictionary<Color, Material>();

        private static Material Paint(Color color, float emission)
        {
            if (!Paints.TryGetValue(color, out Material m) || m == null) m = Paints[color] = ViewLook.Material(color, emission, null);
            return m;
        }

        private static DivaRig BuildPlaceholder(DivaId who, Transform parent)
        {
            var rig = new DivaRig { Root = new GameObject(who + " Placeholder").transform, Placeholder = true };
            rig.Root.SetParent(parent, false);
            for (int i = 0; i < Humanoid.Count; i++)
            {
                var t = new GameObject(((HBone)i).ToString()).transform;
                int p = Humanoid.Parent[i];
                t.SetParent(p < 0 ? rig.Root : rig._bones[p], false);
                t.position = rig.Root.TransformPoint(Humanoid.Rest[i]);
                rig._bones[i] = t;
            }

            bool miku = who == DivaId.Miku;
            Color main = miku ? new Color(0.08f, 0.75f, 0.72f) : new Color(0.85f, 0.1f, 0.2f);
            Material hair = Paint(main, 0.3f);
            Material top = Paint(miku ? new Color(0.5f, 0.55f, 0.6f) : new Color(0.3f, 0.3f, 0.35f), 0.2f);
            Material dark = Paint(new Color(0.07f, 0.07f, 0.1f), 0f);
            Material skin = Paint(new Color(1f, 0.78f, 0.66f), 0.2f);

            rig.Tube(HBone.Hips, HBone.Spine, 0.11f, dark);
            rig.Tube(HBone.Spine, HBone.UpperChest, 0.1f, top);
            rig.Tube(HBone.UpperChest, HBone.Neck, 0.12f, top);
            rig.Tube(HBone.Neck, HBone.Head, 0.035f, skin);
            for (int s = 0; s < 2; s++)
            {
                HBone arm = s == 0 ? HBone.UpperArmL : HBone.UpperArmR, leg = s == 0 ? HBone.UpperLegL : HBone.UpperLegR;
                float x = s == 0 ? -1f : 1f;
                rig.Tube(arm, arm + 1, 0.045f, skin);
                rig.Tube(arm + 1, arm + 2, 0.042f, dark);
                rig.Part(arm + 2, PrimitiveType.Sphere, new Vector3(0.06f * x, 0f, 0f), Vector3.one * 0.085f, Quaternion.identity, skin);
                rig.Tube(leg, leg + 1, 0.065f, skin);
                rig.Tube(leg + 1, leg + 2, 0.06f, dark);
                rig.Part(leg + 2, PrimitiveType.Cube, new Vector3(0f, -0.035f, 0.05f), new Vector3(0.11f, 0.09f, 0.22f), Quaternion.identity, hair);
                rig.Part(HBone.Head, PrimitiveType.Sphere, new Vector3(0.055f * x, 0.13f, 0.12f), new Vector3(0.04f, 0.055f, 0.02f), Quaternion.identity, dark);
                if (miku)   // two long tails
                {
                    rig.Part(HBone.Head, PrimitiveType.Capsule, new Vector3(0.21f * x, -0.18f, -0.05f), new Vector3(0.12f, 0.38f, 0.12f),
                        Quaternion.Euler(0f, 0f, 12f * x), hair);
                }
                else        // two thick drills
                {
                    for (int k = 0; k < 4; k++)
                        rig.Part(HBone.Head, PrimitiveType.Sphere, new Vector3((0.19f + 0.012f * k) * x, 0.1f - 0.085f * k, -0.03f),
                            Vector3.one * (0.15f - 0.025f * k), Quaternion.identity, hair);
                }
            }
            rig.Part(HBone.Head, PrimitiveType.Sphere, new Vector3(0f, 0.11f, 0f), Vector3.one * 0.26f, Quaternion.identity, skin);
            rig.Part(HBone.Head, PrimitiveType.Sphere, new Vector3(0f, 0.15f, -0.025f), new Vector3(0.29f, 0.25f, 0.28f), Quaternion.identity, hair);
            rig.Part(HBone.Hips, PrimitiveType.Cylinder, new Vector3(0f, -0.02f, 0f), new Vector3(0.36f, 0.08f, 0.3f), Quaternion.identity, hair);
            rig.Part(HBone.UpperChest, PrimitiveType.Cube, new Vector3(0f, 0f, 0.115f), new Vector3(0.04f, 0.2f, 0.02f), Quaternion.identity, hair);
            rig.Bind();
            return rig;
        }

        private void Tube(HBone a, HBone b, float radius, Material m)
        {
            Vector3 d = Humanoid.Rest[(int)b] - Humanoid.Rest[(int)a];
            Part(a, PrimitiveType.Capsule, d * 0.5f, new Vector3(radius * 2f, d.magnitude * 0.5f + radius * 0.6f, radius * 2f),
                Quaternion.FromToRotation(Vector3.up, d.normalized), m);
        }

        private void Part(HBone bone, PrimitiveType type, Vector3 pos, Vector3 scale, Quaternion rot, Material m) =>
            ViewLook.Primitive(type, _bones[(int)bone], pos, scale, rot, m);
    }
}
