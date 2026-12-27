using System;
using System.Collections.Generic;
using RepoModKit;
using UnityEngine;

namespace DivaDanceOff
{
    /// <summary>
    /// Makes a player's semibot (no elbows or knees) do an emote, and for the local picker shows it from a third
    /// person camera. Parts are posed after PlayerAvatarVisuals.LateUpdate and put back before its next Update;
    /// the camera is only moved while it renders, so it cannot be left displaced.
    /// </summary>
    public static class PlayerEmoteView
    {
        private enum P
        {
            Lean, Tilt, Bot, LegTwist, LegLBot, LegLTop, LegRBot, LegRTop, BodyBot, BodyTop, BodyUp, BodySide,
            ArmLAnim, ArmL, ArmRAnim, ArmRParent, ArmR, Head, HeadUp, HeadSide, HeadLook, Count
        }

        // names read from the game's player prefab
        private static readonly string[] Names =
        {
            "code_lean", "code_tilt", "ANIM BOT", "code_leg_twist", "ANIM LEG L BOT", "ANIM LEG L TOP",
            "ANIM LEG R BOT", "ANIM LEG R TOP", "ANIM BODY BOT", "ANIM BODY TOP", "code_body_top_up",
            "code_body_top_side", "ANIM ARM L", "code_arm_l", "ANIM ARM R", "code_arm_r_parent", "code_arm_r",
            "ANIM HEAD BOT", "code_head_bot_up", "code_head_bot_side", "code_head_top_look_at"
        };

        private const float BlendTime = 0.25f;
        private const float BotPivot = 0.584f, HipPivot = 0.548f, HipHalfWidth = 0.129f;   // semibot prefab, metres
        private const int VisualLayers = (1 << 26) | (1 << 28);                            // PlayerVisuals, PlayerVisualsLocal

        private sealed class Session
        {
            internal PlayerAvatar Avatar;
            internal PlayerAvatarVisuals Visuals;
            internal int Emote;
            internal float Start, End;
            internal bool Camera;
            internal float CameraYaw, CameraDistance;
            internal readonly Transform[] Parts = new Transform[(int)P.Count];
            internal readonly Vector3[] Pos = new Vector3[(int)P.Count], Scale = new Vector3[(int)P.Count];
            internal readonly Quaternion[] Rot = new Quaternion[(int)P.Count];
            internal bool Saved;
            internal int PosedFrame = -1, PatchFrame = -1;
        }

        private static readonly Dictionary<PlayerAvatar, Session> Sessions = new Dictionary<PlayerAvatar, Session>();
        private static readonly List<Session> Scratch = new List<Session>();
        private static readonly HumanPose Pose = new HumanPose();
        private static readonly Vector3[] Joint = new Vector3[Humanoid.Count];
        private static bool _warnedPatch;

        // camera state, valid between PreCull and PostRender
        private static Transform _moved;
        private static Camera _rendering;
        private static Vector3 _savedPos;
        private static Quaternion _savedRot;
        private static int _savedMask;

        public static void Play(PlayerAvatar p, int emoteId, float seconds, bool isLocal)
        {
            if (p == null || p.playerAvatarVisuals == null) return;
            ViewDriver.Ensure();
            Stop(p);
            var s = new Session
            {
                Avatar = p, Visuals = p.playerAvatarVisuals, Emote = emoteId,
                Start = Time.time, End = Time.time + Mathf.Max(0.1f, seconds), Camera = isLocal
            };
            FindParts(s);
            if (s.Camera)
            {
                ChooseAngle(s);
                ThirdPersonProps(p, true);
            }
            Sessions[p] = s;
        }

        public static void Stop(PlayerAvatar p)
        {
            if ((object)p == null || !Sessions.TryGetValue(p, out Session s)) return;
            Sessions.Remove(p);
            Restore(s);
            if (s.Camera)
            {
                RestoreCamera();
                ThirdPersonProps(p, false);
            }
        }

        public static void StopAll()
        {
            Scratch.Clear();
            Scratch.AddRange(Sessions.Values);
            foreach (Session s in Scratch) Stop(s.Avatar);
        }

