using System;
using System.Collections.Generic;
using RepoModKit;
using UnityEngine;

namespace YandereMod
{
    /// <summary>
    /// Her animation, on the same GameObject as YumiView (YumiView.Current.Anim). Runs on every client. Gameplay uses
    /// SetBase, Play, Bone, LookTarget and SetMeshVisible; the rest is automatic:
    ///   - until SetBase is called (or after SetBase(null)) she idles to suit her mood
    ///   - whenever she actually moves, her legs walk, skip or run at that speed, under whatever else is playing
    ///   - twin tails and skirt swing on springs
    /// Without yumi_skin.json (rigid fallback model) the clip calls do nothing and Play returns a nominal duration.
    /// </summary>
    internal sealed class YumiAnim : MonoBehaviour
    {
        private const float NominalDuration = 1f;

        /// <summary>Head (and neck) turn towards this; null = off. A player object is aimed at by the eyes.</summary>
        public Transform LookTarget;

        private readonly Dictionary<string, Transform> _named = new Dictionary<string, Transform>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, Renderer> _parts = new Dictionary<string, Renderer>(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _complained = new HashSet<string>();

        private SkinData _data;
        private AnimMixer _mixer;
        private AnimDangles _dangles;
        private Transform _model;
        private Transform[] _bones;
        private Vector3[] _worldPos;
        private Quaternion[] _worldRot;
        private AnimInput _input;
        private bool _armsOut, _hasLast, _hasFloor;
        private Vector3 _last;
        private float _speed, _floorY, _armsW, _yaw, _pitch, _lookW, _nextLog, _strike = -1f;

        internal bool Skinned => _mixer != null;
        internal bool Swinging => _mixer != null && _mixer.ShotName == "swing_knife";
        internal IReadOnlyDictionary<string, Renderer> Parts => _parts;

        // ------------------------------------------------------------------ setup
        internal void InitSkin(GameObject model, SkinData data)
        {
            _data = data;
            _model = model.transform;
            _mixer = new AnimMixer(data);

            foreach (SkinnedMeshRenderer r in model.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                _parts[r.gameObject.name] = r;
                if (_bones == null) _bones = r.bones;   // the clone's own transforms, in file order
            }
            foreach (Transform t in _bones) _named[t.name] = t;
            _dangles = new AnimDangles(data);
            _worldPos = new Vector3[_bones.Length];
            _worldRot = new Quaternion[_bones.Length];

            AnimClip swing = data.Clip("swing_knife");
            _strike = AnimMixer.StrikeTime(data, swing);
            var gaits = new List<string>();
            foreach (string g in new[] { "walk", "skip", "sneak", "run_unhinged" })
                if (data.Clip(g) != null) gaits.Add($"{g} {_mixer.StrideSpeed(g):0.0} m/s");
            Kit.Info($"anim: {_dangles.All.Count} spring bones, gaits: {string.Join(", ", gaits)}");
        }

        /// <summary>Rigid fallback model or placeholder: only visibility and Bone() work.</summary>
        internal void InitFallback(Transform model, IEnumerable<Renderer> parts)
        {
            _model = model;
            foreach (Renderer r in parts) _parts[r.gameObject.name] = r;
            if (model == null) return;
            foreach (var pair in new[]
            {
                ("Root", "Body"), ("Hips", "Body"), ("Spine", "Body"), ("Chest", "Body"), ("Neck", "Head"), ("Head", "Head"),
                ("UpperArmL", "ArmL"), ("ForearmL", "ArmL"), ("HandL", "ArmL"), ("UpperArmR", "ArmR"), ("ForearmR", "ArmR"),
                ("HandR", "ArmR"), ("ThighL", "LegL"), ("ShinL", "LegL"), ("FootL", "LegL"), ("ThighR", "LegR"),
                ("ShinR", "LegR"), ("FootR", "LegR"), ("Knife", "Knife")
            })
                if (_parts.TryGetValue(pair.Item2, out Renderer r)) _named[pair.Item1] = r.transform;
        }

        // ------------------------------------------------------------------ gameplay API
        /// <summary>The loop to rest in (idle_*, walk, skip, sneak, run_unhinged, peek_*, hide_crouch, carry, cry,
        /// tired ...). "walk" picks skip or run by itself when she is fast. null = automatic.</summary>
        public void SetBase(string loopClip, float fade = 0.25f)
        {
            if (_mixer != null && !_mixer.SetBase(loopClip, fade)) Complain("clip", loopClip);
        }

        /// <summary>Play a one-shot over the base and return its length in seconds.</summary>
        public float Play(string oneShot, float fade = 0.15f)
        {
            if (_mixer == null) return NominalDuration;
            float duration = _mixer.Play(oneShot, fade);
            if (duration >= 0f) return duration;
            Complain("clip", oneShot);
            return NominalDuration;
        }

        public Transform Bone(string name) => name != null && _named.TryGetValue(name, out Transform t) ? t : null;

        public void SetMeshVisible(string meshName, bool on)
        {
            if (meshName != null && _parts.TryGetValue(meshName, out Renderer r) && r != null) r.enabled = on;
            else Complain("mesh", meshName);
        }

        private void Complain(string what, string name)
        {
            if (_complained.Add(what + name)) Kit.Warn($"anim: no {what} '{name}'");
        }

        // ------------------------------------------------------------------ from the view
        internal void SetState(int strikes, bool violent, bool sweet, bool carrying, bool chasing, bool armsOut)
        {
            _input.Strikes = strikes;
            _input.Violent = violent;
            _input.Sweet = sweet;
            _input.Carrying = carrying;
            _input.Chasing = chasing;
            _armsOut = armsOut;
        }

        /// <summary>The knife swing, timed so the blade lands when the game resolves the hit (0.55 s in).</summary>
        internal void PlaySwing()
        {
            if (_mixer != null) _mixer.Play("swing_knife", 0.1f, _strike > 0f ? Mathf.Clamp(_strike / 0.55f, 0.6f, 1.6f) : 1f);
        }

        // ------------------------------------------------------------------ per frame
        private void LateUpdate()
        {
            float dt = Time.deltaTime;
            if (dt <= 0f || _mixer == null) return;

            Measure(dt);
            _input.Speed = _speed;
            _input.Scale = _model.localScale.y;
            AnimPose pose = _mixer.Evaluate(dt, _input);
            for (int i = 0; i < _bones.Length; i++) _bones[i].localRotation = pose.Rot[i];
            _bones[0].localPosition = pose.Root;

            PinToFloor(dt);
            ReachOut(dt);
            Look(dt);
            Springs(dt, pose);

            if (Time.time < _nextLog) return;
            _nextLog = Time.time + 10f;
            Kit.Info($"anim: speed {_speed:0.00} m/s, base {_mixer.BaseName ?? "auto"}, one-shot {_mixer.ShotName ?? "-"}, " +
                     $"looking {(LookTarget != null ? LookTarget.name : "-")}, floor y {_floorY:0.00}");
        }

        private void Measure(float dt)
        {
            Vector3 pos = transform.position;
            Vector3 d = _hasLast ? pos - _last : Vector3.zero;
            _last = pos;
            _hasLast = true;
            if (d.sqrMagnitude > 2.25f)
            {
                // teleported
                _hasFloor = false;
                _dangles.Reset();
                d = Vector3.zero;
            }
            d.y = 0f;
            float raw = d.magnitude / dt;
            // walking backwards (dragging someone while watching them) plays the gait in reverse
            if (raw > 0.1f && Vector3.Dot(d.normalized, transform.forward) < -0.4f) raw = -raw;
            _speed = Mathf.Lerp(_speed, raw, AnimMath.Damp(10f, dt));
        }

        private void PinToFloor(float dt)
        {
            Vector3 at = transform.position;
            float target = Ground.Ray(at + Vector3.up * 0.3f, 8f, out RaycastHit h, transform.root) &&
                           Mathf.Abs(h.point.y - at.y) < 1.5f ? h.point.y : at.y;
            _floorY = _hasFloor ? Mathf.Lerp(_floorY, target, AnimMath.Damp(12f, dt)) : target;
            _hasFloor = true;
            _model.position = new Vector3(at.x, _floorY, at.z);
        }

        /// <summary>Both hands forward (rigging a trap, shoving), whatever pose her arms rest in.</summary>
        private void ReachOut(float dt)
        {
            _armsW = Mathf.MoveTowards(_armsW, _armsOut && _mixer.ShotName == null ? 1f : 0f, dt * 5f);
            Transform chest = Bone("Chest");
            if (_armsW <= 0f || chest == null) return;
            Vector3 want = chest.rotation * new Vector3(0f, 0.2f, 1f).normalized;
            foreach (string side in new[] { "L", "R" })
            {
                Transform upper = Bone("UpperArm" + side), fore = Bone("Forearm" + side), hand = Bone("Hand" + side);
                Aim(upper, fore, want, _armsW);
                Aim(fore, hand, want, _armsW);
                // the half-turn helpers keep the skin from pinching
                Transform sh = Bone("Shoulder" + side), el = Bone("Elbow" + side);
                if (sh != null && upper != null) sh.localRotation = Quaternion.Slerp(Quaternion.identity, upper.localRotation, 0.5f);
                if (el != null && fore != null) el.localRotation = Quaternion.Slerp(Quaternion.identity, fore.localRotation, 0.5f);
            }
        }

        private static void Aim(Transform bone, Transform child, Vector3 want, float weight)
        {
            if (bone == null || child == null) return;
            Quaternion turn = AnimMath.FromTo(child.position - bone.position, want);
            bone.rotation = AnimMath.Slerp(Quaternion.identity, turn, AnimMath.Smooth(weight)) * bone.rotation;
        }

        private void Look(float dt)
        {
            Transform head = Bone("Head"), neck = Bone("Neck"), chest = Bone("Chest");
            if (head == null || chest == null) return;

            float want = 0f;
            // hands over her eyes: turning the head would pull her face out of them
            bool hiding = _mixer.ShotName == "cry" || _mixer.BaseName == "cry" || _mixer.BaseName == "count_eyes_covered"
                || _mixer.ShotName == "blush" || _mixer.ShotName == "giggle" || _mixer.ShotName == "gasp" || _mixer.ShotName == "shush"
                || _mixer.ShotName == "head_tilt" || _mixer.ShotName == "mime_drink" || _mixer.ShotName == "pose_lookup";
            if (LookTarget != null && !hiding)
            {
                Vector3 local = AnimMath.Inverse(chest.rotation) * (AimPoint(LookTarget) - head.position);
                float yaw = Mathf.Atan2(local.x, local.z) * Mathf.Rad2Deg;
                float pitch = -Mathf.Atan2(local.y, Mathf.Sqrt(local.x * local.x + local.z * local.z)) * Mathf.Rad2Deg;
                if (Mathf.Abs(yaw) < 120f)
                {
                    want = 1f;
                    float k = _lookW > 0.01f ? AnimMath.Damp(8f, dt) : 1f;
                    _yaw = Mathf.Lerp(_yaw, Mathf.Clamp(yaw, -70f, 70f), k);
                    _pitch = Mathf.Lerp(_pitch, Mathf.Clamp(pitch, -30f, 35f), k);
                }
            }
            _lookW = Mathf.MoveTowards(_lookW, want, dt * 3f);
            if (_lookW <= 0f) return;

            Quaternion frame = chest.rotation;
            Quaternion turn = frame * (AnimMath.AngleAxis(_yaw, Vector3.up) * AnimMath.AngleAxis(_pitch, Vector3.right)) *
                              AnimMath.Inverse(frame);
            float w = AnimMath.Smooth(_lookW);
            if (neck != null) neck.rotation = AnimMath.Slerp(Quaternion.identity, turn, 0.4f * w) * neck.rotation;
            head.rotation = AnimMath.Slerp(Quaternion.identity, turn, (neck != null ? 0.6f : 1f) * w) * head.rotation;
        }

        private static Vector3 AimPoint(Transform target)
        {
            PlayerAvatar av = target.GetComponent<PlayerAvatar>();
            PlayerController pc = av == null ? target.GetComponent<PlayerController>() : null;
            if (pc != null) av = pc.playerAvatarScript;
            if (av == null) return target.position;
            Transform eyes = av.PlayerVisionTarget != null ? av.PlayerVisionTarget.VisionTransform : null;
            return eyes != null ? eyes.position : target.position + Vector3.up * 1.5f;
        }

        private void Springs(float dt, AnimPose pose)
        {
            for (int i = 0; i < _bones.Length; i++)
            {
                _worldPos[i] = _bones[i].position;
                _worldRot[i] = _bones[i].rotation;
            }
            _dangles.Step(pose, _worldPos, _worldRot, _model.lossyScale.y, dt);
            foreach (AnimDangles.Dangle d in _dangles.All) _bones[d.Bone].rotation = _worldRot[d.Bone];
        }
    }
}
