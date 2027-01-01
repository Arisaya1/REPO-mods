using System;
using RepoModKit;
using UnityEngine;

namespace ChibiClub
{
    /// <summary>Travels over the network: only add at the end.</summary>
    internal enum GirlPose { Lurk, Stare, Huff, Glow, Rampage, Strike, Leaving, Lunge, Attack = Lunge }

    /// <summary>The girl as seen by every client. Her mood reads from posture, puffs and glowing eyes.</summary>
    internal sealed class GirlView : Puppet
    {
        internal static GirlView Current;

        internal GirlPose Pose { get; private set; }

        private Transform _head;
        private Vector3 _restEyes;
        private Renderer _eyeL, _eyeR;
        private Material _eyeOffL, _eyeOffR;
        private Light _glow;
        private float _since, _nextPuff;
        private bool _glowing;

        internal static GirlView Create(Vector3 pos, float yaw)
        {
            if (Current != null) return Current;
            var go = new GameObject("JealousGirl");
            go.transform.SetPositionAndRotation(pos, Quaternion.Euler(0f, yaw, 0f));
            var v = go.AddComponent<GirlView>();
            GameObject model = null;
            SkinBody skin = null;
            try
            {
                model = SkinBody.Create("girl", go.transform, Cfg.GirlScale.Value, out skin);
            }
            catch (Exception e)
            {
                Kit.Warn("girl skin failed, using the rigid model: " + e.Message);
                // Create may have parented a clone before failing to initialize it.
                foreach (Transform child in go.transform)
                {
                    child.gameObject.SetActive(false);
                    Destroy(child.gameObject);
                }
            }
            if (model == null)
            {
                model = Models.BuildGirl(go.transform);
                skin = null;
            }
            v.Attach(model, skin);
            v.BuildEyes();
            Current = v;
            return v;
        }

        internal static void Clear()
        {
            if (Current != null) Destroy(Current.gameObject);
            Current = null;
        }

        internal void SetPose(GirlPose pose)
        {
            if (pose == Pose) return;
            Pose = pose;
            _since = Time.time;
            SetGlow(pose == GirlPose.Glow || pose == GirlPose.Rampage || pose == GirlPose.Strike || pose == GirlPose.Lunge);
        }

        private void BuildEyes()
        {
            _head = Skin != null ? Skin.Bone("Head") : Rig.Head;
            Vector3 eyeOffset = new Vector3(0f, 0.07f, 0.035f);
            _restEyes = _head != null ? Model.InverseTransformPoint(_head.TransformPoint(eyeOffset)) : new Vector3(0f, 1.4f, 0f);
            if (Skin == null)
            {
                _eyeL = Rig.EyeL != null ? Rig.EyeL.GetComponent<Renderer>() : null;
                _eyeR = Rig.EyeR != null ? Rig.EyeR.GetComponent<Renderer>() : null;
                if (_eyeL != null) _eyeOffL = _eyeL.sharedMaterial;
                if (_eyeR != null) _eyeOffR = _eyeR.sharedMaterial;
            }

            // a red light in front of the face also covers models without EyeL / EyeR parts
            float s = Cfg.GirlScale.Value;
            var go = new GameObject("EyeGlow");
            if (_head != null)
            {
                go.transform.SetParent(_head, false);
                go.transform.localPosition = Skin != null ? eyeOffset + Vector3.forward * 0.09f : new Vector3(0f, 0.14f, 0.28f);
            }
            else
            {
                go.transform.SetParent(transform, false);
                go.transform.localPosition = new Vector3(0f, 1.4f * s, 0.3f * s);
            }
            _glow = go.AddComponent<Light>();
            _glow.type = LightType.Point;
            _glow.color = new Color(1f, 0.05f, 0.02f);
            _glow.range = 1.8f * s;
            _glow.intensity = 2f;
            _glow.shadows = LightShadows.None;
            _glow.enabled = false;
        }

        private void SetGlow(bool on)
        {
            if (on == _glowing) return;
            _glowing = on;
            _glow.enabled = on;
            Material red = on ? Models.Mat(new Color(1f, 0.08f, 0.04f), 3f) : null;
            if (Skin != null) Skin.Glow(on, red);
            else
            {
                if (_eyeL != null) _eyeL.sharedMaterial = on ? red : _eyeOffL;
                if (_eyeR != null) _eyeR.sharedMaterial = on ? red : _eyeOffR;
            }
        }

        protected override void Animate(float dt)
        {
            float t = Time.time, age = t - _since;
            if (Skin != null) AnimateSkin(age, dt);
            else AnimateRigid(t, age, dt);

            if ((Pose == GirlPose.Huff || Pose == GirlPose.Glow) && t >= _nextPuff)
            {
                _nextPuff = t + (Pose == GirlPose.Huff ? 0.7f : 1.3f);
                Vector3 head = _head != null ? _head.position : transform.position + Vector3.up * 1.3f;
                Gore.Puffs(head + Vector3.up * 0.18f, transform.right);
            }
        }

