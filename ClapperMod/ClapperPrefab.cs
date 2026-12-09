using System.Collections.Generic;
using Photon.Pun;
using UnityEngine;

namespace Clapper
{
    /// <summary>
    /// Builds the monster at runtime, so the mod needs no asset bundle and no Unity Editor.
    /// The template GameObject lives far below the map and is cloned by Photon / Object.Instantiate.
    /// </summary>
    internal static class ClapperPrefab
    {
        internal const string ResourcePath = "Enemies/ClapperMonster";
        internal static GameObject Template;

        private static Material _bodyMat;
        private static Material _eyeMat;
        private static Material _mouthMat;

        internal static void EnsureCreated()
        {
            if (Template != null)
                return;

            try
            {
                Template = Build();
                Object.DontDestroyOnLoad(Template);
                ClapperPlugin.Log.LogInfo("Clapper prefab built.");
            }
            catch (System.Exception e)
            {
                ClapperPlugin.Log.LogError($"Failed to build Clapper prefab:\n{e}");
            }
        }

        private static GameObject Build()
        {
            _bodyMat = CreateMaterial("ClapperBody", new Color(0.012f, 0.012f, 0.018f), 0.08f, 0.05f, null, 0f);
            _eyeMat = CreateMaterial("ClapperEyes", new Color(0.02f, 0.0f, 0.0f), 0.6f, 0f, new Color(1f, 0.04f, 0.02f), 9f);
            _mouthMat = CreateMaterial("ClapperMouth", new Color(0.12f, 0.005f, 0.005f), 0.35f, 0f, new Color(0.7f, 0.01f, 0.005f), 3f);

            var root = new GameObject("ClapperMonster");
            root.transform.position = new Vector3(0f, -5000f, 0f);

            // Net + physics -------------------------------------------------
            var view = root.AddComponent<PhotonView>();
            view.Synchronization = ViewSynchronization.UnreliableOnChange;
            view.OwnershipTransfer = OwnershipOption.Fixed;

            var monster = root.AddComponent<ClapperMonster>();

            var body = root.AddComponent<Rigidbody>();
            body.isKinematic = true;
            body.useGravity = false;
            body.interpolation = RigidbodyInterpolation.None;

            var capsule = root.AddComponent<CapsuleCollider>();
            capsule.radius = 0.52f;
            capsule.height = 3.15f;
            capsule.center = new Vector3(0f, 1.58f, 0f);

            var audio = root.AddComponent<AudioSource>();
            audio.playOnAwake = false;
            audio.loop = true;
            audio.spatialBlend = 1f;
            audio.rolloffMode = AudioRolloffMode.Linear;
            audio.minDistance = 3f;
            audio.maxDistance = 220f;
            audio.dopplerLevel = 0f;
            audio.volume = ClapperPlugin.SoundVolume != null ? ClapperPlugin.SoundVolume.Value : 1f;

            // Model ---------------------------------------------------------
            var model = new GameObject("Model").transform;
            model.SetParent(root.transform, false);

            // Long thin body.
            Prim(PrimitiveType.Capsule, "Torso", model, new Vector3(0f, 1.58f, 0f), new Vector3(0.44f, 0.93f, 0.44f), _bodyMat);
            Prim(PrimitiveType.Cylinder, "Neck", model, new Vector3(0f, 2.5f, 0f), new Vector3(0.13f, 0.13f, 0.13f), _bodyMat);

            var head = new GameObject("Head").transform;
            head.SetParent(model, false);
            head.localPosition = new Vector3(0f, 2.9f, 0.02f);
            Prim(PrimitiveType.Sphere, "Skull", head, Vector3.zero, new Vector3(0.66f, 0.72f, 0.62f), _bodyMat);

            // Two tiny burning eyes.
            Prim(PrimitiveType.Sphere, "EyeL", head, new Vector3(-0.13f, 0.03f, 0.28f), Vector3.one * 0.075f, _eyeMat);
            Prim(PrimitiveType.Sphere, "EyeR", head, new Vector3(0.13f, 0.03f, 0.28f), Vector3.one * 0.075f, _eyeMat);

            // A thin red smile under the eyes.
            Prim(PrimitiveType.Cube, "Mouth", head, new Vector3(0f, -0.17f, 0.29f), new Vector3(0.24f, 0.022f, 0.02f), _mouthMat);

            // Legs.
            Prim(PrimitiveType.Capsule, "LegL", model, new Vector3(-0.19f, 0.46f, 0f), new Vector3(0.15f, 0.46f, 0.15f), _bodyMat);
            Prim(PrimitiveType.Capsule, "LegR", model, new Vector3(0.19f, 0.46f, 0f), new Vector3(0.15f, 0.46f, 0.15f), _bodyMat);

            // Arms hang from shoulder pivots so they can swing / reach forward.
            var armL = new GameObject("ArmL").transform;
            armL.SetParent(model, false);
            armL.localPosition = new Vector3(-0.52f, 2.3f, 0f);
            Prim(PrimitiveType.Capsule, "ArmLMesh", armL, new Vector3(0f, -0.56f, 0f), new Vector3(0.13f, 0.56f, 0.13f), _bodyMat);
            Prim(PrimitiveType.Sphere, "HandL", armL, new Vector3(0f, -1.14f, 0f), Vector3.one * 0.17f, _bodyMat);

            var armR = new GameObject("ArmR").transform;
            armR.SetParent(model, false);
            armR.localPosition = new Vector3(0.52f, 2.3f, 0f);
            Prim(PrimitiveType.Capsule, "ArmRMesh", armR, new Vector3(0f, -0.56f, 0f), new Vector3(0.13f, 0.56f, 0.13f), _bodyMat);
            Prim(PrimitiveType.Sphere, "HandR", armR, new Vector3(0f, -1.14f, 0f), Vector3.one * 0.17f, _bodyMat);

            // Faint red glow so the eyes read in the dark.
            var glow = new GameObject("Glow").AddComponent<Light>();
            glow.transform.SetParent(head, false);
            glow.transform.localPosition = new Vector3(0f, 0f, 0.35f);
            glow.type = LightType.Point;
            glow.color = new Color(1f, 0.1f, 0.05f);
            glow.intensity = 1.6f;
            glow.range = 5.5f;
            glow.shadows = LightShadows.None;

            // Fully invisible: no renderers, no light. The root collider stays for line-of-sight.
            Object.Destroy(glow.gameObject);
            foreach (var r in root.GetComponentsInChildren<Renderer>(true))
                r.enabled = false;

            monster.model = model;
            monster.head = head;
            monster.armL = armL;
            monster.armR = armR;

            view.ObservedComponents = new List<Component> { monster };

            return root;
        }

