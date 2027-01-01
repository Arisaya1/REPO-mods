using System;
using System.Collections.Generic;
using Photon.Pun;
using RepoModKit;
using UnityEngine;
using Object = UnityEngine.Object;

namespace LimbLoss
{
    /// <summary>On every limb object: who it belongs to, dressing it in that player's meshes, the first fling.</summary>
    public class LimbProp : MonoBehaviour
    {
        internal static readonly List<LimbProp> All = new List<LimbProp>();

        public int actor, part, carried;
        internal bool dressed, doomed;
        internal float born, lastInRoom;

        private float _nextDress, _flingAt = -1f;
        private Vector3 _velocity, _spin;
        private readonly List<Object> _owned = new List<Object>();

        private void Awake()
        {
            born = lastInRoom = Time.time;
            All.Add(this);
        }

        private void Start() { ReadData(); TryDress(); }

        /// <summary>Host -> others (buffered): who this limb belongs to. Not sent as InstantiationData,
        /// because vanilla PhysGrabObject.Awake casts that and throws on our values.</summary>
        [PunRPC]
        public void LimbLossSetupRPC(int a, int p, int c)
        {
            if (actor != 0) return;
            actor = a; part = p; carried = c;
            Kit.Info($"limb setup received: {Rules.Name(p)} of actor {a}");
            TryDress();
        }

        private void Update()
        {
            if (dressed || doomed || Time.time < _nextDress) return;
            _nextDress = Time.time + 0.5f;
            ReadData();
            TryDress();
        }

        private void ReadData()
        {
            if (actor != 0) return;
            PhotonView pv = GetComponent<PhotonView>();
            object[] d = pv != null ? pv.InstantiationData : null;
            if (d == null || d.Length < 3) return;
            actor = NetEvents.I(d, 0);
            part = NetEvents.I(d, 1);
            carried = NetEvents.I(d, 2);
        }

        internal void Fling(Vector3 velocity, Vector3 spin)
        {
            _velocity = velocity;
            _spin = spin;
            _flingAt = Time.time + 0.2f;     // after PhysGrabObject's own spawn setup
        }

        private void FixedUpdate()
        {
            if (_flingAt < 0f || Time.time < _flingAt) return;
            Rigidbody rb = GetComponent<Rigidbody>();
            if (rb == null) { _flingAt = -1f; return; }
            if (rb.isKinematic && Time.time < _flingAt + 2f) return;
            _flingAt = -1f;
            if (rb.isKinematic) { Kit.Warn("fling skipped: limb rigidbody still kinematic"); return; }
            rb.linearVelocity = _velocity;
            rb.angularVelocity = _spin;
        }

        internal void TryDress()
        {
            if (dressed || actor == 0 || part == 0) return;
            try
            {
                PlayerAvatar owner = State.Find(actor);
                var pieces = new List<Piece>();
                Bounds b = new Bounds();
                bool got = owner != null && Body.Collect(owner.playerAvatarVisuals, part, carried, pieces, out _, out _, out b);
                if (!got && Time.time - born < 3f) return;     // the avatar may not be ready yet
                dressed = true;
                if (got) Dress(owner, pieces, b);
                else Placeholder();
            }
            catch (Exception e) { dressed = true; Kit.Error("dressing limb failed: " + e); Placeholder(); }
        }

