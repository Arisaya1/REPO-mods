using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEngine;

namespace CowMod
{
    /// <summary>
    /// Minimal Wavefront OBJ reader (v / vt / vn / f). Unity cannot load OBJ at runtime, and the
    /// game has no Unity project here, so the cow mesh is built from the loose file.
    ///
    /// OBJ is right-handed and Unity is left-handed: X is mirrored and the triangle winding is
    /// reversed. The mesh is re-centred on X/Z with its feet on y = 0. In this model +Z is the
    /// cow's face, which matches Unity's forward axis.
    /// </summary>
    internal static class ObjLoader
    {
        internal static Bounds LastBounds;

        internal static Mesh Load(string path)
        {
            var positions = new List<Vector3>();
            var texCoords = new List<Vector2>();
            var normalsIn = new List<Vector3>();

            var verts = new List<Vector3>();
            var uvs = new List<Vector2>();
            var norms = new List<Vector3>();
            var tris = new List<int>();
            var map = new Dictionary<long, int>();
            bool hasNormals = true;

            foreach (string raw in File.ReadLines(path))
            {
                if (raw.Length < 2)
                    continue;

                string line = raw.Trim();

                if (line.StartsWith("v "))
                {
                    string[] p = line.Split(new[] { ' ' }, System.StringSplitOptions.RemoveEmptyEntries);
                    positions.Add(new Vector3(-F(p[1]), F(p[2]), F(p[3])));
                }
                else if (line.StartsWith("vt "))
                {
                    string[] p = line.Split(new[] { ' ' }, System.StringSplitOptions.RemoveEmptyEntries);
                    texCoords.Add(new Vector2(F(p[1]), F(p[2])));
                }
                else if (line.StartsWith("vn "))
                {
                    string[] p = line.Split(new[] { ' ' }, System.StringSplitOptions.RemoveEmptyEntries);
                    normalsIn.Add(new Vector3(-F(p[1]), F(p[2]), F(p[3])));
                }
                else if (line.StartsWith("f "))
                {
                    string[] p = line.Split(new[] { ' ' }, System.StringSplitOptions.RemoveEmptyEntries);
                    int count = p.Length - 1;
                    if (count < 3)
                        continue;

                    var idx = new int[count];
                    for (int i = 0; i < count; i++)
                        idx[i] = Vertex(p[i + 1], positions, texCoords, normalsIn, verts, uvs, norms, map, ref hasNormals);

                    // Fan triangulation with reversed winding.
                    for (int i = 1; i < count - 1; i++)
                    {
                        tris.Add(idx[0]);
                        tris.Add(idx[i + 1]);
                        tris.Add(idx[i]);
                    }
                }
            }

            if (verts.Count == 0 || tris.Count == 0)
                return null;

            // Feet on the ground, centred on X/Z.
            Vector3 min = verts[0];
            Vector3 max = verts[0];
            foreach (Vector3 v in verts)
            {
                min = Vector3.Min(min, v);
                max = Vector3.Max(max, v);
            }

            Vector3 offset = new Vector3(-(min.x + max.x) * 0.5f, -min.y, -(min.z + max.z) * 0.5f);
            for (int i = 0; i < verts.Count; i++)
                verts[i] += offset;

            var mesh = new Mesh { name = "CowMesh" };
            if (verts.Count > 65000)
                mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;

            mesh.SetVertices(verts);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(tris, 0);

            if (hasNormals)
                mesh.SetNormals(norms);
            else
                mesh.RecalculateNormals();

            mesh.RecalculateBounds();
            LastBounds = mesh.bounds;
            return mesh;
        }

        private static int Vertex(
            string token,
            List<Vector3> positions, List<Vector2> texCoords, List<Vector3> normalsIn,
            List<Vector3> verts, List<Vector2> uvs, List<Vector3> norms,
            Dictionary<long, int> map, ref bool hasNormals)
        {
            string[] parts = token.Split('/');
            int v = Index(parts[0], positions.Count);
            int vt = parts.Length > 1 && parts[1].Length > 0 ? Index(parts[1], texCoords.Count) : -1;
            int vn = parts.Length > 2 && parts[2].Length > 0 ? Index(parts[2], normalsIn.Count) : -1;

            long key = ((long)(v + 1) << 42) | ((long)(vt + 1) << 21) | (long)(vn + 1);
            if (map.TryGetValue(key, out int existing))
                return existing;

            int index = verts.Count;
            verts.Add(positions[v]);
            uvs.Add(vt >= 0 ? texCoords[vt] : Vector2.zero);

            if (vn >= 0)
                norms.Add(normalsIn[vn]);
            else
            {
                norms.Add(Vector3.up);
                hasNormals = false;
            }

            map[key] = index;
            return index;
        }

        // OBJ indices are 1-based; negative values count back from the end.
        private static int Index(string text, int count)
        {
            int i = int.Parse(text, CultureInfo.InvariantCulture);
            return i > 0 ? i - 1 : count + i;
        }

        private static float F(string text)
        {
            return float.Parse(text, NumberStyles.Float, CultureInfo.InvariantCulture);
        }
    }
}
