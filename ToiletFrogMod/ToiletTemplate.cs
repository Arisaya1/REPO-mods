using System;
using System.Collections.Generic;
using Photon.Pun;
using RepoModKit;
using UnityEngine;

namespace ToiletFrogMod
{
    /// <summary>
    /// The network prefab: a plain heavy vanilla valuable cloned under an inactive holder, its looks and
    /// colliders replaced, its value and mass presets swapped, and served to Photon through the game's
    /// MultiplayerPool.ResourceCache. Built on every client.
    /// </summary>
    internal static class ToiletTemplate
    {
        internal const string ResourcePath = "ToiletFrogMod/ToiletFrog";
        private const int ExtraWeight = 1000;   // one extra behaviour script outweighs any component count

        private struct Source
        {
            public GameObject prefab;
            public string path, how;
        }

        private static GameObject _holder, _template;
        private static string _sourceName = "", _sourcePath = "";
        private static float _nextTry, _nextNoSourceLog;
        private static bool _warnedPool;

        internal static GameObject Prefab => _template;
        internal static bool Ready => _template != null;
        /// <summary>Vanilla prefab the template was cloned from; the host sends it so clients clone the same one.</summary>
        internal static string SourceName => _sourceName;
        internal static string SourcePath => _sourcePath;

        internal static void EnsureBuilt()
        {
            if (_template != null || Time.unscaledTime < _nextTry) return;
            _nextTry = Time.unscaledTime + 2f;
            BuildFromOwnPick();
        }

        internal static void MatchHostSource(string name, string path)
        {
            if (_template != null && (string.IsNullOrEmpty(name) || _sourceName == name)) return;
            if (!string.IsNullOrEmpty(name) && TryFind(name, path, out Source s)) { Build(s); return; }
            Kit.Warn("can't find the host's source valuable '" + name + "' here, using own pick");
            if (_template == null) BuildFromOwnPick();
        }

        /// <summary>Put the template in Photon's prefab pool (again, if the pool or the template changed).</summary>
        internal static void EnsureRegistered()
        {
            if (_template == null) return;
            MultiplayerPool pool = PhotonNetwork.PrefabPool as MultiplayerPool;
            if (pool == null)
            {
                if (!_warnedPool)
                {
                    _warnedPool = true;
                    Kit.Warn("PhotonNetwork.PrefabPool is not the game's MultiplayerPool yet, will retry");
                }
                return;
            }
            if (pool.ResourceCache.TryGetValue(ResourcePath, out GameObject existing) && existing == _template) return;
            pool.ResourceCache[ResourcePath] = _template;
            Kit.Info("registered '" + ResourcePath + "' in the Photon prefab pool");
        }

        // ------------------------------------------------------------------------------------------------
        // picking the vanilla source
        // ------------------------------------------------------------------------------------------------
        private static void BuildFromOwnPick()
        {
            if (TryPick(out Source s)) Build(s);
            else if (Time.unscaledTime >= _nextNoSourceLog)
            {
                _nextNoSourceLog = Time.unscaledTime + 10f;
                Kit.Info("no vanilla valuable to clone yet, will retry");
            }
        }

        private static IEnumerable<PrefabRef> Refs(params List<PrefabRef>[] lists)
        {
            foreach (List<PrefabRef> list in lists)
            {
                if (list == null) continue;
                foreach (PrefabRef pr in list)
                    if (pr != null && pr.IsValid()) yield return pr;
            }
        }

        private static bool TryPick(out Source best)
        {
            best = default(Source);
            int bestScore = int.MaxValue;
            ValuableDirector vd = ValuableDirector.instance;
            if (vd != null)
            {
                // heavy categories first; go further only while nothing plain (no extra behaviour) turned up
                var tiers = new[]
                {
                    Refs(vd.bigValuables, vd.tallValuables, vd.veryTallValuables),
                    Refs(vd.wideValuables, vd.mediumValuables),
                    Refs(vd.smallValuables, vd.tinyValuables)
                };
                foreach (IEnumerable<PrefabRef> tier in tiers)
                {
                    foreach (PrefabRef pr in tier)
                    {
                        try { Consider(pr.Prefab, pr.resourcePath, "ValuableDirector list", ref best, ref bestScore); }
                        catch (Exception e) { Kit.Warn("skipping a valuable ref: " + e.Message); }
                    }
                    if (bestScore < ExtraWeight) return true;
                }
                if (best.prefab != null) return true;
            }

            // clients may not have the director lists: any loaded valuable prefab asset
            foreach (ValuableObject vo in Resources.FindObjectsOfTypeAll<ValuableObject>())
            {
                if (vo == null || vo.gameObject.scene.IsValid() || vo.transform.parent != null) continue;
                if (vo.volumeType < ValuableVolume.Type.Big) continue;
                Consider(vo.gameObject, "", "loaded prefab asset", ref best, ref bestScore);
            }
            return best.prefab != null;
        }

