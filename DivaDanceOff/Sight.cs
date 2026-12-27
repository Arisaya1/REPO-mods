using RepoModKit;
using UnityEngine;

namespace DivaDanceOff
{
    /// <summary>Line of sight: walls and doors block it; players, loose props and enemies don't.</summary>
    internal static class Sight
    {
        private static readonly RaycastHit[] Hits = new RaycastHit[48];

        internal static Vector3 PlayerHead(PlayerAvatar p)
        {
            if (p.PlayerVisionTarget != null && p.PlayerVisionTarget.VisionTransform != null)
                return p.PlayerVisionTarget.VisionTransform.position;
            return PlayerUtil.Pos(p) + Vector3.up * 1.2f;
        }

        internal static bool Clear(Vector3 a, Vector3 b)
        {
            Vector3 d = b - a;
            float len = d.magnitude;
            if (len < 0.05f) return true;
            int n = Physics.RaycastNonAlloc(a, d / len, Hits, len, SemiFunc.LayerMaskGetVisionObstruct(), QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++)
            {
                Collider c = Hits[i].collider;
                if (c == null) continue;
                if (c.GetComponentInParent<PlayerAvatar>() != null || c.GetComponentInParent<PlayerController>() != null ||
                    c.GetComponentInParent<PlayerTumble>() != null || c.GetComponentInParent<EnemyParent>() != null) continue;
                if (c.GetComponentInParent<PhysGrabObject>() != null && c.GetComponentInParent<PhysGrabHinge>() == null) continue;
                return false;
            }
            return true;
        }

        internal static PlayerAvatar Find(int actor)
        {
            var all = SemiFunc.PlayerGetAll();
            if (all == null) return null;
            foreach (PlayerAvatar p in all)
                if (p != null && PlayerUtil.ActorOf(p) == actor) return p;
            return null;
        }
    }
}
