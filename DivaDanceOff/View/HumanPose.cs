using System.Collections.Generic;
using UnityEngine;

namespace DivaDanceOff
{
    /// <summary>The standard humanoid bone set every emote and model uses (see ASSETS.md).</summary>
    internal enum HBone
    {
        Hips, Spine, Chest, UpperChest, Neck, Head,
        ShoulderL, UpperArmL, LowerArmL, HandL,
        ShoulderR, UpperArmR, LowerArmR, HandR,
        UpperLegL, LowerLegL, FootL, ToesL,
        UpperLegR, LowerLegR, FootR, ToesR
    }

    internal static class Humanoid
    {
        internal const int Count = 22;
        internal const float HipsHeight = 0.92f;

        /// <summary>Parents always come before their children in the enum.</summary>
        internal static readonly int[] Parent =
        {
            -1, 0, 1, 2, 3, 4,
            3, 6, 7, 8,
            3, 10, 11, 12,
            0, 14, 15, 16,
            0, 18, 19, 20
        };

        /// <summary>Canonical T-pose joints in metres: Y up, faces +Z, the character's right is +X.</summary>
        internal static readonly Vector3[] Rest =
        {
            new Vector3(0f, 0.92f, 0f), new Vector3(0f, 1.02f, 0f), new Vector3(0f, 1.14f, 0f), new Vector3(0f, 1.26f, 0f),
            new Vector3(0f, 1.42f, 0f), new Vector3(0f, 1.50f, 0f),
            new Vector3(-0.04f, 1.38f, 0f), new Vector3(-0.17f, 1.38f, 0f), new Vector3(-0.43f, 1.38f, 0f), new Vector3(-0.67f, 1.38f, 0f),
            new Vector3(0.04f, 1.38f, 0f), new Vector3(0.17f, 1.38f, 0f), new Vector3(0.43f, 1.38f, 0f), new Vector3(0.67f, 1.38f, 0f),
            new Vector3(-0.09f, 0.90f, 0f), new Vector3(-0.09f, 0.49f, 0f), new Vector3(-0.09f, 0.08f, 0f), new Vector3(-0.09f, 0.02f, 0.12f),
            new Vector3(0.09f, 0.90f, 0f), new Vector3(0.09f, 0.49f, 0f), new Vector3(0.09f, 0.08f, 0f), new Vector3(0.09f, 0.02f, 0.12f)
        };

        private static Dictionary<string, HBone> _names;

        /// <summary>Accepts the canonical names plus ValveBiped and Mixamo names ('.', '_', ' ' and case ignored).</summary>
        internal static bool TryParse(string name, out HBone bone)
        {
            if (_names == null)
            {
                _names = new Dictionary<string, HBone>();
                for (int i = 0; i < Count; i++) _names[((HBone)i).ToString().ToLowerInvariant()] = (HBone)i;
                string[] alias =
                {
                    "pelvis:Hips", "spine1:Chest", "spine2:UpperChest", "spine4:UpperChest", "neck1:Neck", "head1:Head",
                    "lclavicle:ShoulderL", "lupperarm:UpperArmL", "lforearm:LowerArmL", "lhand:HandL",
                    "rclavicle:ShoulderR", "rupperarm:UpperArmR", "rforearm:LowerArmR", "rhand:HandR",
                    "lthigh:UpperLegL", "lcalf:LowerLegL", "lfoot:FootL", "ltoe0:ToesL",
                    "rthigh:UpperLegR", "rcalf:LowerLegR", "rfoot:FootR", "rtoe0:ToesR",
                    "leftshoulder:ShoulderL", "leftarm:UpperArmL", "leftforearm:LowerArmL", "lefthand:HandL",
                    "rightshoulder:ShoulderR", "rightarm:UpperArmR", "rightforearm:LowerArmR", "righthand:HandR",
                    "leftupleg:UpperLegL", "leftleg:LowerLegL", "leftfoot:FootL", "lefttoebase:ToesL",
                    "rightupleg:UpperLegR", "rightleg:LowerLegR", "rightfoot:FootR", "righttoebase:ToesR"
                };
                foreach (string a in alias)
                {
                    int c = a.IndexOf(':');
                    _names[a.Substring(0, c)] = (HBone)System.Enum.Parse(typeof(HBone), a.Substring(c + 1));
                }
            }
            string n = (name ?? "").ToLowerInvariant();
            int colon = n.IndexOf(':');
            if (colon >= 0) n = n.Substring(colon + 1);
            n = n.Replace(".", "").Replace("_", "").Replace(" ", "");
            if (n.StartsWith("valvebipedbip01")) n = n.Substring("valvebipedbip01".Length);
            return _names.TryGetValue(n, out bone);
        }
    }

    /// <summary>
    /// One frame: per bone, the model-space rotation delta from the canonical T-pose, plus the hips offset
    /// in units of hips height. The same pose drives dancer models, previews and the player's semibot.
    /// </summary>
    internal sealed class HumanPose
    {
        internal readonly Quaternion[] Rot = new Quaternion[Humanoid.Count];
        internal Vector3 Hips;

        internal HumanPose() { Reset(); }

        internal void Reset()
        {
            for (int i = 0; i < Rot.Length; i++) Rot[i] = Quaternion.identity;
            Hips = Vector3.zero;
        }

