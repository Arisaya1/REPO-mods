using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEngine;

namespace MattMod
{
    public static class ObjLoader
    {
        public static Mesh LoadObj(string path, string meshName)
        {
            if (!File.Exists(path))
            {
                Plugin.Log.LogError($"[ObjLoader] Missing OBJ file: {path}");
                return null;
            }

            var rawVerts = new List<Vector3>(1500);
            var rawUvs = new List<Vector2>(1500);
            var rawNorms = new List<Vector3>(1500);

            var outVerts = new List<Vector3>(2000);
            var outUvs = new List<Vector2>(2000);
            var outNorms = new List<Vector3>(2000);
            var outTris = new List<int>(4000);
            var vertCache = new Dictionary<(int, int, int), int>(2000);

            bool hasNorms = false;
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
                    {
                        rawVerts.Add(new Vector3(
                            float.Parse(p[1], inv),
                            float.Parse(p[2], inv),
                            float.Parse(p[3], inv)));
                    }
                }
                else if (line.StartsWith("vt "))
                {
                    string[] p = line.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                    if (p.Length >= 3)
                    {
                        rawUvs.Add(new Vector2(
                            float.Parse(p[1], inv),
                            float.Parse(p[2], inv)));
                    }
                }
                else if (line.StartsWith("vn "))
                {
                    string[] p = line.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                    if (p.Length >= 4)
                    {
                        rawNorms.Add(new Vector3(
                            float.Parse(p[1], inv),
                            float.Parse(p[2], inv),
                            float.Parse(p[3], inv)));
                    }
                }
                else if (line.StartsWith("f "))
                {
                    string[] p = line.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                    if (p.Length < 4) continue;

                    int[] faceIdx = new int[p.Length - 1];
                    for (int i = 1; i < p.Length; i++)
                    {
                        string[] sub = p[i].Split('/');
                        int vi = ParseIndex(sub[0], rawVerts.Count);
                        int ti = (sub.Length > 1 && sub[1].Length > 0) ? ParseIndex(sub[1], rawUvs.Count) : -1;
                        int ni = (sub.Length > 2 && sub[2].Length > 0) ? ParseIndex(sub[2], rawNorms.Count) : -1;

                        var key = (vi, ti, ni);
                        if (!vertCache.TryGetValue(key, out int idx))
                        {
                            idx = outVerts.Count;
                            vertCache[key] = idx;
                            outVerts.Add(vi >= 0 && vi < rawVerts.Count ? rawVerts[vi] : Vector3.zero);
                            outUvs.Add(ti >= 0 && ti < rawUvs.Count ? rawUvs[ti] : Vector2.zero);
                            if (ni >= 0 && ni < rawNorms.Count)
                            {
                                outNorms.Add(rawNorms[ni]);
                                hasNorms = true;
                            }
                            else
                            {
                                outNorms.Add(Vector3.up);
                            }
                        }
                        faceIdx[i - 1] = idx;
                    }

                    for (int k = 1; k < faceIdx.Length - 1; k++)
                    {
                        outTris.Add(faceIdx[0]);
                        outTris.Add(faceIdx[k]);
                        outTris.Add(faceIdx[k + 1]);
                    }
                }
            }

            var mesh = new Mesh
            {
                name = meshName,
                hideFlags = HideFlags.HideAndDontSave
            };
            if (outVerts.Count > 65535)
                mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;

            mesh.SetVertices(outVerts);
            mesh.SetUVs(0, outUvs);
            mesh.SetTriangles(outTris, 0);
            if (hasNorms)
                mesh.SetNormals(outNorms);
            else
                mesh.RecalculateNormals();
            mesh.RecalculateBounds();

            Plugin.Log.LogInfo($"[ObjLoader] Loaded '{meshName}': {outVerts.Count} verts, {outTris.Count / 3} tris, bounds={mesh.bounds.size}");
            return mesh;
        }

        private static int ParseIndex(string s, int count)
        {
            int v = int.Parse(s, CultureInfo.InvariantCulture);
            return v < 0 ? count + v : v - 1;
        }

        public static Texture2D LoadPng(string path, string texName)
        {
            if (!File.Exists(path))
            {
                Plugin.Log.LogError($"[ObjLoader] Missing PNG file: {path}");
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
                Plugin.Log.LogError($"[ObjLoader] ImageConversion.LoadImage failed for: {path}");
                UnityEngine.Object.Destroy(tex);
                return null;
            }
            Plugin.Log.LogInfo($"[ObjLoader] Loaded texture '{texName}': {tex.width}x{tex.height}");
            return tex;
        }

        public static Material CreateTexturedMaterial(Texture2D tex, string matName, float smoothness = 0.25f)
        {
            Shader shader = Shader.Find("Standard");
            if (shader == null) shader = Shader.Find("Legacy Shaders/Diffuse");
            if (shader == null) shader = Shader.Find("Sprites/Default");

            Plugin.Log.LogInfo($"[ObjLoader] Creating material '{matName}' with shader '{(shader != null ? shader.name : "NULL")}'");
            var mat = new Material(shader)
            {
                name = matName,
                hideFlags = HideFlags.HideAndDontSave,
                mainTexture = tex,
                color = Color.white
            };
            if (mat.HasProperty("_Glossiness"))
                mat.SetFloat("_Glossiness", smoothness);
            if (mat.HasProperty("_Metallic"))
                mat.SetFloat("_Metallic", 0.0f);
            return mat;
        }
    }
}
