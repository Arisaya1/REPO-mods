using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using ExitGames.Client.Photon;
using Photon.Pun;
using Photon.Realtime;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.Networking;
using Random = UnityEngine.Random;

namespace PoopMod
{
    // Press a key (hold to repeat) -> fart + a gold nugget worth $5,000 drops out your back.
    // Every poop has a chance to rupture your internals: you leak oil (black decals that vanish after 5 s)
    // and lose 1 HP per second until you find the bandage that spawns somewhere on the map.
    //
    // Networking (no custom RPC views needed):
    //   171 POOP     [actor, pos(3), back(3), fartIndex]   everybody plays the fart, the host spawns the nugget
    //   172 RUPTURE  [actor]                               everybody shows the leak, the host picks a bandage spot
    //   173 BANDAGE  [actor, id, pos(3)]                   everybody builds the same bandage at the same spot
    //   174 PATCHED  [actor, id]                           everybody removes it and stops that player's leak
    [BepInPlugin("com.poopmod.repo", "Poop Mod", "1.0.0")]
    public class PoopPlugin : BaseUnityPlugin
    {
        internal static ManualLogSource Log;
        internal static PoopPlugin I;

        private const byte EvtPoop = 171, EvtRupture = 172, EvtBandage = 173, EvtPatched = 174;
        private const string NuggetPath = "PoopMod/GoldNugget";

        // ---- config ----
        private static ConfigEntry<KeyCode> cfgKey;
        private static ConfigEntry<float> cfgHoldDelay, cfgIntervalMin, cfgInterval, cfgRupture, cfgLeakInterval, cfgToughness, cfgScale, cfgVolume, cfgBandMin, cfgBandMax, cfgToss;
        private static ConfigEntry<int> cfgValue, cfgLeakDmg, cfgPoopLeakDmg;
        private static ConfigEntry<float> cfgNuggetChance;
        private static ConfigEntry<bool> cfgCanKill, cfgHint;

        // ---- audio ----
        private static readonly AudioClip[] FartFiles = new AudioClip[3];   // dry, meme, boo
        private static readonly string[] FartNames = { "dry-fart.ogg", "fart-meme-sound.ogg", "boo-fart.ogg" };
        private static readonly float[] FartWeights = { 0.40f, 0.45f, 0.15f };
        private static AudioClip sFart, sPlop, sClink, sRupture, sDrip, sZap, sBeep, sPatch;

        // ---- state ----
        private static float _nextPoop;
        private static float _nextTemplateTry;
        private static GameObject _holder, _template;
        private static bool _warnedPool, _warnedTemplate;
        private static int _levelKey = int.MinValue;
        private static int _nextBandageId = 1;
        private static string _toast = ""; private static float _toastUntil;
        private static float _nextErrLog;

        private class Leak { public float nextDecal, nextDrip, nextTick = 1f; }
        private class Bandage { public int id, actor; public GameObject go; public Light light; public Vector3 pos; public float beep = 0.5f; }
        private class Decal { public GameObject go; public SpriteRenderer sr; public float born, life, alpha; }

        private static readonly Dictionary<int, Leak> Leaks = new Dictionary<int, Leak>();
        private static readonly List<Bandage> Bandages = new List<Bandage>();
        private static readonly List<Decal> Decals = new List<Decal>();
        private static Sprite[] _blobs;
        private const int MaxDecals = 160;

        // =====================================================================================
        // lifecycle
        // =====================================================================================
        private void Awake()
        {
            I = this; Log = Logger;

            cfgKey = Config.Bind("Poop", "PoopKey", KeyCode.P, "Hold this key to poop. Rebind if it clashes with something.");
            cfgHoldDelay = Config.Bind("Poop", "HoldDelay", 0.25f, "Tap = one poop. Keep holding longer than this (seconds) and it starts streaming.");
            cfgInterval = Config.Bind("Poop", "StreamIntervalStart", 0.35f, "Seconds between poops when a hold starts streaming.");
            cfgIntervalMin = Config.Bind("Poop", "StreamIntervalMin", 0.12f, "Fastest seconds between poops after holding for ~2 seconds.");
            cfgValue = Config.Bind("Poop", "NuggetValue", 5000, "Sell value of each gold nugget in dollars.");
            cfgNuggetChance = Config.Bind("Poop", "NuggetChance", 0.15f, "Chance (0-1) that a poop actually produces a gold nugget. Most are just farts.");
            cfgPoopLeakDmg = Config.Bind("Rupture", "PoopWhileLeakingDamage", 20, "Damage you take every time you poop while you are leaking oil.");
            cfgScale = Config.Bind("Poop", "NuggetScale", 1f, "Size multiplier for the gold nugget.");
            cfgToughness = Config.Bind("Poop", "NuggetFragility", 0.15f, "Multiplier on the fragility of nuggets (1 = like the vanilla valuable it is built from, lower = tougher).");
            cfgToss = Config.Bind("Poop", "NuggetToss", 1.4f, "How hard the nugget is kicked out backwards.");
            cfgVolume = Config.Bind("Audio", "Volume", 1f, "Volume multiplier for all poop mod sounds.");
            cfgRupture = Config.Bind("Rupture", "RuptureChance", 1f / 3f, "Chance per poop to rupture your internals (0-1).");
            cfgLeakDmg = Config.Bind("Rupture", "LeakDamage", 1, "Health lost per leak tick.");
            cfgLeakInterval = Config.Bind("Rupture", "LeakInterval", 1f, "Seconds between leak ticks.");
            cfgCanKill = Config.Bind("Rupture", "LeakCanKill", true, "If false the leak never takes you below 1 HP.");
            cfgBandMin = Config.Bind("Rupture", "BandageMinDistance", 15f, "Bandage spawns at least this far from you (metres).");
            cfgBandMax = Config.Bind("Rupture", "BandageMaxDistance", 60f, "Bandage spawns at most this far from you (metres).");
            cfgHint = Config.Bind("Rupture", "ShowHint", true, "Show the on-screen leak warning and distance to the bandage.");

            sFart = Synth.Fart(); sPlop = Synth.Plop(); sClink = Synth.Clink(); sRupture = Synth.Rupture();
            sDrip = Synth.Drip(); sZap = Synth.Zap(); sBeep = Synth.Beep(); sPatch = Synth.Patch();
            BuildBlobSprites();

            string dir = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location);
            for (int i = 0; i < FartNames.Length; i++) StartCoroutine(LoadClip(Path.Combine(dir, FartNames[i]), i));

