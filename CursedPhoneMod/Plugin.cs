using System;
using System.Collections;
using System.IO;
using System.Reflection;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Networking;
using AudioType = UnityEngine.AudioType;

namespace CursedPhoneMod
{
    /// <summary>
    /// The cursed phone. Built on the game's own phone valuable (the <c>PhoneValuable</c> component), so
    /// grabbing, physics, breaking, extraction and network sync are all vanilla. The mod changes four things:
    ///   1. its value is forced to a huge number (default $30,000),
    ///   2. it is very fragile (weakest vanilla durability preset + an extra break-on-hit rule),
    ///   3. while somebody holds it, a looping sound plays from the phone, loud and with the game's 3D echo,
    ///   4. while somebody holds it, every enemy on the map keeps being sent to the phone's position.
    /// Every client runs the same logic locally on the shared phone object (the "held" state is already
    /// synchronised by the game), so nothing extra needs to go over the network. The enemy lure is host-only.
    /// </summary>
    [BepInPlugin(Guid, "Cursed Phone", "1.0.0")]
    public class CursedPhonePlugin : BaseUnityPlugin
    {
        public const string Guid = "com.owner.cursedphone";

        internal static ManualLogSource Log;

        internal static ConfigEntry<float> DollarValue;
        internal static ConfigEntry<float> Volume;
        internal static ConfigEntry<float> SoundRange;
        internal static ConfigEntry<float> ReverbMix;
        internal static ConfigEntry<float> LureRange;
        internal static ConfigEntry<float> LureInterval;
        internal static ConfigEntry<bool> KeepRingingAfterDrop;
        internal static ConfigEntry<bool> WeakestDurability;
        internal static ConfigEntry<float> ExtraBreakSpeed;

        internal static AudioClip Clip;
        private static string _dir;

        private void Awake()
        {
            Log = Logger;
            _dir = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location);

            DollarValue = Config.Bind("Phone", "DollarValue", 30000f,
                "What the phone is worth, in dollars.");
            WeakestDurability = Config.Bind("Phone", "UseWeakestDurability", true,
                "Give the phone the game's weakest durability preset (Weak+++).");
            ExtraBreakSpeed = Config.Bind("Phone", "ExtraBreakSpeed", 3f,
                "After the phone has been picked up once, any hit harder than this relative speed (m/s) forces a break, on top of the game's own damage rules. 0 turns this off.");

            Volume = Config.Bind("Sound", "Volume", 1f, "Loudness of the looping sound.");
            SoundRange = Config.Bind("Sound", "RangeMetres", 90f, "How far away (m) the sound can still be heard.");
            ReverbMix = Config.Bind("Sound", "ReverbMix", 1.1f,
                "How much of the game's 3D reverb / echo is applied (0 to 1.1).");
            KeepRingingAfterDrop = Config.Bind("Sound", "KeepRingingAfterDrop", false,
                "If true, once picked up the phone never stops ringing, even when dropped.");

            LureRange = Config.Bind("Enemies", "LureRangeMetres", 500f,
                "Enemies within this distance (m) of the phone are sent to it. The default covers the whole map.");
            LureInterval = Config.Bind("Enemies", "LureIntervalSeconds", 2f,
                "How often (s) the lure is repeated while the phone is ringing.");

            StartCoroutine(LoadClip("cb.ogg"));
            new Harmony(Guid).PatchAll();
            Log.LogInfo("Cursed Phone loaded");
        }