        private void Dress(PlayerAvatar owner, List<Piece> pieces, Bounds b)
        {
            Vector3 rootScale = SafeScale(transform.lossyScale);
            var container = new GameObject("LimbLossVisual");
            container.transform.SetParent(transform, false);

            PlayerHealth health = owner.playerHealth;
            int hurtId = health != null ? health.materialHurtAmount : 0;

            foreach (Piece p in pieces)
            {
                var go = new GameObject(p.source.name);
                go.layer = LimbProps.VisualLayer;
                go.transform.SetParent(container.transform, false);
                go.transform.localPosition = Divide(p.pos - b.center, rootScale);
                go.transform.localRotation = p.rot;
                go.transform.localScale = Divide(p.scale, rootScale);
                go.AddComponent<MeshFilter>().sharedMesh = p.mesh;
                if (p.ownsMesh) _owned.Add(p.mesh);

                var mr = go.AddComponent<MeshRenderer>();
                Material[] src = p.source.sharedMaterials;
                var copy = new Material[src.Length];
                for (int i = 0; i < src.Length; i++)
                {
                    if (src[i] == null) continue;
                    copy[i] = new Material(src[i]);                      // keeps the owner's current colours
                    if (hurtId != 0) copy[i].SetFloat(hurtId, 0f);       // without the hurt flash
                    _owned.Add(copy[i]);
                }
                mr.sharedMaterials = copy;
                var block = new MaterialPropertyBlock();
                p.source.GetPropertyBlock(block);
                if (!block.isEmpty) mr.SetPropertyBlock(block);
            }
            Resize(b.size);
            Kit.Info($"limb dressed: {Rules.Name(part)} of {State.NameOf(owner)}, {pieces.Count} mesh(es), size {b.size.ToString("F2")}");
        }

        private void Placeholder()
        {
            Kit.Warn($"limb object for actor {actor} {Rules.Name(part)} has no meshes, using a box");
            Vector3 size = part == Rules.Torso ? new Vector3(0.45f, 0.55f, 0.35f) : new Vector3(0.16f, 0.16f, 0.5f);
            Vector3 rootScale = SafeScale(transform.lossyScale);
            GameObject cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
            Object.DestroyImmediate(cube.GetComponent<Collider>());
            cube.layer = LimbProps.VisualLayer;
            cube.transform.SetParent(transform, false);
            cube.transform.localScale = Divide(size, rootScale);
            Shader shader = Shader.Find("Standard");
            MeshRenderer mr = cube.GetComponent<MeshRenderer>();
            if (shader != null)
            {
                var mat = new Material(shader) { color = new Color(0.45f, 0.45f, 0.5f) };
                mr.sharedMaterial = mat;
                _owned.Add(mat);
            }
            Resize(size);
        }

        private void Resize(Vector3 size)
        {
            size = new Vector3(Mathf.Clamp(size.x, 0.14f, 1.1f), Mathf.Clamp(size.y, 0.14f, 1.1f), Mathf.Clamp(size.z, 0.14f, 1.1f));
            Vector3 rootScale = SafeScale(transform.lossyScale);
            PhysGrabObjectCollider col = GetComponentInChildren<PhysGrabObjectCollider>(true);
            if (col != null) col.transform.localScale = Divide(size, rootScale);
            else Kit.Warn("limb object has no PhysGrabObjectCollider");
            RoomVolumeCheck room = GetComponent<RoomVolumeCheck>();
            if (room != null) { room.CheckPosition = Vector3.zero; room.currentSize = size; }
            PhysGrabObject body = GetComponent<PhysGrabObject>();
            float mass = part == Rules.Torso ? LimbProps.TorsoMass : LimbProps.LimbMass;
            if (body != null) body.massOriginal = mass;
            Rigidbody rb = GetComponent<Rigidbody>();
            if (rb != null) { rb.mass = mass; rb.ResetCenterOfMass(); }
        }

        private static Vector3 SafeScale(Vector3 s) =>
            new Vector3(Mathf.Abs(s.x) < 0.001f ? 1f : s.x, Mathf.Abs(s.y) < 0.001f ? 1f : s.y, Mathf.Abs(s.z) < 0.001f ? 1f : s.z);

        private static Vector3 Divide(Vector3 a, Vector3 b) => new Vector3(a.x / b.x, a.y / b.y, a.z / b.z);

        private void OnDestroy()
        {
            All.Remove(this);
            foreach (Object o in _owned)
                if (o != null) Destroy(o);
            _owned.Clear();
        }
    }

