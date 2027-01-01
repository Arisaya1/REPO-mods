using System.Collections.Generic;
using RepoModKit;
using UnityEngine;
using UnityEngine.AI;

namespace ChibiClub
{
    /// <summary>NavMesh (the same agent type the vanilla enemies walk on) and line-of-sight helpers.</summary>
    internal static class Nav
    {
        private static readonly RaycastHit[] Hits = new RaycastHit[32];
        private static int _level;
        private static bool _has;
        internal static NavMeshQueryFilter Filter;

        /// <summary>Finds an agent type that has navmesh at `at`. False while the navmesh is not ready.</summary>
        internal static bool Ready(Vector3 at)
        {
            if (LevelGenerator.Instance == null || !LevelGenerator.Instance.Generated) return false;
            if (_has && _level == Puppet.CurrentLevel()) return true;

            var candidates = new List<NavMeshQueryFilter>();
            if (EnemyDirector.instance != null)
                foreach (EnemyParent ep in EnemyDirector.instance.enemiesSpawned)
                {
                    NavMeshAgent a = ep != null ? ep.GetComponentInChildren<NavMeshAgent>(true) : null;
                    if (a != null) candidates.Add(new NavMeshQueryFilter { agentTypeID = a.agentTypeID, areaMask = a.areaMask });
                }
            for (int i = 0; i < NavMesh.GetSettingsCount(); i++)
                candidates.Add(new NavMeshQueryFilter { agentTypeID = NavMesh.GetSettingsByIndex(i).agentTypeID, areaMask = NavMesh.AllAreas });

            foreach (NavMeshQueryFilter f in candidates)
            {
                if (!NavMesh.SamplePosition(at, out _, 3f, f)) continue;
                Filter = f;
                _has = true;
                _level = Puppet.CurrentLevel();
                Kit.Info($"navmesh agent type {f.agentTypeID}, area mask {f.areaMask}");
                return true;
            }
            return false;
        }

        internal static bool Sample(Vector3 p, float range, out Vector3 result)
        {
            if (NavMesh.SamplePosition(p, out NavMeshHit hit, range, Filter)) { result = hit.position; return true; }
            result = p;
            return false;
        }

        /// <summary>A navmesh point minR..maxR from `center` that can be walked to from it.</summary>
        internal static bool SpotNear(Vector3 center, float minR, float maxR, out Vector3 spot, System.Predicate<Vector3> accept = null)
        {
            spot = center;
            if (!Sample(center, 3f, out Vector3 from)) return false;
            var path = new NavMeshPath();
            for (int i = 0; i < 30; i++)
            {
                Vector2 dir = Random.insideUnitCircle.normalized * Random.Range(minR, maxR);
                if (!Sample(from + new Vector3(dir.x, 0f, dir.y), 1.5f, out Vector3 p)) continue;
                if (Mathf.Abs(p.y - from.y) > 2.5f || PlayerUtil.FlatDist(p, from) < minR * 0.6f) continue;
                if (accept != null && !accept(p)) continue;
                if (!Reachable(from, p, path)) continue;
                spot = p;
                return true;
            }
            return false;
        }

        internal static bool Reachable(Vector3 from, Vector3 to, NavMeshPath path = null)
        {
            if (path == null) path = new NavMeshPath();
            return Sample(from, 2f, out Vector3 a) && Sample(to, 2f, out Vector3 b) &&
                   NavMesh.CalculatePath(a, b, Filter, path) && path.status == NavMeshPathStatus.PathComplete;
        }

        // ------------------------------------------------------------------ agents
        /// <summary>Gives a puppet a navmesh agent. The brain turns it, the agent only moves it.</summary>
        internal static NavMeshAgent AddAgent(GameObject go, Vector3 at, float radius, float height)
        {
            // added while inactive, or Unity first tries to place a default-type agent and complains
            go.SetActive(false);
            NavMeshAgent agent = go.AddComponent<NavMeshAgent>();
            agent.enabled = false;
            go.SetActive(true);
            agent.agentTypeID = Filter.agentTypeID;
            agent.areaMask = Filter.areaMask;
            agent.radius = radius;
            agent.height = height;
            agent.baseOffset = 0f;
            agent.angularSpeed = 0f;
            agent.updateRotation = false;
            agent.acceleration = 14f;
            agent.stoppingDistance = 0.1f;
            agent.autoBraking = true;
            agent.obstacleAvoidanceType = ObstacleAvoidanceType.NoObstacleAvoidance;
            agent.enabled = true;
            Warp(agent, at);
            return agent;
        }

        internal static void Warp(NavMeshAgent agent, Vector3 to)
        {
            if (agent == null) return;
            if (Sample(to, 3f, out Vector3 p)) to = p;
            if (!agent.enabled) agent.enabled = true;
            agent.Warp(to);
        }

        // ------------------------------------------------------------------ sight
        /// <summary>No walls or doors between two points. Players and loose props don't block.</summary>
        internal static bool Sight(Vector3 a, Vector3 b)
        {
            Vector3 d = b - a;
            float length = d.magnitude;
            if (length < 0.01f) return true;
            int n = Physics.RaycastNonAlloc(a, d / length, Hits, length, SemiFunc.LayerMaskGetVisionObstruct(), QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++)
            {
                Collider c = Hits[i].collider;
                if (c == null) continue;
                if (c.GetComponentInParent<PlayerAvatar>() != null || c.GetComponentInParent<PlayerController>() != null ||
                    c.GetComponentInParent<PlayerTumble>() != null) continue;
                if (c.GetComponentInParent<PhysGrabObject>() != null && c.GetComponentInParent<PhysGrabHinge>() == null) continue;
                return false;
            }
            return true;
        }

        internal static Vector3 Head(PlayerAvatar p)
        {
            if (p == SemiFunc.PlayerAvatarLocal() && SemiFunc.MainCamera() != null) return SemiFunc.MainCamera().transform.position;
            return PlayerUtil.Pos(p) + Vector3.up * (p.isCrouching ? 0.8f : 1.5f);
        }

        /// <summary>Is any living player looking roughly at this spot with nothing in the way?</summary>
        internal static bool Seen(Vector3 floor)
        {
            foreach (PlayerAvatar p in SemiFunc.PlayerGetAll())
            {
                if (!PlayerUtil.Alive(p)) continue;
                if (Looking(p, floor + Vector3.up, 0.35f) && Sight(Head(p), floor + Vector3.up)) return true;
            }
            return false;
        }

        internal static bool Looking(PlayerAvatar p, Vector3 at, float dot)
        {
            Vector3 forward;
            if (p == SemiFunc.PlayerAvatarLocal() && SemiFunc.MainCamera() != null) forward = SemiFunc.MainCamera().transform.forward;
            else if (p.localCamera != null) forward = p.localCamera.transform.forward;
            else forward = p.playerTransform != null ? p.playerTransform.forward : Vector3.forward;
            Vector3 to = at - Head(p);
            forward.y = 0f;
            to.y = 0f;
            return to.magnitude < 35f && Vector3.Dot(forward.normalized, to.normalized) > dot;
        }
    }
}