        /// <summary>Lowest score wins: extra behaviour scripts weigh far more than component count.</summary>
        private static void Consider(GameObject p, string path, string how, ref Source best, ref int bestScore)
        {
            if (p == null || p.GetComponent<ValuableObject>() == null || p.GetComponent<PhysGrabObject>() == null ||
                p.GetComponent<PhysGrabObjectImpactDetector>() == null || p.GetComponent<PhotonView>() == null ||
                p.GetComponent<Rigidbody>() == null) return;
            if (p.GetComponentsInChildren<PhotonView>(true).Length > 1 || p.GetComponentsInChildren<Rigidbody>(true).Length > 1 ||
                p.GetComponentInChildren<Joint>(true) != null) return;

            int total = 0, extra = 0;
            foreach (Component c in p.GetComponentsInChildren<Component>(true))
            {
                total++;
                if (c is Animator || c is ParticleSystem || (c is MonoBehaviour && !IsStandard(c.GetType().Name))) extra++;
            }
            int score = extra * ExtraWeight + total;
            // name as tie-break so every client lands on the same prefab
            if (score > bestScore || (score == bestScore && best.prefab != null && string.CompareOrdinal(p.name, best.prefab.name) >= 0)) return;
            bestScore = score;
            best = new Source { prefab = p, path = path ?? "", how = how };
        }

        private static bool IsStandard(string type)
        {
            switch (type)
            {
                case "PhotonView":
                case "PhotonTransformView":
                case "ValuableObject":
                case "PhysGrabObject":
                case "PhysGrabObjectImpactDetector":
                case "RoomVolumeCheck":
                case "AudioLowPassLogic":
                    return true;
                default:
                    return type.StartsWith("PhysGrabObject") && type.EndsWith("Collider");
            }
        }

        private static bool TryFind(string name, string path, out Source found)
        {
            found = default(Source);
            ValuableDirector vd = ValuableDirector.instance;
            if (vd != null)
            {
                foreach (PrefabRef pr in Refs(vd.bigValuables, vd.tallValuables, vd.veryTallValuables, vd.wideValuables,
                                              vd.mediumValuables, vd.smallValuables, vd.tinyValuables))
                {
                    if (pr.prefabName != name && pr.resourcePath != path) continue;
                    GameObject p = pr.Prefab;
                    if (p != null && p.name == name) { found = new Source { prefab = p, path = pr.resourcePath, how = "host's choice" }; return true; }
                }
            }
            if (!string.IsNullOrEmpty(path))
            {
                GameObject p = Resources.Load<GameObject>(path);
                if (p != null) { found = new Source { prefab = p, path = path, how = "host's choice (Resources)" }; return true; }
            }
            foreach (ValuableObject vo in Resources.FindObjectsOfTypeAll<ValuableObject>())
            {
                if (vo == null || vo.gameObject.scene.IsValid() || vo.name != name) continue;
                found = new Source { prefab = vo.gameObject, path = path, how = "host's choice (loaded asset)" };
                return true;
            }
            return false;
        }