            PhotonNetwork.NetworkingClient.EventReceived += OnPhotonEvent;
            Log.LogInfo("Poop Mod loaded. Hold [" + cfgKey.Value + "] in a level to poop.");
        }

        private void OnDestroy()
        {
            try { PhotonNetwork.NetworkingClient.EventReceived -= OnPhotonEvent; } catch { }
        }

        private IEnumerator LoadClip(string path, int index)
        {
            if (!File.Exists(path)) { Log.LogWarning("[Poop] missing sound file " + path + " (synth fallback will be used)"); yield break; }
            float t0 = Time.realtimeSinceStartup;
            using (var req = UnityWebRequestMultimedia.GetAudioClip(new Uri(path).AbsoluteUri, AudioType.OGGVORBIS))
            {
                yield return req.SendWebRequest();
                if (req.result != UnityWebRequest.Result.Success) { Log.LogWarning("[Poop] could not load " + path + ": " + req.error); yield break; }
                var clip = DownloadHandlerAudioClip.GetContent(req);
                if (clip == null) { Log.LogWarning("[Poop] clip was null for " + path); yield break; }
                clip.name = Path.GetFileNameWithoutExtension(path);
                FartFiles[index] = clip;
                Log.LogInfo("[Poop] loaded " + clip.name + " (" + clip.length.ToString("0.00") + "s) in " + ((Time.realtimeSinceStartup - t0) * 1000f).ToString("0") + " ms");
            }
        }

        private void Update()
        {
            try
            {
                int key = LevelGenerator.Instance != null ? LevelGenerator.Instance.GetInstanceID() : 0;
                if (key != _levelKey) { _levelKey = key; ClearAll(); }

                if (Time.time >= _nextTemplateTry)
                {
                    _nextTemplateTry = Time.time + 2f;
                    if (_template == null && LevelGenerator.Instance != null && LevelGenerator.Instance.Generated) TryBuildTemplate();
                    EnsureRegistered();
                }

                LocalInput();
                UpdateLeaks(Time.deltaTime);
                UpdateBandages(Time.deltaTime);
                UpdateDecals();
            }
            catch (Exception e)
            {
                if (Time.time >= _nextErrLog) { _nextErrLog = Time.time + 5f; Log.LogError("[Poop] Update error: " + e); }
            }
        }

        // =====================================================================================
        // helpers
        // =====================================================================================
        private static bool Playable()
        {
            var lg = LevelGenerator.Instance;
            if (lg == null || !lg.Generated) return false;
            if (!SemiFunc.RunIsLevel()) return false;
            var gd = GameDirector.instance;
            return gd != null && gd.currentState == GameDirector.gameState.Main;
        }

        private static int LocalActor()
        {
            if (SemiFunc.IsMultiplayer() && PhotonNetwork.LocalPlayer != null) return PhotonNetwork.LocalPlayer.ActorNumber;
            return 1;
        }

        private static PlayerAvatar FindAvatar(int actor)
        {
            if (!SemiFunc.IsMultiplayer()) return PlayerAvatar.instance;
            var list = GameDirector.instance != null ? GameDirector.instance.PlayerList : null;
            if (list == null) return null;
            foreach (var p in list)
                if (p != null && p.photonView != null && p.photonView.OwnerActorNr == actor) return p;
            return null;
        }

        private static Vector3 CamPos()
        {
            var cam = SemiFunc.MainCamera();
            if (cam != null) return cam.transform.position;
            return PlayerAvatar.instance != null ? PlayerAvatar.instance.transform.position : Vector3.zero;
        }

        // approx. body centre of a player (used for sounds / decals)
        private static Vector3 BodyPos(PlayerAvatar av)
        {
            if (av == PlayerAvatar.instance) return CamPos() + Vector3.down * 0.5f;
            return av.transform.position + Vector3.up * 0.3f;
        }

        private static bool GroundRay(Vector3 origin, float dist, out RaycastHit best)
        {
            best = default;
            var hits = Physics.RaycastAll(origin, Vector3.down, dist, ~0, QueryTriggerInteraction.Ignore);
            float bd = float.MaxValue; bool found = false;
            foreach (var h in hits)
            {
                if (h.distance <= 0f || h.distance >= bd) continue;
                var c = h.collider;
                if (c.GetComponentInParent<PlayerAvatar>() != null || c.GetComponentInParent<PlayerController>() != null ||
                    c.GetComponentInParent<PhysGrabObject>() != null || c.GetComponentInParent<EnemyParent>() != null) continue;
                bd = h.distance; best = h; found = true;
            }
            return found;
        }

        private static void Play(AudioClip clip, Vector3 pos, float volume, float range, float pitch = 1f)
        {
            if (clip == null) return;
            volume *= cfgVolume.Value;
            try
            {
                float defRange = 20f;
                if (AudioManager.instance != null && AudioManager.instance.AudioDefault != null)
                {
                    var src = AudioManager.instance.AudioDefault.GetComponent<AudioSource>();
                    if (src != null && src.maxDistance > 1f) defRange = src.maxDistance;
                }
                var s = new Sound
                {
                    Sounds = new[] { clip },
                    Type = AudioManager.AudioType.Default,
                    Volume = volume, VolumeRandom = 0f, Pitch = pitch, PitchRandom = 0f,
                    SpatialBlend = 1f, Doppler = 0f, ReverbMix = 1f,
                    FalloffMultiplier = range / defRange,
                    OffscreenVolume = 1f, OffscreenFalloff = 1f,
                    LowPassIgnoreColliders = new List<Collider>()
                };
                s.Play(pos, 1f, 1f, 1f, 1f);
            }
            catch (Exception e)
            {
                Log.LogWarning("[Poop] game Sound failed (" + e.Message + "), using plain AudioSource");
                AudioSource.PlayClipAtPoint(clip, pos, Mathf.Clamp01(volume));
            }
        }

