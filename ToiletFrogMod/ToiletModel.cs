using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using RepoModKit;
using UnityEngine;

namespace ToiletFrogMod
{
    /// <summary>The look: toiletfrog.obj + .png from next to the DLL, or a plain box while they don't exist.</summary>
    internal static class ToiletModel
    {
        internal const string ObjFile = "toiletfrog.obj";
        internal const string PngFile = "toiletfrog.png";
        private static readonly Vector3 PlaceholderSize = new Vector3(0.78f, 1.02f, 0.70f);
        private static readonly Color PlaceholderColor = new Color(0.45f, 0.62f, 0.28f);

        private static bool _loaded;
        private static List<Mesh> _meshes;
        private static Material _material;

        /// <summary>Add the visual under root with its base at y = 0. Returns its bounds in root space.</summary>
        internal static Bounds Attach(Transform root)
        {
            Load();
            var visual = new GameObject("ToiletFrogVisual");
            visual.transform.SetParent(root, false);

            if (_meshes == null)
            {
                GameObject cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
                UnityEngine.Object.DestroyImmediate(cube.GetComponent<Collider>());
                cube.transform.SetParent(visual.transform, false);
                cube.transform.localScale = PlaceholderSize;
                cube.transform.localPosition = new Vector3(0f, PlaceholderSize.y * 0.5f, 0f);
                cube.GetComponent<Renderer>().sharedMaterial = _material;
                return new Bounds(cube.transform.localPosition, PlaceholderSize);
            }

            Bounds b = _meshes[0].bounds;
            foreach (Mesh mesh in _meshes)
            {
                b.Encapsulate(mesh.bounds);
                var part = new GameObject(mesh.name);
                part.transform.SetParent(visual.transform, false);
                part.AddComponent<MeshFilter>().sharedMesh = mesh;
                part.AddComponent<MeshRenderer>().sharedMaterial = _material;
            }
            float lift = -b.min.y;   // stand it on y = 0 whatever the export origin was
            visual.transform.localPosition = new Vector3(0f, lift, 0f);
            b.center += new Vector3(0f, lift, 0f);
            return b;
        }

        private static void Load()
        {
            if (_loaded) return;
            _loaded = true;

            string obj = Path.Combine(Kit.PluginDir, ObjFile);
            string png = Path.Combine(Kit.PluginDir, PngFile);
            try
            {
                if (File.Exists(obj))
                {
                    Dictionary<string, Mesh> groups = ObjLoader.LoadObjGroups(obj, null);
                    if (groups != null && groups.Count > 0)
                    {
                        _meshes = groups.Values.ToList();
                        bool fileNormals = File.ReadLines(obj).Any(l => l.StartsWith("vn "));
                        foreach (Mesh m in _meshes) FixWinding(m, fileNormals);
                    }
                }
                Texture2D tex = _meshes != null && File.Exists(png) ? ObjLoader.LoadPng(png, "ToiletFrog") : null;
                _material = ObjLoader.CreateTexturedMaterial(tex, "ToiletFrog");
                if (tex == null) _material.color = PlaceholderColor;

                if (_meshes == null) Kit.Warn("model: no usable " + ObjFile + " next to the DLL, using the placeholder box");
                else Kit.Info("model: " + ObjFile + " loaded" + (tex != null ? " with " + PngFile : ", " + PngFile + " MISSING (plain colour)"));
            }
            catch (Exception e)
            {
                Kit.Error("model load failed, using the placeholder box: " + e);
                _meshes = null;
                _material = ObjLoader.CreateTexturedMaterial(null, "ToiletFrog placeholder");
                _material.color = PlaceholderColor;
            }
        }

        /// <summary>
        /// ObjLoader mirrors X but keeps the winding, so a normally exported OBJ comes out inside-out unless the
        /// exporter already reversed its faces. Check which it is and flip only if needed.
        /// </summary>
        private static void FixWinding(Mesh mesh, bool fileNormals)
        {
            Vector3[] v = mesh.vertices, n = mesh.normals;
            int[] t = mesh.triangles;
            int agree = 0, disagree = 0;
            float volume = 0f;
            for (int i = 0; i + 2 < t.Length; i += 3)
            {
                Vector3 a = v[t[i]], b = v[t[i + 1]], c = v[t[i + 2]];
                float d = Vector3.Dot(Vector3.Cross(b - a, c - a), n[t[i]] + n[t[i + 1]] + n[t[i + 2]]);
                if (d > 0f) agree++; else if (d < 0f) disagree++;
                volume += Vector3.Dot(a, Vector3.Cross(b, c));
            }
            // with normals from the file they are the truth; without, a closed mesh must have positive volume
            if (fileNormals ? disagree <= agree : volume >= 0f) return;

            for (int i = 0; i + 2 < t.Length; i += 3)
            {
                int tmp = t[i + 1]; t[i + 1] = t[i + 2]; t[i + 2] = tmp;
            }
            mesh.triangles = t;
            if (!fileNormals) mesh.RecalculateNormals();
            Kit.Info("model: flipped the triangle winding of '" + mesh.name + "' (was inside-out)");
        }
    }
}
