using System;
using System.Collections.Generic;
using System.IO;
using RepoModKit;
using UnityEngine;

namespace SemiBotCurves
{
    /// <summary>Loads assets\curves.obj + curves.png once. Every avatar clones the template meshes.</summary>
    internal static class CurveAssets
    {
        internal const int BreastL = 0, BreastR = 1, ButtL = 2, ButtR = 3;
        internal static readonly string[] Names = { "BreastL", "BreastR", "ButtL", "ButtR" };

        internal sealed class Template
        {
            internal Mesh Mesh;
            internal Vector3[] Rest, RestNormals, CalculatedRest;
            internal int[] Triangles, Weld;
            internal int WeldGroups;
            internal float[] Weights;
            internal float Depth;
            internal float NormalSign;   // +1 when calculated normals agree with the file's normals
        }

        internal static readonly Template[] Parts = new Template[4];
        internal static Material Material;

        private static bool _tried, _ready;

        internal static bool EnsureLoaded()
        {
            if (_tried) return _ready;
            _tried = true;
            try { _ready = Load(); }
            catch (Exception e) { Kit.Error("asset load failed, avatars stay vanilla: " + e); }
            return _ready;
        }

        private static bool Load()
        {
            string dir = Path.Combine(Kit.PluginDir, "assets");
            string obj = Path.Combine(dir, "curves.obj");
            string png = Path.Combine(dir, "curves.png");
            bool missing = false;
            if (!File.Exists(obj)) { Kit.Error("missing asset: " + obj); missing = true; }
            if (!File.Exists(png)) { Kit.Error("missing asset: " + png); missing = true; }
            if (missing) return false;

            Dictionary<string, Mesh> meshes = ObjLoader.LoadObjGroups(obj, null);
            if (meshes == null) return false;
            for (int i = 0; i < Names.Length; i++)
            {
                if (!meshes.TryGetValue(Names[i], out Mesh mesh)) { Kit.Error("object '" + Names[i] + "' missing in " + obj); return false; }
                Parts[i] = Prepare(mesh);
                if (Parts[i].Depth <= 0.01f) { Kit.Error("object '" + Names[i] + "' does not extend toward +Z in " + obj); return false; }
            }

            Texture2D tex = ObjLoader.LoadPng(png, "SemiBotCurves");
            if (tex == null) return false;
            tex.wrapMode = TextureWrapMode.Repeat;
            Material = ObjLoader.CreateTexturedMaterial(tex, "SemiBotCurves", 0.3f);
            Kit.Info($"assets loaded from {dir}; depth breast {Parts[BreastL].Depth:0.000} m, butt {Parts[ButtL].Depth:0.000} m");
            return Material != null;
        }

        private static Template Prepare(Mesh mesh)
        {
            var t = new Template { Mesh = mesh, Rest = mesh.vertices, RestNormals = mesh.normals, Triangles = mesh.triangles };
            t.Depth = CurveMath.Depth(t.Rest);
            t.Weights = CurveMath.Weights(t.Rest, t.Depth);
            t.Weld = CurveMath.Weld(t.Rest, out t.WeldGroups);
            t.CalculatedRest = new Vector3[t.Rest.Length];
            CurveMath.SmoothNormals(t.Rest, t.Triangles, t.Weld, new Vector3[t.WeldGroups], t.CalculatedRest);
            float agreement = 0f;
            for (int i = 0; i < t.Rest.Length; i++) agreement += Vector3.Dot(t.CalculatedRest[i], t.RestNormals[i]);
            t.NormalSign = agreement < 0f ? -1f : 1f;
            if (t.NormalSign < 0f) Kit.Warn("'" + mesh.name + "': triangle winding disagrees with its normals (may render inside out)");
            return t;
        }
    }
}
