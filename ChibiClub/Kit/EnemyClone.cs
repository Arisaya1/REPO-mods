using System;
using System.Collections.Generic;
using Photon.Pun;
using UnityEngine;

namespace RepoModKit
{
    /// <summary>
    /// Custom enemy type made by cloning the closest vanilla enemy prefab at runtime (no AssetBundle), so grab,
    /// damage, stun, death and network sync come for free. Candidate base components are tried in order.
    /// Usage:
    ///   static readonly EnemyClone Boss = new EnemyClone("MyMod/Boss", "Boss",
    ///       new[] { typeof(EnemyRunner), typeof(EnemyRobe) }, Customise);
    ///   Awake:  EnemyClone.InstallPatches(patcher);
    ///   Update: Boss.EnsureBuilt(); EnemyClone.RegisterAllInPool();   (every ~2 s is enough for the pool)
    ///   Host:   Boss.Spawn(pos);
    /// In Customise: EnemyClone.HideVanillaVisuals(t, typeof(EnemyRunnerAnim)), disable HurtColliders if you
    /// silence the AI, attach your model under the EnemyRigidbody (that is what moves, not EnemyParent).
    /// </summary>
    internal sealed class EnemyClone
    {
        private static GameObject _holder;
        internal static readonly Dictionary<string, GameObject> ByPath = new Dictionary<string, GameObject>();
        private static readonly HashSet<string> _poolLogged = new HashSet<string>();

        internal readonly string ResourcePath;
        internal readonly string DisplayName;
        private readonly Type[] _baseComponents;
        private readonly Action<EnemyClone, GameObject> _customise;
        private float _nextTry;
        private bool _failed;

        internal GameObject Template;
        internal EnemySetup Setup;
        internal EnemySetup BaseSetup;
        internal Type BaseComponent;

        internal EnemyClone(string resourcePath, string displayName, Type[] baseComponents, Action<EnemyClone, GameObject> customise)
        {
            ResourcePath = resourcePath;
            DisplayName = displayName;
            _baseComponents = baseComponents;
            _customise = customise;
        }

        internal bool Ready => Template != null && Setup != null;

        /// <summary>Retries every 2 s until the vanilla prefabs are loaded; gives up permanently on an exception.</summary>
        internal bool EnsureBuilt()
        {
            if (Ready) return true;
            if (_failed || Time.unscaledTime < _nextTry) return false;
            _nextTry = Time.unscaledTime + 2f;

            try
            {
                EnemySetup baseSetup = null; PrefabRef baseRef = null; GameObject basePrefab = null; Type used = null;
                foreach (Type t in _baseComponents)
                    if (FindBase(t, out baseSetup, out baseRef, out basePrefab)) { used = t; break; }
                if (used == null) return false;

                if (_holder == null)
                {
                    _holder = new GameObject(Kit.Tag + "EnemyTemplates");
                    _holder.SetActive(false);
                    _holder.hideFlags = HideFlags.HideAndDontSave;
                    UnityEngine.Object.DontDestroyOnLoad(_holder);
                }

                GameObject template = UnityEngine.Object.Instantiate(basePrefab, _holder.transform);
                template.name = "Enemy - " + DisplayName;
                EnemyParent parent = template.GetComponentInChildren<EnemyParent>(true);
                if (parent != null) parent.enemyName = DisplayName;

                BaseComponent = used;
                _customise?.Invoke(this, template);

                var prefabRef = new PrefabRef();
                prefabRef.SetPrefab(template, ResourcePath);

                EnemySetup setup = UnityEngine.Object.Instantiate(baseSetup);
                setup.name = "Enemy - " + DisplayName;
                setup.hideFlags = HideFlags.HideAndDontSave;
                setup.spawnObjects = new List<PrefabRef>();
                foreach (PrefabRef r in baseSetup.spawnObjects)
                    setup.spawnObjects.Add(ReferenceEquals(r, baseRef) ? prefabRef : r);

                Template = template; Setup = setup; BaseSetup = baseSetup;
                ByPath[ResourcePath] = template;
                Kit.Info($"{DisplayName}: built from vanilla '{baseSetup.name}' ({basePrefab.name}), base {used.Name}");
                LogLayout(template);
                return true;
            }
            catch (Exception e)
            {
                _failed = true;
                Kit.Error($"{DisplayName}: failed to build from vanilla enemy:\n{e}");
                return false;
            }
        }

