using System.Collections.Generic;
using UnityEngine;

namespace YandereMod
{
    /// <summary>
    /// Twin tails and skirt panels on top of the animation: springs that react to how she really moves and looks, and
    /// skirt panels that stay out of the legs' way. Works on world-space bone arrays, so it can be run outside Unity.
    /// </summary>
    internal sealed class AnimDangles
    {
        internal sealed class Dangle
        {
            internal int Bone;
            internal Vector3 Axis;
            internal float Length, Side;   // Length in model units
            internal char Skirt;           // 'F','B','L','R' for skirt panels, 0 for hair
            internal AnimSpring Spring;
        }

        internal readonly List<Dangle> All = new List<Dangle>();
        private readonly SkinData _d;
        private readonly AnimSphere[] _spheres = new AnimSphere[4];

        internal AnimDangles(SkinData data)
        {
            _d = data;
            int hips = data.Index("Hips");
            for (int i = 0; i < data.Bones.Length; i++)
            {
                SkinBone b = data.Bones[i];
                bool skirt = b.Name.StartsWith("Skirt"), tail = b.Name.StartsWith("TwinTail");
                if ((!skirt && !tail) || b.Parent < 0) continue;
                Vector3 end = EndOf(i);
                All.Add(new Dangle
                {
                    Bone = i, Axis = end.normalized, Length = Mathf.Max(0.03f, end.magnitude),
                    Skirt = skirt ? b.Name[b.Name.Length - 1] : '\0',
                    Side = hips >= 0 && b.Model.x + end.x < data.Bones[hips].Model.x ? -1f : 1f,
                    Spring = tail
                        ? new AnimSpring { Stiffness = 160f, Keep = 0.9f, Gravity = 0.15f, MaxAngle = 40f }
                        : new AnimSpring { Stiffness = 340f, Keep = 0.82f, Gravity = 0f, MaxAngle = 22f }
                });
            }
        }

        internal void Reset()
        {
            foreach (Dangle d in All) d.Spring.Reset();
        }

        /// <summary>From a bone to the end of what hangs from it: its child bone, or a way past the middle of the
        /// vertices it moves.</summary>
        private Vector3 EndOf(int bone)
        {
            for (int c = bone + 1; c < _d.Bones.Length; c++)
                if (_d.Bones[c].Parent == bone && _d.Bones[c].Local.sqrMagnitude > 1e-4f) return _d.Bones[c].Local;
            Vector3 sum = Vector3.zero;
            float total = 0f;
            foreach (SkinMesh m in _d.Meshes)
                for (int i = 0; i < m.Vertices.Length; i++)
                {
                    BoneWeight w = m.Weights[i];
                    float k = (w.boneIndex0 == bone ? w.weight0 : 0f) + (w.boneIndex1 == bone ? w.weight1 : 0f) +
                              (w.boneIndex2 == bone ? w.weight2 : 0f) + (w.boneIndex3 == bone ? w.weight3 : 0f);
                    sum += m.Vertices[i] * k;
                    total += k;
                }
            Vector3 end = total > 0f ? (sum / total - _d.Bones[bone].Model) * 1.6f : Vector3.zero;
            return end.sqrMagnitude > 1e-3f ? end : new Vector3(0f, -0.15f, 0f);
        }

        /// <param name="pose">this frame's animation</param>
        /// <param name="pos">world bone positions; dangling bones are overwritten</param>
        /// <param name="rot">world bone rotations; dangling bones are overwritten with the result</param>
        internal void Step(AnimPose pose, Vector3[] pos, Quaternion[] rot, float scale, float dt)
        {
            if (All.Count == 0) return;
            SetSphere(0, "Head", new Vector3(0f, 0.11f, 0f), 0.115f, pos, rot, scale);
            SetSphere(1, "Chest", new Vector3(0f, 0.04f, 0f), 0.11f, pos, rot, scale);
            SetSphere(2, "UpperArmL", Vector3.zero, 0.055f, pos, rot, scale);
            SetSphere(3, "UpperArmR", Vector3.zero, 0.055f, pos, rot, scale);

            LegAngles("L", -1f, pos, rot, out float forwardL, out float outL);
            LegAngles("R", 1f, pos, rot, out float forwardR, out float outR);

            foreach (Dangle d in All)   // file order is parents first
            {
                Quaternion local = pose.Rot[d.Bone];
                if (d.Skirt != '\0')
                {
                    // the panel stays out of a leg's way: top up whatever swing the clip already gives it (the first few
                    // degrees of a thigh stay inside the flare by themselves)
                    float leg = d.Skirt == 'F' ? Mathf.Max(forwardL, forwardR)
                        : d.Skirt == 'B' ? Mathf.Max(-forwardL, -forwardR)
                        : d.Side < 0f ? outL : outR;
                    Vector3 hang = local * Vector3.down;
                    float has = Mathf.Atan2(d.Skirt == 'F' ? hang.z : d.Skirt == 'B' ? -hang.z : hang.x * d.Side, -hang.y) * Mathf.Rad2Deg;
                    float push = Mathf.Clamp((leg - 15f) * 0.9f - has, 0f, 60f);
                    if (d.Skirt == 'F') local = AnimMath.AngleAxis(-push, Vector3.right) * local;
                    else if (d.Skirt == 'B') local = AnimMath.AngleAxis(push, Vector3.right) * local;
                    else local = AnimMath.AngleAxis(d.Side * push, Vector3.forward) * local;
                }
                int p = _d.Bones[d.Bone].Parent;
                pos[d.Bone] = pos[p] + rot[p] * (_d.Bones[d.Bone].Local * scale);
                rot[d.Bone] = d.Spring.Step(pos[d.Bone], rot[p] * local, d.Axis, d.Length * scale, dt,
                    d.Skirt == '\0' ? _spheres : null);
            }
        }

        private void SetSphere(int i, string bone, Vector3 offset, float radius, Vector3[] pos, Quaternion[] rot, float scale)
        {
            int b = _d.Index(bone);
            _spheres[i] = b < 0 ? default : new AnimSphere { Center = pos[b] + rot[b] * (offset * scale), Radius = radius * scale };
        }

        /// <summary>How far a thigh points forwards and outwards, in degrees, relative to the hips.</summary>
        private void LegAngles(string side, float outwards, Vector3[] pos, Quaternion[] rot, out float forward, out float sideways)
        {
            forward = sideways = 0f;
            int hips = _d.Index("Hips"), thigh = _d.Index("Thigh" + side), shin = _d.Index("Shin" + side);
            if (hips < 0 || thigh < 0 || shin < 0) return;
            Vector3 d = AnimMath.Inverse(rot[hips]) * (pos[shin] - pos[thigh]);
            forward = Mathf.Atan2(d.z, -d.y) * Mathf.Rad2Deg;
            sideways = Mathf.Atan2(d.x * outwards, -d.y) * Mathf.Rad2Deg;
        }
    }
}
