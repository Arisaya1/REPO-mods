using System.Collections.Generic;
using RepoModKit;
using UnityEngine;
using UnityEngine.AI;

namespace YandereMod
{
    /// <summary>NavMesh and sight helpers for an agent of the same type as the vanilla enemies.</summary>
    internal static class Nav
    {
        private static int _type = int.MinValue, _mask = NavMesh.AllAreas;
        private static int _levelKey;
        private static readonly RaycastHit[] Hits = new RaycastHit[32];

        /// <summary>Finds an agent type that has navmesh at `at`. False while the navmesh is not ready.</summary>
        internal static bool TryFilter(Vector3 at, out NavMeshQueryFilter filter)
        {
            filter = default(NavMeshQueryFilter);
            if (LevelGenerator.Instance == null || !LevelGenerator.Instance.Generated) return false;
            int key = LevelGenerator.Instance.GetInstanceID();
            if (_type != int.MinValue && key == _levelKey)
            {
                filter = new NavMeshQueryFilter { agentTypeID = _type, areaMask = _mask };
                if (NavMesh.SamplePosition(at, out _, 3f, filter)) return true;
            }

            var candidates = new List<(int type, int mask, string from)>();
            if (EnemyDirector.instance != null)
                foreach (EnemyParent ep in EnemyDirector.instance.enemiesSpawned)
                {
                    NavMeshAgent a = ep != null ? ep.GetComponentInChildren<NavMeshAgent>(true) : null;
                    if (a != null) candidates.Add((a.agentTypeID, a.areaMask, "vanilla enemy " + ep.enemyName));
                }
            foreach (NavMeshAgent a in Resources.FindObjectsOfTypeAll<NavMeshAgent>())
                if (a != null && a.GetComponentInParent<YumiView>() == null) candidates.Add((a.agentTypeID, a.areaMask, "agent " + a.name));
            for (int i = 0; i < NavMesh.GetSettingsCount(); i++)
                candidates.Add((NavMesh.GetSettingsByIndex(i).agentTypeID, NavMesh.AllAreas, "settings " + i));

            foreach (var c in candidates)
            {
                var f = new NavMeshQueryFilter { agentTypeID = c.type, areaMask = c.mask };
                if (!NavMesh.SamplePosition(at, out _, 3f, f)) continue;
                if (c.type != _type || key != _levelKey) Kit.Info("navmesh agent type " + c.type + " taken from " + c.from);
                _type = c.type; _mask = c.mask; _levelKey = key;
                filter = f;
                return true;
            }
            return false;
        }

        internal static bool Sample(NavMeshQueryFilter f, Vector3 p, float range, out Vector3 result)
        {
            if (NavMesh.SamplePosition(p, out NavMeshHit hit, range, f)) { result = hit.position; return true; }
            result = p;
            return false;
        }

        /// <summary>Reachable navmesh point in a ring around `center`, optionally out of every player's view.</summary>
        internal static bool SpotNear(NavMeshQueryFilter f, Vector3 center, float minR, float maxR, bool hidden, out Vector3 spot)
        {
            spot = center;
            if (!Sample(f, center, 3f, out Vector3 goal)) return false;
            var path = new NavMeshPath();
            for (int i = 0; i < 30; i++)
            {
                Vector2 dir = Random.insideUnitCircle.normalized * Random.Range(minR, maxR);
                if (!Sample(f, center + new Vector3(dir.x, 0f, dir.y), 1.5f, out Vector3 p)) continue;
                if (Mathf.Abs(p.y - goal.y) > 2.5f || PlayerUtil.FlatDist(p, center) < minR * 0.6f) continue;
                if (!NavMesh.CalculatePath(p, goal, f, path) || path.status != NavMeshPathStatus.PathComplete) continue;
                if (hidden && Seen(p)) continue;
                spot = p;
                return true;
            }
            return false;
        }

        internal static Vector3 Head(PlayerAvatar p)
        {
            if (p == SemiFunc.PlayerAvatarLocal() && SemiFunc.MainCamera() != null) return SemiFunc.MainCamera().transform.position;
            return PlayerUtil.Pos(p) + Vector3.up * 1.4f;
        }

