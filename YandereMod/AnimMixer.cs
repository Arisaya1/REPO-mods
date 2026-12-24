using System;
using System.Collections.Generic;
using UnityEngine;

namespace YandereMod
{
    internal struct AnimInput
    {
        internal float Speed;       // ground speed in m/s; negative while walking backwards
        internal float Scale;       // model scale (a bigger model has a longer stride)
        internal int Strikes;
        internal bool Violent, Sweet, Carrying, Chasing;
    }

    /// <summary>
    /// Turns "which clips, how fast she moves, what mood" into one pose per frame. Layers, bottom up:
    ///   base     the loop picked with SetBase (or automatic: an idle that fits her mood), crossfaded
    ///   gait     whenever she moves, her legs walk, skip or run at the speed she covers ground, so feet never skate
    ///   carry    arms holding loot
    ///   one-shot Play() on top, fading in and out, then back to the base
    /// </summary>
    internal sealed class AnimMixer
    {
        private const float MaxRate = 2.3f;   // fastest a gait clip is played
        private sealed class Track
        {
            internal AnimClip Clip;          // null = automatic base
            internal float T, W, Fade, Speed = 1f;
            internal float Run;              // 0..1: how much of this gait's legs have been swapped for running ones
        }

        private enum Layer { Base, Gait, Idle, Shot }

        private readonly SkinData _d;
        private readonly List<Track> _base = new List<Track>(), _gait = new List<Track>(), _idle = new List<Track>(), _shot = new List<Track>();
        private readonly Dictionary<AnimClip, float> _stride = new Dictionary<AnimClip, float>();
        private readonly bool[] _legs, _upper;
        private readonly List<AnimPose> _pool = new List<AnimPose>();
        private int _used;
        private float _shotW, _shotFade = 0.15f, _moveW, _carryW, _time;
        private bool _fast;

        internal float ShotWeight => _shotW;
        internal float MoveWeight => _moveW;
        /// <summary>The loop set with SetBase, or null while automatic.</summary>
        internal string BaseName => _base[_base.Count - 1].Clip?.Name;
        /// <summary>The one-shot playing now, or null.</summary>
        internal string ShotName => _shot.Count > 0 ? _shot[_shot.Count - 1].Clip.Name : null;

        internal AnimMixer(SkinData data)
        {
            _d = data;
            _legs = new bool[data.Bones.Length];
            _upper = new bool[data.Bones.Length];
            for (int i = 0; i < _legs.Length; i++)
            {
                string n = data.Bones[i].Name;
                // the skirt goes with the legs: its clip motion is what keeps them from coming through it
                _legs[i] = i == 0 || n == "Hips" || n.StartsWith("Thigh") || n.StartsWith("Knee") || n.StartsWith("Shin") ||
                           n.StartsWith("Foot") || n.StartsWith("Skirt");
                _upper[i] = !_legs[i];
            }
            foreach (AnimClip c in data.Clips.Values)
                if (IsGait(c.Name))
                {
                    float v = c.Speed > 0f ? c.Speed : GroundSpeed(data, c);
                    _stride[c] = v > 0.25f && v < 8f ? v : DefaultStride(c.Name);
                }
            _base.Add(new Track { W = 1f });
        }

        internal float StrideSpeed(string clip)
        {
            AnimClip c = _d.Clip(clip);
            return c != null && _stride.TryGetValue(c, out float v) ? v : 0f;
        }

