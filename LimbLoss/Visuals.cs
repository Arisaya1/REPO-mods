using System;
using System.Collections.Generic;
using RepoModKit;
using UnityEngine;

namespace LimbLoss
{
    /// <summary>
    /// What everyone sees on a player's own avatar: missing parts are hidden with Renderer.forceRenderingOff
    /// (survives animation and ApplyLocalVisibility) and a legless body is lowered onto the floor. Re-asserted
    /// every LateUpdate; only things we switched off are ever switched back on.
    /// </summary>
    internal static class Visuals
    {
        private sealed class Fx
        {
            public readonly HashSet<Renderer> renderers = new HashSet<Renderer>();
            public readonly HashSet<Light> lights = new HashSet<Light>();
            public float offset;
            public bool moved, logged;
            public Vector3 leanLocal;
        }

        private sealed class Flash
        {
            public bool spot, halo, active;
        }

        private static readonly Dictionary<PlayerAvatarVisuals, Fx> Active = new Dictionary<PlayerAvatarVisuals, Fx>();
        private static readonly Dictionary<FlashlightController, Flash> Flashlights = new Dictionary<FlashlightController, Flash>();
        private static readonly HashSet<Renderer> WantR = new HashSet<Renderer>();
        private static readonly HashSet<Light> WantL = new HashSet<Light>();
        private static readonly List<Renderer> RBuf = new List<Renderer>();
        private static readonly List<Light> LBuf = new List<Light>();
        private static readonly List<Renderer> RGone = new List<Renderer>();
        private static readonly List<Light> LGone = new List<Light>();
        private static float _nextError;

        // ------------------------------------------------------------------ patches

        /// <summary>PlayerAvatarVisuals.Update prefix: put the body back before the game animates it.</summary>
        internal static void BeforeUpdate(PlayerAvatarVisuals __instance)
        {
            if (Active.Count != 0 && Active.TryGetValue(__instance, out Fx fx)) Unmove(__instance, fx);
        }

        /// <summary>PlayerAvatarVisuals.LateUpdate postfix.</summary>
        internal static void AfterLateUpdate(PlayerAvatarVisuals __instance)
        {
            try { Apply(__instance); }
            catch (Exception e)
            {
                if (Time.unscaledTime < _nextError) return;
                _nextError = Time.unscaledTime + 5f;
                Kit.Error("avatar visuals: " + e);
            }
        }

        private static void Apply(PlayerAvatarVisuals v)
        {
            if (v.isMenuAvatar || v.playerAvatar == null) return;
            int state = State.Of(PlayerUtil.ActorOf(v.playerAvatar));
            bool have = Active.TryGetValue(v, out Fx fx);
            if (state == 0)
            {
                if (have)
                {
                    Restore(v, fx);
                    Active.Remove(v);
                    Kit.Info("body restored for " + State.NameOf(v.playerAvatar));
                }
                return;
            }
            if (!have) Active[v] = fx = new Fx();
            Unmove(v, fx);

            WantR.Clear();
            WantL.Clear();
            int missing = Rules.Missing(state);
            foreach (int part in Rules.PartList)
            {
                if ((missing & part) == 0) continue;
                foreach (Transform root in Body.PartRoots(v, part)) Gather(root, true);
            }
            PlayerAvatarRightArm arm = RightArm(v);
            if ((missing & Rules.ArmR) != 0)
            {
                if (arm != null && arm.grabberTransform != null) Gather(arm.grabberTransform, true);
                else if (!fx.logged) Kit.Warn("missing member: PlayerAvatarRightArm.grabberTransform");
            }
            if ((missing & Rules.ArmL) != 0)
            {
                FlashlightController fc = v.playerAvatar.flashlightController;
                if (fc != null) Gather(fc.transform, false);     // its lights are handled by the flashlight patch
                else if (!fx.logged) Kit.Warn("missing member: PlayerAvatar.flashlightController");
            }
            Sync(fx);
            Lower(v, fx, state, arm);
            fx.logged = true;
        }

        private static PlayerAvatarRightArm RightArm(PlayerAvatarVisuals v)
        {
            PlayerAvatarRightArm a = v.playerAvatarRightArm;
            return a != null ? a : v.GetComponent<PlayerAvatarRightArm>();
        }

        private static void Gather(Transform root, bool lights)
        {
            if (root == null) return;
            RBuf.Clear();
            root.GetComponentsInChildren(true, RBuf);
            foreach (Renderer r in RBuf) WantR.Add(r);
            if (!lights) return;
            LBuf.Clear();
            root.GetComponentsInChildren(true, LBuf);
            foreach (Light l in LBuf) WantL.Add(l);
        }

        private static void Sync(Fx fx)
        {
            RGone.Clear();
            foreach (Renderer r in fx.renderers)
                if (r == null || !WantR.Contains(r)) RGone.Add(r);
            foreach (Renderer r in RGone)
            {
                if (r != null) r.forceRenderingOff = false;
                fx.renderers.Remove(r);
            }
            foreach (Renderer r in WantR)
            {
                if (r == null || r.forceRenderingOff) continue;
                r.forceRenderingOff = true;
                fx.renderers.Add(r);
            }

            LGone.Clear();
            foreach (Light l in fx.lights)
                if (l == null || !WantL.Contains(l)) LGone.Add(l);
            foreach (Light l in LGone)
            {
                if (l != null) l.enabled = true;
                fx.lights.Remove(l);
            }
            foreach (Light l in WantL)
            {
                if (l == null || !l.enabled) continue;
                l.enabled = false;
                fx.lights.Add(l);
            }
        }

