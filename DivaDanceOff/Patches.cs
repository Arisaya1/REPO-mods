using HarmonyLib;
using RepoModKit;
using UnityEngine;

namespace DivaDanceOff
{
    /// <summary>
    /// Silences the vanilla AI of the cloned enemy and makes the dancers unkillable. Every prefix only blocks
    /// components that sit under a DivaBrain; vanilla enemies behave as before.
    /// </summary>
    internal static class Patches
    {
        internal static void Install(Harmony harmony)
        {
            var p = new SafePatcher(harmony);
            EnemyClone.InstallPatches(p);

            var skip = SafePatcher.M(typeof(Patches), nameof(SkipForDivas));
            foreach (string m in new[] { "Update", "OnSpawn", "OnHurt", "OnDeath", "OnVision", "OnInvestigate", "OnGrabbed" })
            {
                p.Patch(typeof(EnemyRunner), m, prefix: skip);
                p.Patch(typeof(EnemyAnimal), m, prefix: skip);
            }
            p.Patch(typeof(EnemyRunnerAnim), "Update", prefix: skip);
            p.Patch(typeof(EnemyAnimalAnim), "Update", prefix: skip);

            // cannot be killed, stunned or despawned for being stuck
            p.Patch(typeof(EnemyHealth), "Hurt", prefix: skip);
            p.Patch(typeof(EnemyHealth), "DeathRPC", prefix: skip);
            p.Patch(typeof(EnemyStateStunned), "Set", prefix: skip);
            p.Patch(typeof(EnemyStateDespawn), "Despawn", prefix: skip);

            // the picker's emote pose (View/PlayerEmoteView)
            p.Patch(typeof(PlayerAvatarVisuals), "Update",
                prefix: SafePatcher.M(typeof(PlayerEmoteView), nameof(PlayerEmoteView.VisualsUpdatePrefix)));
            p.Patch(typeof(PlayerAvatarVisuals), "LateUpdate",
                postfix: SafePatcher.M(typeof(PlayerEmoteView), nameof(PlayerEmoteView.VisualsLateUpdatePostfix)));
            p.Done();
        }

        private static bool SkipForDivas(Component __instance)
        {
            return __instance == null || __instance.GetComponentInParent<DivaBrain>(true) == null;
        }
    }
}
