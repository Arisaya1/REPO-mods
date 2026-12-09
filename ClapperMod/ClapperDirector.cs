using System.Collections.Generic;
using Photon.Pun;
using UnityEngine;
using UnityEngine.AI;

namespace Clapper
{
    /// <summary>
    /// Spawns The Clapper on the host, keeps one alive at a time, and schedules respawns.
    /// Every client also builds the prefab locally so Photon can instantiate it.
    /// </summary>
    internal static class ClapperDirector
    {
        private static GameObject _currentMonster;
        private static LevelGenerator _lastLevel;
        private static float _nextSpawnTime;

        internal static void Update()
        {
            LevelGenerator level = LevelGenerator.Instance;

            if (level == null)
            {
                _lastLevel = null;
                _currentMonster = null;
                return;
            }

            // Every client needs the prefab registered in its Resources lookup.
            ClapperPrefab.EnsureCreated();

            if (level != _lastLevel)
            {
                _lastLevel = level;
                _currentMonster = null;

                float first = Mathf.Max(0f, ClapperPlugin.FirstSpawnDelay.Value);
                _nextSpawnTime = Time.time + Random.Range(first * 0.85f, first * 1.15f);
                ClapperPlugin.Log.LogInfo($"Clapper armed for this level (first spawn in ~{first:0}s).");
            }

            if (!SemiFunc.IsMasterClientOrSingleplayer())
                return;

            if (_currentMonster != null)
                return;

            if (Time.time < _nextSpawnTime)
                return;

            if (!level.Generated || !level.NavMeshReady)
                return;

            if (GameDirector.instance == null || GameDirector.instance.currentState != GameDirector.gameState.Main)
                return;

            if (RunManager.instance != null && RunManager.instance.levelIsShop)
                return;

            List<PlayerAvatar> players = SemiFunc.PlayerGetAll();
            if (players == null || players.Count == 0 || !AnyAlive(players))
                return;

            if (!TryPickSpawn(players, out Vector3 position, out Quaternion rotation))
            {
                _nextSpawnTime = Time.time + 2f;
                return;
            }

            Spawn(position, rotation);
        }

        /// <summary>Debug: spawn the Clapper right now near the local player, ignoring timers and hiding rules.</summary>
        internal static string DebugSpawn()
        {
            if (LevelGenerator.Instance == null || PlayerAvatar.instance == null)
                return "Not in a level.";

            if (!SemiFunc.IsMasterClientOrSingleplayer())
                return "Only the host can spawn it.";

            ClapperPrefab.EnsureCreated();

            if (_currentMonster != null)
            {
                if (SemiFunc.IsMultiplayer() && _currentMonster.GetComponent<PhotonView>() != null)
                    PhotonNetwork.Destroy(_currentMonster);
                else
                    Object.Destroy(_currentMonster);
                _currentMonster = null;
            }

            Transform player = PlayerAvatar.instance.transform;
            Vector3 position = player.position;
            bool found = false;

            // Try a few spots 12-18 m away on the navmesh, preferring the one behind the player's view.
            for (int i = 0; i < 24 && !found; i++)
            {
                Vector2 circle = Random.insideUnitCircle.normalized * Random.Range(12f, 18f);
                Vector3 candidate = player.position + new Vector3(circle.x, 0f, circle.y);
                if (NavMesh.SamplePosition(candidate, out NavMeshHit hit, 6f, NavMesh.AllAreas))
                {
                    position = hit.position;
                    found = true;
                }
            }

            if (!found)
                return "No navmesh spot found near you.";

            Vector3 toPlayer = player.position - position;
            toPlayer.y = 0f;
            Quaternion rotation = toPlayer.sqrMagnitude > 0.05f ? Quaternion.LookRotation(toPlayer.normalized, Vector3.up) : Quaternion.identity;

            Spawn(position, rotation);
            return _currentMonster != null ? "Clapper spawned ~15 m away." : "Spawn failed, see log.";
        }

