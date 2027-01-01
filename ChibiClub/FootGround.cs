using System.Collections.Generic;
using UnityEngine;

namespace ChibiClub
{
    /// <summary>Finds sole penetration after clip mixing using the exporter’s original skin weights.</summary>
    internal sealed class FootGround
    {
        private readonly SkinData _data;
        private readonly int[] _soles, _chain;
        private readonly Vector3[] _positions;
        private readonly Quaternion[] _turns;

        internal FootGround(SkinData data)
        {
            _data = data;
            _positions = new Vector3[data.Names.Length];
            _turns = new Quaternion[data.Names.Length];

            float low = float.PositiveInfinity, high = float.NegativeInfinity;
            foreach (Vector3 v in data.Vertices)
            {
                low = Mathf.Min(low, v.y);
                high = Mathf.Max(high, v.y);
            }

            // All four exports have their floor at model Y=0. Keep the heel/toe surface,
            // not the ankle pivots: pitch can put a shoe below the floor without lowering its ankle.
            float band = low + (high - low) * 0.08f;
            var soles = new List<int>();
            var used = new bool[data.Names.Length];
            for (int i = 0; i < data.Vertices.Length; i++)
            {
                if (data.Vertices[i].y > band) continue;
                soles.Add(i);
                BoneWeight w = data.Weights[i];
                Mark(w.boneIndex0, w.weight0);
                Mark(w.boneIndex1, w.weight1);
                Mark(w.boneIndex2, w.weight2);
                Mark(w.boneIndex3, w.weight3);
            }
            _soles = soles.ToArray();
            var chain = new List<int>();
            for (int i = 0; i < used.Length; i++)
                if (used[i]) chain.Add(i);  // SkinData guarantees parents first.
            _chain = chain.ToArray();

            void Mark(int bone, float weight)
            {
                if (weight <= 0f) return;
                for (int b = bone; b >= 0 && !used[b]; b = data.Parents[b]) used[b] = true;
            }
        }

        internal float Lift(SkinPose pose)
        {
            foreach (int i in _chain)
            {
                int parent = _data.Parents[i];
                _positions[i] = parent < 0 ? pose.Hips : _positions[parent] + _turns[parent] * _data.Local[i];
                _turns[i] = parent < 0 ? pose.Rot[i] : _turns[parent] * pose.Rot[i];
            }

            float lowest = 0f;
            foreach (int i in _soles)
            {
                Vector3 v = _data.Vertices[i];
                BoneWeight w = _data.Weights[i];
                float y = Height(v, w.boneIndex0, w.weight0) + Height(v, w.boneIndex1, w.weight1)
                        + Height(v, w.boneIndex2, w.weight2) + Height(v, w.boneIndex3, w.weight3);
                lowest = Mathf.Min(lowest, y);
            }
            return -lowest;   // Never lower the model: hops and the gait's airborne frames stay airborne.
        }

        private float Height(Vector3 vertex, int bone, float weight) => weight <= 0f ? 0f
            : (_positions[bone] + _turns[bone] * (vertex - _data.Model[bone])).y * weight;
    }
}