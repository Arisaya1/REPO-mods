using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEngine;

namespace RepoModKit
{
    /// <summary>
    /// Runtime OBJ loader. Unlike a whole-file loader this splits the file by its 'o &lt;name&gt;' groups, so a
    /// rigged low-poly model (one object per body part) comes back as one mesh per part. Vertices and normals
    /// have X mirrored, which is what Unity's own OBJ importer does with a right-handed file (X -> -X), and
    /// the triangle winding is left alone so faces stay front-facing in Unity's left-handed space.
    /// The supplied pivot is subtracted, so each mesh's origin sits on its part's joint.
    /// </summary>
    internal static class ObjLoader
    {
        private static readonly int[] Winding = { 0, 2, 1 };

        internal static Dictionary<string, Mesh> LoadObjGroups(string path, Func<string, Vector3> pivotFor)
        {
            if (!File.Exists(path))
            {
                Kit.Error("ObjLoader: Missing OBJ file: " + path);
                return null;
            }

            var rawVerts = new List<Vector3>(1500);
            var rawUvs = new List<Vector2>(1500);
            var rawNorms = new List<Vector3>(1500);

            var order = new List<string>();
            var faces = new Dictionary<string, List<int[]>>();
            string current = "";
            var inv = CultureInfo.InvariantCulture;

            foreach (string rawLine in File.ReadLines(path))
            {
                if (string.IsNullOrWhiteSpace(rawLine)) continue;
                string line = rawLine.Trim();
                if (line.Length < 2 || line[0] == '#') continue;

                if (line.StartsWith("v "))
                {
                    string[] p = line.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                    if (p.Length >= 4)
                        rawVerts.Add(new Vector3(float.Parse(p[1], inv), float.Parse(p[2], inv), float.Parse(p[3], inv)));
                }
                else if (line.StartsWith("vt "))
                {
                    string[] p = line.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                    if (p.Length >= 3)
                        rawUvs.Add(new Vector2(float.Parse(p[1], inv), float.Parse(p[2], inv)));
                }
                else if (line.StartsWith("vn "))
                {
                    string[] p = line.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                    if (p.Length >= 4)
                        rawNorms.Add(new Vector3(float.Parse(p[1], inv), float.Parse(p[2], inv), float.Parse(p[3], inv)));
                }
                else if (line.StartsWith("o ") || line.StartsWith("g "))
                {
                    current = line.Substring(2).Trim();
                    if (current.Length == 0) current = "unnamed";
                    if (!faces.ContainsKey(current)) { faces[current] = new List<int[]>(); order.Add(current); }
                }
                else if (line.StartsWith("f "))
                {
                    string[] p = line.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                    if (p.Length < 4) continue;
                    if (!faces.ContainsKey(current)) { faces[current] = new List<int[]>(); order.Add(current); }

                    int[] face = new int[(p.Length - 1) * 3];
                    for (int i = 1; i < p.Length; i++)
                    {
                        string[] sub = p[i].Split('/');
                        face[(i - 1) * 3 + 0] = ParseIndex(sub[0], rawVerts.Count);
                        face[(i - 1) * 3 + 1] = (sub.Length > 1 && sub[1].Length > 0) ? ParseIndex(sub[1], rawUvs.Count) : -1;
                        face[(i - 1) * 3 + 2] = (sub.Length > 2 && sub[2].Length > 0) ? ParseIndex(sub[2], rawNorms.Count) : -1;
                    }
                    // fan triangulation covers tris and any convex ngon
                    int corners = p.Length - 1;
                    for (int k = 1; k < corners - 1; k++)
                    {
                        faces[current].Add(new[] { face[0], face[1], face[2], face[k * 3], face[k * 3 + 1], face[k * 3 + 2], face[(k + 1) * 3], face[(k + 1) * 3 + 1], face[(k + 1) * 3 + 2] });
                    }
                }
            }

            var result = new Dictionary<string, Mesh>();
            int totalVerts = 0, totalTris = 0;

            foreach (string name in order)
            {
                Vector3 pivot = pivotFor != null ? pivotFor(name) : Vector3.zero;
                var outVerts = new List<Vector3>();
                var outUvs = new List<Vector2>();
                var outNorms = new List<Vector3>();
                var outTris = new List<int>();
                var cache = new Dictionary<(int, int, int), int>();
                bool hasNorms = false;

                foreach (int[] f in faces[name])
                {
                    // ChibiClub: corners 0,2,1. Mirroring X flips the winding, so standard OBJ files
                    // (outward CCW faces) need it reversed here or they render inside-out.
                    foreach (int c in Winding)
                    {
                        int vi = f[c * 3 + 0], ti = f[c * 3 + 1], ni = f[c * 3 + 2];
                        var key = (vi, ti, ni);
                        if (!cache.TryGetValue(key, out int idx))
                        {
                            idx = outVerts.Count;
                            cache[key] = idx;
                            Vector3 v = vi >= 0 && vi < rawVerts.Count ? rawVerts[vi] : Vector3.zero;
                            outVerts.Add(new Vector3(-v.x, v.y, v.z) - pivot);
                            outUvs.Add(ti >= 0 && ti < rawUvs.Count ? rawUvs[ti] : Vector2.zero);
                            if (ni >= 0 && ni < rawNorms.Count)
                            {
                                Vector3 n = rawNorms[ni];
                                outNorms.Add(new Vector3(-n.x, n.y, n.z));
                                hasNorms = true;
                            }
                            else
                            {
                                outNorms.Add(Vector3.up);
                            }
                        }
                        outTris.Add(idx);
                    }
                }

                if (outTris.Count == 0) continue;

                var mesh = new Mesh { name = name, hideFlags = HideFlags.HideAndDontSave };
                if (outVerts.Count > 65535) mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
                mesh.SetVertices(outVerts);
                mesh.SetUVs(0, outUvs);
                mesh.SetTriangles(outTris, 0);
                if (hasNorms) mesh.SetNormals(outNorms); else mesh.RecalculateNormals();
                mesh.RecalculateBounds();

                result[name] = mesh;
                totalVerts += outVerts.Count;
                totalTris += outTris.Count / 3;
            }

            Kit.Info($"ObjLoader: '{Path.GetFileName(path)}': {result.Count} groups, {totalVerts} verts, {totalTris} tris");
            return result;
        }

