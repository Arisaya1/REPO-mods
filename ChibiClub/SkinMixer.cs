using System;
using UnityEngine;

namespace ChibiClub
{
    /// <summary>What a character should be doing this frame.</summary>
    internal struct Act
    {
        public string Stand, Walk, Run;     // clips: standing still / the two gaits
        public float RunAbove;              // m/s at scale 1
        public string Overlay;              // upper body while walking or running (or null)
        public string Once;                 // one-shot that overrides everything (or null)
        public float Age;                   // seconds since the one-shot began
        public float Yaw, Pitch;            // extra head turn in degrees: + right, + down
    }

    /// <summary>
    /// Picks and cross-fades clips. Gaits share one phase and play at the rate that matches the ground
    /// speed, so feet do not skate. No engine calls.
    /// </summary>
    internal sealed class SkinMixer
    {
        private readonly SkinData _data;
        private readonly float _scale;
        private readonly SkinPose _base, _from, _target, _over, _out;
        private readonly bool[] _upper;
        private readonly int _neck, _head;
        private string _key;
        private float _fade = 1f, _fadeTime = 0.2f, _clock, _overClock, _phase, _yaw, _pitch;
        private bool _moving, _running;

        /// <summary>The clip now playing.</summary>
        internal string Current => _key;

        internal SkinMixer(SkinData data, float scale)
        {
            _data = data;
            _scale = Mathf.Max(0.05f, scale);
            int n = data.Names.Length;
            Vector3 rest = data.Local[0];
            _base = new SkinPose(n, rest);
            _from = new SkinPose(n, rest);
            _target = new SkinPose(n, rest);
            _over = new SkinPose(n, rest);
            _out = new SkinPose(n, rest);
            _upper = data.Under("Chest");
            _neck = data.Bone("Neck");
            _head = data.Bone("Head");
        }

        internal SkinPose Update(Act a, float speed, float dt)
        {
            _moving = speed > (_moving ? 0.08f : 0.2f);
            float run = a.RunAbove * _scale;
            _running = _moving && a.Run != null && speed > (_running ? run * 0.85f : run);

            string key = a.Once ?? (_moving ? (_running ? a.Run : a.Walk) : a.Stand);
            SkinClip clip = _data.Clip(key) ?? _data.Clip("idle");
            if (clip == null) return _out;

            if (clip.Name != _key)
            {
                _from.CopyFrom(_base);
                _fade = _key == null ? 1f : 0f;
                _fadeTime = a.Once != null ? 0.1f : 0.22f;
                _clock = 0f;
                _key = clip.Name;
            }

            float time;
            if (a.Once != null) time = a.Age;
            else if (clip.Speed > 0f)
            {
                float rate = Mathf.Clamp(speed / (clip.Speed * _scale), 0.35f, 2.5f);
                _phase = Mathf.Repeat(_phase + dt * rate / clip.Length, 1f);
                time = _phase * clip.Length;
            }
            else time = _clock += dt;
            clip.Sample(time, _target);

            SkinClip over = a.Once == null && _moving ? _data.Clip(a.Overlay) : null;
            if (over != null)
            {
                over.Sample(_overClock += dt, _over);
                for (int i = 0; i < _upper.Length; i++)
                    if (_upper[i]) _target.Rot[i] = _over.Rot[i];
            }

            _fade = Mathf.Min(1f, _fade + dt / _fadeTime);
            if (_fade >= 1f) _base.CopyFrom(_target);
            else
            {
                float w = _fade * _fade * (3f - 2f * _fade);
                for (int i = 0; i < _base.Rot.Length; i++) _base.Rot[i] = Turn.Blend(_from.Rot[i], _target.Rot[i], w);
                _base.Hips = Vector3.Lerp(_from.Hips, _target.Hips, w);
            }

            // head turning goes on top, so it never feeds back into the next cross-fade
            float ease = 1f - (float)Math.Exp(-7f * dt);
            _yaw += (a.Yaw - _yaw) * ease;
            _pitch += (a.Pitch - _pitch) * ease;
            _out.CopyFrom(_base);
            Look(_neck, 0.35f);
            Look(_head, 0.65f);
            return _out;
        }

        private void Look(int bone, float share)
        {
            if (bone < 0) return;
            _out.Rot[bone] = Turn.Around(Vector3.up, _yaw * share) * Turn.Around(Vector3.right, _pitch * share) * _out.Rot[bone];
        }
    }
}