        private static GameObject Prim(PrimitiveType type, string name, Transform parent, Vector3 localPos, Vector3 localScale, Material material)
        {
            var go = GameObject.CreatePrimitive(type);
            go.name = name;

            var collider = go.GetComponent<Collider>();
            if (collider != null)
                Object.Destroy(collider);

            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localScale = localScale;

            var renderer = go.GetComponent<Renderer>();
            if (renderer != null && material != null)
                renderer.sharedMaterial = material;

            return go;
        }

        private static Material CreateMaterial(string name, Color color, float smoothness, float metallic, Color? emission, float emissionIntensity)
        {
            Shader shader = Shader.Find("Standard");
            if (shader == null)
                shader = Shader.Find("Legacy Shaders/Diffuse");

            if (shader == null)
            {
                ClapperPlugin.Log.LogError("Could not find a usable shader (Standard/Diffuse).");
                return null;
            }

            var material = new Material(shader) { name = name, color = color };

            if (material.HasProperty("_Glossiness"))
                material.SetFloat("_Glossiness", smoothness);
            if (material.HasProperty("_Metallic"))
                material.SetFloat("_Metallic", metallic);

            if (emission.HasValue)
            {
                material.EnableKeyword("_EMISSION");
                if (material.HasProperty("_EmissionColor"))
                    material.SetColor("_EmissionColor", emission.Value * emissionIntensity);
                material.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
            }

            return material;
        }
    }
}
