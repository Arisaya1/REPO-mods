using System.Collections.Generic;
using System.IO;
using Photon.Pun;
using UnityEngine;

namespace CowMod
{
    /// <summary>
    /// Builds the cow at runtime from the loose OBJ + PNG (no asset bundle, no Unity Editor).
    /// The template lives far below the map and is cloned by Photon / Object.Instantiate.
    /// The model is a static mesh; nothing about it is animated.
    /// </summary>
    internal static class CowPrefab
    {
        internal const string ResourcePath = "Enemies/CowMonster";
        internal static GameObject Template;

        internal static void EnsureCreated()
        {
            if (Template != null)
                return;

            try
            {
                Template = Build();
                if (Template != null)
                {
                    Object.DontDestroyOnLoad(Template);
                    CowPlugin.Log.LogInfo("Cow prefab built.");
                }
            }
            catch (System.Exception e)
            {
                CowPlugin.Log.LogError($"Failed to build cow prefab:\n{e}");
            }
        }

        private static GameObject Build()
        {
            string objPath = Path.Combine(CowPlugin.PluginDir, "cow.obj");
            string texPath = Path.Combine(CowPlugin.PluginDir, "cow_texture.png");

            if (!File.Exists(objPath))
            {
                CowPlugin.Log.LogError($"Model not found: {objPath}");
                return null;
            }

            Mesh mesh = ObjLoader.Load(objPath);
            if (mesh == null)
            {
                CowPlugin.Log.LogError("cow.obj contained no geometry.");
                return null;
            }

            Bounds bounds = mesh.bounds;
            float scale = CowPlugin.ModelScale.Value;

            Texture2D texture = null;
            if (File.Exists(texPath))
            {
                texture = new Texture2D(2, 2, TextureFormat.RGBA32, true);
                if (!ImageConversion.LoadImage(texture, File.ReadAllBytes(texPath)))
                {
                    CowPlugin.Log.LogError("Could not decode cow_texture.png.");
                    texture = null;
                }
                else
                {
                    texture.name = "cow_texture";
                    texture.wrapMode = TextureWrapMode.Clamp;
                    texture.filterMode = FilterMode.Bilinear;
                }
            }
            else
                CowPlugin.Log.LogWarning($"Texture not found: {texPath}");

            Material material = CreateMaterial(texture);

            var root = new GameObject("CowMonster");
            root.transform.position = new Vector3(0f, -5000f, 0f);

            // Net + physics ------------------------------------------------
            var view = root.AddComponent<PhotonView>();
            view.Synchronization = ViewSynchronization.UnreliableOnChange;
            view.OwnershipTransfer = OwnershipOption.Fixed;

            var cow = root.AddComponent<CowMonster>();

            var body = root.AddComponent<Rigidbody>();
            body.isKinematic = true;
            body.useGravity = false;
            body.interpolation = RigidbodyInterpolation.None;

            // Kept solid (not a trigger) so thrown objects produce collision events on it.
            var box = root.AddComponent<BoxCollider>();
            box.size = new Vector3(bounds.size.x * 0.95f, bounds.size.y, bounds.size.z * 0.95f) * scale;
            box.center = bounds.center * scale;

            var audio = root.AddComponent<AudioSource>();
            audio.playOnAwake = false;
            audio.loop = false;
            audio.spatialBlend = 1f;
            audio.rolloffMode = AudioRolloffMode.Linear;
            audio.minDistance = 4f;
            audio.maxDistance = 120f;
            audio.dopplerLevel = 0f;
            audio.volume = CowPlugin.SoundVolume.Value;

            // Model --------------------------------------------------------
            var model = new GameObject("Model");
            model.transform.SetParent(root.transform, false);
            model.transform.localScale = Vector3.one * scale;

            var filter = model.AddComponent<MeshFilter>();
            filter.sharedMesh = mesh;

            var renderer = model.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
            renderer.receiveShadows = true;

            cow.bodyRenderer = renderer;
            cow.box = box;

            view.ObservedComponents = new List<Component> { cow };

            return root;
        }

        private static Material CreateMaterial(Texture2D texture)
        {
            // Standard first (lit). The game build may have stripped it, so fall back to shaders
            // that are known to ship (Sprites/Default is used by the other mods in this profile).
            string[] candidates = { "Standard", "Legacy Shaders/Diffuse", "Unlit/Texture", "Sprites/Default" };
            Shader shader = null;

            foreach (string name in candidates)
            {
                Shader found = Shader.Find(name);
                if (found != null && found.isSupported)
                {
                    shader = found;
                    CowPlugin.Log.LogInfo($"Cow material uses shader '{name}'.");
                    break;
                }
            }

            if (shader == null)
            {
                CowPlugin.Log.LogError("No usable shader found for the cow.");
                return null;
            }

            var material = new Material(shader) { name = "CowMaterial" };

            if (texture != null)
                material.mainTexture = texture;

            if (material.HasProperty("_Glossiness"))
                material.SetFloat("_Glossiness", 0.12f);
            if (material.HasProperty("_Metallic"))
                material.SetFloat("_Metallic", 0f);

            return material;
        }
    }
}