    /// <summary>
    /// The limb objects: a template cloned from the plainest vanilla valuable of the current level (so every
    /// client picks the same one), served to Photon through MultiplayerPool.ResourceCache. The host keeps one
    /// object in the world for every separated part and removes the ones no longer needed.
    /// </summary>
    internal static class LimbProps
    {
        internal const string ResourcePath = "LimbLoss/Limb";
        internal const float LimbMass = 0.8f, TorsoMass = 1.5f;
        internal static int VisualLayer;

        private sealed class Pending
        {
            public int actor, part, carried;
            public Vector3 pos;
            public Quaternion rot;
            public float due;
            public bool atPose;     // false: place it next to the owner when it spawns
        }

        private static readonly Dictionary<int, Pending> Queue = new Dictionary<int, Pending>();
        private static readonly List<KeyValuePair<float, GameObject>> Doomed = new List<KeyValuePair<float, GameObject>>();
        private static readonly string[] Standard =
        {
            "ValuableObject", "PhysGrabObject", "PhysGrabObjectImpactDetector", "PhotonView", "PhotonTransformView",
            "PhysGrabObjectCollider", "RoomVolumeCheck"
        };

        private static GameObject _holder, _template;
        private static int _templateKey;
        private static float _nextBuild, _nextRegister, _nextReconcile;
        private static bool _warnedPool;

        private static int Key(int actor, int part) => actor * 64 + part;

        internal static void Tick()
        {
            if (LevelState.InLevel())
            {
                EnsureBuilt(false);
                if (Time.unscaledTime >= _nextRegister) { _nextRegister = Time.unscaledTime + 2f; Register(); }
            }
            for (int i = Doomed.Count - 1; i >= 0; i--)
            {
                if (Time.time < Doomed[i].Key) continue;
                DestroyNow(Doomed[i].Value);
                Doomed.RemoveAt(i);
            }
            if (!LevelState.Playable() || !LevelState.IsHost || Time.time < _nextReconcile) return;
            _nextReconcile = Time.time + 0.25f;
            Reconcile();
        }

        internal static void PrepareNow()
        {
            EnsureBuilt(true);
            Register();
        }

        // ------------------------------------------------------------------ template

        private static void EnsureBuilt(bool now)
        {
            LevelGenerator lg = LevelGenerator.Instance;
            if (lg == null || !lg.Generated || !LevelState.InLevel()) return;
            int key = lg.GetInstanceID();
            if (_template != null && _templateKey == key) return;
            if (!now && Time.unscaledTime < _nextBuild) return;
            _nextBuild = Time.unscaledTime + 2f;
            try { Build(key); }
            catch (Exception e) { Kit.Error("building the limb template failed: " + e); }
        }

        private static void AddRefs(List<GameObject> into, List<PrefabRef> refs)
        {
            if (refs == null) return;
            foreach (PrefabRef r in refs)
            {
                try { if (r != null && r.IsValid() && r.Prefab != null) into.Add(r.Prefab); }
                catch (Exception e) { Kit.Warn("valuable prefab ref failed: " + e.Message); }
            }
        }

        private static int Score(GameObject p)
        {
            if (p == null || p.GetComponent<ValuableObject>() == null || p.GetComponent<PhysGrabObject>() == null ||
                p.GetComponent<PhysGrabObjectImpactDetector>() == null || p.GetComponent<PhotonView>() == null ||
                p.GetComponent<Rigidbody>() == null || p.GetComponentInChildren<PhysGrabObjectCollider>(true) == null)
                return int.MaxValue;
            int odd = 0;
            Component[] all = p.GetComponentsInChildren<Component>(true);
            foreach (Component c in all)
                if (c is MonoBehaviour && Array.IndexOf(Standard, c.GetType().Name) < 0) odd++;
            return odd * 10000 + p.GetComponentsInChildren<PhysGrabObjectCollider>(true).Length * 100 + all.Length;
        }

