using System.Collections;
using System.Collections.Generic;
using Photon.Pun;
using UnityEngine;
using UnityEngine.AI;

namespace Clapper
{
    /// <summary>Debug helper: spawns the game's Hidden enemy near you and points it at you.</summary>
    internal static class ClapperDebug
    {
        internal static string SpawnNearPlayer()
        {
            if (LevelGenerator.Instance == null || PlayerAvatar.instance == null)
                return "Not in a level.";

            if (!SemiFunc.IsMasterClientOrSingleplayer())
                return "Only the host can spawn it.";

            EnemySetup setup = FindHiddenSetup();
            if (setup == null)
                return "Could not find the Hidden enemy setup.";

            Transform player = PlayerAvatar.instance.transform;
            Vector3 position = player.position;
            bool found = false;

            for (int i = 0; i < 24 && !found; i++)
            {
                Vector2 circle = Random.insideUnitCircle.normalized * Random.Range(14f, 20f);
                Vector3 candidate = player.position + new Vector3(circle.x, 0f, circle.y);
                if (NavMesh.SamplePosition(candidate, out NavMeshHit hit, 6f, NavMesh.AllAreas))
                {
                    position = hit.position;
                    found = true;
                }
            }

            if (!found)
                return "No navmesh spot found near you.";

            var existing = new HashSet<EnemyHidden>(Object.FindObjectsOfType<EnemyHidden>());
            LevelGenerator.Instance.EnemySpawn(setup, position);
            ClapperPlugin.Instance.StartCoroutine(AggroNew(existing));
            return "Spawned the Hidden ~15 m away, sending it after you...";
        }

        internal static EnemySetup FindHiddenSetup()
        {
            foreach (EnemySetup setup in Resources.FindObjectsOfTypeAll<EnemySetup>())
            {
                if (setup == null || setup.spawnObjects == null)
                    continue;

                if (setup.name.IndexOf("Hidden", System.StringComparison.OrdinalIgnoreCase) >= 0)
                    return setup;

                foreach (PrefabRef prefab in setup.spawnObjects)
                {
                    if (prefab != null && prefab.PrefabName != null
                        && prefab.PrefabName.IndexOf("Hidden", System.StringComparison.OrdinalIgnoreCase) >= 0)
                        return setup;
                }
            }

            return null;
        }

        private static IEnumerator AggroNew(HashSet<EnemyHidden> existing)
        {
            EnemyHidden spawned = null;

            for (float t = 0f; t < 8f && spawned == null; t += 0.25f)
            {
                yield return new WaitForSeconds(0.25f);
                foreach (EnemyHidden hidden in Object.FindObjectsOfType<EnemyHidden>())
                {
                    if (!existing.Contains(hidden))
                    {
                        spawned = hidden;
                        break;
                    }
                }
            }

            if (spawned == null)
            {
                ClapperPlugin.Log.LogWarning("Debug spawn: the Hidden never appeared.");
                yield break;
            }

            // Let its spawn animation finish, then send it after the local player.
            yield return new WaitForSeconds(2f);
            if (spawned == null || PlayerAvatar.instance == null || PlayerAvatar.instance.photonView == null)
                yield break;

            spawned.playerTarget = PlayerAvatar.instance;
            if (SemiFunc.IsMultiplayer() && spawned.photonView != null)
                spawned.photonView.RPC("UpdatePlayerTargetRPC", RpcTarget.Others, PlayerAvatar.instance.photonView.ViewID);

            spawned.UpdateState(EnemyHidden.State.PlayerGoTo);
            ClapperPlugin.Log.LogInfo("Debug spawn: the Hidden is coming for you.");
        }
    }
}
