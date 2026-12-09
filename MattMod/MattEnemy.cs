using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

namespace MattMod
{
    public static class MattEnemy
    {
        public const string ResourcePath = "Enemies/Enemy - Matt";
        public const string SetupName = "Enemy - Matt";

        public static GameObject TemplatePrefab { get; private set; }
        public static EnemySetup MattSetup { get; private set; }
        public static bool IsBuilt => TemplatePrefab != null && MattSetup != null;

        private static GameObject _holder;
        private static int _injectedLevelId = -1;
        private static int _rolledLevelId = -1;
        private static bool _rolledMattThisLevel;
        private static int _overridesThisLevel;

        public static bool TryBuildTemplate(string pluginDir)
        {
            if (IsBuilt) return true;

            if (!MattModel.EnsureAssetsLoaded(pluginDir))
                Plugin.Log.LogWarning("[MattEnemy] Some Matt OBJ assets failed to load; fallback visuals will be used.");

            // Find vanilla EnemyAnimal setup (skip clones with parents, DontSave setups, and our own setup — Pitfall P2!)
            EnemySetup baseSetup = null;
            GameObject basePrefab = null;

            var setups = Resources.FindObjectsOfTypeAll<EnemySetup>();
            if (setups == null || setups.Length == 0) return false;

            foreach (var setup in setups)
            {
                if (setup == null) continue;
                if (setup.name == SetupName) continue;
                if ((setup.hideFlags & HideFlags.DontSave) != 0) continue;
                if (setup.spawnObjects == null || setup.spawnObjects.Count == 0) continue;

                foreach (var prefRef in setup.spawnObjects)
                {
                    if (prefRef == null) continue;
                    GameObject go = null;
                    try { go = prefRef.Prefab; } catch { }
                    if (go == null) continue;
                    // Real vanilla prefabs are root objects (no parent); other mods' clones sit under a holder!
                    if (go.transform.parent != null) continue;

                    var animal = go.GetComponentInChildren<EnemyAnimal>(true);
                    if (animal != null)
                    {
                        baseSetup = setup;
                        basePrefab = go;
                        break;
                    }
                }
                if (basePrefab != null) break;
            }

            if (baseSetup == null || basePrefab == null)
                return false;

            if (_holder == null)
            {
                _holder = new GameObject("MattMod_TemplateHolder");
                _holder.SetActive(false);
                _holder.hideFlags = HideFlags.HideAndDontSave;
                UnityEngine.Object.DontDestroyOnLoad(_holder);
            }

            // Clone vanilla EnemyAnimal prefab under inactive holder
            var clone = UnityEngine.Object.Instantiate(basePrefab, _holder.transform);
            clone.name = SetupName;
            clone.hideFlags = HideFlags.HideAndDontSave;

            var enemyParent = clone.GetComponent<EnemyParent>();
            if (enemyParent != null)
                enemyParent.enemyName = "Matt";

            var enemy = enemyParent != null ? enemyParent.Enemy : clone.GetComponentInChildren<Enemy>(true);
            var enemyRb = enemy != null ? enemy.Rigidbody : clone.GetComponentInChildren<EnemyRigidbody>(true);
            var health = enemy != null ? enemy.Health : clone.GetComponentInChildren<EnemyHealth>(true);

            // Log vanilla stats for diagnostics
            if (enemyRb != null)
            {
                Plugin.Log.LogInfo($"[MattEnemy] Vanilla base '{baseSetup.name}' rb.yOffset={enemyRb.yOffset:F3}, grabForce={(enemyRb.grabForceNeeded != null ? enemyRb.grabForceNeeded.amount.ToString("F2") : "null")}");
            }

            // Hide vanilla renderers and disable vanilla Animator & EnemyAnimalAnim
            foreach (var r in clone.GetComponentsInChildren<Renderer>(true))
                r.enabled = false;
            foreach (var a in clone.GetComponentsInChildren<Animator>(true))
                a.enabled = false;
            foreach (var aa in clone.GetComponentsInChildren<EnemyAnimalAnim>(true))
                aa.enabled = false;

            // Compute local floor Y relative to EnemyRigidbody from collider local geometry
            // (col.bounds is zero on inactive prefabs, so read Box/Capsule/Sphere local sizes directly!)
            float floorLocalY = -0.45f;
            if (enemyRb != null)
            {
                float minY = float.MaxValue;
                foreach (var col in enemyRb.GetComponentsInChildren<Collider>(true))
                {
                    if (col == null || col.isTrigger) continue;
                    Vector3 localBottom = Vector3.zero;
                    bool got = false;
                    if (col is BoxCollider box)
                    {
                        localBottom = box.center - new Vector3(0f, box.size.y * 0.5f, 0f);
                        got = true;
                    }
                    else if (col is CapsuleCollider cap)
                    {
                        float half = Mathf.Max(cap.height * 0.5f, cap.radius);
                        localBottom = cap.center - new Vector3(0f, half, 0f);
                        got = true;
                    }
                    else if (col is SphereCollider sph)
                    {
                        localBottom = sph.center - new Vector3(0f, sph.radius, 0f);
                        got = true;
                    }
                    if (!got) continue;

                    Vector3 worldBottom = col.transform.TransformPoint(localBottom);
                    Vector3 rbLocal = enemyRb.transform.InverseTransformPoint(worldBottom);
                    if (rbLocal.y < minY) minY = rbLocal.y;
                }
                if (minY < float.MaxValue)
                    floorLocalY = Mathf.Clamp(minY, -1.2f, 0.2f);
                Plugin.Log.LogInfo($"[MattEnemy] Computed Matt floorLocalY={floorLocalY:F3} under EnemyRigidbody.");

                // Attach Matt's custom 3D model + bat under EnemyRigidbody!
                MattModel.AttachVisuals(enemyRb.transform, floorLocalY);

                // Own GrabForce instance so we never mutate shared vanilla ScriptableObject (Pitfall P15!)
                var gf = ScriptableObject.CreateInstance<GrabForce>();
                gf.name = "MattGrabForce";
                gf.hideFlags = HideFlags.HideAndDontSave;
                gf.amount = 1.5f;
                enemyRb.grabForceNeeded = gf;
            }

            // Configure health cleanly
            if (health != null)
            {
                Plugin.Log.LogInfo($"[MattEnemy] Vanilla health={health.health}, objectHurt={health.objectHurt}, impactHurt={health.impactHurt}");
                health.health = MattConfig.MattHealth.Value;
                health.healthCurrent = MattConfig.MattHealth.Value;
                health.objectHurt = true;
                health.objectHurtMultiplier = Mathf.Max(health.objectHurtMultiplier, 1f);
                health.impactHurt = true;
            }

            // Attach MattBrain onto the Enemy GameObject
            GameObject brainHost = enemy != null ? enemy.gameObject : clone;
            if (brainHost.GetComponent<MattBrain>() == null)
                brainHost.AddComponent<MattBrain>();

            // Build EnemySetup with PrefabRef pointing to our custom resource path
            var prefabRef = new PrefabRef();
            prefabRef.SetPrefab(clone, ResourcePath);

            var newSetup = UnityEngine.Object.Instantiate(baseSetup);
            newSetup.name = SetupName;
            newSetup.hideFlags = HideFlags.HideAndDontSave;
            newSetup.spawnObjects = new List<PrefabRef> { prefabRef };

            TemplatePrefab = clone;
            MattSetup = newSetup;

            Plugin.Log.LogInfo($"[Matt] built from vanilla '{baseSetup.name}' -> resourcePath='{ResourcePath}'");
            return true;
        }

