using System;
using RepoModKit;
using UnityEngine;

namespace SemiBotCurves
{
    internal static class Patches
    {
        private static int _errors;
        private static float _nextLog;

        internal static void Install(SafePatcher p)
        {
            Type visuals = typeof(PlayerAvatarVisuals);
            p.Patch(visuals, "LateUpdate", postfix: SafePatcher.M(typeof(Patches), nameof(LateUpdatePostfix)));
            p.Patch(visuals, "FootstepLight", postfix: SafePatcher.M(typeof(Patches), nameof(FootstepLightPostfix)));
            p.Patch(visuals, "FootstepMedium", postfix: SafePatcher.M(typeof(Patches), nameof(FootstepMediumPostfix)));
            p.Patch(visuals, "FootstepHeavy", postfix: SafePatcher.M(typeof(Patches), nameof(FootstepHeavyPostfix)));
        }

        private static void LateUpdatePostfix(PlayerAvatarVisuals __instance)
        {
            try
            {
                if (__instance.isMenuAvatar) return;                       // menu and expression-preview avatars
                PlayerAvatar avatar = __instance.playerAvatar;
                if (avatar == null) return;
                if (avatar.playerAvatarVisuals != null && avatar.playerAvatarVisuals != __instance) return;
                if (!CurveAssets.EnsureLoaded()) return;                   // missing art: vanilla stays untouched
                CurveAttachment.For(__instance).Tick();
            }
            catch (Exception e) { Report(e); }
        }

        private static void FootstepLightPostfix(PlayerAvatarVisuals __instance) => Footstep(__instance, 0);
        private static void FootstepMediumPostfix(PlayerAvatarVisuals __instance) => Footstep(__instance, 1);
        private static void FootstepHeavyPostfix(PlayerAvatarVisuals __instance) => Footstep(__instance, 2);

        private static void Footstep(PlayerAvatarVisuals visuals, int weight)
        {
            try
            {
                if (visuals.TryGetComponent(out CurveAttachment a)) a.Footstep(weight);
            }
            catch (Exception e) { Report(e); }
        }

        private static void Report(Exception e)
        {
            if (Time.unscaledTime < _nextLog) return;
            _nextLog = Time.unscaledTime + 5f;
            Kit.Error("avatar update failed (" + (++_errors) + "): " + e);
        }
    }
}