        /// <summary>Host only. Spawns through the game's own enemy spawn so it is networked.</summary>
        internal bool Spawn(Vector3 pos)
        {
            if (!SemiFunc.IsMasterClientOrSingleplayer()) return false;
            if (!Ready) { Kit.Warn(DisplayName + ": spawn requested before template ready"); return false; }
            try { LevelGenerator.Instance.EnemySpawn(Setup, pos); return true; }
            catch (Exception e) { Kit.Error(DisplayName + ": EnemySpawn failed: " + e); return false; }
        }

        private bool FindBase(Type baseComponent, out EnemySetup setup, out PrefabRef prefabRef, out GameObject prefab)
        {
            setup = null; prefabRef = null; prefab = null;
            foreach (EnemySetup s in Resources.FindObjectsOfTypeAll<EnemySetup>())
            {
                if (s == null || s.spawnObjects == null) continue;
                if ((s.hideFlags & HideFlags.DontSave) != 0) continue;   // our own / other mods' clones
                foreach (PrefabRef r in s.spawnObjects)
                {
                    GameObject p = null;
                    try { p = r != null ? r.Prefab : null; } catch { }
                    if (p == null || ByPath.ContainsValue(p) || p.transform.parent != null) continue;
                    if (p.GetComponentInChildren(baseComponent, true) == null) continue;
                    setup = s; prefabRef = r; prefab = p;
                    return true;
                }
            }
            return false;
        }

        /// <summary>Logs body offset + colliders so a size/height mismatch shows up in LogOutput.log.</summary>
        private void LogLayout(GameObject template)
        {
            EnemyRigidbody body = template.GetComponentInChildren<EnemyRigidbody>(true);
            if (body != null) Kit.Info($"{DisplayName}: EnemyRigidbody '{body.name}' localPos {body.transform.localPosition} (model must be ground-snapped, the body hovers)");
            foreach (Collider c in template.GetComponentsInChildren<Collider>(true))
                Kit.Info($"{DisplayName}: collider {c.GetType().Name} on '{c.name}' trigger={c.isTrigger}");
        }

        internal static void HideVanillaVisuals(GameObject template, Type animComponent)
        {
            foreach (Renderer r in template.GetComponentsInChildren<Renderer>(true))
                if (r is MeshRenderer || r is SkinnedMeshRenderer) r.enabled = false;
            foreach (Animator a in template.GetComponentsInChildren<Animator>(true)) a.enabled = false;
            if (animComponent != null)
                foreach (Component c in template.GetComponentsInChildren(animComponent, true))
                    if (c is Behaviour b) b.enabled = false;
        }

        /// <summary>Disarms the base enemy's attack colliders (do this when you silence its AI).</summary>
        internal static void DisarmHurtColliders(GameObject template)
        {
            foreach (HurtCollider hc in template.GetComponentsInChildren<HurtCollider>(true))
            {
                hc.playerLogic = false; hc.playerKill = false; hc.playerDamage = 0;
                hc.enemyLogic = false; hc.physLogic = false; hc.enabled = false;
            }
        }

        /// <summary>Registers every built template (and any extra prop templates) in Photon's prefab pool on every client.</summary>
        internal static void RegisterAllInPool()
        {
            foreach (var kv in ByPath) RegisterInPool(kv.Key, kv.Value);
        }

        internal static void RegisterInPool(string path, GameObject template)
        {
            if (template == null) return;
            if (!(PhotonNetwork.PrefabPool is MultiplayerPool pool)) return;
            if (pool.ResourceCache.TryGetValue(path, out GameObject existing) && existing != null) return;
            pool.ResourceCache[path] = template;
            if (_poolLogged.Add(path)) Kit.Info("registered '" + path + "' in the Photon prefab pool");
        }

        /// <summary>Installs the Resources.Load prefix that serves templates by path.</summary>
        internal static void InstallPatches(SafePatcher p)
        {
            p.Patch(typeof(Resources), "Load", new[] { typeof(string), typeof(Type) },
                prefix: SafePatcher.M(typeof(EnemyClone), nameof(ResourcesLoadPrefix)));
        }

        // Harmony binds by parameter name: keep "systemTypeInstance".
        private static bool ResourcesLoadPrefix(string path, Type systemTypeInstance, ref UnityEngine.Object __result)
        {
            if (systemTypeInstance == typeof(GameObject) && path != null && ByPath.TryGetValue(path, out GameObject t) && t != null)
            {
                __result = t;
                return false;
            }
            return true;
        }
    }
}