        public static void EnsureInjectedForCurrentLevel()
        {
            if (!IsBuilt || !SemiFunc.IsMasterClientOrSingleplayer()) return;
            if (!MattConfig.AddToDifficultyPools.Value) return;

            var lg = LevelGenerator.Instance;
            var ed = EnemyDirector.instance;
            if (lg == null || ed == null) return;

            int levelId = lg.GetInstanceID();
            if (levelId == _injectedLevelId) return;
            _injectedLevelId = levelId;

            AddUnique(ed.enemiesDifficulty1, MattSetup);
            AddUnique(ed.enemiesDifficulty2, MattSetup);
            Plugin.Log.LogInfo($"[MattEnemy] Injected MattSetup into EnemyDirector difficulty 1 & 2 pools for level {levelId}.");
        }

        private static void AddUnique(List<EnemySetup> list, EnemySetup setup)
        {
            if (list != null && setup != null && !list.Contains(setup))
                list.Add(setup);
        }

        public static EnemySetup MaybeOverrideGetEnemy(EnemySetup current)
        {
            if (!IsBuilt || !SemiFunc.IsMasterClientOrSingleplayer()) return current;

            var lg = LevelGenerator.Instance;
            if (lg == null) return current;

            int levelId = lg.GetInstanceID();
            if (levelId != _rolledLevelId)
            {
                _rolledLevelId = levelId;
                _overridesThisLevel = 0;
                float chance = Mathf.Clamp01(MattConfig.SpawnChancePerLevel.Value);
                _rolledMattThisLevel = UnityEngine.Random.value < chance;
                Plugin.Log.LogInfo($"[MattEnemy] Per-level spawn roll (level={levelId}, chance={chance:P0}): {(_rolledMattThisLevel ? "MATT WILL SPAWN" : "skipped")}");
            }

            if (!_rolledMattThisLevel) return current;
            if (_overridesThisLevel >= MattConfig.MaxMattsPerLevel.Value) return current;
            if (MattBrain.ActiveMatts.Count >= MattConfig.MaxMattsPerLevel.Value) return current;

            // Check if Matt is already scheduled/present in EnemyDirector.enemiesSpawned
            var ed = EnemyDirector.instance;
            if (ed != null && ed.enemiesSpawned != null)
            {
                int existing = 0;
                foreach (var ep in ed.enemiesSpawned)
                {
                    if (ep != null && ep.enemyName == "Matt") existing++;
                }
                if (existing >= MattConfig.MaxMattsPerLevel.Value) return current;
            }

            _overridesThisLevel++;
            Plugin.Log.LogInfo($"[MattEnemy] Overriding EnemyDirector.GetEnemy() -> Matt ({_overridesThisLevel}/{MattConfig.MaxMattsPerLevel.Value})!");
            return MattSetup;
        }

