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
using UnityEngine.Networking;
using AudioType = UnityEngine.AudioType;
using Random = UnityEngine.Random;

namespace LoudMouthMod
{
    public enum LoudnessSource { Auto, Recorder, Game, Microphone }
    public enum LevelMetric { Average, Peak }

    /// <summary>
    /// Loud Mouth. The local player's microphone level is read every frame and converted to decibels (dBFS: 0 dB is the
    /// loudest the mic can record, quiet speech is around -35 dB, shouting is around -15 dB and up).
    /// When it crosses the threshold:
    ///   - one of three clips plays from the player (everybody hears it, positional, with the game's echo),
    ///   - oil sprays out across the floor behind the player and fades away after SpillSeconds (default 20 s),
    ///   - the host sends every enemy within AlertRange to the spot (SemiFunc.EnemyInvestigate).
    ///
    /// Networking (no custom RPC view needed):
    ///   181 SPILL  [actor, pos(3), back(3), clipIndex, seed]   everybody plays the clip and sprays the same pattern,
    ///                                                          the host alerts the enemies.
    /// Everyone in the lobby needs the mod, otherwise they simply won't hear or see the spill.
    /// </summary>
    [BepInPlugin(Guid, "Loud Mouth", "1.0.0")]
    public class LoudMouthPlugin : BaseUnityPlugin
    {
        public const string Guid = "com.owner.loudmouth";
        private const byte EvtSpill = 181;

        internal static ManualLogSource Log;
        internal static LoudMouthPlugin I;

        // ---- config ----
        private static ConfigEntry<float> cfgThresholdDb, cfgCooldown;
        private static ConfigEntry<LoudnessSource> cfgSource;
        private static ConfigEntry<LevelMetric> cfgMetric;
        private static ConfigEntry<bool> cfgMeter;
        private static ConfigEntry<float> cfgSpillSeconds, cfgSpillSize, cfgVolume, cfgSoundRange, cfgAlertRange;
        private static ConfigEntry<int> cfgSplats;
        private static readonly ConfigEntry<float>[] cfgGainDb = new ConfigEntry<float>[3];
        private static ConfigEntry<float> cfgMasterGainDb, cfgExplodeChance, cfgExplodeDelay;
        internal static ConfigEntry<float> cfgExplodeSize, cfgLaunchForce, cfgTumbleSeconds;
        internal static ConfigEntry<int> cfgExplodeDamage;

        // ---- audio ----
        private static readonly string[] ClipFiles = { "nuclear-diarrhea.ogg", "echo-fart.ogg", "bike-fart.ogg" };
        private static readonly AudioClip[] Clips = new AudioClip[3];

        // ---- state ----
        private static int _levelKey = int.MinValue;
        private static float _nextAllowed;
        private static float _nextErrLog, _nextNoSourceLog;
        private static float _dbNow = -100f, _recDb = -100f, _gameDb = -100f, _micDb = -100f;
        private static string _srcNow = "none";
        private static int _triggers;

        private class Decal { public GameObject go; public SpriteRenderer sr; public float born, life, alpha; }
        private static readonly List<Decal> Decals = new List<Decal>();
        private static Sprite[] _blobs;
        private const int MaxDecals = 450;

