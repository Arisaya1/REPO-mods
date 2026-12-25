using UnityEngine;

namespace SemiBotCurves
{
    // Only managed UnityEngine math here (no engine calls), so the test harness can run it outside the game.
    internal static class MathUtil
    {
        internal static bool Finite(float f) => !float.IsNaN(f) && !float.IsInfinity(f);
        internal static bool Finite(Vector3 v) => Finite(v.x) && Finite(v.y) && Finite(v.z);
        internal static bool Finite(Quaternion q) => Finite(q.x) && Finite(q.y) && Finite(q.z) && Finite(q.w);

        /// <summary>Inverse of a unit quaternion.</summary>
        internal static Quaternion Conjugate(Quaternion q) => new Quaternion(-q.x, -q.y, -q.z, q.w);

        /// <summary>Unit quaternion as axis * angle (radians), shortest way round.</summary>
        internal static Vector3 RotationVector(Quaternion q)
        {
            float sign = q.w < 0f ? -1f : 1f;
            var v = new Vector3(q.x * sign, q.y * sign, q.z * sign);
            float s = v.magnitude;
            if (!(s > 1e-7f)) return Vector3.zero;
            float angle = 2f * Mathf.Atan2(s, q.w * sign);
            return v * (angle / s);
        }
    }
}