        private static void Toast(string text, float seconds = 3f) { _toast = text; _toastUntil = Time.time + seconds; }

        // =====================================================================================
        // input
        // =====================================================================================
        private static bool _legacyBroken;
        private static Type _kbType, _keyEnum;
        private static PropertyInfo _kbCurrent, _kbItem, _isPressed;

        private static bool KeyHeld(KeyCode k)
        {
            if (!_legacyBroken)
            {
                try { return Input.GetKey(k); }
                catch (Exception e) { _legacyBroken = true; Log.LogWarning("[Poop] legacy Input unavailable (" + e.GetType().Name + "), switching to Input System"); }
            }
            try
            {
                if (_kbType == null)
                {
                    _kbType = Type.GetType("UnityEngine.InputSystem.Keyboard, Unity.InputSystem");
                    _keyEnum = Type.GetType("UnityEngine.InputSystem.Key, Unity.InputSystem");
                    _kbCurrent = _kbType.GetProperty("current", BindingFlags.Public | BindingFlags.Static);
                    _kbItem = _kbType.GetProperty("Item", new[] { _keyEnum });
                    _isPressed = Type.GetType("UnityEngine.InputSystem.Controls.ButtonControl, Unity.InputSystem").GetProperty("isPressed");
                }
                var kb = _kbCurrent.GetValue(null, null);
                if (kb == null) return false;
                var ctrl = _kbItem.GetValue(kb, new[] { Enum.Parse(_keyEnum, k.ToString()) });
                return ctrl != null && (bool)_isPressed.GetValue(ctrl, null);
            }
            catch { return false; }
        }

        private static bool _holding;
        private static float _holdStart, _lastHeld = -10f, _nextBlockLog;
        private static int _streamCount;

        private void LocalInput()
        {
            bool held = KeyHeld(cfgKey.Value);
            float now = Time.unscaledTime;
            if (held) _lastHeld = now;
            // tiny grace so a one-frame input glitch (the game swaps input maps) doesn't cancel a hold
            bool down = held || (now - _lastHeld) < 0.1f;
            if (!down) { _holding = false; return; }

            string blocked = null;
            var me = PlayerAvatar.instance;
            if (!Playable()) blocked = "not in a playable level";
            else if (me == null || me.isDisabled) blocked = "player disabled/dead";
            else if (ChatManager.instance != null && ChatManager.instance.StateIsActive()) blocked = "chat open";
            else if (GameDirector.instance.DisableInput) blocked = "GameDirector.DisableInput";
            if (blocked != null)
            {
                if (held && now >= _nextBlockLog) { _nextBlockLog = now + 1f; Log.LogInfo("[Poop] key held but blocked: " + blocked); }
                return;
            }

            if (!_holding)
            {
                // fresh press: one poop right away
                _holding = true; _holdStart = now; _streamCount = 0;
                _nextPoop = now + Mathf.Max(0.05f, cfgHoldDelay.Value);
                DoPoop(me, false);
                return;
            }
            if (now < _nextPoop) return;

            // holding: stream, speeding up the longer you hold
            float k = Mathf.Clamp01((now - _holdStart) / 2f);
            float interval = Mathf.Lerp(Mathf.Max(0.05f, cfgInterval.Value), Mathf.Max(0.05f, cfgIntervalMin.Value), k);
            _nextPoop = now + interval;
            _streamCount++;
            if (_streamCount == 1) Log.LogInfo("[Poop] hold detected - streaming");
            DoPoop(me, true);
        }

        private void DoPoop(PlayerAvatar me, bool stream)
        {
            var cam = SemiFunc.MainCamera();
            Vector3 camPos = CamPos();
            Vector3 fwd = cam != null ? cam.transform.forward : me.transform.forward;
            fwd.y = 0f;
            if (fwd.sqrMagnitude < 0.001f) fwd = me.transform.forward;
            fwd.Normalize();
            Vector3 back = -fwd;

            float floorY = camPos.y - 1.4f;
            RaycastHit hit;
            if (GroundRay(camPos, 4f, out hit)) floorY = hit.point.y;
            float bottom = me.isCrouching || me.isCrawling ? 0.3f : 0.55f;
            Vector3 pos = new Vector3(camPos.x, floorY + bottom, camPos.z) + back * 0.32f;

            int idx = PickFart(stream);
            bool leaking = Leaks.ContainsKey(LocalActor());
            bool nugget = Random.value < cfgNuggetChance.Value;
            Broadcast(EvtPoop, new object[] { LocalActor(), pos.x, pos.y, pos.z, back.x, back.y, back.z, idx, nugget });
            if (leaking)
            {
                // straining with a ruptured chassis hurts
                HurtLocal(Mathf.Max(1, cfgPoopLeakDmg.Value));
                Toast("Ouch! Pooping while leaking hurts!", 1.5f);
            }

            if (!leaking && Random.value < cfgRupture.Value)
            {
                Log.LogInfo("[Poop] rupture roll hit - leaking oil");
                Broadcast(EvtRupture, new object[] { LocalActor() });
            }
        }

        private static int PickFart(bool stream)
        {
            if (stream && FartFiles[0] != null) return Random.value < 0.75f || FartFiles[1] == null ? 0 : 1; // short clips only while streaming
            float total = 0f;
            for (int i = 0; i < 3; i++) if (FartFiles[i] != null) total += FartWeights[i];
            if (total <= 0f) return 3; // synth fallback
            float r = Random.value * total;
            for (int i = 0; i < 3; i++)
            {
                if (FartFiles[i] == null) continue;
                r -= FartWeights[i];
                if (r <= 0f) return i;
            }
            return 3;
        }

        // =====================================================================================
        // networking
        // =====================================================================================
        private static void Broadcast(byte code, object[] data)
        {
            try { Handle(code, data); } catch (Exception e) { Log.LogError("[Poop] local handle " + code + ": " + e); }
            if (SemiFunc.IsMultiplayer() && PhotonNetwork.InRoom)
            {
                PhotonNetwork.RaiseEvent(code, data, new RaiseEventOptions { Receivers = ReceiverGroup.Others }, SendOptions.SendReliable);
            }
        }

