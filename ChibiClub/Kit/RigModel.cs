using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace RepoModKit
{
#pragma warning disable CS0649 // filled by JsonUtility
    [Serializable] internal class RigPartJson { public string name; public string parent; public float[] pivot; }
    [Serializable] internal class RigJson { public RigPartJson[] parts; }
#pragma warning restore CS0649

    /// <summary>
    /// Builds a rigid-part model from &lt;name&gt;.obj + &lt;name&gt;.png + &lt;name&gt;_rig.json next to the DLL.
    /// Rig JSON (Unity axes: +Y up, +Z forward, metres, feet at y=0):
    ///   {"parts":[{"name":"Body","parent":"","pivot":[0,0,0]},
    ///             {"name":"Head","parent":"Body","pivot":[0,1.5,0]}, ...]}
    /// Each OBJ `o` group = one part, stored relative to its pivot, nested under its parent so rotating a part
    /// turns it around its joint. Parts are named GameObjects, so RigidWalker finds them by name.
    /// </summary>
    internal static class RigModel
    {
        internal static GameObject Build(string baseName, Transform attachTo, float scale = 1f, float yawOffset = 0f, string dir = null)
        {
            if (dir == null) dir = Kit.PluginDir;
            string rigPath = Path.Combine(dir, baseName + "_rig.json");
            if (!File.Exists(rigPath)) throw new Exception("missing " + rigPath);
            RigJson rig = JsonUtility.FromJson<RigJson>(File.ReadAllText(rigPath));
            if (rig == null || rig.parts == null || rig.parts.Length == 0) throw new Exception("empty rig json " + rigPath);

            var pivots = new Dictionary<string, Vector3>();
            foreach (RigPartJson p in rig.parts)
                pivots[p.name] = p.pivot != null && p.pivot.Length >= 3 ? new Vector3(p.pivot[0], p.pivot[1], p.pivot[2]) : Vector3.zero;

            Dictionary<string, Mesh> meshes = ObjLoader.LoadObjGroups(Path.Combine(dir, baseName + ".obj"),
                n => pivots.TryGetValue(n, out Vector3 v) ? v : Vector3.zero);
            if (meshes == null || meshes.Count == 0) throw new Exception(baseName + ".obj could not be loaded");
            Material mat = ObjLoader.CreateTexturedMaterial(ObjLoader.LoadPng(Path.Combine(dir, baseName + ".png"), baseName), baseName + "Mat", 0.22f);

            var root = new GameObject(baseName + "Model");
            root.transform.SetParent(attachTo, false);
            root.transform.localRotation = Quaternion.Euler(0f, yawOffset, 0f);
            root.transform.localScale = Vector3.one * Mathf.Max(0.05f, scale);

            var made = new Dictionary<string, Transform>();
            // parents first: loop until no progress (rig order in JSON doesn't matter)
            bool progress = true;
            while (progress)
            {
                progress = false;
                foreach (RigPartJson p in rig.parts)
                {
                    if (made.ContainsKey(p.name)) continue;
                    bool hasParent = !string.IsNullOrEmpty(p.parent);
                    if (hasParent && !made.ContainsKey(p.parent)) continue;
                    Transform parent = hasParent ? made[p.parent] : root.transform;
                    var go = new GameObject(p.name);
                    go.transform.SetParent(parent, false);
                    go.transform.localPosition = pivots[p.name] - (hasParent ? pivots[p.parent] : Vector3.zero);
                    if (meshes.TryGetValue(p.name, out Mesh mesh))
                    {
                        go.AddComponent<MeshFilter>().sharedMesh = mesh;
                        var mr = go.AddComponent<MeshRenderer>();
                        mr.sharedMaterial = mat;
                    }
                    else Kit.Warn("OBJ group missing for rig part " + p.name);
                    made[p.name] = go.transform;
                    progress = true;
                }
            }
            if (made.Count < rig.parts.Length) Kit.Warn("rig parts with unknown parent skipped: " + (rig.parts.Length - made.Count));
            Kit.Info($"model '{baseName}' built: {made.Count}/{rig.parts.Length} parts, scale {scale:0.00}");
            return root;
        }
    }
}