        private static void Spawn(Vector3 position, Quaternion rotation)
        {
            GameObject monster;

            if (SemiFunc.IsMultiplayer())
            {
                monster = PhotonNetwork.InstantiateRoomObject(ClapperPrefab.ResourcePath, position, rotation, 0, null);
            }
            else
            {
                monster = Object.Instantiate(ClapperPrefab.Template, position, rotation);
                ClapperMonster component = monster.GetComponent<ClapperMonster>();
                if (component != null)
                    component.MarkLocalSpawn();
            }

            if (monster == null)
            {
                ClapperPlugin.Log.LogError("Failed to spawn The Clapper.");
                _nextSpawnTime = Time.time + 4f;
                return;
            }

            _currentMonster = monster;
            ClapperPlugin.Log.LogInfo($"The Clapper spawned at {position}.");
        }

        internal static void NotifyDestroyed(GameObject monster)
        {
            if (_currentMonster != monster && _currentMonster != null)
                return;

            _currentMonster = null;

            float min = Mathf.Max(0f, ClapperPlugin.RespawnMin.Value);
            float max = Mathf.Max(min, ClapperPlugin.RespawnMax.Value);
            float delay = Random.Range(min, max);
            _nextSpawnTime = Time.time + delay;

            ClapperPlugin.Log.LogInfo($"The Clapper is gone. Next spawn in {delay:0}s.");
        }

        private static bool AnyAlive(List<PlayerAvatar> players)
        {
            foreach (PlayerAvatar player in players)
            {
                if (player == null)
                    continue;

                if (player.playerHealth == null || player.playerHealth.health > 0)
                    return true;
            }

            return false;
        }

        private static bool TryPickSpawn(List<PlayerAvatar> players, out Vector3 position, out Quaternion rotation)
        {
            position = Vector3.zero;
            rotation = Quaternion.identity;

            LevelGenerator level = LevelGenerator.Instance;
            List<LevelPoint> points = level != null ? level.LevelPathPoints : null;
            if (points == null || points.Count == 0)
                return false;

            var candidates = new List<Vector3>();

            foreach (LevelPoint point in points)
            {
                if (point == null)
                    continue;

                if (!NavMesh.SamplePosition(point.transform.position, out NavMeshHit hit, 4f, NavMesh.AllAreas))
                    continue;

                Vector3 sample = hit.position;
                float nearest = NearestPlayerDistance(sample, players);

                if (nearest < 22f || nearest > 160f)
                    continue;

                // Try not to spawn in someone's face.
                if (ClapperVision.CanSeePosition(sample, 60f, true))
                    continue;

                candidates.Add(sample);
            }

            Vector3 chosen;

            if (candidates.Count > 0)
            {
                chosen = candidates[Random.Range(0, candidates.Count)];
            }
            else
            {
                // No hidden point found: use the valid point furthest from every player.
                bool found = false;
                float best = -1f;
                chosen = Vector3.zero;

                foreach (LevelPoint point in points)
                {
                    if (point == null)
                        continue;

                    if (!NavMesh.SamplePosition(point.transform.position, out NavMeshHit hit, 4f, NavMesh.AllAreas))
                        continue;

                    float nearest = NearestPlayerDistance(hit.position, players);
                    if (nearest <= best || nearest < 12f)
                        continue;

                    best = nearest;
                    chosen = hit.position;
                    found = true;
                }

                if (!found)
                    return false;
            }

            PlayerAvatar nearestPlayer = NearestPlayer(chosen, players);
            if (nearestPlayer != null)
            {
                Vector3 toPlayer = nearestPlayer.transform.position - chosen;
                toPlayer.y = 0f;

                if (toPlayer.sqrMagnitude > 0.05f)
                    rotation = Quaternion.LookRotation(toPlayer.normalized, Vector3.up);
            }

            position = chosen;
            return true;
        }

        private static float NearestPlayerDistance(Vector3 position, List<PlayerAvatar> players)
        {
            float nearest = float.MaxValue;

            foreach (PlayerAvatar player in players)
            {
                if (player == null)
                    continue;

                float distance = Vector3.Distance(position, player.transform.position);
                if (distance < nearest)
                    nearest = distance;
            }

            return nearest;
        }

        private static PlayerAvatar NearestPlayer(Vector3 position, List<PlayerAvatar> players)
        {
            PlayerAvatar nearest = null;
            float best = float.MaxValue;

            foreach (PlayerAvatar player in players)
            {
                if (player == null)
                    continue;

                float distance = Vector3.Distance(position, player.transform.position);
                if (distance < best)
                {
                    best = distance;
                    nearest = player;
                }
            }

            return nearest;
        }
    }
}
