using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace WilsonMod
{
    /// <summary>
    /// Builds a custom enemy type by cloning a vanilla enemy prefab at runtime (no asset bundle).
    /// Registered through a Resources.Load prefix so PhotonNetwork.InstantiateRoomObject resolves it
    /// on every client identically.
    /// </summary>
    internal sealed class EnemyClone
    {
        private static GameObject _holder;
        internal static readonly Dictionary<string, GameObject> ByPath = new Dictionary<string, GameObject>();

        internal readonly string ResourcePath;
        internal readonly string DisplayName;
        private readonly Type _baseComponent;
        private readonly Action<GameObject> _customise;
        private float _nextTry;
        private bool _failed;

        internal GameObject Template;
        internal EnemySetup Setup;
        internal EnemySetup BaseSetup;

        internal EnemyClone(string resourcePath, string displayName, Type baseComponent, Action<GameObject> customise)
        {
            ResourcePath = resourcePath;
            DisplayName = displayName;
            _baseComponent = baseComponent;
            _customise = customise;
        }

        internal bool Ready { get { return Template != null && Setup != null; } }

        internal bool EnsureBuilt()
        {
            if (Ready)
                return true;
            if (_failed || Time.unscaledTime < _nextTry)
                return false;
            _nextTry = Time.unscaledTime + 2f;

            try
            {
                if (!FindBase(out EnemySetup baseSetup, out PrefabRef baseRef, out GameObject basePrefab))
                    return false;

                if (_holder == null)
                {
                    _holder = new GameObject("WilsonModEnemyTemplates");
                    _holder.SetActive(false);
                    _holder.hideFlags = HideFlags.HideAndDontSave;
                    UnityEngine.Object.DontDestroyOnLoad(_holder);
                }

                GameObject template = UnityEngine.Object.Instantiate(basePrefab, _holder.transform);
                template.name = "Enemy - " + DisplayName;

                EnemyParent parent = template.GetComponentInChildren<EnemyParent>(true);
                if (parent != null)
                    parent.enemyName = DisplayName;

                _customise(template);

                var prefabRef = new PrefabRef();
                prefabRef.SetPrefab(template, ResourcePath);

                EnemySetup setup = UnityEngine.Object.Instantiate(baseSetup);
                setup.name = "Enemy - " + DisplayName;
                setup.hideFlags = HideFlags.HideAndDontSave;
                setup.spawnObjects = new List<PrefabRef>();
                foreach (PrefabRef r in baseSetup.spawnObjects)
                    setup.spawnObjects.Add(ReferenceEquals(r, baseRef) ? prefabRef : r);

                Template = template;
                Setup = setup;
                BaseSetup = baseSetup;
                ByPath[ResourcePath] = template;
                WilsonPlugin.Log.LogInfo($"[{DisplayName}] built from vanilla '{baseSetup.name}' ({basePrefab.name}).");
                return true;
            }
            catch (Exception e)
            {
                _failed = true;
                WilsonPlugin.Log.LogError($"[{DisplayName}] failed to build from vanilla enemy:\n{e}");
                return false;
            }
        }

        private bool FindBase(out EnemySetup setup, out PrefabRef prefabRef, out GameObject prefab)
        {
            setup = null;
            prefabRef = null;
            prefab = null;

            foreach (EnemySetup s in Resources.FindObjectsOfTypeAll<EnemySetup>())
            {
                if (s == null || s.spawnObjects == null)
                    continue;
                if (s.name.StartsWith("Enemy - " + DisplayName, StringComparison.Ordinal))
                    continue;
                if ((s.hideFlags & HideFlags.DontSave) != 0)
                    continue;

                foreach (PrefabRef r in s.spawnObjects)
                {
                    GameObject p = null;
                    try { p = r != null ? r.Prefab : null; } catch { }
                    if (p == null || ByPath.ContainsValue(p) || p.GetComponentInChildren(_baseComponent, true) == null)
                        continue;
                    // Only clone genuine vanilla root prefabs; skip clones created by other mods under a holder.
                    if (p.transform.parent != null)
                        continue;

                    setup = s;
                    prefabRef = r;
                    prefab = p;
                    return true;
                }
            }

            return false;
        }

        internal static void HideVanillaVisuals(GameObject template, Type animComponent)
        {
            foreach (Renderer r in template.GetComponentsInChildren<Renderer>(true))
            {
                if (r is MeshRenderer || r is SkinnedMeshRenderer)
                    r.enabled = false;
            }

            foreach (Animator a in template.GetComponentsInChildren<Animator>(true))
                a.enabled = false;

            if (animComponent != null)
            {
                foreach (Component c in template.GetComponentsInChildren(animComponent, true))
                {
                    if (c is Behaviour b)
                        b.enabled = false;
                }
            }
        }

        /// <summary>
        /// Replace vanilla body colliders with a SphereCollider of the given radius resting on the same
        /// floor level. Preserves layer, tag, physics material, and PhysGrabObjectCollider so grabbing works.
        /// Returns the bottom-centre (floor contact point) in EnemyRigidbody local space.
        /// </summary>
        internal static Vector3 ReplaceBodySphereCollider(EnemyRigidbody body, float radius, out SphereCollider sphere)
        {
            Transform rbT = body.transform;
            var min = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
            var max = new Vector3(float.MinValue, float.MinValue, float.MinValue);
            Collider sample = null;

            foreach (Collider c in rbT.GetComponentsInChildren<Collider>(true))
            {
                if (c.isTrigger || c == body.playerCollision)
                    continue;

                foreach (Vector3 corner in LocalCorners(c))
                {
                    Vector3 p = rbT.InverseTransformPoint(c.transform.TransformPoint(corner));
                    min = Vector3.Min(min, p);
                    max = Vector3.Max(max, p);
                }

                if (sample == null)
                    sample = c;
                c.enabled = false;
            }

            Vector3 floor = sample != null
                ? new Vector3((min.x + max.x) * 0.5f, min.y, (min.z + max.z) * 0.5f)
                : Vector3.zero;

            var go = new GameObject("WilsonBodyCollider");
            go.transform.SetParent(rbT, false);
            if (sample != null)
            {
                go.layer = sample.gameObject.layer;
                go.tag = sample.gameObject.tag;
            }

            sphere = go.AddComponent<SphereCollider>();
            sphere.radius = radius;
            sphere.center = floor + new Vector3(0f, radius, 0f);
            if (sample != null)
                sphere.sharedMaterial = sample.sharedMaterial;

            // Keep PhysGrabObjectCollider so the player's grab beam can still grab Wilson without NRE.
            if (sample != null && sample.GetComponent<PhysGrabObjectCollider>() != null)
                go.AddComponent<PhysGrabObjectCollider>();

            return floor;
        }

        private static IEnumerable<Vector3> LocalCorners(Collider c)
        {
            Vector3 center, half;
            switch (c)
            {
                case BoxCollider b:
                    center = b.center; half = b.size * 0.5f; break;
                case SphereCollider s:
                    center = s.center; half = Vector3.one * s.radius; break;
                case CapsuleCollider cap:
                    center = cap.center;
                    half = Vector3.one * cap.radius;
                    half[cap.direction] = Mathf.Max(cap.radius, cap.height * 0.5f);
                    break;
                case MeshCollider m when m.sharedMesh != null:
                    center = m.sharedMesh.bounds.center; half = m.sharedMesh.bounds.extents; break;
                default:
                    yield break;
            }

            for (int i = 0; i < 8; i++)
                yield return center + new Vector3(
                    (i & 1) == 0 ? -half.x : half.x,
                    (i & 2) == 0 ? -half.y : half.y,
                    (i & 4) == 0 ? -half.z : half.z);
        }
    }

    [HarmonyPatch(typeof(Resources), "Load", new Type[] { typeof(string), typeof(Type) })]
    internal static class EnemyCloneResourcesPatch
    {
        [HarmonyPrefix]
        private static bool Prefix(string path, Type systemTypeInstance, ref UnityEngine.Object __result)
        {
            if (systemTypeInstance == typeof(GameObject) && path != null && EnemyClone.ByPath.TryGetValue(path, out GameObject template) && template != null)
            {
                __result = template;
                return false;
            }
            return true;
        }
    }
}