        private IEnumerator LoadClip(string file)
        {
            float t0 = Time.realtimeSinceStartup;
            string uri = new Uri(Path.Combine(_dir, file)).AbsoluteUri;
            using (UnityWebRequest req = UnityWebRequestMultimedia.GetAudioClip(uri, AudioType.OGGVORBIS))
            {
                yield return req.SendWebRequest();
                if (req.result != UnityWebRequest.Result.Success)
                {
                    Log.LogError("Failed to load " + file + " (" + uri + "): " + req.error);
                    yield break;
                }

                AudioClip c = DownloadHandlerAudioClip.GetContent(req);
                if (c == null)
                {
                    Log.LogError("Loaded " + file + " but the clip is null (bad OGG?)");
                    yield break;
                }

                c.name = file;
                Clip = c;
                Log.LogInfo("Loaded " + file + ": " + c.length.ToString("0.0") + " s in " +
                            (Time.realtimeSinceStartup - t0).ToString("0.00") + " s");
            }
        }
    }

    // --------------------------------------------------------------------------------------------
    // Harmony patches
    // --------------------------------------------------------------------------------------------

    /// <summary>Every phone valuable that spawns gets the curse component.</summary>
    [HarmonyPatch(typeof(PhoneValuable), "Start")]
    internal static class PhoneStartPatch
    {
        [HarmonyPostfix]
        private static void Postfix(PhoneValuable __instance)
        {
            try
            {
                if (__instance.GetComponent<CursedPhone>() == null)
                    __instance.gameObject.AddComponent<CursedPhone>();
            }
            catch (Exception e)
            {
                CursedPhonePlugin.Log.LogError("PhoneValuable.Start postfix failed: " + e);
            }
        }
    }

    /// <summary>The vanilla phone rings on its own when players or enemies are near; that would stack with our loop.</summary>
    [HarmonyPatch(typeof(PhoneValuable), "PhoneRing")]
    internal static class PhoneRingPatch
    {
        [HarmonyPrefix]
        private static bool Prefix()
        {
            return false;
        }
    }

    /// <summary>The value is rolled by the host and sent to everyone; force our number on both paths.</summary>
    [HarmonyPatch(typeof(ValuableObject), "DollarValueSetLogic")]
    internal static class ValueLogicPatch
    {
        [HarmonyPostfix]
        private static void Postfix(ValuableObject __instance) => CursedPhone.ForceValue(__instance);
    }

    [HarmonyPatch(typeof(ValuableObject), "DollarValueSetRPC")]
    internal static class ValueRpcPatch
    {
        [HarmonyPostfix]
        private static void Postfix(ValuableObject __instance) => CursedPhone.ForceValue(__instance);
    }

    // --------------------------------------------------------------------------------------------
    // The curse itself
    // --------------------------------------------------------------------------------------------

    internal class CursedPhone : MonoBehaviour
    {
        private PhysGrabObject _pgo;
        private ValuableObject _valuable;
        private PhysGrabObjectImpactDetector _impact;

        private AudioSource _source;
        private float _nextStartTry;
        private float _nextLure;
        private int _lureCount;
        private bool _ringing;
        private bool _everHeld;
        private float _born;
        private float _nextFragilityApply;
        private float _lastBreak = -10f;
        private bool _loggedPreset;

        private static Durability _weakPreset;
        private static bool _weakSearched;

        private void Start()
        {
            _born = Time.time;
            _pgo = GetComponent<PhysGrabObject>() ?? GetComponentInParent<PhysGrabObject>();
            _valuable = GetComponent<ValuableObject>() ?? GetComponentInParent<ValuableObject>();
            _impact = GetComponent<PhysGrabObjectImpactDetector>() ?? GetComponentInParent<PhysGrabObjectImpactDetector>();

            CursedPhonePlugin.Log.LogInfo("Phone armed: '" + gameObject.name + "' pgo=" + (_pgo != null) +
                                          " valuable=" + (_valuable != null) + " impact=" + (_impact != null) +
                                          " host=" + SemiFunc.IsMasterClientOrSingleplayer());

            ForceValue(_valuable);
            ApplyFragility();
        }

        internal static void ForceValue(ValuableObject v)
        {
            if (v == null || v.GetComponent<PhoneValuable>() == null)
                return;

            float value = CursedPhonePlugin.DollarValue.Value;
            float before = v.dollarValueOriginal;
            v.dollarValueOverride = Mathf.RoundToInt(value);
            v.dollarValueOriginal = value;
            v.dollarValueCurrent = value;
            v.dollarValueSet = true;
            CursedPhonePlugin.Log.LogInfo("Phone value forced: " + before.ToString("0") + " -> " + value.ToString("0"));
        }

        private static Durability FindWeakPreset()
        {
            if (_weakSearched)
                return _weakPreset;
            _weakSearched = true;

            Durability[] all = Resources.FindObjectsOfTypeAll<Durability>();
            string[] order = { "Durability Weak+++", "Durability Weak++", "Durability Weak+", "Durability Weak" };
            foreach (string wanted in order)
            {
                foreach (Durability d in all)
                {
                    if (d != null && d.name == wanted)
                    {
                        _weakPreset = d;
                        CursedPhonePlugin.Log.LogInfo("Using durability preset '" + d.name + "' fragility=" + d.fragility +
                                                      " durability=" + d.durability);
                        return _weakPreset;
                    }
                }
            }

            var names = new System.Text.StringBuilder();
            foreach (Durability d in all)
                names.Append(d != null ? d.name : "null").Append("; ");
            CursedPhonePlugin.Log.LogWarning("No 'Durability Weak' preset found. Presets present: " + names);
            return null;
        }

        private void ApplyFragility()
        {
            if (!CursedPhonePlugin.WeakestDurability.Value)
                return;

            Durability weak = FindWeakPreset();
            if (weak == null)
                return;

            if (!_loggedPreset && _impact != null)
            {
                _loggedPreset = true;
                CursedPhonePlugin.Log.LogInfo("Phone durability before: fragility=" + _impact.fragility + " durability=" + _impact.durability +
                                              " preset=" + (_valuable != null && _valuable.durabilityPreset != null ? _valuable.durabilityPreset.name : "none"));
            }

            if (_valuable != null)
                _valuable.durabilityPreset = weak;
            if (_impact != null)
            {
                _impact.fragility = weak.fragility;
                _impact.durability = weak.durability;
            }
        }

        private bool IsHeld()
        {
            if (_pgo == null)
                return false;
            if (_pgo.grabbed)
                return true;
            return _pgo.playerGrabbing != null && _pgo.playerGrabbing.Count > 0;
        }

        private void Update()
        {
            // The game's Awake/Start may write the preset values after we do, so keep re-applying for a few seconds,
            // then now and then.
            if (Time.time >= _nextFragilityApply)
            {
                ApplyFragility();
                _nextFragilityApply = Time.time + (Time.time - _born < 5f ? 0.1f : 1f);
            }

            bool held = IsHeld();
            if (held && !_everHeld)
            {
                _everHeld = true;
                CursedPhonePlugin.Log.LogInfo("Phone picked up by '" + HolderName() + "'");
            }

            bool shouldRing = held || (CursedPhonePlugin.KeepRingingAfterDrop.Value && _everHeld);
            if (_pgo != null && _pgo.dead)
                shouldRing = false;

            if (shouldRing != _ringing)
            {
                _ringing = shouldRing;
                _lureCount = 0;
                _nextLure = 0f;
                CursedPhonePlugin.Log.LogInfo(_ringing ? "Phone starts ringing" : "Phone stops ringing");
                if (!_ringing)
                    StopSound();
            }

            if (_ringing)
            {
                KeepSoundPlaying();
                LureEnemies();
            }
        }

        private string HolderName()
        {
            try
            {
                if (_pgo != null && _pgo.lastPlayerGrabbing != null)
                    return _pgo.lastPlayerGrabbing.playerName;
            }
            catch (Exception)
            {
            }

            return "?";
        }

        private void KeepSoundPlaying()
        {
            if (_source != null && _source.isPlaying)
                return;
            if (CursedPhonePlugin.Clip == null || Time.time < _nextStartTry)
                return;

            _nextStartTry = Time.time + 0.25f;
            _source = ModAudio.Play(CursedPhonePlugin.Clip, transform, transform.position,
                CursedPhonePlugin.Volume.Value, CursedPhonePlugin.SoundRange.Value, 1f,
                CursedPhonePlugin.ReverbMix.Value, true);
            if (_source == null)
                CursedPhonePlugin.Log.LogWarning("Phone sound failed to start");
        }

        private void StopSound()
        {
            if (_source != null)
                ModAudio.Stop(_source);
            _source = null;
        }

        private void LureEnemies()
        {
            if (!SemiFunc.IsMasterClientOrSingleplayer() || Time.time < _nextLure)
                return;
            _nextLure = Time.time + Mathf.Max(0.5f, CursedPhonePlugin.LureInterval.Value);

            Vector3 pos = transform.position;
            SemiFunc.EnemyInvestigate(pos, CursedPhonePlugin.LureRange.Value, false);
            _lureCount++;
            if (_lureCount == 1 || _lureCount % 15 == 0)
            {
                int enemies = EnemyDirector.instance != null && EnemyDirector.instance.enemiesSpawned != null
                    ? EnemyDirector.instance.enemiesSpawned.Count
                    : -1;
                CursedPhonePlugin.Log.LogInfo("Lure #" + _lureCount + " at " + pos + " range " + CursedPhonePlugin.LureRange.Value +
                                              " (enemies spawned: " + enemies + ")");
            }
        }

        private void OnCollisionEnter(Collision c)
        {
            float threshold = CursedPhonePlugin.ExtraBreakSpeed.Value;
            if (threshold <= 0f || !_everHeld || _impact == null || _pgo == null || _pgo.dead)
                return;
            if (!SemiFunc.IsMasterClientOrSingleplayer())
                return;
            if (Time.time - _lastBreak < 0.6f)
                return;

            float speed = c.relativeVelocity.magnitude;
            if (speed < threshold)
                return;

            _lastBreak = Time.time;
            Vector3 point = c.contactCount > 0 ? c.GetContact(0).point : transform.position;
            if (speed >= threshold * 2f)
                _impact.BreakHeavy(point, true, 0f);
            else
                _impact.BreakMedium(point, true);
            CursedPhonePlugin.Log.LogInfo("Phone forced break: speed " + speed.ToString("0.0") + " m/s (" +
                                          (speed >= threshold * 2f ? "heavy" : "medium") + ")");
        }

        private void OnDestroy()
        {
            StopSound();
        }
    }
}
