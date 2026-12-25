using System.Collections.Generic;
using UnityEngine;

namespace SemiBotCurves
{
    internal struct SpringParams
    {
        internal float Stiffness;    // omega^2
        internal float Damping;      // 2 * zeta * omega
        internal float MaxOffset;    // metres
        internal float Coupling;     // how strongly avatar motion drives the spring
    }

    /// <summary>Firmness tuning and mesh deformation. Plain arrays only, so it runs in the test harness.</summary>
    internal static class CurveMath
    {
        // firmness 0                              firmness 100
        private const float SoftHz = 1.9f, FirmHz = 7.5f;
        private const float SoftDampingRatio = 0.10f, FirmDampingRatio = 0.90f;
        private const float SoftMaxOffset = 0.09f, FirmMaxOffset = 0.008f;   // metres at scale 1
        private const float SoftCoupling = 1.25f, FirmCoupling = 1.0f;

        private const float SquashPerDepth = 0.35f, MaxSquash = 0.12f;
        internal const float MaxMeshOffsetOfDepth = 0.45f;

        internal static SpringParams Params(float firmness01, float scale)
        {
            float f = MathUtil.Finite(firmness01) ? Mathf.Clamp01(firmness01) : 0.5f;
            if (!MathUtil.Finite(scale) || scale < 0f) scale = 0f;
            float omega = 2f * Mathf.PI * Mathf.Lerp(SoftHz, FirmHz, f);
            return new SpringParams
            {
                Stiffness = omega * omega,
                Damping = 2f * Mathf.Lerp(SoftDampingRatio, FirmDampingRatio, f) * omega,
                MaxOffset = Mathf.Lerp(SoftMaxOffset, FirmMaxOffset, f) * scale,
                Coupling = Mathf.Lerp(SoftCoupling, FirmCoupling, f)
            };
        }

        /// <summary>How far past its 100% position a pair root moves, in baseline half spacings: 0 up to 100% size.</summary>
        internal static float ExtraSpread(float size) => MathUtil.Finite(size) ? Mathf.Max(1f, size) - 1f : 0f;

        /// <summary>Root position at a size. spread is the signed baseline half spacing, in the position's own space.</summary>
        internal static Vector3 SizedPosition(Vector3 position, Vector3 spread, float size) =>
            position + spread * ExtraSpread(size);

        /// <summary>0 at the root (planted), 1 at the tip.</summary>
        internal static float Weight(float z, float depth) =>
            depth > 0f ? Mathf.Pow(Mathf.Clamp01(z / depth), 1.5f) : 0f;

        internal static float Depth(Vector3[] rest)
        {
            float d = 0f;
            foreach (Vector3 v in rest) if (v.z > d) d = v.z;
            return d;
        }

        internal static float[] Weights(Vector3[] rest, float depth)
        {
            var w = new float[rest.Length];
            for (int i = 0; i < rest.Length; i++) w[i] = Weight(rest[i].z, depth);
            return w;
        }

        internal static Vector3 ClampMeshOffset(Vector3 offset, float depth) =>
            MathUtil.Finite(offset) ? Vector3.ClampMagnitude(offset, depth * MaxMeshOffsetOfDepth) : Vector3.zero;

        /// <summary>Move vertices by offset * weight, thinning when stretched outward and bulging when pushed in.</summary>
        internal static void Deform(Vector3[] rest, float[] weights, Vector3 offset, float depth, Vector3[] output)
        {
            offset = ClampMeshOffset(offset, depth);
            float squash = depth > 0f ? Mathf.Clamp(offset.z / depth * SquashPerDepth, -MaxSquash, MaxSquash) : 0f;
            for (int i = 0; i < rest.Length; i++)
            {
                float w = weights[i];
                Vector3 v = rest[i];
                float side = 1f - squash * w;
                output[i] = new Vector3(v.x * side + offset.x * w, v.y * side + offset.y * w, v.z + offset.z * w);
            }
        }

        /// <summary>Group vertices that share a position (the OBJ splits them at UV seams).</summary>
        internal static int[] Weld(Vector3[] vertices, out int groups)
        {
            var ids = new Dictionary<(int, int, int), int>();
            var weld = new int[vertices.Length];
            for (int i = 0; i < vertices.Length; i++)
            {
                Vector3 v = vertices[i];
                var key = (Mathf.RoundToInt(v.x * 100000f), Mathf.RoundToInt(v.y * 100000f), Mathf.RoundToInt(v.z * 100000f));
                if (!ids.TryGetValue(key, out int id)) { id = ids.Count; ids[key] = id; }
                weld[i] = id;
            }
            groups = ids.Count;
            return weld;
        }

        /// <summary>Area-weighted normals, smooth across welded vertices. accum needs one slot per weld group.</summary>
        internal static void SmoothNormals(Vector3[] vertices, int[] triangles, int[] weld, Vector3[] accum, Vector3[] output)
        {
            for (int i = 0; i < accum.Length; i++) accum[i] = Vector3.zero;
            for (int t = 0; t + 2 < triangles.Length; t += 3)
            {
                int a = triangles[t], b = triangles[t + 1], c = triangles[t + 2];
                Vector3 n = Vector3.Cross(vertices[b] - vertices[a], vertices[c] - vertices[a]);
                accum[weld[a]] += n;
                accum[weld[b]] += n;
                accum[weld[c]] += n;
            }
            for (int i = 0; i < output.Length; i++)
            {
                Vector3 n = accum[weld[i]];
                float m = n.magnitude;
                output[i] = m > 1e-12f ? n / m : Vector3.forward;
            }
        }
    }
}