        // ------------------------------------------------------------------ resting on the floor

        private static void Lower(PlayerAvatarVisuals v, Fx fx, int state, PlayerAvatarRightArm arm)
        {
            float target = 0f;
            bool tumbling = v.playerAvatar.isTumbling;      // the tumble body rests on the floor by itself
            if (Rules.BothLegsGone(state) && !tumbling)
            {
                float floor = v.transform.position.y;
                float low = float.MaxValue;
                if (!Rules.TorsoGone(state))
                    foreach (Transform root in Body.PartRoots(v, Rules.Torso)) low = Mathf.Min(low, Lowest(root));
                if (v.headUpTransform != null) low = Mathf.Min(low, Lowest(v.headUpTransform));
                else if (!fx.logged) Kit.Warn("missing member: PlayerAvatarVisuals.headUpTransform");
                target = low < float.MaxValue
                    ? Mathf.Clamp(low - floor - 0.01f, 0f, 1.6f)
                    : (Rules.TorsoGone(state) ? 1.15f : 0.55f);
            }
            fx.offset = tumbling ? 0f : Mathf.Lerp(fx.offset, target, 1f - Mathf.Exp(-10f * Time.deltaTime));
            if (fx.offset < 0.005f) return;

            Transform lean = v.leanTransform;
            if (lean == null) { if (!fx.logged) Kit.Warn("missing member: PlayerAvatarVisuals.leanTransform"); return; }
            fx.leanLocal = lean.localPosition;
            fx.moved = true;
            lean.position += Vector3.down * fx.offset;

            // the grabber is not under the rig: keep it on the lowered right hand
            if (!Rules.IsMissing(state, Rules.ArmR) && arm != null && arm.grabberTransform != null && arm.grabberTransformTarget != null
                && arm.grabberTransform.gameObject.activeInHierarchy)
                arm.grabberTransform.position = arm.grabberTransformTarget.position;

            if (Time.frameCount % 600 == 0)
                Kit.Info($"body lowered {fx.offset:0.00} m for {State.NameOf(v.playerAvatar)} (target {target:0.00})");
        }

        private static float Lowest(Transform root)
        {
            float low = float.MaxValue;
            if (root == null) return low;
            RBuf.Clear();
            root.GetComponentsInChildren(false, RBuf);
            foreach (Renderer r in RBuf)
                if (r.enabled && (r is MeshRenderer || r is SkinnedMeshRenderer))
                    low = Mathf.Min(low, r.bounds.min.y);
            return low;
        }

        private static void Unmove(PlayerAvatarVisuals v, Fx fx)
        {
            if (!fx.moved) return;
            if (v != null && v.leanTransform != null) v.leanTransform.localPosition = fx.leanLocal;
            fx.moved = false;
        }

        // ------------------------------------------------------------------ flashlight (left arm)

        internal static void FlashlightBefore(FlashlightController __instance)
        {
            if (Flashlights.Count == 0 || !Flashlights.TryGetValue(__instance, out Flash f)) return;
            if (__instance.spotlight != null) __instance.spotlight.enabled = f.spot;
            if (__instance.halo != null) __instance.halo.enabled = f.halo;
            __instance.LightActive = f.active;
            Flashlights.Remove(__instance);
        }

        internal static void FlashlightAfter(FlashlightController __instance)
        {
            PlayerAvatar owner = __instance.PlayerAvatar;
            if (owner == null || !Rules.IsMissing(State.Of(PlayerUtil.ActorOf(owner)), Rules.ArmL)) return;
            var f = new Flash
            {
                spot = __instance.spotlight != null && __instance.spotlight.enabled,
                halo = __instance.halo != null && __instance.halo.enabled,
                active = __instance.LightActive
            };
            if (__instance.spotlight != null) __instance.spotlight.enabled = false;
            if (__instance.halo != null) __instance.halo.enabled = false;
            __instance.LightActive = false;
            Flashlights[__instance] = f;
        }

        // ------------------------------------------------------------------ cleanup

        private static void Restore(PlayerAvatarVisuals v, Fx fx)
        {
            Unmove(v, fx);
            foreach (Renderer r in fx.renderers)
                if (r != null) r.forceRenderingOff = false;
            foreach (Light l in fx.lights)
                if (l != null) l.enabled = true;
            fx.renderers.Clear();
            fx.lights.Clear();
        }

        internal static void RestoreAll()
        {
            foreach (KeyValuePair<PlayerAvatarVisuals, Fx> p in Active) Restore(p.Key, p.Value);
            Active.Clear();
            foreach (FlashlightController fc in new List<FlashlightController>(Flashlights.Keys))
            {
                if (fc != null) FlashlightBefore(fc);
            }
            Flashlights.Clear();
            Body.ClearCache();
        }
    }
}