        private static void OnPhotonEvent(EventData e)
        {
            if (e.Code < EvtPoop || e.Code > EvtPatched) return;
            var d = e.CustomData as object[];
            if (d == null) return;
            try { Handle(e.Code, d); } catch (Exception ex) { Log.LogError("[Poop] event " + e.Code + ": " + ex); }
        }

        private static float F(object o) { return Convert.ToSingle(o); }
        private static int N(object o) { return Convert.ToInt32(o); }

        private static void Handle(byte code, object[] d)
        {
            switch (code)
            {
                case EvtPoop:
                    OnPoop(N(d[0]), new Vector3(F(d[1]), F(d[2]), F(d[3])), new Vector3(F(d[4]), F(d[5]), F(d[6])), N(d[7]), d.Length > 8 && Convert.ToBoolean(d[8]));
                    break;
                case EvtRupture:
                    OnRupture(N(d[0]));
                    break;
                case EvtBandage:
                    OnBandage(N(d[0]), N(d[1]), new Vector3(F(d[2]), F(d[3]), F(d[4])));
                    break;
                case EvtPatched:
                    OnPatched(N(d[0]), N(d[1]));
                    break;
            }
        }

        // =====================================================================================
        // poop
        // =====================================================================================
        private static void OnPoop(int actor, Vector3 pos, Vector3 back, int fartIdx, bool nugget)
        {
            AudioClip fart = (fartIdx >= 0 && fartIdx < 3 && FartFiles[fartIdx] != null) ? FartFiles[fartIdx] : sFart;
            Play(fart, pos, 1.15f, 32f, Random.Range(0.92f, 1.08f));
            I.StartCoroutine(I.PoopSfxRoutine(pos));
            if (nugget && SemiFunc.IsMasterClientOrSingleplayer()) SpawnNugget(pos, back);
        }

        private IEnumerator PoopSfxRoutine(Vector3 pos)
        {
            yield return new WaitForSeconds(0.18f);
            Play(sPlop, pos, 0.9f, 18f, Random.Range(0.85f, 1.1f));
            yield return new WaitForSeconds(0.45f);
            Play(sClink, pos + Vector3.down * 0.4f, 0.55f, 16f, Random.Range(0.9f, 1.15f));
        }

        private static void SpawnNugget(Vector3 pos, Vector3 back)
        {
            if (_template == null)
            {
                if (!_warnedTemplate) { _warnedTemplate = true; Log.LogWarning("[Poop] nugget template is not built yet - no nugget this time"); }
                return;
            }
            EnsureRegistered();
            GameObject go = null;
            try
            {
                Quaternion rot = Random.rotation;
                if (SemiFunc.IsMultiplayer()) go = PhotonNetwork.InstantiateRoomObject(NuggetPath, pos, rot, 0, null);
                else go = UnityEngine.Object.Instantiate(_template, pos, rot);
            }
            catch (Exception e) { Log.LogError("[Poop] nugget spawn failed: " + e); }
            if (go == null) return;
            var vo = go.GetComponent<ValuableObject>();
            if (vo != null) vo.dollarValueOverride = cfgValue.Value;
            Log.LogInfo("[Poop] spawned nugget at " + pos);
            I.StartCoroutine(I.NuggetPost(go, back));
        }

        private IEnumerator NuggetPost(GameObject go, Vector3 back)
        {
            yield return new WaitForSeconds(0.3f);
            if (go == null) yield break;
            var vo = go.GetComponent<ValuableObject>();
            if (vo != null && _valueLogs++ < 3) Log.LogInfo("[Poop] nugget value is now $" + vo.dollarValueCurrent);
            var rb = go.GetComponent<Rigidbody>();
            if (rb != null && !rb.isKinematic)
                rb.AddForce(back * cfgToss.Value + Vector3.up * 1.1f + Random.insideUnitSphere * 0.25f, ForceMode.VelocityChange);
        }
        private static int _valueLogs;

        // =====================================================================================
        // gold nugget template (a cloned vanilla valuable with a nugget mesh)
        // =====================================================================================
        private static void EnsureRegistered()
        {
            if (_template == null) return;
            var pool = PhotonNetwork.PrefabPool as MultiplayerPool;
            if (pool == null)
            {
                if (!_warnedPool)
                {
                    _warnedPool = true;
                    Log.LogWarning("[Poop] PhotonNetwork.PrefabPool is " + (PhotonNetwork.PrefabPool == null ? "null" : PhotonNetwork.PrefabPool.GetType().Name) + " - will retry");
                }
                return;
            }
            GameObject existing;
            if (!pool.ResourceCache.TryGetValue(NuggetPath, out existing) || existing == null)
            {
                pool.ResourceCache[NuggetPath] = _template;
                Log.LogInfo("[Poop] nugget registered with the Photon prefab pool as '" + NuggetPath + "'");
            }
        }

