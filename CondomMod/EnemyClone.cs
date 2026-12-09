using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace CondomMod
{
    /// <summary>
    /// Builds a new enemy type out of a vanilla one at runtime, with no asset bundle.
    ///
    /// The vanilla prefab is cloned under an inactive holder (so none of its scripts wake up),
    /// customised (model swapped, our brain added), and registered under its own resource path.
    /// A copy of the vanilla EnemySetup points at it. The game then spawns, networks, grabs,
    /// stuns, damages and kills it exactly like the vanilla enemy, because it is one.
    ///
    /// Every client must build the same template (Photon instantiates by resource path), which
    /// happens as soon as the vanilla enemy setups are loaded.
    /// (Same file is copied into the Yeah Okay mod; only the namespace differs.)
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

        /// <summary>Call every frame; builds once the vanilla enemy is available.</summary>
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
                    _holder = new GameObject("ModEnemyTemplates");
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
                Debug.Log($"[{DisplayName}] built from vanilla '{baseSetup.name}' ({basePrefab.name}).");
                return true;
            }
            catch (Exception e)
            {
                _failed = true;
                Debug.LogError($"[{DisplayName}] failed to build from the vanilla enemy:\n{e}");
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
                if (s == null || s.spawnObjects == null || s.name.StartsWith("Enemy - " + DisplayName, StringComparison.Ordinal))
                    continue;
                // Setups made by other mods at runtime (e.g. the Cow, which is also an Animal) are not the vanilla one.
                if ((s.hideFlags & HideFlags.DontSave) != 0)
                    continue;

                foreach (PrefabRef r in s.spawnObjects)
                {
                    GameObject p = null;
                    try { p = r != null ? r.Prefab : null; } catch { }
                    if (p == null || ByPath.ContainsValue(p) || p.GetComponentInChildren(_baseComponent, true) == null)
                        continue;
                    // Skip enemies other mods built at runtime (their templates sit under a holder object);
                    // only a real vanilla prefab is a root object. Cloning another mod's enemy drags its
                    // brain along, which hides our model.
                    if (p.transform.parent != null)
                        continue;
                    if (p.transform.root != null && p.transform.root.name == "ModEnemyTemplates")
                        continue;

                    setup = s;
                    prefabRef = r;
                    prefab = p;
                    return true;
                }
            }

            return false;
        }

        /// <summary>The clone belongs to this enemy type (works on any child of the spawned enemy).</summary>
        internal static bool IsClone<T>(Component c) where T : Component
        {
            return c != null && c.GetComponentInParent<EnemyParent>() != null
                && c.GetComponentInParent<EnemyParent>().GetComponentInChildren<T>(true) != null;
        }

        // ------------------------------------------------------------------
        // Helpers for customising a template
        // ------------------------------------------------------------------

        /// <summary>Hide every vanilla mesh and stop the vanilla animation from running.</summary>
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
        /// Swap the vanilla body colliders for one box of the given size, standing on the same floor
        /// point as the old ones. Keeps layer, tag and physics material so grabbing works as before.
        /// Returns the bottom-centre of the old colliders in the rigidbody's local space.
        /// </summary>
        internal static Vector3 ReplaceBodyCollider(EnemyRigidbody body, Vector3 size, out BoxCollider box)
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

            Vector3 floor = sample != null ? new Vector3((min.x + max.x) * 0.5f, min.y, (min.z + max.z) * 0.5f) : Vector3.zero;

            var go = new GameObject("BodyCollider");
            go.transform.SetParent(rbT, false);
            if (sample != null)
            {
                go.layer = sample.gameObject.layer;
                go.tag = sample.gameObject.tag;
            }

            box = go.AddComponent<BoxCollider>();
            box.size = size;
            box.center = floor + new Vector3(0f, size.y * 0.5f, 0f);
            if (sample != null)
                box.sharedMaterial = sample.sharedMaterial;
            // The grab beam looks up this component on whatever collider it hits; keep it on the replacement.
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
                yield return center + new Vector3((i & 1) == 0 ? -half.x : half.x, (i & 2) == 0 ? -half.y : half.y, (i & 4) == 0 ? -half.z : half.z);
        }
    }

    /// <summary>
    /// Photon resolves prefab ids through Resources.Load(name, typeof(GameObject)); hand it our clones.
    /// </summary>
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
