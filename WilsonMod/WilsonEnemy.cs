using UnityEngine;

namespace WilsonMod
{
    /// <summary>
    /// Builds the Wilson volleyball enemy type by cloning R.E.P.O.'s vanilla Duck enemy, hiding the
    /// duck visuals/feathers, replacing its body collider with a sphere, and attaching the sculpted
    /// 3D Wilson volleyball mesh + WilsonBrain.
    /// </summary>
    internal static class WilsonEnemy
    {
        internal const string ResourcePath = "Enemies/Enemy - Wilson (WilsonMod)";
        internal static readonly EnemyClone Clone = new EnemyClone(ResourcePath, "Wilson", typeof(EnemyDuck), Customise);

        private static void Customise(GameObject template)
        {
            EnemyClone.HideVanillaVisuals(template, typeof(EnemyDuckAnim));

            EnemyDuck duck = template.GetComponentInChildren<EnemyDuck>(true);
            EnemyRigidbody body = template.GetComponentInChildren<EnemyRigidbody>(true);
            if (duck == null || body == null)
                throw new System.Exception("Vanilla Duck enemy is missing EnemyDuck or EnemyRigidbody.");

            // Disable vanilla Duck particle systems (feathers) and bucket collider.
            foreach (ParticleSystem ps in template.GetComponentsInChildren<ParticleSystem>(true))
                ps.gameObject.SetActive(false);
            foreach (DuckBucketCollider bucket in template.GetComponentsInChildren<DuckBucketCollider>(true))
                bucket.enabled = false;

            // Attach WilsonBrain on the same GameObject as the enemy's PhotonView so Photon finds its RPCs.
            Photon.Pun.PhotonView view = duck.GetComponent<Photon.Pun.PhotonView>() ?? duck.GetComponentInParent<Photon.Pun.PhotonView>();
            GameObject brainHost = view != null ? view.gameObject : duck.gameObject;
            brainHost.AddComponent<WilsonBrain>();

            float diameter = Mathf.Clamp(WilsonPlugin.BallDiameter.Value, 0.25f, 1.5f);
            float radius = diameter * 0.5f;

            // Replace vanilla colliders with a SphereCollider sitting cleanly on the floor.
            Vector3 floor = EnemyClone.ReplaceBodySphereCollider(body, radius, out SphereCollider _);

            // Pivot centered right at the sphere center so the ball rolls cleanly around its exact centre.
            var rollPivot = new GameObject("WilsonRollPivot");
            rollPivot.transform.SetParent(body.transform, false);
            rollPivot.transform.localPosition = floor + new Vector3(0f, radius, 0f);
            rollPivot.transform.localRotation = Quaternion.identity;

            var model = new GameObject("WilsonModel");
            model.transform.SetParent(rollPivot.transform, false);
            model.transform.localPosition = Vector3.zero;
            model.transform.localRotation = Quaternion.identity;
            model.transform.localScale = Vector3.one;

            model.AddComponent<MeshFilter>().sharedMesh = WilsonMesh.GetMesh(radius);
            MeshRenderer renderer = model.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = WilsonMesh.GetMaterial();
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
            renderer.receiveShadows = true;

            // Assign our own GrabForce ScriptableObject (never mutate the shared vanilla asset!).
            GrabForce grabForce = ScriptableObject.CreateInstance<GrabForce>();
            grabForce.amount = 0.2f;
            grabForce.hideFlags = HideFlags.HideAndDontSave;
            body.grabForceNeeded = grabForce;
            body.grabTimeNeeded = 0f;
            body.hasShakeRelease = false;

            EnemyHealth health = template.GetComponentInChildren<EnemyHealth>(true);
            if (health != null)
            {
                health.health = Mathf.Max(10, WilsonPlugin.Health.Value);
                health.objectHurt = true;
                health.impactHurt = true;
            }
        }
    }
}