        // =====================================================================================
        // lifecycle
        // =====================================================================================
        private void Awake()
        {
            I = this; Log = Logger;

            cfgThresholdDb = Config.Bind("Loudness", "ThresholdDb", -16f,
                "Mic level (dBFS, 0 = loudest possible, normal speech is about -35, shouting about -15) at which you blow out. Raise it (e.g. -10) to make it harder, lower it (e.g. -22) to make it easier. Use the on-screen meter to find your value.");
            cfgCooldown = Config.Bind("Loudness", "CooldownSeconds", 6f, "Minimum seconds between two blow-outs.");
            cfgSource = Config.Bind("Loudness", "Source", LoudnessSource.Auto,
                "Where the loudness comes from. Every option uses the microphone selected in the game's audio settings. Recorder = the voice chat recorder's level meter. Game = the game's own PlayerVoiceChat.clipLoudness. Microphone = the mod opens the selected microphone itself. Auto = Recorder when the game has voice chat running, otherwise Microphone in singleplayer. (Forcing Microphone in a lobby can fight the voice chat for the device, so only use it if Auto shows no source.)");
            cfgMetric = Config.Bind("Loudness", "Metric", LevelMetric.Average,
                "Average = the recorder's smoothed level (ignores a single click or bump). Peak = its short-term peak (reacts faster, easier to trigger). Only used with the Recorder source.");
            cfgMeter = Config.Bind("Loudness", "ShowMeter", true, "Show a small mic level meter (with the trigger line) at the top left while in a level.");

            cfgSpillSeconds = Config.Bind("Spill", "SpillSeconds", 20f, "How long the oil stays on the floor before it disappears.");
            cfgSpillSize = Config.Bind("Spill", "SpillSize", 1f, "Size multiplier for the oil splats.");
            cfgSplats = Config.Bind("Spill", "SplatCount", 60, "How many oil splats one blow-out sprays (more = bigger spray, costs a little more performance).");

            cfgVolume = Config.Bind("Audio", "Volume", 1.2f, "Volume of the blow-out sound.");
            cfgSoundRange = Config.Bind("Audio", "RangeMetres", 45f, "How far away (m) the sound can still be heard.");
            // the nuclear clip is mastered ~14 dB hotter than the other two (it clips at 0 dB), so it starts turned down
            cfgGainDb[0] = Config.Bind("Audio", "NuclearDiarrheaGainDb", -14f, "Gain in dB for the nuclear-diarrhea clip (negative = quieter). It is recorded far louder than the others.");
            cfgGainDb[1] = Config.Bind("Audio", "EchoFartGainDb", 0f, "Gain in dB for the echo-fart clip.");
            cfgGainDb[2] = Config.Bind("Audio", "BikeFartGainDb", 0f, "Gain in dB for the bike-fart clip.");

            cfgMasterGainDb = Config.Bind("Audio", "MasterGainDb", -5f, "Extra gain in dB applied to every blow-out sound on top of the per-clip gains (negative = quieter).");

            cfgExplodeChance = Config.Bind("Explosion", "ExplodeChance", 0.1f, "Chance (0-1) that a blow-out also makes you explode. 0.1 = 1 in 10, 0 = never.");
            cfgExplodeDelay = Config.Bind("Explosion", "ExplodeDelaySeconds", 0.8f, "Seconds between the sound starting and the explosion.");
            cfgExplodeSize = Config.Bind("Explosion", "ExplosionSize", 1.5f, "Size of the explosion effect (vanilla grenades are roughly 1 to 3).");
            cfgExplodeDamage = Config.Bind("Explosion", "ExplosionDamage", 30, "Health you lose when you explode. It can never kill you: it is cut down so you always keep at least 1 HP. 0 = no damage.");
            cfgLaunchForce = Config.Bind("Explosion", "LaunchForce", 14f, "How hard the explosion throws you (upwards, and a bit backwards). 0 = no launch. Tune this if you fly too far or not at all.");
            cfgTumbleSeconds = Config.Bind("Explosion", "TumbleSeconds", 2.5f, "How long you stay ragdolled (and protected from damage) after exploding.");

            cfgAlertRange = Config.Bind("Enemies", "AlertRangeMetres", 40f, "Enemies within this distance (m) of you come to investigate when you blow out.");

            BuildBlobSprites();

            string dir = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location);
            for (int i = 0; i < ClipFiles.Length; i++) StartCoroutine(LoadClip(Path.Combine(dir, ClipFiles[i]), i));

            PhotonNetwork.NetworkingClient.EventReceived += OnPhotonEvent;
            Log.LogInfo("Loud Mouth loaded. Threshold " + cfgThresholdDb.Value.ToString("0.0") + " dB, spill " + cfgSpillSeconds.Value.ToString("0") + " s.");
        }