        private static bool Is(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
        internal static bool IsGait(string n) => Is(n, "walk") || Is(n, "skip") || Is(n, "sneak") || Is(n, "run_unhinged");
        private static float DefaultStride(string n) => Is(n, "run_unhinged") ? 3.8f : Is(n, "skip") ? 2.4f : Is(n, "sneak") ? 0.7f : 1.3f;

        // ------------------------------------------------------------------ control
        /// <summary>Loop to sit in between one-shots; null or "" goes back to automatic. False if there is no such clip.</summary>
        internal bool SetBase(string name, float fade)
        {
            AnimClip clip = null;
            if (!string.IsNullOrEmpty(name) && (clip = _d.Clip(name)) == null) return false;
            if (_base[_base.Count - 1].Clip == clip) return true;
            var t = new Track { Clip = clip, Fade = fade, W = fade <= 0f ? 1f : 0f };
            if (clip != null && IsGait(clip.Name)) t.T = Phase(_gait) * clip.Length;
            Push(_base, t);
            return true;
        }

        /// <summary>Returns how long the one-shot lasts in seconds, or -1 if there is no such clip.</summary>
        internal float Play(string name, float fade, float speed = 1f)
        {
            AnimClip clip = _d.Clip(name);
            if (clip == null) return -1f;
            speed = Mathf.Max(0.05f, speed);
            if (_shot.Count > 0)
            {
                Track last = _shot[_shot.Count - 1];
                // the same gesture asked for twice at once (swing event and gameplay call): don't restart it
                if (last.Clip == clip && last.T < 0.25f) return (clip.Length - last.T) / last.Speed;
            }
            _shotFade = Mathf.Max(0.01f, fade);
            Push(_shot, new Track { Clip = clip, Fade = _shotFade, W = _shot.Count == 0 ? 1f : 0f, Speed = speed });
            return clip.Length / speed;
        }

        private static void Push(List<Track> stack, Track t)
        {
            stack.Add(t);
            if (stack.Count > 4) stack.RemoveAt(0);
        }

        private static float Phase(List<Track> stack)
        {
            if (stack.Count == 0) return 0f;
            Track t = stack[stack.Count - 1];
            return t.Clip == null ? 0f : Mathf.Repeat(t.T / t.Clip.Length, 1f);
        }

        // ------------------------------------------------------------------ evaluation
        internal AnimPose Evaluate(float dt, in AnimInput input)
        {
            _used = 0;
            _time += dt;
            float speed = Mathf.Abs(input.Speed);

            string mood = input.Violent ? "idle_angry" : input.Sweet ? "idle_sweet"
                : input.Strikes >= 3 ? "idle_angry" : input.Strikes == 2 ? "idle_pout" : "idle_sweet";
            SwitchTo(_idle, _d.Clip(mood) ?? _d.Clip("idle_sweet"), 0.4f, false);

            // past about twice walking pace she skips, or runs if it is not a happy trot (never backwards)
            AnimClip walk = _d.Clip("walk");
            float brisk = (walk != null && _stride.TryGetValue(walk, out float w) ? w : 1f) * Mathf.Max(0.1f, input.Scale) * 2.1f;
            _fast = input.Speed > (_fast ? brisk - 0.3f : brisk);
            string gait = !_fast ? "walk" : input.Violent || input.Chasing ? "run_unhinged" : "skip";
            SwitchTo(_gait, _d.Clip(gait) ?? _d.Clip("walk"), 0.3f, true);
            _moveW = Mathf.MoveTowards(_moveW, speed > 0.2f ? 1f : 0f, dt * 4f);

            Advance(_idle, dt, input, MaxRate);
            Advance(_gait, dt, input, 1.7f);
            Advance(_base, dt, input, MaxRate);   // asked for by name, so it keeps its own steps as long as possible
            foreach (Track t in _shot) t.T = Mathf.Min(t.T + dt * t.Speed, t.Clip.Length);
            Weights(_shot, dt);

            AnimPose idlePose = Stack(_idle, Layer.Idle, null, null);
            AnimPose gaitPose = Stack(_gait, Layer.Gait, null, null);
            AnimPose pose = Stack(_base, Layer.Base, idlePose, gaitPose);

            AnimClip carry = _d.Clip("carry");
            _carryW = Mathf.MoveTowards(_carryW, input.Carrying && carry != null && !Is(BaseName, "carry") ? 1f : 0f, dt * 4f);
            if (_carryW > 0f && carry != null)
            {
                AnimPose c = Rent();
                carry.Sample(_time, _d.RootRest, c);
                pose.Blend(c, AnimMath.Smooth(_carryW), _upper);
            }

            if (_shot.Count > 0)
            {
                Track last = _shot[_shot.Count - 1];
                float remaining = (last.Clip.Length - last.T) / last.Speed;
                if (remaining <= 1e-4f) { _shot.Clear(); _shotW = 0f; }
                else
                {
                    float fadeOut = Mathf.Max(0.01f, Mathf.Min(Mathf.Max(_shotFade, 0.2f), last.Clip.Length / last.Speed * 0.4f));
                    _shotW = Mathf.Min(_shotW + dt / _shotFade, Mathf.Clamp01(remaining / fadeOut));
                    AnimPose shot = Stack(_shot, Layer.Shot, null, null);
                    AnimPose before = Rent();
                    before.CopyFrom(pose);
                    pose.Blend(shot, AnimMath.Smooth(_shotW));
                    pose.Blend(before, AnimMath.Smooth(_moveW), _legs);   // she keeps walking under a gesture
                }
            }
            else _shotW = 0f;
            return pose;
        }

        private void SwitchTo(List<Track> stack, AnimClip clip, float fade, bool keepPhase)
        {
            if (stack.Count > 0 && stack[stack.Count - 1].Clip == clip) return;
            var t = new Track { Clip = clip, Fade = fade, W = stack.Count == 0 ? 1f : 0f };
            if (keepPhase && clip != null) t.T = Phase(stack) * clip.Length;
            if (keepPhase && stack.Count > 0) t.Run = stack[stack.Count - 1].Run;
            Push(stack, t);
        }

        /// <summary>Gaits are played at the rate that matches her ground speed. Past `comfort` times the clip's own
        /// speed (a sneak at a trot, a skip at a sprint) the legs hand over to the run, at the run's cadence, while the
        /// body keeps the gait in step with them.</summary>
        private void Advance(List<Track> stack, float dt, in AnimInput input, float comfort)
        {
            float speed = Mathf.Abs(input.Speed), scale = Mathf.Max(0.1f, input.Scale);
            AnimClip run = _d.Clip("run_unhinged");
            foreach (Track t in stack)
            {
                if (t.Clip == null || !_stride.TryGetValue(t.Clip, out float natural))
                {
                    t.T += dt;
                    continue;
                }
                float cycles = Mathf.Clamp(speed / (natural * scale), 0.55f, MaxRate) / t.Clip.Length;
                if (run != null && run != t.Clip && _stride.TryGetValue(run, out float fast))
                {
                    float want = AnimMath.Smooth((speed - natural * scale * comfort) / 0.5f);
                    t.Run = Mathf.MoveTowards(t.Run, want, dt * 3f);
                    cycles = Mathf.Lerp(cycles, Mathf.Clamp(speed / (fast * scale), 0.55f, MaxRate) / run.Length, t.Run);
                }
                t.T += dt * cycles * t.Clip.Length * (input.Speed < 0f ? -1f : 1f);
            }
            Weights(stack, dt);
        }

        private static void Weights(List<Track> stack, float dt)
        {
            for (int i = 1; i < stack.Count; i++)
                stack[i].W = stack[i].Fade <= 0f ? 1f : Mathf.Min(1f, stack[i].W + dt / stack[i].Fade);
            for (int i = stack.Count - 1; i > 0; i--)
                if (stack[i].W >= 1f) { stack.RemoveRange(0, i); break; }
        }

        private AnimPose Stack(List<Track> stack, Layer layer, AnimPose idle, AnimPose gait)
        {
            AnimPose result = Rent();
            Sample(stack[0], layer, idle, gait, result);
            for (int i = 1; i < stack.Count; i++)
            {
                AnimPose next = Rent();
                Sample(stack[i], layer, idle, gait, next);
                result.Blend(next, AnimMath.Smooth(stack[i].W));
            }
            return result;
        }

        private void Sample(Track t, Layer layer, AnimPose idle, AnimPose gait, AnimPose into)
        {
            if (layer != Layer.Base)
            {
                if (t.Clip != null) t.Clip.Sample(t.T, _d.RootRest, into);
                else Rest(into);
                RunningLegs(t, into);
                return;
            }

            float move = AnimMath.Smooth(_moveW);
            string name = t.Clip?.Name;
            if (name == null || name.StartsWith("idle", StringComparison.OrdinalIgnoreCase))
            {
                if (t.Clip == null) into.CopyFrom(idle); else t.Clip.Sample(t.T, _d.RootRest, into);
                into.Blend(gait, move);
            }
            else if (IsGait(name))
            {
                // standing still she idles; "walk" is the generic gait and turns into a skip or run when she is fast
                into.CopyFrom(idle);
                if (Is(name, "walk")) into.Blend(gait, move);
                else
                {
                    AnimPose own = Rent();
                    t.Clip.Sample(t.T, _d.RootRest, own);
                    RunningLegs(t, own);
                    into.Blend(own, move);
                }
            }
            else
            {
                t.Clip.Sample(t.T, _d.RootRest, into);
                if (t.Clip.Speed > 0f) into.Blend(idle, 1f, _legs);   // a clip with its own steps (carry) stands still when she does
                into.Blend(gait, move, _legs);
            }
        }

        /// <summary>The hand-over from Advance: the run's legs, at the same point of the step as this gait.</summary>
        private void RunningLegs(Track t, AnimPose pose)
        {
            AnimClip run = _d.Clip("run_unhinged");
            if (t.Run <= 0f || run == null) return;
            AnimPose legs = Rent();
            run.Sample(Mathf.Repeat(t.T / t.Clip.Length, 1f) * run.Length, _d.RootRest, legs);
            pose.Blend(legs, AnimMath.Smooth(t.Run), _legs);
        }

        private void Rest(AnimPose p)
        {
            for (int i = 0; i < p.Rot.Length; i++) p.Rot[i] = Quaternion.identity;
            p.Root = _d.RootRest;
        }

        private AnimPose Rent()
        {
            if (_used == _pool.Count) _pool.Add(new AnimPose(_d.Bones.Length));
            return _pool[_used++];
        }

        // ------------------------------------------------------------------ measuring clips
        /// <summary>How fast the ground passes under her in this gait at playback speed 1: the backward speed of
        /// whichever foot is lower. 0 if the clip has no feet to measure.</summary>
        internal static float GroundSpeed(SkinData d, AnimClip c)
        {
            int l = d.Index("FootL"), r = d.Index("FootR");
            if (l < 0 || r < 0 || c.Frames < 4) return 0f;
            var pose = new AnimPose(d.Bones.Length);
            var pos = new Vector3[d.Bones.Length];
            var rot = new Quaternion[d.Bones.Length];
            var left = new Vector3[c.Frames];
            var right = new Vector3[c.Frames];
            for (int f = 0; f < c.Frames; f++)
            {
                c.Sample(f / c.Fps, d.RootRest, pose);
                d.Solve(pose, pos, rot);
                left[f] = pos[l];
                right[f] = pos[r];
            }
            float sum = 0f;
            int n = 0;
            for (int f = 0; f < c.Frames; f++)
            {
                int g = (f + 1) % c.Frames;
                bool useLeft = left[f].y + left[g].y <= right[f].y + right[g].y;
                float back = (useLeft ? left[f].z - left[g].z : right[f].z - right[g].z) * c.Fps;
                if (back > 0f) { sum += back; n++; }
            }
            return n > c.Frames / 5 ? sum / n : 0f;
        }

        /// <summary>When the right hand moves fastest: the moment a swing lands. -1 if it cannot tell.</summary>
        internal static float StrikeTime(SkinData d, AnimClip c)
        {
            int hand = d.Index("HandR");
            if (c == null || hand < 0 || c.Frames < 4) return -1f;
            var pose = new AnimPose(d.Bones.Length);
            var pos = new Vector3[d.Bones.Length];
            var rot = new Quaternion[d.Bones.Length];
            Vector3 last = Vector3.zero;
            float best = 0f, at = -1f;
            for (int f = 0; f < c.Frames; f++)
            {
                c.Sample(f / c.Fps, d.RootRest, pose);
                d.Solve(pose, pos, rot);
                float move = (pos[hand] - last).magnitude;
                if (f > 0 && move > best) { best = move; at = (f - 0.5f) / c.Fps; }
                last = pos[hand];
            }
            return at;
        }
    }
}
