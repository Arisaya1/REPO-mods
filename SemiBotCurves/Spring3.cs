using UnityEngine;

namespace SemiBotCurves
{
    /// <summary>
    /// Damped spring toward zero, driven by a forcing acceleration. State is position and velocity only.
    /// Fixed-size substeps with a capped catch-up, a hard offset limit and finite-value guards.
    /// </summary>
    internal sealed class Spring3
    {
        internal const float Substep = 1f / 120f;
        internal const int MaxSubsteps = 12;          // a long hitch simulates at most 0.1 s
        internal const float MaxSpeed = 6f;           // m/s

        internal Vector3 Position;
        internal Vector3 Velocity;

        internal void Reset()
        {
            Position = Vector3.zero;
            Velocity = Vector3.zero;
        }

        internal void Impulse(Vector3 deltaVelocity)
        {
            if (!MathUtil.Finite(deltaVelocity)) return;
            Velocity = Vector3.ClampMagnitude(Velocity + deltaVelocity, MaxSpeed);
        }

        internal void Step(Vector3 forcing, float dt, float stiffness, float damping, float maxOffset)
        {
            if (!MathUtil.Finite(dt) || dt <= 0f) return;
            if (!MathUtil.Finite(forcing)) forcing = Vector3.zero;
            if (!MathUtil.Finite(maxOffset) || maxOffset < 0f) maxOffset = 0f;

            float total = Mathf.Min(dt, Substep * MaxSubsteps);
            int steps = Mathf.Clamp(Mathf.CeilToInt(total / Substep - 0.001f), 1, MaxSubsteps);
            float h = total / steps;

            for (int i = 0; i < steps; i++)
            {
                Velocity += (forcing - Position * stiffness - Velocity * damping) * h;
                Velocity = Vector3.ClampMagnitude(Velocity, MaxSpeed);
                Position += Velocity * h;

                float m = Position.magnitude;
                if (m > maxOffset)
                {
                    Vector3 n = Position / m;
                    Position = n * maxOffset;
                    float outward = Vector3.Dot(Velocity, n);
                    if (outward > 0f) Velocity -= n * outward;   // don't stick to the limit
                }
            }

            if (!MathUtil.Finite(Position) || !MathUtil.Finite(Velocity)) { Reset(); return; }

            // snap to exact rest so idle avatars stop rebuilding their meshes
            if (forcing.sqrMagnitude < 1e-6f && Position.sqrMagnitude < 4e-10f && Velocity.sqrMagnitude < 4e-8f) Reset();
        }
    }
}
