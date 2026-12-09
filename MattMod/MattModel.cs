using System.IO;
using UnityEngine;

namespace MattMod
{
    public enum MattAnimState : byte
    {
        Roam = 0,
        Warning = 1,
        Charge = 2,
        Swing = 3,
        WalkAway = 4
    }

    public class MattVisualController : MonoBehaviour
    {
        public Transform BodyPivot;
        public Transform BatPivot;

        private float _walkPhase;
        private float _swingTimer;
        private bool _swinging;
        private MattAnimState _state = MattAnimState.Roam;

        // Bat resting rotation in Matt's right hand (classic over-shoulder Wii Baseball hold)
        private static readonly Quaternion BatRestRot = Quaternion.Euler(-18f, 0f, -22f);
        private static readonly Quaternion BatWarningRot = Quaternion.Euler(-38f, -15f, -35f);
        private static readonly Quaternion BatChargeRot = Quaternion.Euler(-48f, -25f, -42f);
        private static readonly Quaternion BatWalkAwayRot = Quaternion.Euler(48f, 8f, -10f);

        public void SetAnimState(MattAnimState state)
        {
            if (_state != state)
            {
                _state = state;
                if (state == MattAnimState.Swing)
                {
                    _swinging = true;
                    _swingTimer = 0f;
                }
            }
        }

        public void TriggerSwing()
        {
            _state = MattAnimState.Swing;
            _swinging = true;
            _swingTimer = 0f;
        }

        public void TickVisual(float horizontalSpeed, float dt)
        {
            if (BodyPivot == null || BatPivot == null) return;

            if (_swinging)
            {
                _swingTimer += dt;
                // 0.00..0.06: coil back; 0.06..0.18: explosive horizontal home-run swing; 0.18..0.70: hold & recover
                if (_swingTimer < 0.06f)
                {
                    float u = _swingTimer / 0.06f;
                    BodyPivot.localRotation = Quaternion.Euler(0f, Mathf.Lerp(0f, -42f, u), 0f);
                    BatPivot.localRotation = Quaternion.Slerp(BatChargeRot, Quaternion.Euler(-55f, -35f, -55f), u);
                }
                else if (_swingTimer < 0.18f)
                {
                    float u = (_swingTimer - 0.06f) / 0.12f;
                    float ease = 1f - (1f - u) * (1f - u);
                    BodyPivot.localRotation = Quaternion.Euler(6f * ease, Mathf.Lerp(-42f, 78f, ease), 0f);
                    BatPivot.localRotation = Quaternion.Slerp(
                        Quaternion.Euler(-55f, -35f, -55f),
                        Quaternion.Euler(85f, 75f, 35f),
                        ease);
                }
                else if (_swingTimer < 0.70f)
                {
                    float u = (_swingTimer - 0.18f) / 0.52f;
                    BodyPivot.localRotation = Quaternion.Slerp(Quaternion.Euler(6f, 78f, 0f), Quaternion.identity, u * u);
                    BatPivot.localRotation = Quaternion.Slerp(Quaternion.Euler(85f, 75f, 35f), BatWalkAwayRot, u * u);
                }
                else
                {
                    _swinging = false;
                }
                BodyPivot.localPosition = Vector3.zero;
                return;
            }

            float freq = _state == MattAnimState.Charge ? 15f : 8.5f;
            float amp = Mathf.Clamp01(horizontalSpeed / 2.2f);
            _walkPhase += dt * freq * (0.25f + 0.75f * amp);

            float bobY = Mathf.Abs(Mathf.Sin(_walkPhase)) * 0.06f * amp;
            float waddleZ = Mathf.Sin(_walkPhase) * (_state == MattAnimState.Charge ? 9f : 4.5f) * amp;
            float leanX = _state == MattAnimState.Charge ? 12f : (_state == MattAnimState.Warning ? -5f : 2f * amp);

            if (_state == MattAnimState.Warning)
            {
                // Menacing bat tap / cock while counting down 3 seconds
                float tap = Mathf.Sin(Time.time * 7.5f) * 8f;
                BodyPivot.localPosition = new Vector3(0f, Mathf.Abs(Mathf.Sin(Time.time * 3.5f)) * 0.02f, 0f);
                BodyPivot.localRotation = Quaternion.Slerp(BodyPivot.localRotation, Quaternion.Euler(leanX, -18f, 0f), dt * 8f);
                BatPivot.localRotation = Quaternion.Slerp(BatPivot.localRotation, BatWarningRot * Quaternion.Euler(tap, 0f, tap * 0.5f), dt * 10f);
                return;
            }

            BodyPivot.localPosition = new Vector3(0f, bobY, 0f);
            BodyPivot.localRotation = Quaternion.Slerp(BodyPivot.localRotation, Quaternion.Euler(leanX, 0f, waddleZ), dt * 10f);

            Quaternion targetBat = _state switch
            {
                MattAnimState.Charge => BatChargeRot * Quaternion.Euler(Mathf.Sin(_walkPhase) * 10f, 0f, 0f),
                MattAnimState.WalkAway => BatWalkAwayRot * Quaternion.Euler(Mathf.Sin(_walkPhase) * 7f, 0f, 0f),
                _ => BatRestRot * Quaternion.Euler(Mathf.Sin(_walkPhase) * 5f, 0f, 0f)
            };
            BatPivot.localRotation = Quaternion.Slerp(BatPivot.localRotation, targetBat, dt * 8f);
        }
    }

