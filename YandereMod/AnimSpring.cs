using UnityEngine;

namespace YandereMod
{
    internal struct AnimSphere
    {
        internal Vector3 Center;
        internal float Radius;
    }

    /// <summary>
    /// One dangling bone (twin tail segment, skirt panel). A point at the end of the bone keeps its momentum, is pulled
    /// back towards where the animation would put it, stays at bone length, within a maximum angle and outside the
    /// body spheres; the bone is then turned to point at it. World space throughout.
    /// </summary>
    internal sealed class AnimSpring
    {
        internal float Stiffness = 180f;  // pull towards the animated direction (angular frequency squared)
        internal float Keep = 0.9f;       // momentum kept per 1/60 s
        internal float Gravity;           // how much the rest direction sags towards straight down
        internal float MaxAngle = 45f;

        private Vector3 _tail, _previous;
        private bool _has;

        internal Vector3 Tail => _tail;
        internal void Reset() => _has = false;

        /// <param name="head">bone position</param>
        /// <param name="animated">bone rotation the animation asks for</param>
        /// <param name="axis">unit vector from the bone to its end, in bone space</param>
        /// <returns>the rotation to give the bone</returns>
        internal Quaternion Step(Vector3 head, Quaternion animated, Vector3 axis, float length, float dt, AnimSphere[] spheres)
        {
            Vector3 aimed = animated * axis;
            Vector3 dir = Gravity > 0f ? (aimed + Vector3.down * Gravity).normalized : aimed;
            Vector3 target = head + dir * length;
            if (!_has || (_tail - target).sqrMagnitude > length * length * 6f) { _tail = _previous = target; _has = true; }

            float step = Mathf.Min(dt, 0.05f);
            Vector3 momentum = (_tail - _previous) * Mathf.Pow(Keep, step * 60f);
            _previous = _tail;
            _tail += momentum;
            _tail += (target - _tail) * Mathf.Min(0.5f, Stiffness * step * step);   // after the momentum: same trail at any frame rate
            Constrain(head, dir, length);

            if (spheres != null)
                foreach (AnimSphere s in spheres)
                {
                    // never push harder than the resting shape, or a tail that rests against her would be bent for good
                    float r = Mathf.Min(s.Radius, Vector3.Distance(s.Center, target));
                    Vector3 off = _tail - s.Center;
                    float m = off.magnitude;
                    if (m >= r || m < 1e-5f) continue;
                    _tail = s.Center + off * (r / m);
                    Vector3 d = (_tail - head).normalized;
                    _tail = head + d * length;
                }

            return AnimMath.FromTo(aimed, _tail - head) * animated;
        }

        private void Constrain(Vector3 head, Vector3 dir, float length)
        {
            Vector3 d = _tail - head;
            d = d.sqrMagnitude < 1e-10f ? dir : d.normalized;
            float angle = Vector3.Angle(dir, d);
            if (angle > MaxAngle) d = AnimMath.Slerp(Quaternion.identity, AnimMath.FromTo(dir, d), MaxAngle / angle) * dir;
            _tail = head + d * length;
        }
    }
}