        private static GameObject Best(List<GameObject> list, out int score)
        {
            GameObject best = null;
            score = int.MaxValue;
            foreach (GameObject p in list)
            {
                int s = Score(p);
                if (s == int.MaxValue) continue;
                if (s < score || (s == score && string.CompareOrdinal(p.name, best.name) < 0)) { best = p; score = s; }
            }
            return best;
        }

        private static GameObject PickSource(out string how, out int score)
        {
            var list = new List<GameObject>();
            Level level = RunManager.instance != null ? RunManager.instance.levelCurrent : null;
            if (level != null && level.ValuablePresets != null)
                foreach (LevelValuables v in level.ValuablePresets)
                    if (v != null) { AddRefs(list, v.tiny); AddRefs(list, v.small); }
            how = "level presets";
            GameObject best = Best(list, out score);
            if (best != null) return best;

            ValuableDirector vd = ValuableDirector.instance;
            list.Clear();
            if (vd != null) { AddRefs(list, vd.tinyValuables); AddRefs(list, vd.smallValuables); }
            how = "valuable director";
            best = Best(list, out score);
            if (best != null) return best;

            list.Clear();
            foreach (ValuableObject v in Resources.FindObjectsOfTypeAll<ValuableObject>())
                if (v != null && !v.gameObject.scene.IsValid() && v.transform.parent == null) list.Add(v.gameObject);
            how = "loaded assets";
            return Best(list, out score);
        }

        private static void Build(int key)
        {
            GameObject src = PickSource(out string how, out int score);
            if (src == null) { Kit.Warn("no vanilla valuable to clone yet, will retry"); return; }

            if (_holder == null)
            {
                _holder = new GameObject("LimbLoss_Holder");
                _holder.SetActive(false);
                _holder.hideFlags = HideFlags.HideAndDontSave;
                Object.DontDestroyOnLoad(_holder);
            }
            if (_template != null) Object.Destroy(_template);
            _template = null;

            GameObject tpl = Object.Instantiate(src, _holder.transform);
            tpl.name = "LimbLoss Limb";
            PhotonView pv = tpl.GetComponent<PhotonView>();
            if (pv != null && pv.ViewID != 0) pv.ViewID = 0;

            MakeNotValuable(tpl);

            VisualLayer = tpl.layer;
            bool layerSet = false;
            foreach (Renderer r in tpl.GetComponentsInChildren<Renderer>(true))
            {
                if (!(r is MeshRenderer) && !(r is SkinnedMeshRenderer)) continue;
                if (!layerSet) { VisualLayer = r.gameObject.layer; layerSet = true; }
                r.enabled = false;
            }
            foreach (Light l in tpl.GetComponentsInChildren<Light>(true)) l.enabled = false;

            ReplaceColliders(tpl, new Vector3(0.18f, 0.18f, 0.5f));
            tpl.AddComponent<LimbProp>();

            _template = tpl;
            _templateKey = key;
            string comps = "";
            foreach (MonoBehaviour m in tpl.GetComponentsInChildren<MonoBehaviour>(true))
                if (m != null) comps += (comps.Length > 0 ? ", " : "") + m.GetType().Name;
            Kit.Info($"limb template built from vanilla '{src.name}' ({how}, score {score}): {comps}");
            Register();
        }