        private static int ParseIndex(string s, int count)
        {
            int v = int.Parse(s, CultureInfo.InvariantCulture);
            return v < 0 ? count + v : v - 1;
        }

        internal static Texture2D LoadPng(string path, string texName)
        {
            if (!File.Exists(path))
            {
                Kit.Error("ObjLoader: Missing PNG file: " + path);
                return null;
            }

            byte[] bytes = File.ReadAllBytes(path);
            var tex = new Texture2D(2, 2, TextureFormat.RGBA32, true)
            {
                name = texName,
                hideFlags = HideFlags.HideAndDontSave,
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
            if (!ImageConversion.LoadImage(tex, bytes, false))
            {
                Kit.Error("ObjLoader: ImageConversion.LoadImage failed for: " + path);
                UnityEngine.Object.Destroy(tex);
                return null;
            }
            Kit.Info($"ObjLoader: texture '{texName}': {tex.width}x{tex.height}");
            return tex;
        }

        internal static Material CreateTexturedMaterial(Texture2D tex, string matName, float smoothness = 0.25f)
        {
            Shader shader = Shader.Find("Standard");
            if (shader == null) shader = Shader.Find("Legacy Shaders/Diffuse");
            if (shader == null) shader = Shader.Find("Sprites/Default");

            Kit.Info("ObjLoader: material '" + matName + "' shader '" + (shader != null ? shader.name : "NULL") + "'");
            var mat = new Material(shader)
            {
                name = matName,
                hideFlags = HideFlags.HideAndDontSave,
                mainTexture = tex,
                color = Color.white
            };
            if (mat.HasProperty("_Glossiness")) mat.SetFloat("_Glossiness", smoothness);
            if (mat.HasProperty("_Metallic")) mat.SetFloat("_Metallic", 0.0f);
            return mat;
        }
    }
}
