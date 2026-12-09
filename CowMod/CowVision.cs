using UnityEngine;

namespace CowMod
{
    /// <summary>Local-camera visibility test, used only to avoid spawning cows in someone's face.</summary>
    internal static class CowVision
    {
        internal static bool CanSeePosition(Vector3 feetPosition, float range)
        {
            Camera camera = SemiFunc.MainCamera();
            if (camera == null)
                camera = Camera.main;
            if (camera == null)
                return false;

            Vector3 origin = camera.transform.position;
            Vector3 point = feetPosition + Vector3.up * 1.2f;
            Vector3 direction = point - origin;
            float distance = direction.magnitude;

            if (distance > range || distance < 0.3f)
                return false;

            Vector3 viewport = camera.WorldToViewportPoint(point);
            if (viewport.z <= 0f || viewport.x < -0.05f || viewport.x > 1.05f || viewport.y < -0.05f || viewport.y > 1.05f)
                return false;

            RaycastHit[] hits = Physics.RaycastAll(origin, direction / distance, distance, ~0, QueryTriggerInteraction.Ignore);
            System.Array.Sort(hits, (a, b) => a.distance.CompareTo(b.distance));

            foreach (RaycastHit hit in hits)
            {
                if (hit.collider == null)
                    continue;

                if (hit.collider.GetComponentInParent<PlayerAvatar>() != null)
                    continue;

                return false;
            }

            return true;
        }
    }
}