        private static void MakeNotValuable(GameObject tpl)
        {
            ValuableObject vo = tpl.GetComponent<ValuableObject>();
            PhysAudio audio = vo.audioPreset;
            float pitch = vo.audioPresetPitch;
            Gradient colors = vo.particleColors;
            Object.DestroyImmediate(vo);

            var phys = ScriptableObject.CreateInstance<PhysAttribute>();
            phys.hideFlags = HideFlags.HideAndDontSave;
            phys.mass = LimbMass;
            var durability = ScriptableObject.CreateInstance<Durability>();
            durability.hideFlags = HideFlags.HideAndDontSave;
            durability.fragility = 0f;
            durability.durability = 100f;

            NotValuableObject nv = tpl.GetComponent<NotValuableObject>();
            if (nv == null) nv = tpl.AddComponent<NotValuableObject>();
            nv.physAttributePreset = phys;
            nv.durabilityPreset = durability;
            nv.audioPreset = audio;
            nv.audioPresetPitch = pitch;
            nv.particleColors = colors ?? new Gradient();
            nv.hasHealth = false;
            nv.healthMax = 0;
            nv.healthDestroy = false;

            foreach (PhysGrabObjectImpactDetector det in tpl.GetComponentsInChildren<PhysGrabObjectImpactDetector>(true))
            {
                det.isValuable = false;
                det.destroyDisable = true;
                det.playerHurtDisable = true;      // a flung limb must not cost its owner another limb
                det.canHurtLogic = false;
            }
        }

        /// <summary>One box collider child (unit box sized by scale, like vanilla valuables).</summary>
        private static void ReplaceColliders(GameObject tpl, Vector3 size)
        {
            PhysGrabObjectCollider proto = tpl.GetComponentInChildren<PhysGrabObjectCollider>(true);
            GameObject boxGo = proto.gameObject;
            if (boxGo == tpl)
            {
                boxGo = new GameObject("Limb Collider") { layer = tpl.layer, tag = tpl.tag };
                boxGo.transform.SetParent(tpl.transform, false);
                Object.DestroyImmediate(proto);
            }

            BoxCollider box = boxGo.GetComponent<BoxCollider>();
            if (box == null) box = boxGo.AddComponent<BoxCollider>();
            foreach (Collider c in tpl.GetComponentsInChildren<Collider>(true))
            {
                if (c == null || c == box) continue;
                if (c.isTrigger && c.gameObject != boxGo) continue;
                PhysGrabObjectCollider other = c.GetComponent<PhysGrabObjectCollider>();
                if (other != null && c.gameObject != boxGo) Object.DestroyImmediate(other);
                Object.DestroyImmediate(c);
            }

            boxGo.transform.SetParent(tpl.transform, false);
            boxGo.transform.localPosition = Vector3.zero;
            boxGo.transform.localRotation = Quaternion.identity;
            boxGo.transform.localScale = size;
            boxGo.SetActive(true);
            box.center = Vector3.zero;
            box.size = Vector3.one;
            box.isTrigger = false;
            box.enabled = true;
            if (boxGo.GetComponent<PhysGrabObjectCollider>() == null) boxGo.AddComponent<PhysGrabObjectCollider>();

            PhysGrabObject body = tpl.GetComponent<PhysGrabObject>();
            var strays = new List<GameObject>();
            foreach (Transform t in tpl.GetComponentsInChildren<Transform>(true))
            {
                string n = t.name.ToLowerInvariant();
                if (t != boxGo.transform && (n.Contains("center of mass") || n.Contains("force grab"))) strays.Add(t.gameObject);
            }
            foreach (GameObject s in strays)
                if (s != null) Object.DestroyImmediate(s);
            body.forceGrabPoint = null;
            if (body.colliders != null && body.colliders.Count > 0) { body.colliders.Clear(); body.colliders.Add(boxGo.transform); }
            foreach (PhysGrabObjectImpactDetector det in tpl.GetComponentsInChildren<PhysGrabObjectImpactDetector>(true))
                if (det.colliderTransforms != null && det.colliderTransforms.Count > 0)
                {
                    det.colliderTransforms.Clear();
                    det.colliderTransforms.Add(boxGo.transform);
                }

            RoomVolumeCheck room = tpl.GetComponent<RoomVolumeCheck>();
            if (room != null) { room.CheckPosition = Vector3.zero; room.currentSize = size; }
            tpl.GetComponent<Rigidbody>().mass = LimbMass;
        }