        private static void TryBuildTemplate()
        {
            GameObject src = null; string how = ""; int best = int.MaxValue;

            Action<GameObject, string> consider = (p, h) =>
            {
                if (p == null || p.GetComponent<ValuableObject>() == null || p.GetComponent<PhotonView>() == null) return;
                if (p.name.IndexOf("Gold Nugget", StringComparison.OrdinalIgnoreCase) >= 0) return;
                int comps = p.GetComponentsInChildren<Component>(true).Length;
                if (comps < best) { best = comps; src = p; how = h; }
            };

            var vd = ValuableDirector.instance;
            if (vd != null)
            {
                foreach (var list in new[] { vd.tinyValuables, vd.smallValuables })
                {
                    if (list == null) continue;
                    foreach (var pr in list)
                    {
                        try { if (pr != null && pr.IsValid()) consider(pr.Prefab, "director list"); } catch { }
                    }
                }
            }
            if (src == null)
            {
                foreach (var vo in Resources.FindObjectsOfTypeAll<ValuableObject>())
                    if (vo != null && !vo.gameObject.scene.IsValid() && vo.transform.parent == null) consider(vo.gameObject, "loaded prefab asset");
            }
            if (src == null)
            {
                foreach (var vo in UnityEngine.Object.FindObjectsByType<ValuableObject>(FindObjectsSortMode.None))
                    if (vo != null && vo.transform.parent == null) consider(vo.gameObject, "live scene valuable");
            }
            if (src == null) { Log.LogInfo("[Poop] no vanilla valuable to clone yet, will retry"); return; }

            try
            {
                if (_holder == null)
                {
                    _holder = new GameObject("PoopMod_Holder");
                    _holder.SetActive(false);
                    _holder.hideFlags = HideFlags.HideAndDontSave;
                    UnityEngine.Object.DontDestroyOnLoad(_holder);
                }
                var tpl = UnityEngine.Object.Instantiate(src, _holder.transform);
                tpl.name = "Gold Nugget";
                var pv = tpl.GetComponent<PhotonView>();
                if (pv != null && pv.ViewID != 0) pv.ViewID = 0;

                CustomiseNugget(tpl);
                _template = tpl;
                Log.LogInfo("[Poop] nugget template built from vanilla '" + src.name + "' (" + how + ", " + best + " components)");
                EnsureRegistered();
            }
            catch (Exception e)
            {
                Log.LogError("[Poop] building the nugget template failed: " + e);
            }
        }

