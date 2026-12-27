using System;
using RepoModKit;
using UnityEngine;

namespace DivaDanceOff
{
    /// <summary>
    /// Both dancers are clones of a vanilla enemy (Reaper, else Animal): the game keeps pathing, physics, grab and
    /// Photon sync; its own AI is silenced (Patches.cs) and DivaBrain drives the clone.
    /// </summary>
    internal static class DivaEnemy
    {
        // declared before the clones: static initialisers run in order
        private static readonly Type[] Bases = { typeof(EnemyRunner), typeof(EnemyAnimal) };

        internal static readonly EnemyClone Miku = new EnemyClone("DivaDanceOff/Miku", "Miku", Bases, Customise);
        internal static readonly EnemyClone Teto = new EnemyClone("DivaDanceOff/Teto", "Teto", Bases, Customise);

        internal static EnemyClone Of(DivaId id) => id == DivaId.Miku ? Miku : Teto;
        internal static bool Ready => Miku.Ready && Teto.Ready;

        internal static void EnsureBuilt()
        {
            Miku.EnsureBuilt();
            Teto.EnsureBuilt();
        }

        private static void Customise(EnemyClone clone, GameObject template)
        {
            EnemyClone.HideVanillaVisuals(template,
                clone.BaseComponent == typeof(EnemyRunner) ? typeof(EnemyRunnerAnim) : typeof(EnemyAnimalAnim));
            EnemyClone.DisarmHurtColliders(template);
            foreach (Light l in template.GetComponentsInChildren<Light>(true)) l.enabled = false;

            foreach (Enemy e in template.GetComponentsInChildren<Enemy>(true))
            {
                e.SightingStinger = false;
                e.EnemyNearMusic = false;
            }

            EnemyHealth health = template.GetComponentInChildren<EnemyHealth>(true);
            if (health != null)
            {
                health.health = 100000;
                health.impactHurt = false;
                health.objectHurt = false;
                health.spawnValuable = false;
            }

            EnemyParent parent = template.GetComponentInChildren<EnemyParent>(true);
            if (parent != null)
            {
                parent.SpawnedTimeMin = parent.SpawnedTimeMax = 100000f;
                parent.DespawnedTimeMin = 1f;
                parent.DespawnedTimeMax = 2f;
            }

            if (template.GetComponentInChildren<EnemyRigidbody>(true) == null)
                throw new Exception("base enemy has no EnemyRigidbody");

            // public serialized field, so it survives Instantiate on every client
            template.AddComponent<DivaBrain>().who = clone.DisplayName == "Teto" ? DivaId.Teto : DivaId.Miku;
        }
    }
}
