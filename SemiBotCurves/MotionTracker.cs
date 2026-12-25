using UnityEngine;

namespace SemiBotCurves
{
    /// <summary>
    /// Turns successive positions/rotations of one attachment root into a smoothed linear acceleration and a
    /// bounded change of angular velocity. Teleports and hitches reset the history instead of producing a kick.
    /// </summary>
    internal sealed class MotionTracker
    {
        internal const float SmoothingSeconds = 0.045f;   // velocity low-pass: hides network/physics stepping
        internal const float TeleportDistance = 1.5f;     // metres in one frame
        internal const float TeleportSpeed = 40f;         // m/s (only counted beyond 0.3 m)
        internal const float TeleportRadians = 1.75f;     // ~100 degrees in one frame
        internal const float MaxGapSeconds = 0.25f;
        internal const float MaxAcceleration = 60f;       // m/s^2
        internal const float AccelerationDeadZone = 0.25f;
        internal const float MaxAngularStep = 6f;         // rad/s of angular velocity change per frame

        private int _samples;
        private Vector3 _position, _offset, _velocity, _angular;
        private Quaternion _rotation;

        internal void Reset()
        {
            _samples = 0;
            _velocity = Vector3.zero;
            _angular = Vector3.zero;
        }

        /// <summary>
        /// Feed one frame. With useRootVelocity the velocity is rootVelocity plus the attachment's own movement
        /// relative to root (animation bob); otherwise it is the observed movement. Returns true when the
        /// history had to be thrown away (teleport, hitch, bad input), so the caller can reset its spring too.
        /// </summary>
        internal bool Sample(Vector3 position, Vector3 root, bool useRootVelocity, Vector3 rootVelocity,
            Quaternion rotation, float dt, out Vector3 acceleration, out Vector3 angularStep)
        {
            acceleration = Vector3.zero;
            angularStep = Vector3.zero;

            if (!MathUtil.Finite(dt) || dt <= 0f) return false;   // paused: keep everything as it is
            if (!MathUtil.Finite(position) || !MathUtil.Finite(root) || !MathUtil.Finite(rotation))
            {
                Reset();
                return true;
            }

            Vector3 offset = position - root;
            if (_samples == 0) { Store(position, offset, rotation); _samples = 1; return false; }

            float moved = (position - _position).magnitude;
            Vector3 turn = MathUtil.RotationVector(rotation * MathUtil.Conjugate(_rotation));
            if (dt > MaxGapSeconds || moved > TeleportDistance || (moved > 0.3f && moved / dt > TeleportSpeed)
                || turn.magnitude > TeleportRadians)
            {
                Reset();
                Store(position, offset, rotation);
                _samples = 1;
                return true;
            }

            Vector3 rawVelocity = useRootVelocity && MathUtil.Finite(rootVelocity)
                ? rootVelocity + (offset - _offset) / dt
                : (position - _position) / dt;
            Vector3 rawAngular = turn / dt;
            Store(position, offset, rotation);

            if (_samples == 1)   // first velocity: adopt it, no kick for already-moving avatars
            {
                _velocity = rawVelocity;
                _angular = rawAngular;
                _samples = 2;
                return false;
            }

            float k = 1f - Mathf.Exp(-dt / SmoothingSeconds);
            Vector3 velocity = _velocity + (rawVelocity - _velocity) * k;
            Vector3 angular = _angular + (rawAngular - _angular) * k;

            acceleration = Vector3.ClampMagnitude((velocity - _velocity) / dt, MaxAcceleration);
            if (acceleration.magnitude < AccelerationDeadZone) acceleration = Vector3.zero;
            angularStep = Vector3.ClampMagnitude(angular - _angular, MaxAngularStep);

            _velocity = velocity;
            _angular = angular;
            return false;
        }

        private void Store(Vector3 position, Vector3 offset, Quaternion rotation)
        {
            _position = position;
            _offset = offset;
            _rotation = rotation;
        }
    }
}
