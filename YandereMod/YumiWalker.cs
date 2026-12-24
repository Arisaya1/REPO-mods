using RepoModKit;
using UnityEngine;

namespace YandereMod
{
    /// <summary>RigidWalker plus her own poses: carrying loot, holding the knife, and the baseball swing.</summary>
    internal sealed class YumiWalker : RigidWalker
    {
        internal YumiView view;

        protected override void Pose()
        {
            base.Pose();
            if (view == null) return;
            float t = Time.time - view.SwingStarted;

            if (view.ArmsOut)
            {
                // reaching up to rig a trap, or both hands out for a shove
                if (armL) armL.localRotation = armL0 * Quaternion.AngleAxis(-110f, Vector3.right);
                if (armR) armR.localRotation = armR0 * Quaternion.AngleAxis(-110f, Vector3.right);
                return;
            }

            if (view.Carrying)
            {
                // negative X rotation raises a hanging arm forwards
                if (armL) armL.localRotation = armL0 * Quaternion.AngleAxis(-65f, Vector3.right);
                if (armR) armR.localRotation = armR0 * Quaternion.AngleAxis(-65f, Vector3.right);
                return;
            }

            if (t >= 0f && t < 1.1f)
            {
                // 0.5 s windup (twist right, knife back), 0.15 s sweep across, then settle
                float twist, raise;
                if (t < 0.5f) { float k = Mathf.SmoothStep(0f, 1f, t / 0.5f); twist = 75f * k; raise = -50f * k; }
                else if (t < 0.65f) { float k = (t - 0.5f) / 0.15f; twist = Mathf.Lerp(75f, -95f, k); raise = -55f; }
                else { float k = Mathf.SmoothStep(0f, 1f, (t - 0.65f) / 0.45f); twist = Mathf.Lerp(-95f, 0f, k); raise = Mathf.Lerp(-55f, 0f, k); }

                if (torso) torso.localRotation = torso0 * Quaternion.AngleAxis(twist, Vector3.up);
                if (armR) armR.localRotation = armR0 * Quaternion.AngleAxis(raise, Vector3.right) * Quaternion.AngleAxis(twist * 0.35f, Vector3.up);
                if (armL) armL.localRotation = armL0 * Quaternion.AngleAxis(raise * 0.8f, Vector3.right);
                return;
            }

            if (view.Chasing && armR) armR.localRotation = armR0 * Quaternion.AngleAxis(-18f + Mathf.Sin(phase) * 8f * amp, Vector3.right);
        }
    }
}
