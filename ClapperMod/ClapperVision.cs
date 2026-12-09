using UnityEngine;

namespace Clapper
{
    /// <summary>
    /// Local-client line-of-sight helper. Only the local camera can be trusted on a client,
    /// so every client checks its own view and reports a sighting to the host.
    /// </summary>
    internal static class ClapperVision
    {
        internal static Camera LocalCamera()
        {
            Camera camera = SemiFunc.MainCamera();
            if (camera == null)
                camera = Camera.main;
            return camera;
        }

        internal static bool IsMonsterVisible(Transform monster, float range)
        {
            if (monster == null)
                return false;

            Camera camera = LocalCamera();
            if (camera == null)
                return false;

            Vector3 origin = camera.transform.position;

            // Check a couple of points on the body: chest and head.
            if (CanSeePoint(camera, origin, monster.position + Vector3.up * 1.6f, range, monster))
                return true;

            if (CanSeePoint(camera, origin, monster.position + Vector3.up * 2.8f, range, monster))
                return true;

            return false;
        }

        internal static bool CanSeePosition(Vector3 feetPosition, float range, bool requireOnScreen)
        {
            Camera camera = LocalCamera();
            if (camera == null)
                return false;

            Vector3 origin = camera.transform.position;
            Vector3 point = feetPosition + Vector3.up * 1.6f;
            Vector3 direction = point - origin;
            float distance = direction.magnitude;

            if (distance > range || distance < 0.3f)
                return false;

            if (requireOnScreen)
            {
                Vector3 viewport = camera.WorldToViewportPoint(point);
                if (viewport.z <= 0f || viewport.x < -0.05f || viewport.x > 1.05f || viewport.y < -0.05f || viewport.y > 1.05f)
                    return false;
            }

            RaycastHit[] hits = Physics.RaycastAll(origin, direction / distance, distance, ~0, QueryTriggerInteraction.Ignore);
            System.Array.Sort(hits, (a, b) => a.distance.CompareTo(b.distance));

            foreach (RaycastHit hit in hits)
            {
                if (hit.collider == null)
                    continue;

                // Players (including held props on them) do not count as walls.
                if (hit.collider.GetComponentInParent<PlayerAvatar>() != null)
                    continue;

                return false;
            }

            return true;
        }

        private static bool CanSeePoint(Camera camera, Vector3 origin, Vector3 point, float range, Transform monster)
        {
            Vector3 direction = point - origin;
            float distance = direction.magnitude;

            if (distance > range || distance < 0.3f)
                return false;

            Vector3 viewport = camera.WorldToViewportPoint(point);
            if (viewport.z <= 0f || viewport.x < -0.05f || viewport.x > 1.05f || viewport.y < -0.05f || viewport.y > 1.05f)
                return false;

            RaycastHit[] hits = Physics.RaycastAll(origin, direction / distance, distance + 0.2f, ~0, QueryTriggerInteraction.Ignore);
            System.Array.Sort(hits, (a, b) => a.distance.CompareTo(b.distance));

            foreach (RaycastHit hit in hits)
            {
                if (hit.collider == null)
                    continue;

                Transform hitTransform = hit.collider.transform;

                if (hitTransform == monster || hitTransform.IsChildOf(monster))
                    return true;

                // Another player's body / held item does not block sight of the monster.
                if (hit.collider.GetComponentInParent<PlayerAvatar>() != null)
                    continue;

                return false;
            }

            // The ray reached the point without hitting anything solid.
            return true;
        }
    }
}
