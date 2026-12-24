using System;
using System.Collections.Generic;
using RepoModKit;
using UnityEngine;

namespace HelpingFromBehind
{
    /// <summary>
    /// Everything visible. Nothing here is permanent: input locks and camera aim use the game's timed overrides,
    /// the camera bob only exists while a camera renders, and the body pose is put back before the game's next Update.
    /// </summary>
    internal static class Effects
    {
        private struct Pose { internal Transform T; internal Vector3 Pos; internal Quaternion Rot; }

        private const float Lock = 0.2f;    // every lock lapses this soon after we stop refreshing it
        private const int AimPriority = 90;

        private static readonly Dictionary<PlayerAvatarVisuals, Pose> Posed = new Dictionary<PlayerAvatarVisuals, Pose>();
        private static readonly Dictionary<Camera, Vector3> CamSaved = new Dictionary<Camera, Vector3>();
        private static Vector3 _bob;
        private static float _bobUntil;
        private static bool _poseLogged, _poseBroken;
        private static readonly RaycastHit[] Hits = new RaycastHit[16];

        internal static void Install(SafePatcher p)
        {
            p.Patch(typeof(PlayerAvatarVisuals), "Update", prefix: SafePatcher.M(typeof(Effects), nameof(VisualsUpdatePrefix)));
            p.Patch(typeof(PlayerAvatarVisuals), "LateUpdate", postfix: SafePatcher.M(typeof(Effects), nameof(VisualsLateUpdatePostfix)));
            Camera.onPreCull += PreCull;
            Camera.onPostRender += PostRender;
        }

        // ------------------------------------------------------------------ healer's body (every client)

        private static void VisualsUpdatePrefix(PlayerAvatarVisuals __instance)
        {
            if (Posed.Count != 0) Restore(__instance);
        }

        private static void VisualsLateUpdatePostfix(PlayerAvatarVisuals __instance)
        {
            if (_poseBroken) return;
            try
            {
                if (Posed.Count != 0) Restore(__instance);
                if (Sessions.Active.Count == 0 || __instance.isMenuAvatar || __instance.playerAvatar == null) return;
                Session s = Sessions.ByHealer(__instance.playerAvatar);
                if (s == null || Time.time - s.Updated > 0.25f) return;

                Transform body = __instance.meshParent != null ? __instance.meshParent.transform : __instance.transform;
                var saved = new Pose { T = body, Pos = body.localPosition, Rot = body.localRotation };

                Vector3 pivot = __instance.transform.position;          // feet
                Vector3 forward = Flat(__instance.transform.forward);
                Quaternion yaw = Quaternion.identity;
                if (s.Target != null && s.Target.playerAvatarVisuals != null)
                {
                    Vector3 to = s.Target.playerAvatarVisuals.transform.position - pivot;
                    to.y = 0f;
                    if (to.sqrMagnitude > 0.01f && to.magnitude < 1.6f)     // only when actually standing behind them
                    {
                        yaw = Quaternion.AngleAxis(Vector3.SignedAngle(forward, to.normalized, Vector3.up), Vector3.up);
                        forward = to.normalized;
                    }
                }

                float tilt = Plugin.RockTilt.Value * s.Intensity * (s.Stroke * 1.4f - 0.4f);
                Quaternion turn = Quaternion.AngleAxis(tilt, Vector3.Cross(Vector3.up, forward)) * yaw;
                Vector3 shift = forward * (Plugin.RockDistance.Value * s.Intensity * (s.Stroke - 0.35f))
                                + Vector3.up * (0.03f * s.Intensity * s.Stroke);

                Posed[__instance] = saved;
                body.SetPositionAndRotation(pivot + turn * (body.position - pivot) + shift, turn * body.rotation);

                if (!_poseLogged)
                {
                    _poseLogged = true;
                    PlayerLocalCamera look = __instance.playerAvatar.localCamera;
                    Kit.Info($"rocking transform: '{body.name}', visual yaw {__instance.transform.eulerAngles.y:0}, " +
                             $"look yaw {(look != null ? look.transform.eulerAngles.y : -1f):0}");
                }
            }
            catch (Exception e) { _poseBroken = true; Kit.Error("body animation disabled: " + e); }
        }

        private static void Restore(PlayerAvatarVisuals v)
        {
            if (!Posed.TryGetValue(v, out Pose p)) return;
            if (p.T != null) { p.T.localPosition = p.Pos; p.T.localRotation = p.Rot; }
            Posed.Remove(v);
        }

        internal static void Release(PlayerAvatar healer)
        {
            if (healer != null && healer.playerAvatarVisuals != null) Restore(healer.playerAvatarVisuals);
        }

        internal static void ReleaseAll()
        {
            foreach (Pose p in Posed.Values)
                if (p.T != null) { p.T.localPosition = p.Pos; p.T.localRotation = p.Rot; }
            Posed.Clear();
        }

        // ------------------------------------------------------------------ camera bob (healer's own view)

        internal static void BeginFrame()
        {
            foreach (KeyValuePair<Camera, Vector3> c in CamSaved)       // only if a render was cut short
                if (c.Key != null) c.Key.transform.localPosition = c.Value;
            CamSaved.Clear();
        }

        internal static void Bob(Session s)
        {
            Camera cam = SemiFunc.MainCamera();
            if (cam == null) return;
            float amount = Plugin.CameraBob.Value * s.Intensity * s.Stroke;
            _bob = Flat(cam.transform.forward) * (0.07f * amount) - Vector3.up * (0.025f * amount);
            _bobUntil = Time.time + 0.1f;
        }

        private static void PreCull(Camera cam)
        {
            if (Time.time > _bobUntil || cam == null || CamSaved.ContainsKey(cam) || !IsViewCamera(cam)) return;
            CamSaved[cam] = cam.transform.localPosition;
            cam.transform.position += _bob;
        }