        private static void Register()
        {
            if (_template == null) return;
            var pool = PhotonNetwork.PrefabPool as MultiplayerPool;
            if (pool == null)
            {
                if (!_warnedPool && SemiFunc.IsMultiplayer()) { _warnedPool = true; Kit.Warn("PhotonNetwork.PrefabPool is not MultiplayerPool"); }
                return;
            }
            if (!pool.ResourceCache.TryGetValue(ResourcePath, out GameObject have) || have != _template)
            {
                pool.ResourceCache[ResourcePath] = _template;
                Kit.Info("limb template registered in the Photon pool as '" + ResourcePath + "'");
            }
        }

        // ------------------------------------------------------------------ host

        internal static void QueueSpawn(int actor, int part, int carried, Vector3 pos, Quaternion rot)
        {
            foreach (LimbProp p in LimbProp.All.ToArray())
                if (!p.doomed && p.actor == actor && p.part == part) Remove(p, "replaced");
            Queue[Key(actor, part)] = new Pending
            {
                actor = actor, part = part, carried = carried, pos = pos, rot = rot, atPose = true,
                due = Time.time + 0.35f      // other clients register the template first
            };
        }

        private static void Reconcile()
        {
            var need = new Dictionary<int, Pending>();
            foreach (KeyValuePair<int, int> s in State.Snapshot())
            {
                int separate = Rules.SeparateObjects(s.Value);
                foreach (int p in Rules.PartList)
                    if ((separate & p) != 0)
                        need[Key(s.Key, p)] = new Pending { actor = s.Key, part = p, carried = p == Rules.Torso ? Rules.Carried(s.Value) : 0 };
            }

            var have = new HashSet<int>();
            foreach (LimbProp prop in LimbProp.All.ToArray())
            {
                if (prop == null || prop.doomed) continue;
                if (prop.actor == 0) { if (Time.time - prop.born > 5f) Remove(prop, "no owner data"); continue; }
                int k = Key(prop.actor, prop.part);
                if (!need.ContainsKey(k) || have.Contains(k)) { Remove(prop, "no longer needed"); continue; }
                if (FellOut(prop)) { Remove(prop, "fell out of the map at " + prop.transform.position); continue; }
                have.Add(k);
            }

            foreach (KeyValuePair<int, Pending> n in need)
            {
                if (have.Contains(n.Key) || Queue.ContainsKey(n.Key)) continue;
                n.Value.due = Time.time + 1.5f;
                Queue[n.Key] = n.Value;
                Kit.Info($"limb object missing: {Rules.Name(n.Value.part)} of actor {n.Value.actor}, respawning next to the owner");
            }

            var done = new List<int>();
            foreach (KeyValuePair<int, Pending> q in Queue)
            {
                if (!need.ContainsKey(q.Key) || have.Contains(q.Key)) { done.Add(q.Key); continue; }
                if (Time.time < q.Value.due || _template == null) continue;
                Spawn(q.Value);
                done.Add(q.Key);
            }
            foreach (int k in done) Queue.Remove(k);
        }

        private static bool FellOut(LimbProp prop)
        {
            Vector3 p = prop.transform.position;
            if (p.y < -30f) return true;
            RoomVolumeCheck room = prop.GetComponent<RoomVolumeCheck>();
            PhysGrabObject body = prop.GetComponent<PhysGrabObject>();
            if (room == null || room.CurrentRooms == null || room.CurrentRooms.Count > 0 || (body != null && body.grabbed))
            {
                prop.lastInRoom = Time.time;
                return false;
            }
            return p.y < -3f && Time.time - prop.lastInRoom > 8f;
        }