        private static void CustomiseNugget(GameObject tpl)
        {
            var root = tpl.transform;
            // original footprint (root-local) so the nugget matches the vanilla colliders
            bool have = false; Bounds b = new Bounds(Vector3.up * 0.1f, Vector3.one * 0.15f);
            foreach (var mf in tpl.GetComponentsInChildren<MeshFilter>(true))
            {
                if (mf.sharedMesh == null) continue;
                var mb = mf.sharedMesh.bounds;
                for (int i = 0; i < 8; i++)
                {
                    Vector3 c = mb.center + Vector3.Scale(mb.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                    Vector3 p = root.InverseTransformPoint(mf.transform.TransformPoint(c));
                    if (!have) { b = new Bounds(p, Vector3.zero); have = true; } else b.Encapsulate(p);
                }
            }
            float scale = Mathf.Max(0.0001f, root.lossyScale.x);
            float maxExt = Mathf.Max(b.extents.x, Mathf.Max(b.extents.y, b.extents.z)) * scale;
            float worldR = Mathf.Clamp(maxExt * 0.85f, 0.06f, 0.14f) * Mathf.Max(0.2f, cfgScale.Value);
            float r = worldR / scale;
            Vector3 radii = new Vector3(r, r * 0.78f, r * 0.92f);

            MeshFilter target = null; MeshRenderer targetR = null;
            foreach (var mf in tpl.GetComponentsInChildren<MeshFilter>(true))
            {
                var mr = mf.GetComponent<MeshRenderer>();
                if (mr != null && mf.sharedMesh != null) { target = mf; targetR = mr; break; }
            }
            Material baseMat = targetR != null && targetR.sharedMaterial != null ? targetR.sharedMaterial : null;
            Material gold = MakeGold(baseMat);

            if (target == null)
            {
                var child = new GameObject("NuggetVisual");
                child.transform.SetParent(root, false);
                target = child.AddComponent<MeshFilter>();
                targetR = child.AddComponent<MeshRenderer>();
            }
            Matrix4x4 rootToMesh = (root.worldToLocalMatrix * target.transform.localToWorldMatrix).inverse;
            target.sharedMesh = BuildNuggetMesh(b.center, radii, rootToMesh);
            targetR.sharedMaterials = new[] { gold };
            targetR.enabled = true;
            foreach (var rend in tpl.GetComponentsInChildren<Renderer>(true))
                if (rend != targetR) rend.enabled = false;

            // value: preset is a public (serialised) field so every client gets it; override is set on spawn too
            var vo = tpl.GetComponent<ValuableObject>();
            var vp = ScriptableObject.CreateInstance<Value>();
            Log.LogInfo("[Poop] vanilla value preset was " + (vo.valuePreset != null ? vo.valuePreset.valueMin + ".." + vo.valuePreset.valueMax : "null"));
            vp.valueMin = vp.valueMax = cfgValue.Value;
            vp.hideFlags = HideFlags.HideAndDontSave;
            vo.valuePreset = vp;
            vo.dollarValueOverride = cfgValue.Value;

            // tougher than the source valuable so a nugget survives being kicked around
            if (vo.durabilityPreset != null)
            {
                var dp = UnityEngine.Object.Instantiate(vo.durabilityPreset);
                Log.LogInfo("[Poop] vanilla durability preset fragility=" + dp.fragility + " durability=" + dp.durability);
                dp.fragility *= cfgToughness.Value;
                dp.hideFlags = HideFlags.HideAndDontSave;
                vo.durabilityPreset = dp;
            }
            var det = tpl.GetComponent<PhysGrabObjectImpactDetector>();
            if (det != null) det.fragility *= cfgToughness.Value;
        }

        private static Material MakeGold(Material fallbackBase)
        {
            Color gold = new Color(1f, 0.77f, 0.18f);
            var sh = Shader.Find("Standard");
            Material m;
            if (sh != null)
            {
                m = new Material(sh);
                m.color = gold;
                m.SetFloat("_Metallic", 0.55f);
                m.SetFloat("_Glossiness", 0.7f);
                m.EnableKeyword("_EMISSION");
                m.SetColor("_EmissionColor", new Color(0.32f, 0.2f, 0.02f));
            }
            else if (fallbackBase != null)
            {
                Log.LogWarning("[Poop] Standard shader not found, tinting the vanilla material instead");
                m = new Material(fallbackBase);
                if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", gold);
                if (m.HasProperty("_Color")) m.SetColor("_Color", gold);
            }
            else
            {
                m = new Material(Shader.Find("Sprites/Default")); m.color = gold;
            }
            m.name = "PoopMod Gold";
            m.hideFlags = HideFlags.HideAndDontSave;
            return m;
        }

        // lumpy, flat-shaded icosphere (80 faces) with smooth direction-based noise so shared vertices never crack
        private static Mesh BuildNuggetMesh(Vector3 center, Vector3 radii, Matrix4x4 rootToMesh)
        {
            float t = (1f + Mathf.Sqrt(5f)) / 2f;
            Vector3[] v =
            {
                new Vector3(-1, t, 0), new Vector3(1, t, 0), new Vector3(-1, -t, 0), new Vector3(1, -t, 0),
                new Vector3(0, -1, t), new Vector3(0, 1, t), new Vector3(0, -1, -t), new Vector3(0, 1, -t),
                new Vector3(t, 0, -1), new Vector3(t, 0, 1), new Vector3(-t, 0, -1), new Vector3(-t, 0, 1)
            };
            int[] f =
            {
                0,11,5, 0,5,1, 0,1,7, 0,7,10, 0,10,11, 1,5,9, 5,11,4, 11,10,2, 10,7,6, 7,1,8,
                3,9,4, 3,4,2, 3,2,6, 3,6,8, 3,8,9, 4,9,5, 2,4,11, 6,2,10, 8,6,7, 9,8,1
            };
            float seed = Random.Range(0f, 100f);
            Func<Vector3, Vector3> shape = p =>
            {
                Vector3 d = p.normalized;
                float k = 1f + 0.17f * Mathf.Sin(d.x * 4.1f + seed) * Mathf.Cos(d.y * 3.3f + seed * 0.7f)
                             + 0.12f * Mathf.Sin(d.z * 5.3f + d.x * 2.1f + seed * 1.3f)
                             + 0.06f * Mathf.Sin(d.y * 9.1f + d.z * 4f + seed);
                return center + Vector3.Scale(d * k, radii);
            };

            var tris = new List<Vector3>();
            for (int i = 0; i < f.Length; i += 3)
            {
                Vector3 a = v[f[i]], b = v[f[i + 1]], c = v[f[i + 2]];
                Vector3 ab = (a + b) * 0.5f, bc = (b + c) * 0.5f, ca = (c + a) * 0.5f;
                tris.AddRange(new[] { a, ab, ca,  ab, b, bc,  ca, bc, c,  ab, bc, ca });
            }

            var verts = new List<Vector3>(); var idx = new List<int>(); var uvs = new List<Vector2>();
            for (int i = 0; i < tris.Count; i += 3)
            {
                Vector3 a = shape(tris[i]), b = shape(tris[i + 1]), c = shape(tris[i + 2]);
                Vector3 mid = (a + b + c) / 3f;
                if (Vector3.Dot(Vector3.Cross(b - a, c - a), mid - center) > 0f) { var tmp = b; b = c; c = tmp; } // Unity wants clockwise from outside
                int s = verts.Count;
                verts.Add(rootToMesh.MultiplyPoint3x4(a)); verts.Add(rootToMesh.MultiplyPoint3x4(b)); verts.Add(rootToMesh.MultiplyPoint3x4(c));
                uvs.Add(new Vector2(0, 0)); uvs.Add(new Vector2(1, 0)); uvs.Add(new Vector2(0.5f, 1));
                idx.Add(s); idx.Add(s + 1); idx.Add(s + 2);
            }
            var mesh = new Mesh { name = "PoopMod Nugget" };
            mesh.SetVertices(verts); mesh.SetUVs(0, uvs); mesh.SetTriangles(idx, 0);
            mesh.RecalculateNormals(); mesh.RecalculateBounds();
            mesh.hideFlags = HideFlags.HideAndDontSave;
            return mesh;
        }

        // =====================================================================================
        // rupture / oil leak
        // =====================================================================================
        private static void OnRupture(int actor)
        {
            if (Leaks.ContainsKey(actor)) return;
            var av = FindAvatar(actor);
            if (av == null) { Log.LogWarning("[Poop] rupture for unknown actor " + actor); return; }
            Leaks[actor] = new Leak { nextTick = cfgLeakInterval.Value };
            Vector3 body = BodyPos(av);
            Play(sRupture, body, 1.2f, 34f);
            for (int i = 0; i < 12; i++) SpawnDecal(body, 0.7f, 0.5f, 1.0f);
            if (av == PlayerAvatar.instance) { Toast("Your internals ruptured! You are leaking oil - find the bandage!", 5f); }
            Log.LogInfo("[Poop] " + av.playerName + " (actor " + actor + ") ruptured and is leaking oil");

            if (SemiFunc.IsMasterClientOrSingleplayer())
            {
                Vector3 bp;
                if (!PickBandagePos(body, out bp)) bp = body + new Vector3(Random.Range(-4f, 4f), 0f, Random.Range(-4f, 4f));
                Broadcast(EvtBandage, new object[] { actor, _nextBandageId++, bp.x, bp.y, bp.z });
            }
        }

        private static bool PickBandagePos(Vector3 from, out Vector3 result)
        {
            result = from;
            var lg = LevelGenerator.Instance;
            if (lg == null || lg.LevelPathPoints == null || lg.LevelPathPoints.Count == 0) return false;
            NavMeshHit fromHit;
            Vector3 start = NavMesh.SamplePosition(from, out fromHit, 3f, NavMesh.AllAreas) ? fromHit.position : from;

            var cands = new List<Vector3>();
            foreach (var lp in lg.LevelPathPoints)
            {
                if (lp == null || lp.Truck) continue;
                float dist = Vector3.Distance(lp.transform.position, from);
                if (dist >= cfgBandMin.Value && dist <= cfgBandMax.Value) cands.Add(lp.transform.position);
            }
            // shuffle
            for (int i = cands.Count - 1; i > 0; i--) { int j = Random.Range(0, i + 1); var t = cands[i]; cands[i] = cands[j]; cands[j] = t; }

            var path = new NavMeshPath();
            int tries = Mathf.Min(cands.Count, 25);
            for (int i = 0; i < tries; i++)
            {
                NavMeshHit nh;
                if (!NavMesh.SamplePosition(cands[i], out nh, 2f, NavMesh.AllAreas)) continue;
                if (NavMesh.CalculatePath(start, nh.position, NavMesh.AllAreas, path) && path.status == NavMeshPathStatus.PathComplete)
                {
                    result = nh.position; return true;
                }
            }
            if (cands.Count > 0) { result = cands[0]; return true; }
            return false;
        }

        private static void UpdateLeaks(float dt)
        {
            if (Leaks.Count == 0) return;
            List<int> remove = null;
            foreach (var kv in Leaks)
            {
                var L = kv.Value;
                var av = FindAvatar(kv.Key);
                if (av == null || av.isDisabled)
                {
                    if (remove == null) remove = new List<int>();
                    remove.Add(kv.Key); continue;
                }
                bool local = av == PlayerAvatar.instance;
                Vector3 body = BodyPos(av);

                L.nextDecal -= dt;
                while (L.nextDecal <= 0f) { L.nextDecal += 0.22f; SpawnDecal(body, 0.3f, 0.3f, 0.65f); }

                L.nextDrip -= dt;
                if (L.nextDrip <= 0f)
                {
                    L.nextDrip = Random.Range(0.45f, 1.1f);
                    Play(sDrip, body + Vector3.down * 0.6f, 0.5f, 14f, Random.Range(0.8f, 1.25f));
                }

                L.nextTick -= dt;
                if (L.nextTick <= 0f)
                {
                    L.nextTick += Mathf.Max(0.1f, cfgLeakInterval.Value);
                    Play(sZap, body, 0.6f, 14f, Random.Range(0.9f, 1.2f));
                    if (local && Playable()) HurtLocal(Mathf.Max(1, cfgLeakDmg.Value));
                }
            }
            if (remove != null)
                foreach (int a in remove) StopLeak(a, false);
        }

        private static void HurtLocal(int dmg)
        {
            var ph = PlayerAvatar.instance != null ? PlayerAvatar.instance.playerHealth : null;
            if (ph == null) return;
            if (!cfgCanKill.Value && ph.health <= dmg) return;
            ph.invincibleTimer = 0f;
            ph.Hurt(dmg, false, -1, false);
        }

        private static void StopLeak(int actor, bool patched)
        {
            Leaks.Remove(actor);
            for (int i = Bandages.Count - 1; i >= 0; i--)
            {
                if (Bandages[i].actor != actor) continue;
                if (Bandages[i].go != null) UnityEngine.Object.Destroy(Bandages[i].go);
                Bandages.RemoveAt(i);
            }
        }

        // =====================================================================================
        // bandage
        // =====================================================================================
        private static void OnBandage(int actor, int id, Vector3 pos)
        {
            for (int i = Bandages.Count - 1; i >= 0; i--)
                if (Bandages[i].actor == actor) { if (Bandages[i].go != null) UnityEngine.Object.Destroy(Bandages[i].go); Bandages.RemoveAt(i); }

            var go = new GameObject("PoopMod Bandage " + id);
            go.transform.position = pos + Vector3.up * 0.75f;
            Part(go.transform, PrimitiveType.Cube, new Vector3(0, 0, 0), new Vector3(0.5f, 0.05f, 0.17f), new Color(0.95f, 0.78f, 0.58f), 0.35f);
            Part(go.transform, PrimitiveType.Cube, new Vector3(0, 0.03f, 0), new Vector3(0.18f, 0.05f, 0.15f), new Color(0.97f, 0.97f, 0.97f), 0.5f);
            Part(go.transform, PrimitiveType.Cube, new Vector3(0, 0.06f, 0), new Vector3(0.12f, 0.03f, 0.035f), new Color(0.9f, 0.1f, 0.1f), 0.6f);
            Part(go.transform, PrimitiveType.Cube, new Vector3(0, 0.06f, 0), new Vector3(0.035f, 0.03f, 0.12f), new Color(0.9f, 0.1f, 0.1f), 0.6f);
            go.transform.localScale = Vector3.one * 1.3f;
            var lightGo = new GameObject("Glow");
            lightGo.transform.SetParent(go.transform, false);
            var light = lightGo.AddComponent<Light>();
            light.type = LightType.Point; light.color = new Color(0.6f, 1f, 0.75f); light.range = 7f; light.intensity = 2f;
            Bandages.Add(new Bandage { id = id, actor = actor, go = go, light = light, pos = pos });
            Log.LogInfo("[Poop] bandage " + id + " placed at " + pos + " for actor " + actor);
        }

        private static void Part(Transform parent, PrimitiveType type, Vector3 localPos, Vector3 scale, Color color, float emission)
        {
            var p = GameObject.CreatePrimitive(type);
            var col = p.GetComponent<Collider>(); if (col != null) UnityEngine.Object.Destroy(col);
            p.transform.SetParent(parent, false);
            p.transform.localPosition = localPos; p.transform.localScale = scale;
            var rend = p.GetComponent<Renderer>();
            Shader sh = Shader.Find("Standard");
            var m = sh != null ? new Material(sh) : new Material(Shader.Find("Sprites/Default"));
            m.color = color;
            if (sh != null) { m.EnableKeyword("_EMISSION"); m.SetColor("_EmissionColor", color * emission); }
            rend.sharedMaterial = m;
            rend.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }

        private static void UpdateBandages(float dt)
        {
            if (Bandages.Count == 0) return;
            int patchedActor = -1, patchedId = -1;
            int me = LocalActor();
            Vector3 cam = CamPos();
            foreach (var b in Bandages)
            {
                if (b.go == null) continue;
                b.go.transform.Rotate(0f, 80f * dt, 0f, Space.World);
                var p = b.go.transform.position;
                p.y = b.pos.y + 0.75f + 0.12f * Mathf.Sin(Time.time * 2f + b.id);
                b.go.transform.position = p;
                if (b.light != null) b.light.intensity = 1.6f + 1.2f * Mathf.Sin(Time.time * 4f);
                b.beep -= dt;
                if (b.beep <= 0f) { b.beep = 2.2f; Play(sBeep, b.go.transform.position, 0.7f, 28f); }
                if (b.actor == me && Leaks.ContainsKey(me) && Vector3.Distance(cam, b.go.transform.position) < 2.2f)
                { patchedActor = b.actor; patchedId = b.id; }
            }
            if (patchedId >= 0) Broadcast(EvtPatched, new object[] { patchedActor, patchedId });
        }

        private static void OnPatched(int actor, int id)
        {
            var av = FindAvatar(actor);
            Vector3 at = av != null ? BodyPos(av) : Vector3.zero;
            bool had = Leaks.ContainsKey(actor);
            StopLeak(actor, true);
            if (had && av != null)
            {
                Play(sPatch, at, 1f, 24f);
                if (av == PlayerAvatar.instance) Toast("Patched up! No more leaking.", 3f);
                Log.LogInfo("[Poop] actor " + actor + " patched their leak with bandage " + id);
            }
        }

        // =====================================================================================
        // oil decals (black "spray paint" splats that vanish after 5 seconds)
        // =====================================================================================
        private static void BuildBlobSprites()
        {
            _blobs = new Sprite[4];
            for (int s = 0; s < _blobs.Length; s++)
            {
                const int N = 64;
                var rnd = new System.Random(900 + s * 17);
                int count = 5 + rnd.Next(4);
                var cx = new float[count]; var cy = new float[count]; var cr = new float[count];
                for (int i = 0; i < count; i++)
                {
                    cx[i] = 0.3f + (float)rnd.NextDouble() * 0.4f; cy[i] = 0.3f + (float)rnd.NextDouble() * 0.4f;
                    cr[i] = 0.09f + (float)rnd.NextDouble() * 0.14f;
                }
                var px = new Color32[N * N];
                for (int y = 0; y < N; y++)
                    for (int x = 0; x < N; x++)
                    {
                        float u = x / (float)(N - 1), v = y / (float)(N - 1), a = 0f;
                        for (int i = 0; i < count; i++)
                        {
                            float d = Mathf.Sqrt((u - cx[i]) * (u - cx[i]) + (v - cy[i]) * (v - cy[i]));
                            a = Mathf.Max(a, Mathf.Clamp01((cr[i] - d) / (cr[i] * 0.4f)));
                        }
                        px[y * N + x] = new Color32(0, 0, 0, (byte)(a * 255f));
                    }
                var tex = new Texture2D(N, N, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, name = "PoopMod Oil Blob" };
                tex.SetPixels32(px); tex.Apply();
                tex.hideFlags = HideFlags.HideAndDontSave;
                _blobs[s] = Sprite.Create(tex, new Rect(0, 0, N, N), new Vector2(0.5f, 0.5f), N);
                _blobs[s].hideFlags = HideFlags.HideAndDontSave;
            }
        }

        private static void SpawnDecal(Vector3 around, float radius, float minSize, float maxSize)
        {
            if (Decals.Count >= MaxDecals) return;
            Vector2 o = Random.insideUnitCircle * radius;
            Vector3 origin = new Vector3(around.x + o.x, around.y + 0.5f, around.z + o.y);
            RaycastHit hit;
            if (!GroundRay(origin, 5f, out hit) || hit.normal.y < 0.5f) return;

            var go = new GameObject("PoopMod Oil");
            var sr = go.AddComponent<SpriteRenderer>();
            sr.sprite = _blobs[Random.Range(0, _blobs.Length)];
            sr.color = new Color(0f, 0f, 0f, 0f);
            go.transform.position = hit.point + hit.normal * (0.012f + Random.value * 0.006f);
            go.transform.rotation = Quaternion.AngleAxis(Random.Range(0f, 360f), hit.normal) * Quaternion.FromToRotation(Vector3.back, hit.normal);
            go.transform.localScale = Vector3.one * Random.Range(minSize, maxSize);
            Decals.Add(new Decal { go = go, sr = sr, born = Time.time, life = 5f, alpha = Random.Range(0.85f, 0.97f) });
        }

        private static void UpdateDecals()
        {
            for (int i = Decals.Count - 1; i >= 0; i--)
            {
                var d = Decals[i];
                float age = Time.time - d.born;
                if (d.go == null || age >= d.life)
                {
                    if (d.go != null) UnityEngine.Object.Destroy(d.go);
                    Decals.RemoveAt(i); continue;
                }
                float a = d.alpha * Mathf.Clamp01(age / 0.12f) * Mathf.Clamp01((d.life - age) / 1.5f);
                d.sr.color = new Color(0f, 0f, 0f, a);
            }
        }

        private static void ClearAll()
        {
            Leaks.Clear();
            foreach (var b in Bandages) if (b.go != null) UnityEngine.Object.Destroy(b.go);
            Bandages.Clear();
            foreach (var d in Decals) if (d.go != null) UnityEngine.Object.Destroy(d.go);
            Decals.Clear();
            _warnedTemplate = false;
        }

        // =====================================================================================
        // HUD
        // =====================================================================================
        private GUIStyle _style;

        private void OnGUI()
        {
            if (_style == null)
            {
                _style = new GUIStyle(GUI.skin.label) { fontSize = 22, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter };
            }
            float w = Screen.width;
            if (cfgHint.Value && Leaks.ContainsKey(LocalActor()))
            {
                string txt = "OIL LEAK!  Find the bandage";
                foreach (var b in Bandages)
                    if (b.actor == LocalActor() && b.go != null)
                        txt += "   (" + Vector3.Distance(CamPos(), b.pos).ToString("0") + " m)";
                DrawText(new Rect(0, 90, w, 40), txt, new Color(1f, 0.25f, 0.2f, 0.75f + 0.25f * Mathf.Sin(Time.time * 6f)));
            }
            if (Time.time < _toastUntil) DrawText(new Rect(0, 140, w, 40), _toast, new Color(1f, 0.9f, 0.5f, 1f));
        }

        private void DrawText(Rect r, string text, Color c)
        {
            var old = GUI.color;
            GUI.color = new Color(0, 0, 0, c.a);
            GUI.Label(new Rect(r.x + 2, r.y + 2, r.width, r.height), text, _style);
            GUI.color = c;
            GUI.Label(r, text, _style);
            GUI.color = old;
        }
    }
}
