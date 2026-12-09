using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

namespace WilsonMod
{
    /// <summary>
    /// Handles building the Wilson enemy template on every client, adding Wilson to the vanilla
    /// enemy pool, spawning a guaranteed Wilson per playable level (host), and an optional debug
    /// spawn hotkey for quick testing.
    /// </summary>
    internal static class WilsonDirector
    {
        private static int _lastLevelId = -1;
        private static bool _guaranteedSpawned;
        private static float _levelReadyAt = -1f;
        private static float _nextSpawnRetry;

        internal static void Update()
        {
            WilsonEnemy.Clone.EnsureBuilt();

            LevelGenerator level = LevelGenerator.Instance;
            if (level == null)
            {
                _lastLevelId = -1;
                _guaranteedSpawned = false;
                _levelReadyAt = -1f;
                return;
            }

            int levelId = level.GetInstanceID();
            if (levelId != _lastLevelId)
            {
                _lastLevelId = levelId;
                _guaranteedSpawned = false;
                _levelReadyAt = -1f;
                _nextSpawnRetry = 0f;
            }

            if (!SemiFunc.IsMasterClientOrSingleplayer() || !WilsonEnemy.Clone.Ready)
                return;

            AddToEnemyPool();

            if (!IsPlayableLevel(level))
                return;

            if (_levelReadyAt < 0f)
                _levelReadyAt = Time.time;

            // Optional debug spawn hotkey (host only).
            KeyCode debugKey = WilsonPlugin.DebugSpawnKey.Value;
            if (debugKey != KeyCode.None && Input.GetKeyDown(debugKey))
                SpawnNearLocalPlayer();

            // Guaranteed spawn per level so Wilson actually shows up to roll around and hunt players.
            if (!_guaranteedSpawned && WilsonPlugin.GuaranteedSpawnPerLevel.Value
                && Time.time >= _levelReadyAt + Mathf.Max(1f, WilsonPlugin.FirstSpawnDelay.Value)
                && Time.time >= _nextSpawnRetry)
            {
                int count = Mathf.Clamp(WilsonPlugin.GuaranteedSpawnCount.Value, 1, 10);
                int spawned = SpawnInLevel(count, 10f, 35f);
                if (spawned > 0)
                {
                    _guaranteedSpawned = true;
                    WilsonPlugin.Log.LogInfo($"Guaranteed spawn: spawned {spawned}/{count} Wilson(s) for this level.");
                }
                else
                {
                    _nextSpawnRetry = Time.time + 3f;
                }
            }
        }

        private static bool IsPlayableLevel(LevelGenerator level)
        {
            if (level == null || !level.Generated || !level.NavMeshReady)
                return false;
            if (GameDirector.instance == null || GameDirector.instance.currentState != GameDirector.gameState.Main)
                return false;
            if (RunManager.instance != null && RunManager.instance.levelIsShop)
                return false;
            return true;
        }

        private static void AddToEnemyPool()
        {
            if (!WilsonPlugin.InEnemyPool.Value)
                return;

            EnemyDirector director = EnemyDirector.instance;
            if (director == null)
                return;

            foreach (List<EnemySetup> list in new[] { director.enemiesDifficulty1, director.enemiesDifficulty2, director.enemiesDifficulty3 })
            {
                if (list != null && list.Contains(WilsonEnemy.Clone.BaseSetup) && !list.Contains(WilsonEnemy.Clone.Setup))
                {
                    list.Add(WilsonEnemy.Clone.Setup);
                    WilsonPlugin.Log.LogInfo("Wilson added to the enemy spawn pool.");
                }
            }
        }

        private static int SpawnInLevel(int count, float minDist, float maxDist)
        {
            LevelGenerator level = LevelGenerator.Instance;
            if (level == null || !WilsonEnemy.Clone.Ready)
                return 0;

            List<PlayerAvatar> players = SemiFunc.PlayerGetAll();
            List<LevelPoint> points = level.LevelPathPoints;
            if (points == null || points.Count == 0)
                return 0;

            var preferred = new List<Vector3>();
            var fallback = new List<Vector3>();
            foreach (LevelPoint pt in points)
            {
                if (pt == null || pt.Truck)
                    continue;
                if (!NavMesh.SamplePosition(pt.transform.position, out NavMeshHit hit, 4f, NavMesh.AllAreas))
                    continue;

                float nearest = NearestPlayerDistance(hit.position, players);
                if (nearest < 6f)
                    continue;
                fallback.Add(hit.position);
                if (nearest >= minDist && nearest <= maxDist)
                    preferred.Add(hit.position);
            }

            List<Vector3> pool = preferred.Count > 0 ? preferred : fallback;
            if (pool.Count == 0)
                return 0;

            int spawned = 0;
            for (int i = 0; i < count; i++)
            {
                Vector3 pos = pool[Random.Range(0, pool.Count)];
                level.EnemySpawn(WilsonEnemy.Clone.Setup, pos);
                WilsonPlugin.Log.LogInfo($"Spawning Wilson at {pos} ({NearestPlayerDistance(pos, players):F1}m from nearest player).");
                spawned++;
            }
            return spawned;
        }

        internal static string SpawnNearLocalPlayer()
        {
            if (PlayerAvatar.instance == null || LevelGenerator.Instance == null)
                return "Not in a level.";
            if (!SemiFunc.IsMasterClientOrSingleplayer())
                return "Only the host can spawn Wilson.";
            if (!WilsonEnemy.Clone.EnsureBuilt())
                return "Wilson template not built yet.";

            Vector3 me = PlayerAvatar.instance.playerTransform != null
                ? PlayerAvatar.instance.playerTransform.position
                : PlayerAvatar.instance.transform.position;

            for (int i = 0; i < 30; i++)
            {
                Vector2 c = Random.insideUnitCircle.normalized * Random.Range(6f, 12f);
                if (NavMesh.SamplePosition(me + new Vector3(c.x, 0f, c.y), out NavMeshHit hit, 5f, NavMesh.AllAreas))
                {
                    LevelGenerator.Instance.EnemySpawn(WilsonEnemy.Clone.Setup, hit.position);
                    WilsonPlugin.Log.LogInfo($"Debug-spawned Wilson at {hit.position} ({Vector3.Distance(me, hit.position):F1}m away).");
                    return "Wilson spawning nearby.";
                }
            }
            return "No navmesh spot found nearby.";
        }

        private static float NearestPlayerDistance(Vector3 position, List<PlayerAvatar> players)
        {
            float nearest = float.MaxValue;
            if (players != null)
            {
                foreach (PlayerAvatar p in players)
                {
                    if (p == null || p.isDisabled)
                        continue;
                    Vector3 pp = p.playerTransform != null ? p.playerTransform.position : p.transform.position;
                    nearest = Mathf.Min(nearest, Vector3.Distance(position, pp));
                }
            }
            return nearest;
        }
    }
}