        private static void PostRender(Camera cam)
        {
            if (cam == null || !CamSaved.TryGetValue(cam, out Vector3 pos)) return;
            cam.transform.localPosition = pos;
            CamSaved.Remove(cam);
        }

        private static bool IsViewCamera(Camera cam)
        {
            if (cam == SemiFunc.MainCamera()) return true;
            CameraZoom zoom = CameraZoom.Instance;
            return zoom != null && zoom.cams != null && zoom.cams.Contains(cam);
        }

        // ------------------------------------------------------------------ healer: stand behind the target

        internal static void PinHealer(Session s, PlayerAvatar local)
        {
            InputManager input = InputManager.instance;
            if (input != null) input.DisableMovement(Lock);

            PlayerController pc = PlayerController.instance;
            if (pc == null || pc.rb == null || s.Target == null) return;

            // turn to face them once, then leave the look free
            CameraAim aim = CameraAim.Instance;
            if (aim != null && s.Target.healthGrab != null && Time.time - s.Started < 0.35f)
                aim.AimTargetSet(s.Target.healthGrab.transform.position, 0.1f, 8f, Plugin.Host, AimPriority);

            StopHorizontal(pc);
            if (!FindSpot(s.Target, local, out Vector3 spot)) return;
            Vector3 step = spot - pc.rb.position;
            step.y = 0f;
            Vector3 next = pc.rb.position + step * (1f - Mathf.Exp(-14f * Time.deltaTime));
            pc.rb.position = next;
            pc.rb.transform.position = next;
        }

        /// <summary>A spot behind the target with floor under it and no wall in between. XZ only.</summary>
        private static bool FindSpot(PlayerAvatar target, PlayerAvatar local, out Vector3 spot)
        {
            spot = default(Vector3);
            Vector3 at = target.transform.position;
            if (Mathf.Abs(at.y - local.transform.position.y) > 1f) return false;    // different floor/ledge
            Transform body = target.playerAvatarVisuals != null ? target.playerAvatarVisuals.transform : target.transform;
            Vector3 forward = Flat(body.forward);

            for (int i = 0; i < 2; i++)
            {
                Vector3 c = at - forward * (Plugin.BehindDistance.Value * (i == 0 ? 1f : 0.7f));
                if (Walled(at + Vector3.up * 0.6f, c + Vector3.up * 0.6f)) continue;
                if (!Ground.Ray(c + Vector3.up * 0.8f, 2f, out RaycastHit _)) continue;
                spot = c;
                return true;
            }
            return false;
        }

        /// <summary>Level geometry between two points; players and loose props don't count.</summary>
        private static bool Walled(Vector3 from, Vector3 to)
        {
            Vector3 d = to - from;
            int n = Physics.RaycastNonAlloc(from, d.normalized, Hits, d.magnitude, LayerMask.GetMask("Default"), QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++)
            {
                Collider c = Hits[i].collider;
                if (c == null || (c.attachedRigidbody != null && !c.attachedRigidbody.isKinematic)) continue;
                if (c.GetComponentInParent<PlayerAvatar>() == null && c.GetComponentInParent<PlayerController>() == null) return true;
            }
            return false;
        }

        // ------------------------------------------------------------------ target: held in place, looking down

        internal static void LockTarget(Session s)
        {
            InputManager input = InputManager.instance;
            if (input != null)
            {
                input.DisableMovement(Lock);
                input.DisableAiming(Lock);
            }

            PlayerController pc = PlayerController.instance;
            if (pc != null)
            {
                pc.InputDisable(Lock);
                StopHorizontal(pc);
            }

            CameraAim aim = CameraAim.Instance;
            if (aim == null) return;
            float pitch = Plugin.TargetPitch.Value * Mathf.Deg2Rad;
            Vector3 look = aim.transform.position + (s.LockForward * Mathf.Cos(pitch) + Vector3.down * Mathf.Sin(pitch)) * 2f;
            aim.AimTargetSet(look, Lock, 6f, Plugin.Host, AimPriority);
        }

        /// <summary>Bring the camera back up to level. The input locks lapse by themselves.</summary>
        internal static void ReleaseTarget(Session s, PlayerAvatar local)
        {
            CameraAim aim = CameraAim.Instance;
            if (aim == null || local == null || Sessions.Dead(local) || Sessions.Tumbling(local)) return;
            aim.AimTargetSet(aim.transform.position + s.LockForward * 3f, 0.25f, 6f, Plugin.Host, AimPriority);
        }

        // ------------------------------------------------------------------ helpers

        internal static Vector3 ViewForward(PlayerAvatar local)
        {
            Camera cam = SemiFunc.MainCamera();
            Vector3 f = cam != null ? cam.transform.forward : local.transform.forward;
            f.y = 0f;
            return f.sqrMagnitude > 0.01f ? f.normalized : Flat(local.transform.forward);
        }

        internal static Vector3 ClapPoint(Session s)
        {
            Transform body = s.Healer.playerAvatarVisuals != null ? s.Healer.playerAvatarVisuals.transform : s.Healer.transform;
            return body.position + Flat(body.forward) * 0.35f + Vector3.up * 0.6f;
        }

        private static void StopHorizontal(PlayerController pc)
        {
            if (pc.rb == null || pc.rb.isKinematic) return;
            pc.rb.linearVelocity = new Vector3(0f, pc.rb.linearVelocity.y, 0f);
        }

        private static Vector3 Flat(Vector3 v)
        {
            v.y = 0f;
            return v.sqrMagnitude > 0.0001f ? v.normalized : Vector3.forward;
        }
    }
}
