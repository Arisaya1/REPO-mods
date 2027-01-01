using System;
using System.Collections.Generic;
using RepoModKit;
using UnityEngine;

namespace ChibiClub
{
    /// <summary>Travels over the network: only add at the end.</summary>
    internal enum ChibiPose { Stand, Point, Alarm, Happy, Gift, Carry, Cower, LookUp }

    /// <summary>One chibi as seen by every client.</summary>
    internal sealed class ChibiView : Puppet
    {
        internal static readonly Dictionary<int, ChibiView> All = new Dictionary<int, ChibiView>();
        private const float DeathLength = 1.1f;

        internal int Id;
        internal ChibiPose Pose;

        private Transform _arrow;
        private MeshRenderer[] _arrowParts;
        private float _offset, _squeakUntil, _deathAt = -1f;

        internal int Variant => (Id % Models.Variants + Models.Variants) % Models.Variants;
        /// <summary>Each chibi squeaks in its own register.</summary>
        internal float Voice => 1.22f - Id % 5 * 0.08f;

        internal static ChibiView Create(int id, Vector3 pos)
        {
            if (All.TryGetValue(id, out ChibiView old) && old != null) return old;
            var go = new GameObject("Chibi" + id);
            go.transform.position = pos;
            var v = go.AddComponent<ChibiView>();
            v.Id = id;
            v._offset = id * 1.7f;

            string name = "chibi" + (v.Variant + 1);
            GameObject model = null;
            SkinBody skin = null;
            try
            {
                model = SkinBody.Create(name, go.transform, Cfg.ChibiScale.Value, out skin);
            }
            catch (Exception e)
            {
                // A failed skin may already have added a model under the view.
                foreach (Transform child in go.transform)
                {
                    child.gameObject.SetActive(false);
                    Destroy(child.gameObject);
                }
                Kit.Warn($"skin '{name}' failed, using the rigid model: {e.Message}");
                model = null;
                skin = null;
            }
            v.Attach(model != null ? model : Models.BuildChibi(v.Variant, go.transform), skin);
            v.BuildArrow();
            All[id] = v;
            return v;
        }

        internal static void Remove(int id)
        {
            if (!All.TryGetValue(id, out ChibiView v)) return;
            All.Remove(id);
            if (v != null) Destroy(v.gameObject);
        }

        internal static void Clear()
        {
            foreach (ChibiView v in All.Values)
                if (v != null) Destroy(v.gameObject);
            All.Clear();
        }

        internal void Squeak()
        {
            if (_deathAt < 0f && Skin != null) _squeakUntil = Time.time + 0.22f;
        }

        internal void Die()
        {
            if (_deathAt >= 0f) return;
            _deathAt = Time.time;
            _arrow.gameObject.SetActive(false);
        }

        private void BuildArrow()
        {
            _arrow = Models.Joint("Pointer", transform, new Vector3(0f, 0.95f * Cfg.ChibiScale.Value, 0f));
            Material gold = Models.Mat(new Color(1f, 0.8f, 0.1f), 1.3f);
            Models.Shape(PrimitiveType.Cube, _arrow, new Vector3(0f, 0f, -0.02f), new Vector3(0.035f, 0.035f, 0.18f), gold);
            Models.Shape(PrimitiveType.Cube, _arrow, new Vector3(0f, 0f, 0.07f), new Vector3(0.095f, 0.035f, 0.095f), gold, new Vector3(0f, 45f, 0f));
            _arrowParts = _arrow.GetComponentsInChildren<MeshRenderer>();
            _arrow.gameObject.SetActive(false);
        }

        protected override void Animate(float dt)
        {
            float now = Time.time;
            if (_deathAt >= 0f)
            {
                float age = now - _deathAt;
                if (Skin != null)
                {
                    Skin.Express("dead", "open", false);
                    Skin.Drive(new Act { Once = "death", Age = age }, 0f, dt, groundFeet: false);
                }
                if (age >= DeathLength && All.TryGetValue(Id, out ChibiView current) && current == this)
                    Remove(Id);
                return;
            }

            float t = now + _offset;
            if (Skin != null) AnimateSkin(now, dt);
            else AnimateRigid(t, dt);
            Arrow(t);
        }