        // ------------------------------------------------------------------------------------------------
        // building
        // ------------------------------------------------------------------------------------------------
        private static void Build(Source src)
        {
            GameObject tpl = null;
            try
            {
                if (_holder == null)
                {
                    _holder = new GameObject("ToiletFrogMod_Holder");
                    _holder.SetActive(false);                 // nothing under it ever runs Awake/Start
                    _holder.hideFlags = HideFlags.HideAndDontSave;
                    UnityEngine.Object.DontDestroyOnLoad(_holder);
                }

                tpl = UnityEngine.Object.Instantiate(src.prefab, _holder.transform);
                tpl.name = "ToiletFrog";
                tpl.transform.localPosition = Vector3.zero;
                tpl.transform.localRotation = Quaternion.identity;
                tpl.transform.localScale = Vector3.one;
                PhotonView pv = tpl.GetComponent<PhotonView>();
                if (pv.ViewID != 0) pv.ViewID = 0;

                // layer / tag / physics material of the vanilla colliders, needed by the grab raycast
                Collider sample = null;
                foreach (Collider c in tpl.GetComponentsInChildren<Collider>(true))
                {
                    if (c.isTrigger) continue;
                    if (c.GetComponent<PhysGrabObjectCollider>() != null) { sample = c; break; }
                    if (sample == null) sample = c;
                }
                int layer = sample != null ? sample.gameObject.layer : LayerMask.NameToLayer("PhysGrabObject");
                string tag = sample != null ? sample.gameObject.tag : "Phys Grab Object";
                PhysicsMaterial physicsMaterial = sample != null ? sample.sharedMaterial : null;

                StripVanilla(tpl);

                Bounds b = ToiletModel.Attach(tpl.transform);

                // One box collider, laid out like vanilla's: a child with a unit BoxCollider scaled to size.
                var colliderGo = new GameObject("Valuable Collider") { layer = layer, tag = tag };
                colliderGo.transform.SetParent(tpl.transform, false);
                colliderGo.transform.localPosition = new Vector3(b.center.x, b.max.y * 0.5f, b.center.z);
                colliderGo.transform.localScale = new Vector3(b.size.x, b.max.y, b.size.z);
                BoxCollider box = colliderGo.AddComponent<BoxCollider>();
                box.size = Vector3.one;
                box.sharedMaterial = physicsMaterial;
                colliderGo.AddComponent<PhysGrabObjectCollider>();   // required: grabbing throws without it

                // RoomVolumeCheck drives truck / extraction / room detection; its box must match the new shape.
                RoomVolumeCheck rvc = tpl.GetComponent<RoomVolumeCheck>();
                if (rvc != null)
                {
                    rvc.CheckPosition = colliderGo.transform.localPosition;
                    rvc.currentSize = colliderGo.transform.localScale;
                }

                ValuableObject vo = tpl.GetComponent<ValuableObject>();
                Rigidbody rb = tpl.GetComponent<Rigidbody>();
                float originalMass = vo.physAttributePreset != null ? vo.physAttributePreset.mass : rb.mass;

                Value value = vo.valuePreset != null ? UnityEngine.Object.Instantiate(vo.valuePreset) : ScriptableObject.CreateInstance<Value>();
                value.name = "Value - Toilet Frog";
                value.hideFlags = HideFlags.HideAndDontSave;
                value.valueMin = value.valueMax = Plugin.DollarValue;
                vo.valuePreset = value;
                vo.dollarValueOverride = Plugin.DollarValue;

                PhysAttribute phys = vo.physAttributePreset != null
                    ? UnityEngine.Object.Instantiate(vo.physAttributePreset)
                    : ScriptableObject.CreateInstance<PhysAttribute>();
                phys.name = "PhysAttribute - Toilet Frog";
                phys.hideFlags = HideFlags.HideAndDontSave;
                phys.mass = Plugin.MassTwoPlayers;
                vo.physAttributePreset = phys;
                vo.volumeType = ValuableVolume.Type.Big;
                rb.mass = Plugin.MassTwoPlayers;

                tpl.AddComponent<HeavyCarry>();

                if (_template != null) UnityEngine.Object.DestroyImmediate(_template);
                _template = tpl;
                _sourceName = src.prefab.name;
                _sourcePath = src.path;
                Kit.Info($"template built from vanilla '{src.prefab.name}' ({src.how}; original mass {originalMass}, " +
                         $"new mass {Plugin.MassTwoPlayers}/{Plugin.MassOnePlayer}, value ${Plugin.DollarValue}, collider {colliderGo.transform.localScale})");
                EnsureRegistered();
            }
            catch (Exception e)
            {
                Kit.Error("building the template from '" + (src.prefab != null ? src.prefab.name : "?") + "' failed: " + e);
                if (tpl != null && tpl != _template) UnityEngine.Object.DestroyImmediate(tpl);
            }
        }

        /// <summary>Remove the vanilla colliders and visuals; gameplay components on the root stay.</summary>
        private static void StripVanilla(GameObject tpl)
        {
            foreach (Collider c in tpl.GetComponentsInChildren<Collider>(true))
            {
                if (c == null) continue;   // went with an already destroyed collider object
                GameObject go = c.gameObject;
                if (go != tpl && go.transform.childCount == 0 && go.GetComponent<PhysGrabObjectCollider>() != null)
                {
                    UnityEngine.Object.DestroyImmediate(go);
                    continue;
                }
                foreach (MonoBehaviour m in go.GetComponents<MonoBehaviour>())
                {
                    if (m == null) continue;
                    string n = m.GetType().Name;
                    if (n.StartsWith("PhysGrabObject") && n.EndsWith("Collider")) UnityEngine.Object.DestroyImmediate(m);
                }
                UnityEngine.Object.DestroyImmediate(c);
            }
            foreach (Renderer r in tpl.GetComponentsInChildren<Renderer>(true))
            {
                if (r is MeshRenderer)
                {
                    MeshFilter mf = r.GetComponent<MeshFilter>();
                    UnityEngine.Object.DestroyImmediate(r);
                    if (mf != null) UnityEngine.Object.DestroyImmediate(mf);
                }
                else r.enabled = false;
            }
            foreach (Light l in tpl.GetComponentsInChildren<Light>(true)) l.enabled = false;
        }
    }
}
