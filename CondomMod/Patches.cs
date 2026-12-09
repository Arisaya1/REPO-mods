using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace CondomMod
{
    // ----------------------------------------------------------------------
    // Keep the vanilla Animal's own AI out of the condom.
    // ----------------------------------------------------------------------
    [HarmonyPatch(typeof(EnemyAnimal))]
    internal static class AnimalPatches
    {
        private static bool NotCondom(EnemyAnimal a) { return !CondomBrain.Animals.Contains(a); }

        [HarmonyPrefix, HarmonyPatch("Update")] private static bool Update(EnemyAnimal __instance) { return NotCondom(__instance); }
        [HarmonyPrefix, HarmonyPatch("OnHurt")] private static bool OnHurt(EnemyAnimal __instance) { return NotCondom(__instance); }
        [HarmonyPrefix, HarmonyPatch("OnVision")] private static bool OnVision(EnemyAnimal __instance) { return NotCondom(__instance); }
        [HarmonyPrefix, HarmonyPatch("OnInvestigate")] private static bool OnInvestigate(EnemyAnimal __instance) { return NotCondom(__instance); }
        [HarmonyPrefix, HarmonyPatch("OnGrabbed")] private static bool OnGrabbed(EnemyAnimal __instance) { return NotCondom(__instance); }
    }

    // ----------------------------------------------------------------------
    // Damage does not hurt the condom, it inflates it. (Weapons, thrown objects, slams,
    // explosions and enemy attacks all end up here.)
    // ----------------------------------------------------------------------
    [HarmonyPatch(typeof(EnemyHealth), nameof(EnemyHealth.Hurt))]
    internal static class CondomHurtPatch
    {
        [HarmonyPrefix]
        private static bool Prefix(EnemyHealth __instance)
        {
            if (CondomBrain.AllowDamage || !CondomBrain.ByHealth.TryGetValue(__instance, out CondomBrain brain))
                return true;
            brain.OnHurtAttempt();
            return false;
        }
    }

    /// <summary>Hurt colliders (melee weapons, enemy attacks) touching the condom count as a hit even if they deal no damage.</summary>
    [HarmonyPatch(typeof(HurtCollider), "EnemyHurt")]
    internal static class CondomHurtColliderPatch
    {
        [HarmonyPrefix]
        private static void Prefix(HurtCollider __instance, Enemy _enemy)
        {
            if (_enemy == null || _enemy.Health == null || !CondomBrain.ByHealth.TryGetValue(_enemy.Health, out CondomBrain brain))
                return;
            if (__instance.enemyHost == _enemy)
                return; // its own collider
            if (__instance.enemyHost != null && !CondomPlugin.EnemiesHitIt.Value)
                return;
            brain.OnHurtAttempt();
        }
    }

    // ----------------------------------------------------------------------
    // Enemies standing in goo move at reduced speed (runs on the host, which moves enemies).
    // ----------------------------------------------------------------------
    [HarmonyPatch(typeof(EnemyNavMeshAgent))]
    internal static class GooSlowEnemyPatches
    {
        private static readonly HashSet<EnemyNavMeshAgent> Slowed = new HashSet<EnemyNavMeshAgent>();

        [HarmonyPrefix, HarmonyPatch(nameof(EnemyNavMeshAgent.OverrideAgent))]
        private static void OverrideAgent(EnemyNavMeshAgent __instance, ref float speed)
        {
            if (Goo.SlowsAgent(__instance))
                speed *= CondomPlugin.GooSlow.Value;
        }

        [HarmonyPrefix, HarmonyPatch(nameof(EnemyNavMeshAgent.UpdateAgent))]
        private static void UpdateAgent(EnemyNavMeshAgent __instance, ref float speed)
        {
            if (Goo.SlowsAgent(__instance))
                speed *= CondomPlugin.GooSlow.Value;
        }

        [HarmonyPostfix, HarmonyPatch("Update")]
        private static void Update(EnemyNavMeshAgent __instance)
        {
            if (!Goo.Any && Slowed.Count == 0)
                return;
            UnityEngine.AI.NavMeshAgent agent = __instance.Agent;
            if (agent == null)
                return;

            bool slowed = Goo.SlowsAgent(__instance);
            if (slowed)
            {
                Slowed.Add(__instance);
                if (__instance.OverrideTimer <= 0f)
                {
                    float cap = __instance.DefaultSpeed * CondomPlugin.GooSlow.Value;
                    if (agent.speed > cap)
                        agent.speed = cap;
                }
            }
            else if (Slowed.Remove(__instance) && __instance.OverrideTimer <= 0f)
            {
                agent.speed = __instance.DefaultSpeed;
            }
        }
    }
}