        public static void DebugSpawnNearLocalPlayer()
        {
            if (!IsBuilt)
            {
                Plugin.Log.LogWarning("[MattEnemy] Debug spawn requested before template was built.");
                return;
            }
            if (!SemiFunc.IsMasterClientOrSingleplayer())
            {
                Plugin.Log.LogWarning("[MattEnemy] Debug spawn only works for host / singleplayer.");
                return;
            }
            var lg = LevelGenerator.Instance;
            var local = PlayerAvatar.instance;
            if (lg == null || local == null || local.playerTransform == null)
            {
                Plugin.Log.LogWarning("[MattEnemy] Cannot debug spawn: not in an active level.");
                return;
            }

            Vector3 fwd = local.localCamera != null ? local.localCamera.transform.forward : local.playerTransform.forward;
            fwd.y = 0f;
            if (fwd.sqrMagnitude < 0.01f) fwd = Vector3.forward;
            fwd.Normalize();

            Vector3 desired = local.playerTransform.position + fwd * 8.0f;
            if (NavMesh.SamplePosition(desired, out NavMeshHit hit, 6.0f, NavMesh.AllAreas))
                desired = hit.position;

            Plugin.Log.LogInfo($"[MattEnemy] Debug spawning Matt at {desired}");
            lg.EnemySpawn(MattSetup, desired);
        }
    }
}