        private void AnimateSkin(float now, float dt)
        {
            string clip = null, face = null;
            bool open = now < _squeakUntil;
            switch (Pose)
            {
                case ChibiPose.Point: clip = "point"; open = true; break;
                case ChibiPose.Alarm: clip = "alarm"; face = "scared"; open = true; break;
                case ChibiPose.Happy: clip = "happy"; face = "happy"; open = true; break;
                case ChibiPose.Gift: clip = "gift"; face = "happy"; break;
                case ChibiPose.Carry: clip = "carry"; face = "shut"; break;
                case ChibiPose.Cower: clip = "cower"; face = "shut"; break;
                case ChibiPose.LookUp: clip = "lookup"; break;
            }

            Skin.Express(face, open ? "open" : null, face == null);
            Skin.Drive(new Act { Stand = clip ?? "idle", Walk = "walk", Run = "run", RunAbove = 1.8f, Overlay = clip }, Speed, dt);
        }

        private void AnimateRigid(float t, float dt)
        {
            var p = new Rig.Pose();
            float wave = Mathf.Sin(t * 14f);
            switch (Pose)
            {
                case ChibiPose.Point:
                    p.ArmR = new Vector3(-105f, 0f, 0f);
                    p.ArmL = new Vector3(0f, 0f, -35f - wave * 15f);
                    p.Head = new Vector3(-10f, 0f, 0f);
                    p.Lift = Mathf.Abs(Mathf.Sin(t * 7f)) * 0.07f;
                    break;
                case ChibiPose.Alarm:
                    p.ArmR = new Vector3(-100f, 0f, 0f);
                    p.ArmL = new Vector3(0f, 0f, -140f - wave * 30f);
                    p.Head = new Vector3(-6f, 0f, wave * 8f);
                    p.Lift = Mathf.Abs(Mathf.Sin(t * 11f)) * 0.11f;
                    break;
                case ChibiPose.Happy:
                    p.ArmL = new Vector3(0f, 0f, -145f - wave * 20f);
                    p.ArmR = new Vector3(0f, 0f, 145f + wave * 20f);
                    p.Lift = Mathf.Abs(Mathf.Sin(t * 8f)) * 0.14f;
                    break;
                case ChibiPose.Gift:
                    p.ArmL = new Vector3(-95f, 0f, 8f);
                    p.ArmR = new Vector3(-95f, 0f, -8f);
                    p.Body = new Vector3(12f, 0f, 0f);
                    p.Head = new Vector3(-24f, 0f, Mathf.Sin(t * 5f) * 8f);
                    break;
                case ChibiPose.Carry:
                    p.ArmL = new Vector3(0f, 0f, -168f);
                    p.ArmR = new Vector3(0f, 0f, 168f);
                    p.Head = new Vector3(-15f, 0f, 0f);
                    break;
                case ChibiPose.Cower:
                    p.ArmL = new Vector3(-155f, 0f, 20f);
                    p.ArmR = new Vector3(-155f, 0f, -20f);
                    p.Body = new Vector3(22f, 0f, Mathf.Sin(t * 40f) * 4f);
                    p.Head = new Vector3(18f, 0f, 0f);
                    break;
                case ChibiPose.LookUp:
                    p.Head = new Vector3(-28f, 0f, Mathf.Sin(t * 2f) * 12f);
                    break;
                default:
                    p.Head = new Vector3(0f, Mathf.Sin(t * 0.7f) * 25f, Mathf.Sin(t * 1.3f) * 4f);
                    p.Lift = Mathf.Sin(t * 3f) * 0.006f;
                    break;
            }
            Rig.Apply(Speed, 0.42f * Cfg.ChibiScale.Value, 42f, p, dt);
        }

        private void Arrow(float t)
        {
            bool show = HasAim && (Pose == ChibiPose.Point || Pose == ChibiPose.Alarm);
            if (_arrow.gameObject.activeSelf != show)
            {
                _arrow.gameObject.SetActive(show);
                if (show)
                {
                    Material m = Models.Mat(Pose == ChibiPose.Alarm ? new Color(1f, 0.1f, 0.05f) : new Color(1f, 0.8f, 0.1f), 1.3f);
                    foreach (MeshRenderer r in _arrowParts) r.sharedMaterial = m;
                }
            }
            if (!show) return;
            Vector3 dir = Aim - _arrow.position;
            if (dir.sqrMagnitude > 0.05f) _arrow.rotation = Quaternion.LookRotation(dir.normalized);
            _arrow.localPosition = new Vector3(0f, (0.95f + Mathf.Sin(t * 6f) * 0.05f) * Cfg.ChibiScale.Value, 0f);
        }
    }
}
