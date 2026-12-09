using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

namespace CondomMod
{
    /// <summary>
    /// - Builds the condom enemy type on every client (needed for network spawning).
    /// - Host: puts it in the game's normal enemy pool, next to the Animal.
    /// - Debug menu hooks.
    /// </summary>
    internal static class CondomDirector
    {
        internal static void Update()
        {
            CondomEnemy.Clone.EnsureBuilt();

            if (LevelGenerator.Instance == null || !SemiFunc.IsMasterClientOrSingleplayer() || !CondomEnemy.Clone.Ready)
                return;

            AddToEnemyPool();
        }

        private static void AddToEnemyPool()
        {
            if (!CondomPlugin.InEnemyPool.Value)
                return;
            EnemyDirector director = EnemyDirector.instance;
            if (director == null)
                return;

            foreach (List<EnemySetup> list in new[] { director.enemiesDifficulty1, director.enemiesDifficulty2, director.enemiesDifficulty3 })
            {
                if (list != null && list.Contains(CondomEnemy.Clone.BaseSetup) && !list.Contains(CondomEnemy.Clone.Setup))
                {
                    list.Add(CondomEnemy.Clone.Setup);
                    CondomPlugin.Log.LogInfo("Condom added to the enemy spawn pool.");
                }
            }
        }

        // ------------------------------------------------------------------
        // Debug menu hooks (called by reflection from the Debug Menu mod)
        // ------------------------------------------------------------------
        internal static string DebugSpawn()
        {
            if (PlayerAvatar.instance == null || LevelGenerator.Instance == null)
                return "Not in a level.";
            if (!SemiFunc.IsMasterClientOrSingleplayer())
                return "Only the host can spawn the condom.";
            if (!CondomEnemy.Clone.EnsureBuilt())
                return "Condom enemy not built yet (vanilla Animal not loaded?). See log.";

            Vector3 me = PlayerAvatar.instance.transform.position;
            for (int i = 0; i < 30; i++)
            {
                Vector2 c = Random.insideUnitCircle.normalized * Random.Range(6f, 10f);
                if (NavMesh.SamplePosition(me + new Vector3(c.x, 0f, c.y), out NavMeshHit hit, 6f, NavMesh.AllAreas))
                {
                    LevelGenerator.Instance.EnemySpawn(CondomEnemy.Clone.Setup, hit.position);
                    return "Condom spawning ~8 m away (takes a few seconds).";
                }
            }
            return "No navmesh spot found near you.";
        }

        internal static string DebugHit()
        {
            if (!SemiFunc.IsMasterClientOrSingleplayer())
                return "Only the host can do that.";
            CondomBrain c = Nearest();
            if (c == null)
                return "No condom around.";
            c.RegisterHit();
            return $"Hit the nearest condom ({c.Hits}/{CondomPlugin.HitsToBurst.Value}).";
        }

        internal static string DebugPop()
        {
            if (!SemiFunc.IsMasterClientOrSingleplayer())
                return "Only the host can do that.";
            CondomBrain c = Nearest();
            if (c == null)
                return "No condom around.";
            int guard = 100;
            while (c.Hits < CondomPlugin.HitsToBurst.Value && guard-- > 0)
            {
                c.HitCooldown = 0f;
                c.RegisterHit();
            }
            return "Popping the nearest condom.";
        }

        private static CondomBrain Nearest()
        {
            if (PlayerAvatar.instance == null)
                return null;
            CondomBrain best = null;
            float bestD = float.MaxValue;
            foreach (CondomBrain c in CondomBrain.All)
            {
                if (c == null || !c.Alive)
                    continue;
                float d = (c.Position - PlayerAvatar.instance.transform.position).sqrMagnitude;
                if (d < bestD)
                {
                    bestD = d;
                    best = c;
                }
            }
            return best;
        }
    }
}