    public static class MattModel
    {
        private static bool _loaded;
        private static Mesh _headMesh;
        private static Mesh _bodyMesh;
        private static Mesh _batMesh;
        private static Material _headMat;
        private static Material _bodyMat;
        private static Material _batMat;

        // Exact Unity-space right-hand grip coordinate from convert_matt.py
        private static readonly Vector3 RightHandGripLocal = new Vector3(0.3320f, 0.8748f, 0.3800f);

        public static bool EnsureAssetsLoaded(string pluginDir)
        {
            if (_loaded) return _headMesh != null && _bodyMesh != null && _batMesh != null;
            _loaded = true;

            _headMesh = ObjLoader.LoadObj(Path.Combine(pluginDir, "matt_head.obj"), "MattHeadMesh");
            _bodyMesh = ObjLoader.LoadObj(Path.Combine(pluginDir, "matt_body.obj"), "MattBodyMesh");
            _batMesh = ObjLoader.LoadObj(Path.Combine(pluginDir, "matt_bat.obj"), "MattBatMesh");

            var headTex = ObjLoader.LoadPng(Path.Combine(pluginDir, "matt_head.png"), "MattHeadTex");
            var bodyTex = ObjLoader.LoadPng(Path.Combine(pluginDir, "matt_body.png"), "MattBodyTex");
            var batTex = ObjLoader.LoadPng(Path.Combine(pluginDir, "matt_bat.png"), "MattBatTex");

            _headMat = ObjLoader.CreateTexturedMaterial(headTex, "MattHeadMat", 0.22f);
            _bodyMat = ObjLoader.CreateTexturedMaterial(bodyTex, "MattBodyMat", 0.28f);
            _batMat = ObjLoader.CreateTexturedMaterial(batTex, "MattBatMat", 0.42f);

            return _headMesh != null && _bodyMesh != null && _batMesh != null;
        }

        public static MattVisualController AttachVisuals(Transform rigidbodyRoot, float floorLocalY)
        {
            var root = new GameObject("MattVisualRoot");
            root.transform.SetParent(rigidbodyRoot, false);
            root.transform.localPosition = new Vector3(0f, floorLocalY, 0f);
            root.transform.localRotation = Quaternion.identity;
            float scale = Mathf.Clamp(MattConfig.MattScale.Value, 0.4f, 2.5f);
            root.transform.localScale = Vector3.one * scale;

            var bodyPivot = new GameObject("MattBodyPivot");
            bodyPivot.transform.SetParent(root.transform, false);

            CreateMeshPart("MattBody", bodyPivot.transform, _bodyMesh, _bodyMat);
            CreateMeshPart("MattHead", bodyPivot.transform, _headMesh, _headMat);

            var batPivot = new GameObject("MattBatPivot");
            batPivot.transform.SetParent(bodyPivot.transform, false);
            batPivot.transform.localPosition = RightHandGripLocal;
            batPivot.transform.localRotation = Quaternion.Euler(-18f, 0f, -22f);

            CreateMeshPart("MattBat", batPivot.transform, _batMesh, _batMat);

            var vis = root.AddComponent<MattVisualController>();
            vis.BodyPivot = bodyPivot.transform;
            vis.BatPivot = batPivot.transform;
            return vis;
        }

        private static void CreateMeshPart(string name, Transform parent, Mesh mesh, Material mat)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            if (mesh == null)
            {
                // Fallback primitive if OBJ failed to load
                var prim = GameObject.CreatePrimitive(PrimitiveType.Capsule);
                var col = prim.GetComponent<Collider>();
                if (col != null) Object.DestroyImmediate(col);
                prim.transform.SetParent(go.transform, false);
                return;
            }
            var mf = go.AddComponent<MeshFilter>();
            mf.sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = mat;
        }
    }
}
