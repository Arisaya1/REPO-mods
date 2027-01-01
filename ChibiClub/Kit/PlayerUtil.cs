using System.Collections.Generic;
using Photon.Pun;
using UnityEngine;
using UnityEngine.AI;

namespace RepoModKit
{
    internal static class PlayerUtil
    {
        /// <summary>Local player velocity: PlayerController.Velocity, then its rigidbody, then the avatar.</summary>
        internal static Vector3 LocalVelocity(PlayerAvatar av = null)
        {
            PlayerController pc = PlayerController.instance;
            if (pc != null)
            {
                Vector3 v = pc.Velocity;
                if (v.sqrMagnitude > 0.0001f) return v;
                if (pc.rb != null) return pc.rb.linearVelocity;
            }
            if (av == null) av = SemiFunc.PlayerAvatarLocal();
            return av != null ? av.rbVelocity : Vector3.zero;
        }

        internal static Vector3 Pos(PlayerAvatar p)
        {
            if (p == null) return Vector3.zero;
            return p.playerTransform != null ? p.playerTransform.position : p.transform.position;
        }

        internal static bool Alive(PlayerAvatar p) =>
            p != null && !p.isDisabled && (p.playerHealth == null || p.playerHealth.health > 0);

        internal static float FlatDist(Vector3 a, Vector3 b) { a.y = 0f; b.y = 0f; return Vector3.Distance(a, b); }

        internal static PlayerAvatar NearestAlive(Vector3 from)
        {
            List<PlayerAvatar> all = SemiFunc.PlayerGetAll();
            if (all == null) return null;
            PlayerAvatar best = null; float bd = float.MaxValue;
            foreach (PlayerAvatar p in all)
            {
                if (!Alive(p)) continue;
                float d = FlatDist(from, Pos(p));
                if (d < bd) { bd = d; best = p; }
            }
            return best;
        }

        internal static int LocalActor() =>
            SemiFunc.IsMultiplayer() && PhotonNetwork.LocalPlayer != null ? PhotonNetwork.LocalPlayer.ActorNumber : 1;

        internal static int ActorOf(PlayerAvatar p) =>
            !SemiFunc.IsMultiplayer() ? 1 : (p != null && p.photonView != null ? p.photonView.OwnerActorNr : 0);

        /// <summary>Tumble the local player with a push. Call on the victim's own client.</summary>
        internal static void Tumble(PlayerAvatar av, Vector3 push, float seconds = 1.1f)
        {
            if (av == null || av.tumble == null) return;
            try
            {
                av.tumble.TumbleRequest(true, false);
                av.tumble.TumbleOverrideTime(seconds);
                av.tumble.TumbleForce(push);
                av.tumble.TumbleTorque(Random.onUnitSphere * 6f);
            }
            catch (System.Exception e) { Kit.Warn("tumble failed: " + e.Message); }
        }

        /// <summary>Random navmesh point in a ring around center.</summary>
        internal static bool NavPointNear(Vector3 center, float minR, float maxR, out Vector3 result)
        {
            for (int i = 0; i < 16; i++)
            {
                Vector2 a = Random.insideUnitCircle.normalized * Random.Range(minR, maxR);
                if (NavMesh.SamplePosition(center + new Vector3(a.x, 0f, a.y), out NavMeshHit hit, Mathf.Max(2f, maxR * 0.6f), NavMesh.AllAreas))
                { result = hit.position; return true; }
            }
            result = center; return false;
        }
    }

    internal static class Ground
    {
        private static readonly RaycastHit[] _hits = new RaycastHit[24];

        /// <summary>Nearest level floor below origin, skipping players, enemies, grabbable props, triggers and
        /// anything under `ignoreRoot`.</summary>
        internal static bool Ray(Vector3 origin, float dist, out RaycastHit best, Transform ignoreRoot = null)
        {
            best = default(RaycastHit);
            int n = Physics.RaycastNonAlloc(origin, Vector3.down, _hits, dist, ~0, QueryTriggerInteraction.Ignore);
            float bd = float.MaxValue; bool found = false;
            for (int i = 0; i < n; i++)
            {
                RaycastHit h = _hits[i];
                Collider c = h.collider;
                if (c == null || h.distance >= bd) continue;
                if (ignoreRoot != null && c.transform.IsChildOf(ignoreRoot)) continue;
                if (c.attachedRigidbody != null && !c.attachedRigidbody.isKinematic) continue;
                if (c.GetComponentInParent<PlayerAvatar>() != null || c.GetComponentInParent<PlayerController>() != null ||
                    c.GetComponentInParent<PhysGrabObject>() != null || c.GetComponentInParent<EnemyParent>() != null) continue;
                bd = h.distance; best = h; found = true;
            }
            return found;
        }

        internal static Vector3 FloorPoint(Vector3 p, float up = 0.9f, float dist = 3f) =>
            Ray(p + Vector3.up * up, dist, out RaycastHit h) ? h.point : p;
    }
}
