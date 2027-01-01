using System;
using System.Collections.Generic;
using System.IO;
using RepoModKit;
using UnityEngine;

namespace ChibiClub
{
    /// <summary>
    /// A skinned model built at runtime from assets/&lt;name&gt;/&lt;name&gt;_skin.json and its PNGs (no AssetBundle).
    /// Each file is loaded once; every spawn clones the inactive template, sharing mesh, textures and materials.
    /// </summary>
    internal sealed class SkinBody
    {
        private sealed class Template
        {
            internal GameObject Root;
            internal SkinData Data;
        }

        private static readonly Dictionary<string, Template> Loaded = new Dictionary<string, Template>();
        private static Transform _holder;

        private readonly SkinnedMeshRenderer _renderer;
        private readonly Transform[] _bones;
        private readonly SkinData _data;
        private readonly SkinMixer _mixer;
        private readonly FootGround _feet;
        private readonly Material[] _materials;
        private readonly float[] _face, _wanted;
        private float _nextBlink, _blinkUntil;
        private bool _glowing;

        internal static string FilePath(string name) => Path.Combine(Models.Folder(name), name + "_skin.json");

        private SkinBody(GameObject model, SkinData data, float scale)
        {
            _renderer = model.GetComponentInChildren<SkinnedMeshRenderer>(true);
            _bones = _renderer.bones;
            _data = data;
            _mixer = new SkinMixer(data, scale);
            _feet = new FootGround(data);
            _materials = _renderer.sharedMaterials;
            _face = new float[data.Shapes.Length];
            _wanted = new float[data.Shapes.Length];
            _nextBlink = Time.time + UnityEngine.Random.Range(0.5f, 4f);
        }

        /// <summary>A new model under `parent`, or null if there is no skin file. Throws if the file is broken.</summary>
        internal static GameObject Create(string name, Transform parent, float scale, out SkinBody body)
        {
            body = null;
            if (!Loaded.TryGetValue(name, out Template t) || t.Root == null)
            {
                if (!File.Exists(FilePath(name))) return null;
                t = Loaded[name] = Build(name);
            }
            GameObject model = UnityEngine.Object.Instantiate(t.Root, parent, false);
            model.name = name + "Model";
            model.transform.localScale = Vector3.one * scale;
            body = new SkinBody(model, t.Data, scale);
            return model;
        }