        /// <summary>Harmony prefix for PlayerAvatarVisuals.Update: put the vanilla pose back.</summary>
        public static void VisualsUpdatePrefix(PlayerAvatarVisuals __instance)
        {
            if (Sessions.Count == 0) return;
            Session s = Find(__instance);
            if (s != null) Restore(s);
        }

        /// <summary>Harmony postfix for PlayerAvatarVisuals.LateUpdate: apply the emote.</summary>
        public static void VisualsLateUpdatePostfix(PlayerAvatarVisuals __instance)
        {
            if (Sessions.Count == 0) return;
            Session s = Find(__instance);
            if (s == null) return;
            s.PatchFrame = Time.frameCount;
            try { Apply(s); }
            catch (Exception e)
            {
                Kit.Error("player emote: " + e);
                Stop(s.Avatar);
            }
        }

        private static Session Find(PlayerAvatarVisuals v)
        {
            if (v == null || v.isMenuAvatar || v.playerAvatar == null) return null;
            return Sessions.TryGetValue(v.playerAvatar, out Session s) && s.Visuals == v ? s : null;
        }

        internal static void Tick()
        {
            if (Sessions.Count == 0) return;
            Scratch.Clear();
            Scratch.AddRange(Sessions.Values);
            foreach (Session s in Scratch)
            {
                if (s.Avatar == null || s.Visuals == null || s.Avatar.isDisabled || Time.time >= s.End) { Stop(s.Avatar); continue; }
                if (s.PosedFrame >= 0 && s.PatchFrame < 0) Restore(s);   // no Update patch: undo here
                if (s.Camera) s.Visuals.ShowSelfOverride(0.25f);
            }
        }

        /// <summary>Fallback in case the LateUpdate patch was never registered or did not fire.</summary>
        internal static void LateTick()
        {
            foreach (Session s in Sessions.Values)
            {
                if (s.PatchFrame >= 0 || Time.time - s.Start < 0.2f || s.Visuals == null) continue;
                if (!_warnedPatch)
                {
                    _warnedPatch = true;
                    Kit.Warn("PlayerAvatarVisuals.LateUpdate postfix is not firing; posing from the view driver");
                }
                Restore(s);
                Apply(s);
            }
        }

        private static void FindParts(Session s)
        {
            Transform[] all = s.Visuals.GetComponentsInChildren<Transform>(true);
            foreach (Transform t in all)
            {
                int i = Array.IndexOf(Names, t.name);
                if (i >= 0 && s.Parts[i] == null) s.Parts[i] = t;
            }
            var missing = new List<string>();
            for (int i = 0; i < Names.Length; i++)
                if (s.Parts[i] == null) missing.Add(Names[i]);
            if (missing.Count > 0) Kit.Warn("player parts not found: " + string.Join(", ", missing.ToArray()));
        }

        private static void Restore(Session s)
        {
            if (!s.Saved) return;
            s.Saved = false;
            for (int i = 0; i < (int)P.Count; i++)
            {
                Transform t = s.Parts[i];
                if (t == null) continue;
                t.localPosition = s.Pos[i];
                t.localRotation = s.Rot[i];
                t.localScale = s.Scale[i];
            }
        }

