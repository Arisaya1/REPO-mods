using System;
using HarmonyLib;
using UnityEngine;

namespace MattMod
{
    // R1: Serve runtime-built Matt prefab to PhotonNetwork / Resources.Load
    [HarmonyPatch(typeof(Resources), "Load", new Type[] { typeof(string), typeof(Type) })]
    internal static class Patch_ResourcesLoad
    {
        [HarmonyPrefix]
        private static bool Prefix(string path, Type systemTypeInstance, ref UnityEngine.Object __result)
        {
            if (systemTypeInstance == typeof(GameObject)
                && path == MattEnemy.ResourcePath
                && MattEnemy.TemplatePrefab != null)
            {
                __result = MattEnemy.TemplatePrefab;
                return false;
            }
            return true;
        }
    }

    // R5: Controlled per-level spawn chance
    [HarmonyPatch(typeof(EnemyDirector), nameof(EnemyDirector.GetEnemy))]
    internal static class Patch_EnemyDirector_GetEnemy
    {
        [HarmonyPostfix]
        private static void Postfix(ref EnemySetup __result)
        {
            __result = MattEnemy.MaybeOverrideGetEnemy(__result);
        }
    }

    // R2: Silence vanilla EnemyAnimal AI strictly for Matt clones (one patch class per method!)
    internal static class MattPatchHelper
    {
        public static bool IsMatt(Component comp)
        {
            if (comp == null) return false;
            var ep = comp.GetComponentInParent<EnemyParent>();
            if (ep == null) return false;
            return ep.GetComponentInChildren<MattBrain>(true) != null;
        }
    }

    [HarmonyPatch(typeof(EnemyAnimal), "Update")]
    internal static class Patch_EnemyAnimal_Update
    {
        [HarmonyPrefix]
        private static bool Prefix(EnemyAnimal __instance) => !MattPatchHelper.IsMatt(__instance);
    }

    [HarmonyPatch(typeof(EnemyAnimal), "OnHurt")]
    internal static class Patch_EnemyAnimal_OnHurt
    {
        [HarmonyPrefix]
        private static bool Prefix(EnemyAnimal __instance) => !MattPatchHelper.IsMatt(__instance);
    }

    [HarmonyPatch(typeof(EnemyAnimal), "OnVision")]
    internal static class Patch_EnemyAnimal_OnVision
    {
        [HarmonyPrefix]
        private static bool Prefix(EnemyAnimal __instance) => !MattPatchHelper.IsMatt(__instance);
    }

    [HarmonyPatch(typeof(EnemyAnimal), "OnInvestigate")]
    internal static class Patch_EnemyAnimal_OnInvestigate
    {
        [HarmonyPrefix]
        private static bool Prefix(EnemyAnimal __instance) => !MattPatchHelper.IsMatt(__instance);
    }

    [HarmonyPatch(typeof(EnemyAnimal), "OnGrabbed")]
    internal static class Patch_EnemyAnimal_OnGrabbed
    {
        [HarmonyPrefix]
        private static bool Prefix(EnemyAnimal __instance) => !MattPatchHelper.IsMatt(__instance);
    }

    [HarmonyPatch(typeof(EnemyAnimal), "OnSpawn")]
    internal static class Patch_EnemyAnimal_OnSpawn
    {
        [HarmonyPrefix]
        private static bool Prefix(EnemyAnimal __instance) => !MattPatchHelper.IsMatt(__instance);
    }

    [HarmonyPatch(typeof(EnemyAnimal), "OnDeath")]
    internal static class Patch_EnemyAnimal_OnDeath
    {
        [HarmonyPrefix]
        private static bool Prefix(EnemyAnimal __instance) => !MattPatchHelper.IsMatt(__instance);
    }

    [HarmonyPatch(typeof(EnemyAnimalAnim), "Update")]
    internal static class Patch_EnemyAnimalAnim_Update
    {
        [HarmonyPrefix]
        private static bool Prefix(EnemyAnimalAnim __instance) => !MattPatchHelper.IsMatt(__instance);
    }

    // Bulletproof invincibility during Matt's 5s ricochet + landing grace ("You don't die and you can't die from it")
    [HarmonyPatch(typeof(PlayerHealth), nameof(PlayerHealth.Hurt))]
    internal static class Patch_PlayerHealth_Hurt
    {
        [HarmonyPrefix]
        private static bool Prefix(PlayerHealth __instance)
        {
            if (MattPinballManager.IsLocalPlayerProtected
                && __instance != null
                && __instance.playerAvatar != null
                && __instance.playerAvatar.isLocal)
            {
                return false;
            }
            return true;
        }
    }

    [HarmonyPatch(typeof(PlayerHealth), nameof(PlayerHealth.Death))]
    internal static class Patch_PlayerHealth_Death
    {
        [HarmonyPrefix]
        private static bool Prefix(PlayerHealth __instance)
        {
            if (MattPinballManager.IsLocalPlayerProtected
                && __instance != null
                && __instance.playerAvatar != null
                && __instance.playerAvatar.isLocal)
            {
                return false;
            }
            return true;
        }
    }

    [HarmonyPatch(typeof(PlayerAvatar), nameof(PlayerAvatar.PlayerDeath))]
    internal static class Patch_PlayerAvatar_PlayerDeath
    {
        [HarmonyPrefix]
        private static bool Prefix(PlayerAvatar __instance)
        {
            if (MattPinballManager.IsLocalPlayerProtected
                && __instance != null
                && __instance.isLocal)
            {
                return false;
            }
            return true;
        }
    }
}
