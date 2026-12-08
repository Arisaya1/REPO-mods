using System.Collections.Generic;
using ExitGames.Client.Photon;
using Photon.Pun;
using Photon.Realtime;
using UnityEngine;
using UnityEngine.AI;

namespace CowMod
{
    /// <summary>
    /// - Builds the cow enemy type on every client (needed for network spawning).
    /// - Host: puts the cow in the game's normal enemy pool, next to the Animal, so it turns up
    ///   at the same rate as any other enemy.
    /// - Host: the first time a cow appears in a level a timer starts. Kill a cow before it runs
    ///   out and the level is safe. Otherwise the rampage starts: every cow turns aggressive and a
    ///   swarm spawns. All of them are normal enemies: grab them, slam them, shoot them.
    /// </summary>
    internal static class CowDirector
    {
        private const byte EvRampage = 181;

        internal static bool RampageActive;
        internal static float BannerUntil;

        private static LevelGenerator _lastLevel;
        private static float _timerStart = -1f;
        private static bool _cowKilled;
        private static bool _chaosExtrasDone;
        private static LoadBalancingClient _subscribed;

        internal static void Update()
        {
            CowEnemy.Clone.EnsureBuilt();
            EnsureSubscribed();

            LevelGenerator level = LevelGenerator.Instance;
            if (level == null)
            {
                _lastLevel = null;
                return;
            }

            if (level != _lastLevel)
            {
                _lastLevel = level;
                _timerStart = -1f;
                _cowKilled = false;
                _chaosExtrasDone = false;
                RampageActive = false;
                BannerUntil = 0f;
            }

            if (!SemiFunc.IsMasterClientOrSingleplayer() || !CowEnemy.Clone.Ready)
                return;

            AddToEnemyPool();

            if (_timerStart >= 0f && !RampageActive && !_cowKilled
                && Time.time - _timerStart >= CowPlugin.RampageSeconds.Value / ChaosLink.Multiplier)
                StartRampage();
        }

        /// <summary>Put the cow in whichever difficulty list holds the vanilla Animal (host picks enemies).</summary>
        private static void AddToEnemyPool()
        {
            if (!CowPlugin.InEnemyPool.Value)
                return;

            EnemyDirector director = EnemyDirector.instance;
            if (director == null)
                return;

            foreach (List<EnemySetup> list in new[] { director.enemiesDifficulty1, director.enemiesDifficulty2, director.enemiesDifficulty3 })
            {
                if (list != null && list.Contains(CowEnemy.Clone.BaseSetup) && !list.Contains(CowEnemy.Clone.Setup))
                {
                    list.Add(CowEnemy.Clone.Setup);
                    CowPlugin.Log.LogInfo("Cow added to the enemy spawn pool.");
                }
            }
        }

        internal static void OnCowSpawned(CowBrain cow)
        {
            if (_timerStart < 0f && !_cowKilled)
            {
                _timerStart = Time.time;
                CowPlugin.Log.LogInfo($"A cow appeared. Kill one within {CowPlugin.RampageSeconds.Value / ChaosLink.Multiplier:0}s or the cows come.");
            }

            // Chaos: the first cow brings (multiplier - 1) friends.
            if (!_chaosExtrasDone && ChaosLink.Active && !RampageActive)
            {
                _chaosExtrasDone = true;
                SpawnCows(Mathf.RoundToInt(ChaosLink.Multiplier) - 1, 25f, 200f);
            }
        }

        internal static void OnCowKilled(CowBrain cow)
        {
            if (RampageActive || _cowKilled)
                return;
            _cowKilled = true;
            CowPlugin.Log.LogInfo("A cow was slain before the timer ran out. No rampage this level.");
        }

        // ------------------------------------------------------------------
        // Rampage
        // ------------------------------------------------------------------
        internal static void StartRampage()
        {
            if (RampageActive || !SemiFunc.IsMasterClientOrSingleplayer())
                return;

            OnRampageSeen();

            if (SemiFunc.IsMultiplayer())
                PhotonNetwork.RaiseEvent(EvRampage, new object[] { 1 }, new RaiseEventOptions { Receivers = ReceiverGroup.Others }, SendOptions.SendReliable);

            int alive = Mathf.Max(1, CountAlive(SemiFunc.PlayerGetAll()));
            int swarm = Mathf.Clamp(Mathf.RoundToInt(CowPlugin.SwarmPerPlayer.Value * alive * ChaosLink.Multiplier), 4, 24);
            int spawned = SpawnCows(swarm, 20f, 140f);
            CowPlugin.Log.LogInfo($"RAMPAGE: {spawned}/{swarm} swarm cows spawning for {alive} living player(s).");
        }

        /// <summary>Every client, the moment it learns the rampage started.</summary>
        private static void OnRampageSeen()
        {
            RampageActive = true;
            BannerUntil = Time.time + 7f;
            try { SemiFunc.CameraShake(2f, 1f); } catch { }
            foreach (CowBrain cow in CowBrain.All)
                if (cow != null)
                    cow.EnterRampage();
        }

