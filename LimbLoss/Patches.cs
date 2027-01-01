using System;
using Photon.Pun;
using RepoModKit;
using UnityEngine;

namespace LimbLoss
{
    /// <summary>Harmony patches (installed one by one) and the damage watcher.</summary>
    internal static class Patches
    {
        private static int _depth, _depthFrame = -1;
        private static bool _hurtPatched;
        private static int _lastHealth = -1;

        internal static void Install(SafePatcher p)
        {
            // damage: Hurt, plus the HurtOther path in case it does not end in Hurt (nested calls roll once)
            var before = M(nameof(HurtBefore));
            var after = M(nameof(HurtAfter));
            _hurtPatched = p.Patch(typeof(PlayerHealth), "Hurt", prefix: before, postfix: after);
            p.Patch(typeof(PlayerHealth), "HurtOther", prefix: before, postfix: after);
            p.Patch(typeof(PlayerHealth), "HurtOtherRPC", prefix: before, postfix: after);

            p.Patch(typeof(PlayerAvatarVisuals), "Update", prefix: E(typeof(Visuals), nameof(Visuals.BeforeUpdate)));
            p.Patch(typeof(PlayerAvatarVisuals), "LateUpdate", postfix: E(typeof(Visuals), nameof(Visuals.AfterLateUpdate)));
            p.Patch(typeof(FlashlightController), "Update",
                prefix: E(typeof(Visuals), nameof(Visuals.FlashlightBefore)),
                postfix: E(typeof(Visuals), nameof(Visuals.FlashlightAfter)));

            p.Patch(typeof(PlayerController), "Update",
                prefix: E(typeof(Effects), nameof(Effects.ControllerBefore)),
                postfix: E(typeof(Effects), nameof(Effects.ControllerAfter)));
            p.Patch(typeof(PlayerController), "FixedUpdate",
                prefix: E(typeof(Effects), nameof(Effects.ControllerBefore)),
                postfix: E(typeof(Effects), nameof(Effects.ControllerAfter)));
            p.Patch(typeof(CameraPosition), "Update",
                prefix: E(typeof(Effects), nameof(Effects.CameraBefore)),
                postfix: E(typeof(Effects), nameof(Effects.CameraRestore)));
            p.Patch(typeof(InputManager), "KeyDown", postfix: E(typeof(Effects), nameof(Effects.KeyPostfix)));
            p.Patch(typeof(InputManager), "KeyHold", postfix: E(typeof(Effects), nameof(Effects.KeyPostfix)));
            p.Patch(typeof(PhysGrabber), "StartGrabbingPhysObject", prefix: E(typeof(Effects), nameof(Effects.GrabStartPrefix)));
            p.Patch(typeof(PhysGrabber), "RayCheck", prefix: E(typeof(Effects), nameof(Effects.RayCheckPrefix)));
            p.Patch(typeof(InventorySpot), "HandleInput", prefix: E(typeof(Effects), nameof(Effects.InventoryPrefix)));

            p.Patch(typeof(PlayerAvatar), "PlayerDeathRPC", postfix: M(nameof(DeathAfter)));
            p.Patch(typeof(PlayerAvatar), "ReviveRPC", postfix: M(nameof(ReviveAfter)));
        }

        private static System.Reflection.MethodInfo M(string name) => SafePatcher.M(typeof(Patches), name);
        private static System.Reflection.MethodInfo E(Type t, string name) => SafePatcher.M(t, name);

        private static bool IsLocal(PlayerHealth h) =>
            h != null && !h.isMenuAvatar && h.playerAvatar != null && h.playerAvatar == PlayerAvatar.instance;

        // __state: -1 not the local player, -2 nested call, otherwise health before the outermost call
        private static void HurtBefore(PlayerHealth __instance, out int __state)
        {
            __state = -1;
            if (!IsLocal(__instance)) return;
            if (_depthFrame != Time.frameCount) { _depthFrame = Time.frameCount; _depth = 0; }
            __state = _depth == 0 ? Mathf.Max(0, __instance.health) : -2;
            _depth++;
        }

        // all three patched methods name the parameter hurtByHeal
        private static void HurtAfter(PlayerHealth __instance, int __state, bool hurtByHeal, System.Reflection.MethodBase __originalMethod)
        {
            if (__state == -1) return;
            _depth = Mathf.Max(0, _depth - 1);
            _lastHealth = __instance.health;
            if (__state < 0) return;
            try
            {
                int taken = __state - __instance.health;
                if (taken <= 0) return;             // invincible, godmode, or nothing happened
                if (hurtByHeal) return;             // health given away by healing a friend is not damage
                State.OnDamage(__instance.playerAvatar, taken, __originalMethod != null ? __originalMethod.Name : "Hurt");
            }
            catch (Exception e) { Kit.Error("damage roll failed: " + e); }
        }

        /// <summary>Log health drops no patch saw; roll on them only if the Hurt patch could not be installed.</summary>
        internal static void WatchHealth()
        {
            PlayerAvatar av = PlayerAvatar.instance;
            if (av == null || av.playerHealth == null || !LevelState.Playable()) { _lastHealth = -1; return; }
            int health = av.playerHealth.health;
            if (_lastHealth > 0 && health < _lastHealth)
            {
                Kit.Info($"health dropped {_lastHealth} -> {health} outside Hurt" + (_hurtPatched ? " (no roll)" : ""));
                if (!_hurtPatched) State.OnDamage(av, _lastHealth - health, "health watch");
            }
            _lastHealth = health;
        }

        private static void DeathAfter(PlayerAvatar __instance) { State.ResetPlayer(__instance, "death"); }
        private static void ReviveAfter(PlayerAvatar __instance) { State.ResetPlayer(__instance, "revive"); }
    }
}