        private void AnimateSkin(float age, float dt)
        {
            var act = new Act { Stand = "lurk", Walk = "walk", Run = "run", RunAbove = 2.2f, Age = age };
            string face = null, extra = null;
            bool blink = true;
            switch (Pose)
            {
                case GirlPose.Stare:
                    act.Stand = "stare";
                    face = "stare";
                    blink = false;
                    break;
                case GirlPose.Huff:
                    act.Stand = "huff";
                    face = "angry";
                    break;
                case GirlPose.Glow:
                    act.Stand = "glow";
                    face = "angry";
                    extra = "stare";
                    blink = false;
                    break;
                case GirlPose.Rampage:
                    act.Stand = "menace_idle";
                    act.Walk = "menace_walk";
                    act.Run = "menace_run";
                    act.RunAbove = 2.5f;
                    face = "mad";
                    blink = false;
                    break;
                case GirlPose.Strike:
                case GirlPose.Lunge:
                    act.Once = Pose == GirlPose.Strike ? "smash" : "lunge";
                    face = "mad";
                    blink = false;
                    break;
                case GirlPose.Leaving:
                    act.Stand = "leave";
                    face = "sad";
                    break;
            }
            // Keep the mood in the upper body without replacing the gait's footwork.
            if (Pose != GirlPose.Rampage && act.Once == null) act.Overlay = act.Stand;

            if (HasAim)
            {
                // A rest-space origin avoids feeding last frame's head animation back into the aim.
                Vector3 dir = Model.InverseTransformPoint(Aim) - _restEyes;
                float flat = new Vector2(dir.x, dir.z).magnitude;
                if (flat > 0.001f) act.Yaw = Mathf.Clamp(Mathf.Atan2(dir.x, dir.z) * Mathf.Rad2Deg, -65f, 65f);
                act.Pitch = Mathf.Clamp(Mathf.Atan2(-dir.y, flat) * Mathf.Rad2Deg, -30f, 35f);
            }

            Skin.Express(face, extra, blink);
            Skin.Drive(act, Speed, dt);
        }

        private void AnimateRigid(float t, float age, float dt)
        {
            var p = new Rig.Pose();
            float headYaw = 0f;
            if (HasAim)
            {
                Vector3 local = transform.InverseTransformPoint(Aim);
                headYaw = Mathf.Clamp(Mathf.Atan2(local.x, local.z) * Mathf.Rad2Deg, -65f, 65f);
            }

            switch (Pose)
            {
                case GirlPose.Stare:
                    p.Head = new Vector3(4f, headYaw, 17f);
                    break;
                case GirlPose.Huff:
                    float heave = Mathf.Sin(t * 7f);
                    p.Head = new Vector3(12f, headYaw, 8f);
                    p.ArmL = new Vector3(0f, 0f, -14f - heave * 5f);
                    p.ArmR = new Vector3(0f, 0f, 14f + heave * 5f);
                    p.Lift = Mathf.Max(0f, heave) * 0.05f;
                    break;
                case GirlPose.Glow:
                    p.Head = new Vector3(16f, headYaw, Mathf.Sin(t * 23f) * 3f);
                    p.Body = new Vector3(8f, 0f, 0f);
                    p.ArmL = new Vector3(-18f, 0f, -20f);
                    p.ArmR = new Vector3(-18f, 0f, 20f);
                    break;
                case GirlPose.Rampage:
                    p.Head = new Vector3(8f, headYaw, 24f + Mathf.Sin(t * 1.7f) * 8f);
                    p.Body = new Vector3(11f, 0f, 0f);
                    p.ArmL = new Vector3(-72f + Mathf.Sin(t * 3.1f) * 9f, 0f, -16f);
                    p.ArmR = new Vector3(-72f - Mathf.Sin(t * 3.1f) * 9f, 0f, 16f);
                    break;
                case GirlPose.Strike:
                    // wind up high, then slam down
                    float swing = age < 0.3f ? Mathf.Lerp(-72f, -175f, age / 0.3f) : Mathf.Lerp(-175f, -35f, (age - 0.3f) / 0.15f);
                    p.ArmL = new Vector3(swing, 0f, -8f);
                    p.ArmR = new Vector3(swing, 0f, 8f);
                    p.Body = new Vector3(age < 0.3f ? -12f : 30f, 0f, 0f);
                    p.Head = new Vector3(10f, headYaw, 20f);
                    break;
                case GirlPose.Lunge:
                    float wind = Mathf.SmoothStep(0f, 1f, age / 0.27f);
                    float thrust = Mathf.SmoothStep(0f, 1f, (age - 0.27f) / 0.15f);
                    float recover = Mathf.SmoothStep(0f, 1f, (age - 0.85f) / 0.55f);
                    float reach = Mathf.Lerp(Mathf.Lerp(Mathf.Lerp(-55f, 28f, wind), -95f, thrust), -55f, recover);
                    p.ArmL = new Vector3(reach, 0f, -10f);
                    p.ArmR = new Vector3(reach, 0f, 10f);
                    p.Body = new Vector3(Mathf.Lerp(Mathf.Lerp(-8f * wind, 23f, thrust), 6f, recover), 0f, 0f);
                    p.Head = new Vector3(10f - 16f * thrust * (1f - recover), headYaw, 16f);
                    break;
                case GirlPose.Leaving:
                    p.Head = new Vector3(26f, 0f, 0f);
                    p.Body = new Vector3(6f, 0f, 0f);
                    break;
                default:
                    p.Head = new Vector3(0f, headYaw, Mathf.Sin(t * 0.6f) * 6f);
                    p.ArmL = new Vector3(14f, 0f, 6f);   // hands behind her back
                    p.ArmR = new Vector3(14f, 0f, -6f);
                    p.Lift = Mathf.Sin(t * 1.8f) * 0.008f;
                    break;
            }
            Rig.Apply(Speed, 1.15f * Cfg.GirlScale.Value, 24f, p, dt);
        }
    }
}
