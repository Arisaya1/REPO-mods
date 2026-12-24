using UnityEngine;

namespace YandereMod
{
    /// <summary>
    /// The few quaternion operations the animation code needs, written in managed C#. Unity's own Slerp, AngleAxis,
    /// FromToRotation and Euler are engine calls; keeping these managed lets the clip, mixer and spring code run
    /// (and be tested) outside the game.
    /// </summary>
    internal static class AnimMath
    {
        internal static Quaternion Normalize(Quaternion q)
        {
            float m = Mathf.Sqrt(q.x * q.x + q.y * q.y + q.z * q.z + q.w * q.w);
            return m < 1e-8f ? Quaternion.identity : new Quaternion(q.x / m, q.y / m, q.z / m, q.w / m);
        }

        internal static float Dot(Quaternion a, Quaternion b) => a.x * b.x + a.y * b.y + a.z * b.z + a.w * b.w;

        internal static Quaternion Inverse(Quaternion q) => new Quaternion(-q.x, -q.y, -q.z, q.w);

        internal static Quaternion Slerp(Quaternion a, Quaternion b, float t)
        {
            if (t <= 0f) return a;
            float dot = Dot(a, b);
            if (dot < 0f) { b = new Quaternion(-b.x, -b.y, -b.z, -b.w); dot = -dot; }
            if (t >= 1f) return b;
            float wa = 1f - t, wb = t;
            if (dot < 0.9995f)
            {
                float th = Mathf.Acos(dot), s = Mathf.Sin(th);
                wa = Mathf.Sin(wa * th) / s;
                wb = Mathf.Sin(wb * th) / s;
            }
            return Normalize(new Quaternion(a.x * wa + b.x * wb, a.y * wa + b.y * wb, a.z * wa + b.z * wb, a.w * wa + b.w * wb));
        }

        internal static Quaternion AngleAxis(float degrees, Vector3 axis)
        {
            axis = axis.normalized;
            float half = degrees * Mathf.Deg2Rad * 0.5f, s = Mathf.Sin(half);
            return new Quaternion(axis.x * s, axis.y * s, axis.z * s, Mathf.Cos(half));
        }

        /// <summary>Shortest rotation taking direction a to direction b.</summary>
        internal static Quaternion FromTo(Vector3 a, Vector3 b)
        {
            a = a.normalized; b = b.normalized;
            float d = Vector3.Dot(a, b);
            if (d > 0.99999f) return Quaternion.identity;
            if (d < -0.99999f)
            {
                Vector3 axis = Vector3.Cross(a, Vector3.right);
                if (axis.sqrMagnitude < 1e-6f) axis = Vector3.Cross(a, Vector3.up);
                return AngleAxis(180f, axis);
            }
            Vector3 c = Vector3.Cross(a, b);
            return Normalize(new Quaternion(c.x, c.y, c.z, 1f + d));
        }

        internal static float Smooth(float t)
        {
            t = Mathf.Clamp01(t);
            return t * t * (3f - 2f * t);
        }

        /// <summary>Frame-rate independent blend factor for exponential damping.</summary>
        internal static float Damp(float rate, float dt) => 1f - Mathf.Exp(-rate * dt);
    }
}