        internal void CopyFrom(HumanPose o)
        {
            for (int i = 0; i < Rot.Length; i++) Rot[i] = o.Rot[i];
            Hips = o.Hips;
        }

        /// <summary>this = from blended towards `to` by w.</summary>
        internal void Blend(HumanPose from, HumanPose to, float w)
        {
            for (int i = 0; i < Rot.Length; i++) Rot[i] = Quaternion.Slerp(from.Rot[i], to.Rot[i], w);
            Hips = Vector3.Lerp(from.Hips, to.Hips, w);
        }

        /// <summary>Joint positions of the canonical skeleton in this pose (metres, model space).</summary>
        internal void Joints(Vector3[] p)
        {
            p[0] = Humanoid.Rest[0] + Hips * Humanoid.HipsHeight;
            for (int i = 1; i < Humanoid.Count; i++)
            {
                int par = Humanoid.Parent[i];
                p[i] = p[par] + Rot[par] * (Humanoid.Rest[i] - Humanoid.Rest[par]);
            }
        }
    }

    /// <summary>
    /// Authoring helper for the procedural emotes. Limbs are given as directions: x = away from the body on
    /// that side, y = up, z = forward. side is -1 for left, +1 for right. Feet are kept on the floor.
    /// </summary>
    internal sealed class PoseBuilder
    {
        private readonly Quaternion[] _local = new Quaternion[Humanoid.Count];
        private readonly Vector3[] _joints = new Vector3[Humanoid.Count];
        private Vector3 _move;
        private float _jump;

        internal void Reset()
        {
            for (int i = 0; i < _local.Length; i++) _local[i] = Quaternion.identity;
            _move = Vector3.zero;
            _jump = 0f;
            for (int s = -1; s <= 1; s += 2)
            {
                Arm(s, new Vector3(0.22f, -1f, 0f), new Vector3(0.18f, -1f, 0.08f));
                Leg(s, new Vector3(0.03f, -1f, 0f), new Vector3(0f, -1f, 0f));
            }
        }

        private static Quaternion Swing(Vector3 from, Vector3 to)
        {
            from.Normalize();
            to.Normalize();
            if (Vector3.Dot(from, to) > -0.9f) return Quaternion.FromToRotation(from, to);
            // nearly opposite: sweep through the front of the body instead of picking a random axis
            Vector3 mid = Vector3.forward;
            return Quaternion.FromToRotation(mid, to) * Quaternion.FromToRotation(from, mid);
        }

        internal void Arm(int side, Vector3 upper, Vector3 fore)
        {
            int u = side < 0 ? (int)HBone.UpperArmL : (int)HBone.UpperArmR;
            var rest = new Vector3(side, 0f, 0f);
            _local[u] = Swing(rest, new Vector3(side * upper.x, upper.y, upper.z));
            _local[u + 1] = Swing(rest, Quaternion.Inverse(_local[u]) * new Vector3(side * fore.x, fore.y, fore.z));
        }

        internal void Arm(int side, Vector3 straight) => Arm(side, straight, straight);

        internal void Leg(int side, Vector3 thigh, Vector3 shin)
        {
            int u = side < 0 ? (int)HBone.UpperLegL : (int)HBone.UpperLegR;
            _local[u] = Swing(Vector3.down, new Vector3(side * thigh.x, thigh.y, thigh.z));
            _local[u + 1] = Swing(Vector3.down, Quaternion.Inverse(_local[u]) * new Vector3(side * shin.x, shin.y, shin.z));
            _local[u + 2] = Quaternion.Inverse(_local[u] * _local[u + 1]);   // sole stays level with the hips
        }

        /// <summary>Degrees. +pitch leans forward, +yaw turns right, +roll leans left.</summary>
        internal void Hips(float pitch, float yaw, float roll) => _local[0] = Quaternion.Euler(pitch, yaw, roll);

        internal void Torso(float pitch, float yaw, float roll)
        {
            Quaternion third = Quaternion.Euler(pitch / 3f, yaw / 3f, roll / 3f);
            _local[(int)HBone.Spine] = third;
            _local[(int)HBone.Chest] = third;
            _local[(int)HBone.UpperChest] = third;
        }

        internal void Head(float pitch, float yaw, float roll)
        {
            _local[(int)HBone.Neck] = Quaternion.Euler(pitch * 0.35f, yaw * 0.35f, roll * 0.35f);
            _local[(int)HBone.Head] = Quaternion.Euler(pitch * 0.65f, yaw * 0.65f, roll * 0.65f);
        }

        /// <summary>Slide the hips (metres).</summary>
        internal void Move(float x, float z) => _move = new Vector3(x, 0f, z);

        /// <summary>Lift the lowest foot this far off the floor (metres).</summary>
        internal void Jump(float height) => _jump = Mathf.Max(0f, height);

        internal void Build(HumanPose pose)
        {
            for (int i = 0; i < Humanoid.Count; i++)
            {
                int par = Humanoid.Parent[i];
                pose.Rot[i] = par < 0 ? _local[i] : pose.Rot[par] * _local[i];
            }
            pose.Hips = _move / Humanoid.HipsHeight;
            pose.Joints(_joints);
            float low = Mathf.Min(_joints[(int)HBone.FootL].y, _joints[(int)HBone.FootR].y);
            pose.Hips.y = (Humanoid.Rest[(int)HBone.FootL].y - low + _jump) / Humanoid.HipsHeight;
        }
    }
}