        private static void Spawn(Pending s)
        {
            try
            {
                Register();
                PlayerAvatar owner = State.Find(s.actor);
                if (owner == null) { Kit.Warn("spawn skipped: no avatar for actor " + s.actor); return; }
                Vector3 feet = PlayerUtil.Pos(owner);
                Vector3 pos = s.pos;
                Quaternion rot = s.rot;
                if (!s.atPose)
                {
                    Vector2 c = UnityEngine.Random.insideUnitCircle.normalized * 0.6f;
                    pos = feet + new Vector3(c.x, 0.9f, c.y);
                    rot = UnityEngine.Random.rotation;
                }

                bool mp = SemiFunc.IsMultiplayer();
                GameObject go = mp
                    ? PhotonNetwork.InstantiateRoomObject(ResourcePath, pos, rot, 0, null)
                    : Object.Instantiate(_template, pos, rot);
                if (go == null) { Kit.Error("limb spawn returned nothing"); return; }
                LimbProp prop = go.GetComponent<LimbProp>();
                if (prop == null) prop = go.AddComponent<LimbProp>();
                prop.actor = s.actor;
                prop.part = s.part;
                prop.carried = s.carried;
                if (mp)
                {
                    PhotonView view = go.GetComponent<PhotonView>();
                    if (view != null) view.RPC(nameof(LimbProp.LimbLossSetupRPC), RpcTarget.OthersBuffered, s.actor, s.part, s.carried);
                    else Kit.Error("limb has no PhotonView: other players can't dress it");
                }
                prop.TryDress();

                if (s.atPose)
                {
                    Vector3 away = pos - feet; away.y = 0f;
                    Vector3 velocity = away.normalized * UnityEngine.Random.Range(1.5f, 3f)
                                       + Vector3.up * UnityEngine.Random.Range(2f, 3.5f)
                                       + UnityEngine.Random.insideUnitSphere;
                    prop.Fling(velocity, UnityEngine.Random.insideUnitSphere * 10f);
                }
                Kit.Info($"spawned {Rules.Name(s.part)} of {State.NameOf(owner)} at {pos.ToString("F2")}" + (s.atPose ? " (flung)" : " (respawn)"));
            }
            catch (Exception e) { Kit.Error("limb spawn failed: " + e); }
        }

        /// <summary>Make holders let go, then destroy a moment later.</summary>
        private static void Remove(LimbProp prop, string why)
        {
            prop.doomed = true;
            Kit.Info($"removing {Rules.Name(prop.part)} object of actor {prop.actor}: {why}");
            Release(prop);
            Doomed.Add(new KeyValuePair<float, GameObject>(Time.time + 0.15f, prop.gameObject));
        }

        private static void Release(LimbProp prop)
        {
            try
            {
                PhysGrabObject body = prop.GetComponent<PhysGrabObject>();
                PhotonView pv = prop.GetComponent<PhotonView>();
                if (body == null || body.playerGrabbing == null) return;
                foreach (PhysGrabber g in body.playerGrabbing.ToArray())
                    if (g != null) g.ReleaseObject(pv != null ? pv.ViewID : 0, 0.3f);
            }
            catch (Exception e) { Kit.Warn("release before destroy failed: " + e.Message); }
        }

        private static void DestroyNow(GameObject go)
        {
            if (go == null) return;
            try
            {
                PhotonView pv = go.GetComponent<PhotonView>();
                if (SemiFunc.IsMultiplayer() && PhotonNetwork.InRoom && pv != null && pv.ViewID != 0) PhotonNetwork.Destroy(go);
                else Object.Destroy(go);
            }
            catch (Exception e)
            {
                Kit.Warn("destroying a limb object failed: " + e.Message);
                Object.Destroy(go);
            }
        }

        /// <summary>Level change: the host removes every limb object.</summary>
        internal static void DestroyAll(string why)
        {
            Queue.Clear();
            if (LevelState.IsHost)
            {
                if (LimbProp.All.Count > 0) Kit.Info($"removing {LimbProp.All.Count} limb object(s): {why}");
                foreach (LimbProp p in LimbProp.All.ToArray())
                {
                    if (p == null) continue;
                    p.doomed = true;
                    Release(p);
                    DestroyNow(p.gameObject);
                }
                foreach (KeyValuePair<float, GameObject> d in Doomed) DestroyNow(d.Value);
            }
            Doomed.Clear();
        }
    }
}