        private static Template Build(string name)
        {
            SkinData d = SkinData.Parse(File.ReadAllText(FilePath(name)));
            var textures = new Dictionary<string, Texture2D>();
            var materials = new Material[d.Subs.Length];
            Shader shader = Shader.Find("Standard");
            if (shader == null) shader = Shader.Find("Legacy Shaders/Diffuse");
            for (int s = 0; s < materials.Length; s++)
            {
                SubMesh sub = d.Subs[s];
                Texture2D tex = null;
                if (sub.Texture.Length > 0 && !textures.TryGetValue(sub.Texture, out tex))
                {
                    tex = ObjLoader.LoadPng(Path.Combine(Models.Folder(name), sub.Texture), name + "/" + sub.Texture);
                    if (tex == null) throw new Exception("texture " + sub.Texture + " could not be loaded");
                    tex.wrapMode = TextureWrapMode.Repeat;   // hair and shirt UVs run outside 0..1
                    textures[sub.Texture] = tex;
                }
                var m = new Material(shader) { name = name + s, hideFlags = HideFlags.HideAndDontSave, color = sub.Color, mainTexture = tex };
                if (m.HasProperty("_Glossiness")) m.SetFloat("_Glossiness", 0.08f);
                if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", 0f);
                // a faint self-light so a character in an unlit room is still a shape, not a hole
                m.EnableKeyword("_EMISSION");
                if (tex != null) m.SetTexture("_EmissionMap", tex);
                m.SetColor("_EmissionColor", sub.Color * 0.07f);
                materials[s] = m;
            }

            var mesh = new Mesh { name = name, hideFlags = HideFlags.HideAndDontSave };
            if (d.Vertices.Length > 65535) mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            mesh.vertices = d.Vertices;
            mesh.normals = d.Normals;
            mesh.uv = d.Uv;
            mesh.subMeshCount = d.Subs.Length;
            for (int s = 0; s < d.Subs.Length; s++) mesh.SetTriangles(d.Subs[s].Triangles, s);
            mesh.boneWeights = d.Weights;
            var delta = new Vector3[d.Vertices.Length];
            foreach (Shape shape in d.Shapes)
            {
                Array.Clear(delta, 0, delta.Length);
                for (int i = 0; i < shape.Index.Length; i++) delta[shape.Index[i]] = shape.Delta[i];
                mesh.AddBlendShapeFrame(shape.Name, 100f, delta, null, null);
            }

            if (_holder == null)
            {
                var holder = new GameObject("ChibiClubModels") { hideFlags = HideFlags.HideAndDontSave };
                holder.SetActive(false);
                UnityEngine.Object.DontDestroyOnLoad(holder);
                _holder = holder.transform;
            }
            var root = new GameObject(name);
            root.transform.SetParent(_holder, false);

            // rest rotations are identity, so a bind pose is just "minus the bone's rest position"
            var bones = new Transform[d.Names.Length];
            var bind = new Matrix4x4[d.Names.Length];
            for (int i = 0; i < bones.Length; i++)
            {
                bones[i] = new GameObject(d.Names[i]).transform;
                bones[i].SetParent(d.Parents[i] < 0 ? root.transform : bones[d.Parents[i]], false);
                bones[i].localPosition = d.Local[i];
                bind[i] = Matrix4x4.Translate(-d.Model[i]);
            }
            mesh.bindposes = bind;
            mesh.RecalculateBounds();

            var go = new GameObject("mesh");
            go.transform.SetParent(root.transform, false);
            var r = go.AddComponent<SkinnedMeshRenderer>();
            r.sharedMesh = mesh;
            r.bones = bones;
            r.rootBone = bones[0];
            // generous, in hip space: a clip (even the death tumble) must never get a visible model culled
            r.localBounds = new Bounds(Vector3.zero, Vector3.one * (mesh.bounds.size.y * 2.4f));
            r.quality = SkinQuality.Bone4;
            r.sharedMaterials = materials;

            Kit.Info($"model '{name}': {d.Names.Length} bones, {d.Vertices.Length} verts, {materials.Length} materials, " +
                     $"{textures.Count} textures, {d.Shapes.Length} expressions, {d.Clips.Count} clips");
            return new Template { Root = root, Data = d };
        }

        /// <summary>Wear up to two expressions (names from the file; unknown or null ones are ignored).</summary>
        internal void Express(string a, string b, bool blink)
        {
            float now = Time.time;
            if (blink && now >= _nextBlink)
            {
                _blinkUntil = now + 0.12f;
                _nextBlink = now + UnityEngine.Random.Range(2f, 5f);
            }
            bool closed = blink && now < _blinkUntil;
            for (int i = 0; i < _wanted.Length; i++)
            {
                string shape = _data.Shapes[i].Name;
                _wanted[i] = shape == a || shape == b || (closed && shape == "blink") ? 1f : 0f;
            }
        }

        /// <summary>Call once a frame, after the puppet has been moved.</summary>
        internal void Drive(Act act, float speed, float dt, bool groundFeet = true)
        {
            SkinPose pose = _mixer.Update(act, speed, dt);
            for (int i = 0; i < _bones.Length; i++) _bones[i].localRotation = pose.Rot[i];
            // Hips are in model metres; the parent transform applies the configured scale once.
            _bones[0].localPosition = groundFeet ? pose.Hips + Vector3.up * _feet.Lift(pose) : pose.Hips;

            for (int i = 0; i < _face.Length; i++)
            {
                if (_face[i] == _wanted[i]) continue;
                _face[i] = Mathf.MoveTowards(_face[i], _wanted[i], dt * 9f);
                _renderer.SetBlendShapeWeight(i, _face[i] * 100f);
            }
        }

        internal Transform Bone(string name)
        {
            int i = _data.Bone(name);
            return i >= 0 ? _bones[i] : null;
        }

        /// <summary>Swap the irises for a glowing material and back.</summary>
        internal void Glow(bool on, Material red)
        {
            if (on == _glowing) return;
            _glowing = on;
            var now = (Material[])_materials.Clone();
            if (on)
                for (int s = 0; s < now.Length; s++)
                    if (_data.Subs[s].Eye) now[s] = red;
            _renderer.sharedMaterials = now;
        }
    }
}