        private static void Apply(Session s)
        {
            if (s.PosedFrame == Time.frameCount) return;
            if (s.Avatar.isTumbling) return;                        // the tumble body owns the pose
            s.PosedFrame = Time.frameCount;
            if (s.Camera) s.Visuals.ShowSelfOverride(0.25f);

            for (int i = 0; i < (int)P.Count; i++)
            {
                Transform t = s.Parts[i];
                if (t == null) continue;
                s.Pos[i] = t.localPosition;
                s.Rot[i] = t.localRotation;
                s.Scale[i] = t.localScale;
            }
            s.Saved = true;

            EmoteLibrary.Sample(s.Emote, Time.time - s.Start, Pose);
            Pose.Joints(Joint);
            Quaternion hips = Pose.Rot[(int)HBone.Hips], chest = Pose.Rot[(int)HBone.UpperChest];

            Set(s, P.Lean, Quaternion.identity);
            Set(s, P.Tilt, Quaternion.identity);
            Set(s, P.LegTwist, Quaternion.identity);
            Set(s, P.BodyBot, Quaternion.identity);
            Set(s, P.BodyUp, Quaternion.identity);
            Set(s, P.BodySide, Quaternion.identity);
            Set(s, P.HeadUp, Quaternion.identity);
            Set(s, P.HeadSide, Quaternion.identity);
            Set(s, P.HeadLook, Quaternion.identity);
            Set(s, P.ArmLAnim, Quaternion.identity);
            Set(s, P.ArmRAnim, Quaternion.identity);
            Set(s, P.ArmRParent, Quaternion.identity);
            Set(s, P.LegLBot, Quaternion.identity);
            Set(s, P.LegRBot, Quaternion.identity);

            // whole body: rotate about hip height and keep the lower foot on the floor (knees become shorter legs)
            var pivot = new Vector3(0f, BotPivot, 0f);
            Vector3 legL = Joint[(int)HBone.FootL] - Joint[(int)HBone.UpperLegL];
            Vector3 legR = Joint[(int)HBone.FootR] - Joint[(int)HBone.UpperLegR];
            float shortL = Mathf.Clamp(legL.magnitude / 0.82f, 0.55f, 1f), shortR = Mathf.Clamp(legR.magnitude / 0.82f, 0.55f, 1f);
            float footL = (pivot + hips * (new Vector3(-HipHalfWidth, HipPivot, 0f) - pivot)).y + legL.normalized.y * HipPivot * shortL;
            float footR = (pivot + hips * (new Vector3(HipHalfWidth, HipPivot, 0f) - pivot)).y + legR.normalized.y * HipPivot * shortR;
            float lift = Mathf.Max(0f, Mathf.Min(Joint[(int)HBone.FootL].y, Joint[(int)HBone.FootR].y) -
                                       Humanoid.Rest[(int)HBone.FootL].y) * 0.7f;
            Vector3 bot = pivot - hips * pivot;
            bot += new Vector3(Pose.Hips.x * 0.65f, lift - Mathf.Min(footL, footR), Pose.Hips.z * 0.65f);
            Transform botT = s.Parts[(int)P.Bot];
            if (botT != null)
            {
                botT.localPosition = bot;
                botT.localRotation = hips;
            }
            Quaternion frame = botT != null && botT.parent != null ? botT.parent.rotation : s.Visuals.transform.rotation;

            Set(s, P.BodyTop, Quaternion.Inverse(hips) * chest);
            Set(s, P.Head, Quaternion.Inverse(chest) * Pose.Rot[(int)HBone.Head]);

            // each arm is one piece: point it from shoulder to hand
            Quaternion body = frame * chest;
            Arm(s.Parts[(int)P.ArmL], body, frame * (Joint[(int)HBone.HandL] - Joint[(int)HBone.UpperArmL]));
            Arm(s.Parts[(int)P.ArmR], body, frame * (Joint[(int)HBone.HandR] - Joint[(int)HBone.UpperArmR]));
            Leg(s.Parts[(int)P.LegLTop], frame * legL.normalized, shortL);
            Leg(s.Parts[(int)P.LegRTop], frame * legR.normalized, shortR);

            float w = Mathf.Clamp01(Mathf.Min((Time.time - s.Start) / BlendTime, (s.End - Time.time) / BlendTime));
            if (w >= 1f) return;
            for (int i = 0; i < (int)P.Count; i++)
            {
                Transform t = s.Parts[i];
                if (t == null) continue;
                t.localPosition = Vector3.Lerp(s.Pos[i], t.localPosition, w);
                t.localRotation = Quaternion.Slerp(s.Rot[i], t.localRotation, w);
                t.localScale = Vector3.Lerp(s.Scale[i], t.localScale, w);
            }
        }

        private static void Set(Session s, P part, Quaternion local)
        {
            Transform t = s.Parts[(int)part];
            if (t != null) t.localRotation = local;
        }

        private static void Arm(Transform arm, Quaternion body, Vector3 shoulderToHand)
        {
            if (arm == null) return;
            float length = shoulderToHand.magnitude;
            if (length < 0.01f) return;
            // the arm mesh runs along the transform's +Z
            arm.rotation = Quaternion.FromToRotation(body * Vector3.forward, shoulderToHand / length) * body;
            Vector3 sc = arm.localScale;
            sc.z *= Mathf.Lerp(1f, Mathf.Clamp(length / 0.5f, 0.6f, 1f), 0.7f);
            arm.localScale = sc;
        }