        private void OnDestroy()
        {
            try { PhotonNetwork.NetworkingClient.EventReceived -= OnPhotonEvent; } catch { }
            OwnMic.Stop();
        }

        private void OnApplicationQuit()
        {
            OwnMic.Stop();
        }

        private IEnumerator LoadClip(string path, int index)
        {
            if (!File.Exists(path)) { Log.LogWarning("[LoudMouth] missing sound file " + path); yield break; }
            float t0 = Time.realtimeSinceStartup;
            using (var req = UnityWebRequestMultimedia.GetAudioClip(new Uri(path).AbsoluteUri, AudioType.OGGVORBIS))
            {
                yield return req.SendWebRequest();
                if (req.result != UnityWebRequest.Result.Success) { Log.LogWarning("[LoudMouth] could not load " + path + ": " + req.error); yield break; }
                var clip = DownloadHandlerAudioClip.GetContent(req);
                if (clip == null) { Log.LogWarning("[LoudMouth] clip was null for " + path); yield break; }
                clip.name = Path.GetFileNameWithoutExtension(path);
                Clips[index] = clip;
                Log.LogInfo("[LoudMouth] loaded " + clip.name + " (" + clip.length.ToString("0.00") + "s) in " + ((Time.realtimeSinceStartup - t0) * 1000f).ToString("0") + " ms");
            }
        }

