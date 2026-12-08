using System.IO;
using UnityEngine;

namespace CowMod
{
    /// <summary>
    /// The cow enemy type: the game's own "Animal" enemy with the cow model on it and the cow brain
    /// in place of the Animal's AI. Because it is a real enemy the game handles grabbing it with the
    /// beam, slamming it into walls, weapon / thrown-object damage, stuns, death and network sync.
    /// </summary>
    internal static class CowEnemy
    {
        internal const string ResourcePath = "Enemies/Enemy - Cow (CowMod)";
        internal static readonly EnemyClone Clone = new EnemyClone(ResourcePath, "Cow", typeof(EnemyAnimal), Customise);

        private static void Customise(GameObject template)
        {
            EnemyClone.HideVanillaVisuals(template, typeof(EnemyAnimalAnim));

            EnemyAnimal animal = template.GetComponentInChildren<EnemyAnimal>(true);
            EnemyRigidbody body = template.GetComponentInChildren<EnemyRigidbody>(true);
            if (animal == null || body == null)
                throw new System.Exception("Animal enemy is missing EnemyAnimal or EnemyRigidbody.");

            // The brain goes on the same object as the enemy's PhotonView so its RPCs are found.
            Photon.Pun.PhotonView view = animal.GetComponent<Photon.Pun.PhotonView>() ?? animal.GetComponentInParent<Photon.Pun.PhotonView>();
            GameObject brainHost = view != null ? view.gameObject : animal.gameObject;
            brainHost.AddComponent<CowBrain>();

            Mesh mesh = ObjLoader.Load(Path.Combine(CowPlugin.PluginDir, "cow.obj"));
            if (mesh == null)
                throw new System.Exception("cow.obj not found or empty.");

            float scale = CowPlugin.ModelScale.Value;
            Bounds b = mesh.bounds;

            // Physical body a bit smaller than the model so it fits through doors.
            Vector3 size = new Vector3(b.size.x * 0.8f, b.size.y * 0.85f, b.size.z * 0.75f) * scale;
            Vector3 floor = EnemyClone.ReplaceBodyCollider(body, size, out BoxCollider _);

            var model = new GameObject("CowModel");
            model.transform.SetParent(body.transform, false);
            model.transform.localScale = Vector3.one * scale;
            model.transform.localPosition = floor - new Vector3(b.center.x, b.min.y, b.center.z) * scale;

            model.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = model.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = CreateMaterial();
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
            renderer.receiveShadows = true;

            EnemyHealth health = template.GetComponentInChildren<EnemyHealth>(true);
            if (health != null)
                health.health = CowPlugin.HealthPerPlayer.Value;
        }

        private static Material CreateMaterial()
        {
            Texture2D texture = null;
            string texPath = Path.Combine(CowPlugin.PluginDir, "cow_texture.png");
            if (File.Exists(texPath))
            {
                texture = new Texture2D(2, 2, TextureFormat.RGBA32, true);
                if (ImageConversion.LoadImage(texture, File.ReadAllBytes(texPath)))
                {
                    texture.name = "cow_texture";
                    texture.wrapMode = TextureWrapMode.Clamp;
                }
                else
                    texture = null;
            }

            Shader shader = null;
            foreach (string name in new[] { "Standard", "Legacy Shaders/Diffuse", "Unlit/Texture" })
            {
                shader = Shader.Find(name);
                if (shader != null && shader.isSupported)
                    break;
            }

            var material = new Material(shader) { name = "CowMaterial" };
            if (texture != null)
                material.mainTexture = texture;
            if (material.HasProperty("_Glossiness"))
                material.SetFloat("_Glossiness", 0.12f);
            return material;
        }
    }
}