        private static void Leg(Transform leg, Vector3 dir, float shorten)
        {
            if (leg == null || leg.parent == null) return;
            Quaternion parent = leg.parent.rotation;
            leg.rotation = Quaternion.FromToRotation(parent * Vector3.down, dir) * parent;
            Vector3 sc = leg.localScale;
            sc.y *= shorten;
            leg.localScale = sc;
        }

        // ---- third person camera ----------------------------------------------------------------------

        private static Vector3 Pivot(Session s) => s.Visuals.transform.position + Vector3.up * 1f;

        private static Vector3 Offset(float yaw) => Quaternion.Euler(0f, yaw, 0f) * new Vector3(0f, 0.45f, 2.4f);

        private static float Clear(Vector3 pivot, Vector3 offset)
        {
            float len = offset.magnitude;
            return ViewPhysics.Sphere(pivot, 0.18f, offset, len, out RaycastHit hit) ? hit.distance : len;
        }

        /// <summary>A view of the front of the player that walls and dancers do not block.</summary>
        private static void ChooseAngle(Session s)
        {
            float facing = s.Visuals.transform.eulerAngles.y;
            Vector3 pivot = Pivot(s);
            float[] tries = { 25f, -25f, 55f, -55f, 95f, -95f, 140f, -140f, 180f };
            float best = float.MinValue;
            foreach (float yaw in tries)
            {
                Vector3 offset = Offset(facing + yaw);
                float clear = Clear(pivot, offset);
                float score = Mathf.Min(clear, 2.3f) - Mathf.Abs(yaw) * 0.004f;
                foreach (DivaBody d in DivaBody.All)
                {
                    if (d == null) continue;
                    Vector3 to = d.transform.position - pivot;
                    to.y = 0f;
                    if (to.magnitude < clear + 0.4f && Vector3.Angle(to, new Vector3(offset.x, 0f, offset.z)) < 30f) score -= 1.2f;
                }
                if (score <= best) continue;
                best = score;
                s.CameraYaw = facing + yaw;
                s.CameraDistance = clear;
            }
        }

        private static void ThirdPersonProps(PlayerAvatar p, bool on)
        {
            try
            {
                if (p != null && p.flashlightController != null) p.flashlightController.SetThirdPerson(on);
            }
            catch (Exception e) { Kit.Warn("flashlight third person: " + e.Message); }
        }

        internal static void PreCull(Camera cam)
        {
            if (Sessions.Count == 0 || _moved != null || cam == null) return;
            Session s = null;
            foreach (Session x in Sessions.Values)
                if (x.Camera && x.Visuals != null) { s = x; break; }
            if (s == null) return;
            Camera main = SemiFunc.MainCamera();
            if (main == null) main = Camera.main;
            if (main == null || (cam != main && !cam.transform.IsChildOf(main.transform))) return;

            _moved = main.transform;
            _rendering = cam;
            _savedPos = _moved.position;
            _savedRot = _moved.rotation;
            _savedMask = cam.cullingMask;

            Vector3 pivot = Pivot(s), offset = Offset(s.CameraYaw);
            float clear = Clear(pivot, offset);
            s.CameraDistance = clear < s.CameraDistance ? clear : Mathf.MoveTowards(s.CameraDistance, clear, Time.deltaTime * 2f);
            Vector3 pos = pivot + offset.normalized * Mathf.Max(0.3f, s.CameraDistance - 0.05f);
            float w = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(Mathf.Min((Time.time - s.Start) / 0.35f, (s.End - Time.time) / BlendTime)));
            _moved.SetPositionAndRotation(Vector3.Lerp(_savedPos, pos, w),
                Quaternion.Slerp(_savedRot, Quaternion.LookRotation(pivot - pos), w));
            if (cam == main) cam.cullingMask |= VisualLayers;
        }

        internal static void PostRender(Camera cam)
        {
            if (_moved != null && cam == _rendering) RestoreCamera();
        }

        private static void RestoreCamera()
        {
            if (_moved != null)
            {
                _moved.SetPositionAndRotation(_savedPos, _savedRot);
                if (_rendering != null) _rendering.cullingMask = _savedMask;
            }
            _moved = null;
            _rendering = null;
        }
    }
}