        private void Update()
        {
            try
            {
                int key = LevelGenerator.Instance != null ? LevelGenerator.Instance.GetInstanceID() : 0;
                if (key != _levelKey) { _levelKey = key; ClearDecals(); }

                MeasureAndTrigger();
                UpdateDecals();
            }
            catch (Exception e)
            {
                if (Time.time >= _nextErrLog) { _nextErrLog = Time.time + 5f; Log.LogError("[LoudMouth] Update error: " + e); }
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

        // What the sound is attached to: your own view for the local player, the avatar for everyone else.
        private static Transform FollowTarget(int actor)
        {
            var av = FindAvatar(actor);
            if (av == null) return null;
            if (av == PlayerAvatar.instance)
            {
                var cam = SemiFunc.MainCamera();
                return cam != null ? cam.transform : av.transform;
            }
            return av.transform;
        }

        private static Vector3 CamPos()
        {
            var cam = SemiFunc.MainCamera();
            if (cam != null) return cam.transform.position;
            return PlayerAvatar.instance != null ? PlayerAvatar.instance.transform.position : Vector3.zero;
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

        private static float ToDb(float amp)
        {
            return 20f * Mathf.Log10(Mathf.Max(amp, 0.00001f));
        }

        // =====================================================================================
        // microphone level
        // =====================================================================================
        // Reads both sources every frame so the log / meter can show them, and picks the one the config asks for.
        private static bool ReadLevel()
        {
            var av = PlayerAvatar.instance;
            var vc = av != null && av.voiceChat != null ? av.voiceChat : PlayerVoiceChat.instance;

            bool haveRec = false, haveGame = false, haveMic = false;
            float recAmp = 0f, gameAmp = 0f, micAmp = 0f;

            if (vc != null)
            {
                var rec = vc.recorder;
                var lm = rec != null ? rec.LevelMeter : null;
                if (lm != null)
                {
                    recAmp = cfgMetric.Value == LevelMetric.Peak ? lm.CurrentPeakAmp : lm.CurrentAvgAmp;
                    haveRec = true;
                }
                gameAmp = vc.clipLoudness;
                haveGame = true;
            }

            var src = cfgSource.Value;
            // the mod's own capture of the selected microphone: only opened when it is actually going to be used
            // (Auto only does it in singleplayer: in a lobby the game's voice recorder owns the mic, so we wait for it.)
            bool wantMic = src == LoudnessSource.Microphone || (src == LoudnessSource.Auto && !haveRec && !SemiFunc.IsMultiplayer());
            if (wantMic) haveMic = OwnMic.Read(vc, cfgMetric.Value == LevelMetric.Peak, src == LoudnessSource.Microphone, out micAmp);
            else OwnMic.Stop();

            _recDb = haveRec ? ToDb(recAmp) : -100f;
            _gameDb = haveGame ? ToDb(gameAmp) : -100f;
            _micDb = haveMic ? ToDb(micAmp) : -100f;

            if ((src == LoudnessSource.Recorder || src == LoudnessSource.Auto) && haveRec) { _dbNow = _recDb; _srcNow = "recorder"; return true; }
            if (src == LoudnessSource.Game && haveGame) { _dbNow = _gameDb; _srcNow = "game"; return true; }
            if (wantMic && haveMic) { _dbNow = _micDb; _srcNow = "mic: " + OwnMic.DeviceLabel; return true; }
            return false;
        }

        private void MeasureAndTrigger()
        {
            if (!Playable())
            {
                _dbNow = -100f;
                return;
            }

            if (!ReadLevel())
            {
                _dbNow = -100f; _srcNow = "none";
                if (Time.time >= _nextNoSourceLog)
                {
                    _nextNoSourceLog = Time.time + 15f;
                    Log.LogWarning("[LoudMouth] no microphone level yet (source=" + cfgSource.Value + ", " + OwnMic.Status + ")");
                }
                return;
            }

            var me = PlayerAvatar.instance;
            if (me == null || me.isDisabled) return;

            if (_dbNow >= cfgThresholdDb.Value && Time.time >= _nextAllowed)
                Trigger(me);
        }

        // =====================================================================================
        // the blow-out
        // =====================================================================================
        private void Trigger(PlayerAvatar me)
        {
            _nextAllowed = Time.time + Mathf.Max(0.5f, cfgCooldown.Value);
            _triggers++;

            var cam = SemiFunc.MainCamera();
            Vector3 camPos = CamPos();
            Vector3 fwd = cam != null ? cam.transform.forward : me.transform.forward;
            fwd.y = 0f;
            if (fwd.sqrMagnitude < 0.001f) fwd = me.transform.forward;
            fwd.Normalize();
            Vector3 back = -fwd;

            // spill origin: on the floor under the player
            Vector3 pos = new Vector3(camPos.x, camPos.y - 1.2f, camPos.z);
            RaycastHit hit;
            if (GroundRay(camPos, 4f, out hit)) pos = hit.point;

            int clip = PickClip();
            int seed = Random.Range(1, int.MaxValue);
            bool explode = Random.value < Mathf.Clamp01(cfgExplodeChance.Value);

            Log.LogInfo("[LoudMouth] BLOW-OUT #" + _triggers + (explode ? " (EXPLODES)" : "") + ": " + _dbNow.ToString("0.0") + " dB via " + _srcNow +
                        " (recorder " + _recDb.ToString("0.0") + " dB, game " + _gameDb.ToString("0.0") + " dB, mic " + _micDb.ToString("0.0") + " dB, threshold " +
                        cfgThresholdDb.Value.ToString("0.0") + " dB) clip=" + clip);

            Broadcast(EvtSpill, new object[] { LocalActor(), pos.x, pos.y, pos.z, back.x, back.y, back.z, clip, seed, explode });
        }

        private static int PickClip()
        {
            var have = new List<int>();
            for (int i = 0; i < Clips.Length; i++) if (Clips[i] != null) have.Add(i);
            if (have.Count == 0) return -1;
            return have[Random.Range(0, have.Count)];
        }

        private static void OnSpill(int actor, Vector3 pos, Vector3 back, int clipIdx, int seed, bool explode)
        {
            Vector3 airPos = pos + Vector3.up * 0.5f;

            if (clipIdx >= 0 && clipIdx < Clips.Length && Clips[clipIdx] != null)
            {
                // attached to the player who blew out, so it moves with them (falls back to the spill spot if they can't be found)
                Transform follow = FollowTarget(actor);
                float vol = cfgVolume.Value * Mathf.Pow(10f, (cfgGainDb[clipIdx].Value + cfgMasterGainDb.Value) / 20f);
                ModAudio.Play(Clips[clipIdx], follow, airPos, vol, cfgSoundRange.Value);
            }
            else
                Log.LogWarning("[LoudMouth] spill " + actor + ": clip " + clipIdx + " not loaded, silent spill");

            Spray(pos, back, seed);

            // everybody sees the bang; only the player who exploded gets hurt / thrown (on their own client)
            if (explode) I.StartCoroutine(I.ExplodeRoutine(actor, pos, back));

            // host: bring the enemies. Repeated, because enemies that were busy ignore the first call.
            if (SemiFunc.IsMasterClientOrSingleplayer())
            {
                Alert(pos);
                I.StartCoroutine(I.AlertAgain(pos, 2f));
                I.StartCoroutine(I.AlertAgain(pos, 5f));
            }
        }

        private IEnumerator ExplodeRoutine(int actor, Vector3 fallbackPos, Vector3 back)
        {
            yield return new WaitForSeconds(Mathf.Max(0f, cfgExplodeDelay.Value));
            if (!Playable()) yield break;

            var av = FindAvatar(actor);
            Vector3 at = fallbackPos + Vector3.up * 0.5f;
            if (av != null) at = av == PlayerAvatar.instance ? CamPos() + Vector3.down * 0.5f : av.transform.position + Vector3.up * 0.3f;

            bool bang = Explosion.Spawn(at);
            Log.LogInfo("[LoudMouth] actor " + actor + " exploded at " + at + " (effect " + (bang ? "played" : "skipped") + ")");

            if (av != null && av == PlayerAvatar.instance && !av.isDisabled)
            {
                Explosion.HurtSafe(av);
                StartCoroutine(Explosion.Launch(av, back));
            }
        }

        private static void Alert(Vector3 pos)
        {
            try
            {
                SemiFunc.EnemyInvestigate(pos, cfgAlertRange.Value, false);
            }
            catch (Exception e) { Log.LogError("[LoudMouth] EnemyInvestigate failed: " + e); }
        }

        private IEnumerator AlertAgain(Vector3 pos, float delay)
        {
            yield return new WaitForSeconds(delay);
            if (Playable()) Alert(pos);
        }

        // =====================================================================================
        // networking
        // =====================================================================================
        private static void Broadcast(byte code, object[] data)
        {
            try { Handle(code, data); } catch (Exception e) { Log.LogError("[LoudMouth] local handle " + code + ": " + e); }
            if (SemiFunc.IsMultiplayer() && PhotonNetwork.InRoom)
            {
                PhotonNetwork.RaiseEvent(code, data, new RaiseEventOptions { Receivers = ReceiverGroup.Others }, SendOptions.SendReliable);
            }
        }

        private static void OnPhotonEvent(EventData e)
        {
            if (e.Code != EvtSpill) return;
            var d = e.CustomData as object[];
            if (d == null) return;
            try { Handle(e.Code, d); } catch (Exception ex) { Log.LogError("[LoudMouth] event " + e.Code + ": " + ex); }
        }

        private static float F(object o) { return Convert.ToSingle(o); }
        private static int N(object o) { return Convert.ToInt32(o); }

        private static void Handle(byte code, object[] d)
        {
            if (code == EvtSpill)
                OnSpill(N(d[0]), new Vector3(F(d[1]), F(d[2]), F(d[3])), new Vector3(F(d[4]), F(d[5]), F(d[6])), N(d[7]), N(d[8]), d.Length > 9 && Convert.ToBoolean(d[9]));
        }

        // =====================================================================================
        // oil spray (black splats on the floor that disappear after SpillSeconds)
        // =====================================================================================
        private static void BuildBlobSprites()
        {
            _blobs = new Sprite[6];
            for (int s = 0; s < _blobs.Length; s++)
            {
                const int N = 96;
                var rnd = new System.Random(4200 + s * 31);
                int sat = 7 + rnd.Next(6);
                var cx = new float[sat + 1]; var cy = new float[sat + 1]; var cr = new float[sat + 1];
                cx[0] = 0.5f; cy[0] = 0.5f; cr[0] = 0.24f + (float)rnd.NextDouble() * 0.06f;           // main body
                for (int i = 1; i <= sat; i++)                                                         // satellite drops
                {
                    double ang = rnd.NextDouble() * Math.PI * 2.0;
                    float dist = 0.16f + (float)rnd.NextDouble() * 0.2f;
                    cx[i] = 0.5f + (float)Math.Cos(ang) * dist; cy[i] = 0.5f + (float)Math.Sin(ang) * dist;
                    cr[i] = 0.04f + (float)rnd.NextDouble() * 0.11f;
                }
                var px = new Color32[N * N];
                for (int y = 0; y < N; y++)
                    for (int x = 0; x < N; x++)
                    {
                        float u = x / (float)(N - 1), v = y / (float)(N - 1), a = 0f;
                        for (int i = 0; i <= sat; i++)
                        {
                            float dd = Mathf.Sqrt((u - cx[i]) * (u - cx[i]) + (v - cy[i]) * (v - cy[i]));
                            a = Mathf.Max(a, Mathf.Clamp01((cr[i] - dd) / (cr[i] * 0.35f)));
                        }
                        // wet look: a faint sheen on one side of the main body
                        float hd = Mathf.Sqrt((u - 0.4f) * (u - 0.4f) + (v - 0.62f) * (v - 0.62f));
                        byte shine = (byte)(Mathf.Clamp01(1f - hd / 0.12f) * 55f);
                        px[y * N + x] = new Color32((byte)(6 + shine), (byte)(5 + shine), (byte)(7 + shine), (byte)(a * 255f));
                    }
                var tex = new Texture2D(N, N, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, name = "LoudMouth Oil Blob" };
                tex.SetPixels32(px); tex.Apply();
                tex.hideFlags = HideFlags.HideAndDontSave;
                _blobs[s] = Sprite.Create(tex, new Rect(0, 0, N, N), new Vector2(0.5f, 0.5f), N);
                _blobs[s].hideFlags = HideFlags.HideAndDontSave;
            }
        }

        // The pattern comes from the seed, so every client sprays the same shape (only the floor hits are local).
        private static void Spray(Vector3 pos, Vector3 back, int seed)
        {
            var rnd = new System.Random(seed);
            float size = Mathf.Max(0.2f, cfgSpillSize.Value);
            float life = Mathf.Max(1f, cfgSpillSeconds.Value);
            float baseAng = Mathf.Atan2(back.z, back.x);
            int total = Mathf.Clamp(cfgSplats.Value, 5, 200);
            int puddle = Mathf.Max(3, total / 10);

            // a puddle right under the player
            for (int i = 0; i < puddle; i++)
            {
                float a = (float)rnd.NextDouble() * Mathf.PI * 2f;
                float r = (float)rnd.NextDouble() * 0.5f;
                AddDecal(pos + new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * r, (0.9f + (float)rnd.NextDouble() * 0.9f) * size, (float)rnd.NextDouble() * 0.15f, life, rnd);
            }

            // the spray: a fan shooting out behind (and a bit to the sides of) the player, droplets get smaller further out
            for (int i = puddle; i < total; i++)
            {
                float spread = ((float)rnd.NextDouble() + (float)rnd.NextDouble() - 1f) * 1.05f;       // -60..60 degrees, centred
                float ang = baseAng + spread;
                float t = Mathf.Pow((float)rnd.NextDouble(), 1.4f);
                float dist = 0.5f + t * 5.5f;
                float sz = Mathf.Lerp(1.1f, 0.22f, t) * (0.7f + (float)rnd.NextDouble() * 0.6f) * size;
                float delay = dist / 9f;                                                                // it visibly shoots out over ~0.6 s
                AddDecal(pos + new Vector3(Mathf.Cos(ang), 0f, Mathf.Sin(ang)) * dist, sz, delay, life, rnd);
            }
        }

        private static void AddDecal(Vector3 around, float size, float delay, float life, System.Random rnd)
        {
            if (Decals.Count >= MaxDecals) return;
            Vector3 origin = new Vector3(around.x, around.y + 0.8f, around.z);
            RaycastHit hit;
            if (!GroundRay(origin, 3.5f, out hit) || hit.normal.y < 0.5f) return;

            var go = new GameObject("LoudMouth Oil");
            var sr = go.AddComponent<SpriteRenderer>();
            sr.sprite = _blobs[rnd.Next(_blobs.Length)];
            sr.color = new Color(1f, 1f, 1f, 0f);
            sr.enabled = false;
            sr.sortingOrder = rnd.Next(0, 8);
            go.transform.position = hit.point + hit.normal * (0.012f + (float)rnd.NextDouble() * 0.008f);
            go.transform.rotation = Quaternion.AngleAxis((float)rnd.NextDouble() * 360f, hit.normal) * Quaternion.FromToRotation(Vector3.back, hit.normal);
            go.transform.localScale = Vector3.one * size;
            Decals.Add(new Decal { go = go, sr = sr, born = Time.time + delay, life = life, alpha = 0.88f + (float)rnd.NextDouble() * 0.1f });
        }

        private static void UpdateDecals()
        {
            for (int i = Decals.Count - 1; i >= 0; i--)
            {
                var d = Decals[i];
                if (d.go == null) { Decals.RemoveAt(i); continue; }
                float age = Time.time - d.born;
                if (age < 0f) continue;                                    // still waiting to be sprayed
                if (age >= d.life) { UnityEngine.Object.Destroy(d.go); Decals.RemoveAt(i); continue; }
                if (!d.sr.enabled) d.sr.enabled = true;
                float a = d.alpha * Mathf.Clamp01(age / 0.08f) * Mathf.Clamp01((d.life - age) / 2.5f);
                d.sr.color = new Color(1f, 1f, 1f, a);
            }
        }

        private static void ClearDecals()
        {
            foreach (var d in Decals) if (d.go != null) UnityEngine.Object.Destroy(d.go);
            Decals.Clear();
        }

        // =====================================================================================
        // HUD: small mic meter so the threshold can be tuned
        // =====================================================================================
        private GUIStyle _style;

        private void OnGUI()
        {
            if (!cfgMeter.Value || !Playable()) return;
            if (_style == null)
                _style = new GUIStyle(GUI.skin.label) { fontSize = 14, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleLeft };

            const float x = 16f, y = 16f, w = 220f, h = 10f;
            bool hot = _dbNow >= cfgThresholdDb.Value;
            string txt = _srcNow == "none"
                ? "MIC: no source"
                : "MIC " + _dbNow.ToString("0") + " dB  (blow out at " + cfgThresholdDb.Value.ToString("0") + ")  [" + _srcNow + "]";

            var old = GUI.color;
            GUI.color = new Color(0f, 0f, 0f, 0.9f);
            GUI.Label(new Rect(x + 1, y + 1, 420, 22), txt, _style);
            GUI.color = hot ? new Color(1f, 0.35f, 0.2f, 1f) : new Color(0.9f, 0.95f, 0.9f, 0.9f);
            GUI.Label(new Rect(x, y, 420, 22), txt, _style);

            var white = Texture2D.whiteTexture;
            GUI.color = new Color(0f, 0f, 0f, 0.55f);
            GUI.DrawTexture(new Rect(x, y + 24, w, h), white);
            float fill = Mathf.Clamp01((_dbNow + 60f) / 60f);
            GUI.color = hot ? new Color(1f, 0.3f, 0.15f, 0.95f) : new Color(0.4f, 0.9f, 0.45f, 0.9f);
            GUI.DrawTexture(new Rect(x, y + 24, w * fill, h), white);
            float tick = Mathf.Clamp01((cfgThresholdDb.Value + 60f) / 60f);
            GUI.color = new Color(1f, 1f, 1f, 0.95f);
            GUI.DrawTexture(new Rect(x + w * tick - 1f, y + 21, 2f, h + 6f), white);
            GUI.color = old;
        }
    }
}