        /// <summary>Flattened direction a player is looking.</summary>
        internal static Vector3 ViewForward(PlayerAvatar p)
        {
            Vector3 f = Vector3.zero;
            if (p == SemiFunc.PlayerAvatarLocal() && SemiFunc.MainCamera() != null) f = SemiFunc.MainCamera().transform.forward;
            else if (p.localCamera != null) f = p.localCamera.transform.forward;
            f.y = 0f;
            if (f.sqrMagnitude < 0.01f && p.playerTransform != null) { f = p.playerTransform.forward; f.y = 0f; }
            return f.normalized;
        }

        internal static bool Seen(Vector3 floorPoint)
        {
            foreach (PlayerAvatar p in SemiFunc.PlayerGetAll())
            {
                if (!PlayerUtil.Alive(p)) continue;
                Vector3 head = Head(p);
                Vector3 to = floorPoint - head; to.y = 0f;
                if (to.magnitude > 40f || Vector3.Dot(ViewForward(p), to.normalized) < 0.35f) continue;
                if (Clear(head, floorPoint + Vector3.up)) return true;
            }
            return false;
        }

        /// <summary>Distance to level geometry from a point, up to `max`.</summary>
        internal static float Open(Vector3 from, Vector3 dir, float max)
        {
            int n = Physics.RaycastNonAlloc(from, dir, Hits, max, SemiFunc.LayerMaskGetVisionObstruct(), QueryTriggerInteraction.Ignore);
            float best = max;
            for (int i = 0; i < n; i++)
            {
                Collider c = Hits[i].collider;
                if (c == null || Hits[i].distance >= best || c.GetComponentInParent<PlayerAvatar>() != null ||
                    c.GetComponentInParent<PlayerController>() != null || c.GetComponentInParent<PlayerTumble>() != null ||
                    c.GetComponentInParent<PhysGrabObject>() != null) continue;
                best = Hits[i].distance;
            }
            return best;
        }

        /// <summary>Height of the ceiling above a floor point (4 m when there is none).</summary>
        internal static float Ceiling(Vector3 floor) => 0.3f + Open(floor + Vector3.up * 0.3f, Vector3.up, 3.7f);

        /// <summary>A doorway or corridor: walls close on two sides. `yaw` faces along the way through.</summary>
        internal static bool Passage(Vector3 floor, out float yaw, out float width)
        {
            yaw = 0f;
            width = 99f;
            Vector3 from = floor + Vector3.up;
            for (int i = 0; i < 4; i++)
            {
                Vector3 side = Quaternion.Euler(0f, i * 45f, 0f) * Vector3.right;
                float w = Open(from, side, 4f) + Open(from, -side, 4f);
                if (w >= width) continue;
                width = w;
                yaw = i * 45f;
            }
            return width >= 0.8f && width <= 3.2f;
        }

        /// <summary>Like Clear, but hinged doors block the view too (for hiding behind them).</summary>
        internal static bool Sight(Vector3 a, Vector3 b)
        {
            Vector3 d = b - a;
            int n = Physics.RaycastNonAlloc(a, d.normalized, Hits, d.magnitude, SemiFunc.LayerMaskGetVisionObstruct(), QueryTriggerInteraction.Ignore);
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

        /// <summary>Where a player is looking, up and down included.</summary>
        internal static Vector3 LookDir(PlayerAvatar p)
        {
            if (p == SemiFunc.PlayerAvatarLocal() && SemiFunc.MainCamera() != null) return SemiFunc.MainCamera().transform.forward;
            if (p.localCamera != null) return p.localCamera.transform.forward;
            return p.playerTransform != null ? p.playerTransform.forward : Vector3.forward;
        }

        /// <summary>No level geometry between two points (players, props and her own parts don't block).</summary>
        internal static bool Clear(Vector3 a, Vector3 b)
        {
            Vector3 d = b - a;
            int n = Physics.RaycastNonAlloc(a, d.normalized, Hits, d.magnitude, SemiFunc.LayerMaskGetVisionObstruct(), QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++)
            {
                Collider c = Hits[i].collider;
                if (c == null) continue;
                if (c.GetComponentInParent<PlayerAvatar>() != null || c.GetComponentInParent<PlayerController>() != null ||
                    c.GetComponentInParent<PlayerTumble>() != null || c.GetComponentInParent<PhysGrabObject>() != null) continue;
                return false;
            }
            return true;
        }
    }
}