        private static void EnsureSubscribed()
        {
            LoadBalancingClient client = PhotonNetwork.NetworkingClient;
            if (client == null || client == _subscribed)
                return;
            if (_subscribed != null)
                _subscribed.EventReceived -= OnEvent;
            client.EventReceived += OnEvent;
            _subscribed = client;
        }

        private static void OnEvent(EventData data)
        {
            if (data.Code == EvRampage && !RampageActive)
                OnRampageSeen();
        }

        private static int SpawnCows(int count, float minDist, float maxDist)
        {
            if (count <= 0 || LevelGenerator.Instance == null || !CowEnemy.Clone.Ready)
                return 0;

            List<PlayerAvatar> players = SemiFunc.PlayerGetAll();
            int spawned = 0;
            for (int i = 0; i < count; i++)
            {
                if (!TryPickSpawn(players, minDist, maxDist, out Vector3 position))
                    continue;
                LevelGenerator.Instance.EnemySpawn(CowEnemy.Clone.Setup, position);
                spawned++;
            }
            return spawned;
        }

        // ------------------------------------------------------------------
        // Debug menu hooks (called by reflection from the Debug Menu mod)
        // ------------------------------------------------------------------
        internal static string DebugSpawn()
        {
            if (PlayerAvatar.instance == null || LevelGenerator.Instance == null)
                return "Not in a level.";
            if (!SemiFunc.IsMasterClientOrSingleplayer())
                return "Only the host can spawn the cow.";
            if (!CowEnemy.Clone.EnsureBuilt())
                return "Cow enemy not built yet (vanilla Animal not loaded?). See log.";

            Vector3 me = PlayerAvatar.instance.transform.position;
            for (int i = 0; i < 30; i++)
            {
                Vector2 c = Random.insideUnitCircle.normalized * Random.Range(10f, 16f);
                if (NavMesh.SamplePosition(me + new Vector3(c.x, 0f, c.y), out NavMeshHit hit, 6f, NavMesh.AllAreas))
                {
                    LevelGenerator.Instance.EnemySpawn(CowEnemy.Clone.Setup, hit.position);
                    return "Cow spawning ~12 m away (takes a few seconds).";
                }
            }
            return "No navmesh spot found near you.";
        }

        internal static string DebugHurt(int damage)
        {
            if (!SemiFunc.IsMasterClientOrSingleplayer())
                return "Only the host can hurt the cow.";
            if (PlayerAvatar.instance == null)
                return "Not in a level.";

            CowBrain nearest = null;
            float best = float.MaxValue;
            foreach (CowBrain cow in CowBrain.All)
            {
                if (cow == null || !cow.Alive)
                    continue;
                float d = (cow.Position - PlayerAvatar.instance.transform.position).sqrMagnitude;
                if (d < best)
                {
                    best = d;
                    nearest = cow;
                }
            }

            if (nearest == null)
                return "No cow to hurt.";
            nearest.health.Hurt(damage, Vector3.up);
            return $"Hurt the nearest cow for {damage}.";
        }

        internal static string DebugRampage()
        {
            if (!SemiFunc.IsMasterClientOrSingleplayer())
                return "Only the host can start the rampage.";
            if (RampageActive)
                return "Rampage already active.";
            StartRampage();
            return "Rampage started.";
        }

        // ------------------------------------------------------------------
        // Helpers
        // ------------------------------------------------------------------
        internal static int CountAlive(List<PlayerAvatar> players)
        {
            int count = 0;
            if (players != null)
                foreach (PlayerAvatar p in players)
                    if (p != null && p.playerHealth != null && p.playerHealth.health > 0)
                        count++;
            return count;
        }

        private static bool TryPickSpawn(List<PlayerAvatar> players, float minDist, float maxDist, out Vector3 position)
        {
            position = Vector3.zero;
            List<LevelPoint> points = LevelGenerator.Instance != null ? LevelGenerator.Instance.LevelPathPoints : null;
            if (points == null || points.Count == 0)
                return false;

            var hidden = new List<Vector3>();
            var fallback = new List<Vector3>();
            foreach (LevelPoint point in points)
            {
                if (point == null || point.Truck || !NavMesh.SamplePosition(point.transform.position, out NavMeshHit hit, 4f, NavMesh.AllAreas))
                    continue;
                float nearest = NearestPlayerDistance(hit.position, players);
                if (nearest < 12f)
                    continue;
                fallback.Add(hit.position);
                if (nearest >= minDist && nearest <= maxDist && !CowVision.CanSeePosition(hit.position, 60f))
                    hidden.Add(hit.position);
            }

            List<Vector3> pool = hidden.Count > 0 ? hidden : fallback;
            if (pool.Count == 0)
                return false;
            position = pool[Random.Range(0, pool.Count)];
            return true;
        }

        internal static float NearestPlayerDistance(Vector3 position)
        {
            return NearestPlayerDistance(position, SemiFunc.PlayerGetAll());
        }

        private static float NearestPlayerDistance(Vector3 position, List<PlayerAvatar> players)
        {
            float nearest = float.MaxValue;
            if (players != null)
                foreach (PlayerAvatar p in players)
                    if (p != null)
                        nearest = Mathf.Min(nearest, Vector3.Distance(position, p.transform.position));
            return nearest;
        }
    }
}
