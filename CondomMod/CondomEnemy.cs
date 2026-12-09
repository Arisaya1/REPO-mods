using UnityEngine;

namespace CondomMod
{
    /// <summary>
    /// The condom enemy type: the game's own "Animal" enemy with the condom model on it and the
    /// condom brain in place of the Animal's AI. The game still handles grabbing it with the beam,
    /// slamming it, weapons, stuns and network sync.
    /// </summary>
    internal static class CondomEnemy
    {
        internal const string ResourcePath = "Enemies/Enemy - Condom (CondomMod)";
        internal const string ModelName = "CondomModel";
        internal static readonly EnemyClone Clone = new EnemyClone(ResourcePath, "Condom", typeof(EnemyAnimal), Customise);

        private static void Customise(GameObject template)
        {
            EnemyClone.HideVanillaVisuals(template, typeof(EnemyAnimalAnim));

            EnemyAnimal animal = template.GetComponentInChildren<EnemyAnimal>(true);
            EnemyRigidbody body = template.GetComponentInChildren<EnemyRigidbody>(true);
            if (animal == null || body == null)
                throw new System.Exception("Animal enemy is missing EnemyAnimal or EnemyRigidbody.");

            // The brain sits on the object with the enemy's PhotonView so its RPCs are found.
            Photon.Pun.PhotonView view = animal.GetComponent<Photon.Pun.PhotonView>() ?? animal.GetComponentInParent<Photon.Pun.PhotonView>();
            GameObject brainHost = view != null ? view.gameObject : animal.gameObject;
            brainHost.AddComponent<CondomBrain>();

            float scale = CondomPlugin.ModelScale.Value;
            float width = CondomModel.BodyRadius * 2f * 0.95f * scale;
            Vector3 size = new Vector3(width, CondomModel.Height * 0.92f * scale, width);
            Vector3 floor = EnemyClone.ReplaceBodyCollider(body, size, out BoxCollider _);

            // Pivot object at the floor point; the brain scales / wobbles this one.
            var pivot = new GameObject("CondomPivot");
            pivot.transform.SetParent(body.transform, false);
            pivot.transform.localPosition = floor;

            var model = new GameObject(ModelName);
            model.transform.SetParent(pivot.transform, false);
            model.transform.localScale = Vector3.one * scale;
            model.AddComponent<MeshFilter>().sharedMesh = CondomModel.GetMesh();
            var renderer = model.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = CondomModel.GetMaterial();
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
            renderer.receiveShadows = true;

            // Health does not matter: hits inflate it instead of hurting it, and it dies by popping.
            EnemyHealth health = template.GetComponentInChildren<EnemyHealth>(true);
            if (health != null)
                health.health = 1000;
        }
    }
}
