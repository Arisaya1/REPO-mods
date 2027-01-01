using UnityEngine;

namespace ChibiClub
{
    /// <summary>The six animated joints of a model, found by name. Missing parts are simply skipped.</summary>
    internal sealed class Rig
    {
        internal readonly Transform Root, Body, Head, ArmL, ArmR, LegL, LegR, EyeL, EyeR;
        private readonly Quaternion _body, _head, _armL, _armR, _legL, _legR;
        private readonly Vector3 _bodyPos;
        private float _phase, _amp;

        internal Rig(Transform root)
        {
            Root = root;
            Body = Find(root, "Body"); Head = Find(root, "Head");
            ArmL = Find(root, "ArmL"); ArmR = Find(root, "ArmR");
            LegL = Find(root, "LegL"); LegR = Find(root, "LegR");
            EyeL = Find(root, "EyeL"); EyeR = Find(root, "EyeR");
            if (Body) { _body = Body.localRotation; _bodyPos = Body.localPosition; }
            if (Head) _head = Head.localRotation;
            if (ArmL) _armL = ArmL.localRotation;
            if (ArmR) _armR = ArmR.localRotation;
            if (LegL) _legL = LegL.localRotation;
            if (LegR) _legR = LegR.localRotation;
        }

        private static Transform Find(Transform root, string name)
        {
            foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
                if (t.name == name) return t;
            return null;
        }

        /// <summary>One frame of offsets on top of the walk cycle. Angles in degrees, lengths in metres.</summary>
        internal struct Pose
        {
            public Vector3 ArmL, ArmR, Head, Body;
            public float Lift;
        }

        /// <summary>
        /// speed drives the walk (stride in metres per leg cycle). Arms: -x raises them forward, +/-z spreads them.
        /// Offsets are eased, so switching pose never snaps.
        /// </summary>
        internal void Apply(float speed, float stride, float legSwing, Pose pose, float dt)
        {
            _amp = Mathf.MoveTowards(_amp, speed > 0.12f ? Mathf.Clamp01(speed / 1.5f) : 0f, dt * 4f);
            _phase += speed / Mathf.Max(0.05f, stride) * Mathf.PI * 2f * dt;
            float s = Mathf.Sin(_phase) * _amp;
            float ease = 1f - Mathf.Exp(-12f * dt);

            if (LegL) LegL.localRotation = _legL * Quaternion.Euler(s * legSwing, 0f, 0f);
            if (LegR) LegR.localRotation = _legR * Quaternion.Euler(-s * legSwing, 0f, 0f);
            Turn(ArmL, _armL * Quaternion.Euler(pose.ArmL) * Quaternion.Euler(-s * legSwing * 0.6f, 0f, 0f), ease);
            Turn(ArmR, _armR * Quaternion.Euler(pose.ArmR) * Quaternion.Euler(s * legSwing * 0.6f, 0f, 0f), ease);
            Turn(Head, _head * Quaternion.Euler(pose.Head), ease);
            if (Body)
            {
                Turn(Body, _body * Quaternion.Euler(pose.Body) * Quaternion.Euler(0f, 0f, s * 4f), ease);
                Body.localPosition = _bodyPos + Vector3.up * (pose.Lift + Mathf.Abs(s) * 0.025f);
            }
        }

        private static void Turn(Transform t, Quaternion to, float ease)
        {
            if (t) t.localRotation = Quaternion.Slerp(t.localRotation, to, ease);
        }
    }
}
