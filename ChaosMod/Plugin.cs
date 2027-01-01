using System;
using System.Collections;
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

namespace ChaosMod
{
    /// <summary>
    /// 1 in 50 levels is a CHAOS level: every other mod's spawn rate is multiplied (20x), a banner
    /// shows, and Beethoven's 5th plays from the middle of the map until the level ends.
    /// Other mods read ChaosPlugin.Active / ChaosPlugin.Multiplier through reflection (ChaosLink).
    /// </summary>
    [BepInPlugin(Guid, "Chaos Level", "1.0.0")]
    public class ChaosPlugin : BaseUnityPlugin
    {
        public const string Guid = "com.owner.chaos";
        private const byte EvChaos = 180;

        internal static ManualLogSource Log;

        // Read by the other mods via reflection.
        public static bool Active;
        public static float Multiplier = 1f;

        internal static ConfigEntry<float> Chance;
        internal static ConfigEntry<float> Mult;
        internal static ConfigEntry<float> MusicVolume;
        internal static ConfigEntry<float> MusicMaxDistance;
        internal static ConfigEntry<bool> AlwaysChaos;

        private static AudioClip _clip;
        private static string _dir;

        private LoadBalancingClient _subscribed;
        private int _levelId;
        private bool _wasInLevel;
        private bool _rolled;
        private int _pendingToken;
        private float _pendingTime;
        private float _bannerUntil;
        private float _musicAt;
        private bool _musicWanted;
        private AudioSource _music;

        private void Awake()
        {
            Log = Logger;
            _dir = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location);

            Chance = Config.Bind("Chaos", "Chance", 0.02f, new ConfigDescription("Chance per level (0.02 = 1 in 50).", new AcceptableValueRange<float>(0f, 1f)));
            Mult = Config.Bind("Chaos", "Spawn multiplier", 20f, new ConfigDescription("Spawn-rate multiplier on a chaos level.", new AcceptableValueRange<float>(1f, 100f)));
            AlwaysChaos = Config.Bind("Chaos", "Every level is chaos", false, "Testing: force chaos on every level.");
            MusicVolume = Config.Bind("Music", "Volume", 1f, new ConfigDescription("Song volume.", new AcceptableValueRange<float>(0f, 1f)));
            MusicMaxDistance = Config.Bind("Music", "Max distance", 150f, new ConfigDescription("How far (m) from the map centre the song can be heard. It gets louder as you get closer and is muffled by walls.", new AcceptableValueRange<float>(50f, 2000f)));

            transform.parent = null;
            gameObject.hideFlags = HideFlags.HideAndDontSave;
            DontDestroyOnLoad(gameObject);

            StartCoroutine(LoadSong());
            Log.LogInfo("Chaos Level loaded.");
        }

        private IEnumerator LoadSong()
        {
            string path = Path.Combine(_dir, "beethoven5.ogg");
            if (!File.Exists(path)) { Log.LogError("Song not found: " + path); yield break; }

            using (UnityWebRequest req = UnityWebRequestMultimedia.GetAudioClip(new Uri(path).AbsoluteUri, AudioType.OGGVORBIS))
            {
                ((DownloadHandlerAudioClip)req.downloadHandler).streamAudio = true;
                yield return req.SendWebRequest();
                if (req.result != UnityWebRequest.Result.Success) { Log.LogError("Song load failed: " + req.error); yield break; }
                _clip = DownloadHandlerAudioClip.GetContent(req);
                _clip.name = "beethoven5";
                Log.LogInfo("Song ready: " + path);
            }
        }

        private static bool IsInLevel()
        {
            if (LevelGenerator.Instance == null || !LevelGenerator.Instance.Generated) return false;
            if (GameDirector.instance == null || GameDirector.instance.currentState != GameDirector.gameState.Main) return false;
            if (!SemiFunc.RunIsLevel()) return false;
            return true;
        }

        private void Update()
        {
            try { Tick(); } catch (Exception e) { Log.LogError(e); }
        }

        private void Tick()
        {
            EnsureSubscribed();

            if (!IsInLevel())
            {
                if (_wasInLevel) Deactivate();
                _wasInLevel = false;
                _rolled = false;
                return;
            }
            _wasInLevel = true;

            int id = LevelGenerator.Instance.GetInstanceID();
            if (id != _levelId)
            {
                _levelId = id;
                _rolled = false;
                Deactivate();
            }

            if (!_rolled && SemiFunc.IsMasterClientOrSingleplayer())
            {
                _rolled = true;
                bool hit = AlwaysChaos.Value || UnityEngine.Random.value < Chance.Value;
                Log.LogInfo("Chaos roll: " + (hit ? "CHAOS!" : "normal level."));
                if (hit)
                {
                    Activate();
                    Broadcast(true);
                }
            }
            else if (!_rolled && _pendingToken != 0 && Time.time - _pendingTime < 180f)
            {
                _rolled = true;
                _pendingToken = 0;
                Activate();
            }

            if (_musicWanted && Time.time >= _musicAt)
                StartMusic();
        }

        private void Broadcast(bool on)
        {
            if (!SemiFunc.IsMultiplayer()) return;
            PhotonNetwork.RaiseEvent(EvChaos, new object[] { on ? UnityEngine.Random.Range(1, int.MaxValue) : 0 },
                new RaiseEventOptions { Receivers = ReceiverGroup.Others }, SendOptions.SendReliable);
        }

        private void Activate()
        {
            if (Active) return;
            Active = true;
            Multiplier = Mathf.Max(1f, Mult.Value);
            _bannerUntil = Time.time + 9f;
            _musicAt = Time.time + 1.5f;
            _musicWanted = true;
            try { SemiFunc.CameraShake(3f, 1f); } catch { }
            Log.LogInfo("CHAOS LEVEL ACTIVE x" + Multiplier);
        }

        private void Deactivate()
        {
            if (Active) Log.LogInfo("Chaos level over.");
            Active = false;
            Multiplier = 1f;
            _musicWanted = false;
            _bannerUntil = 0f;
            if (_music != null) { Destroy(_music.gameObject); _music = null; }
        }

        private void StartMusic()
        {
            if (_music != null || !Active) return;
            if (_clip == null || _clip.loadState == AudioDataLoadState.Loading) return; // retry next frame
            if (_clip.loadState == AudioDataLoadState.Failed) { _musicWanted = false; Log.LogError("Song failed to decode."); return; }

            // "Thing in the middle of the map": a 3D source at the centre of the level path points,
            // routed through the same mixer group as the game's own world sounds, so the game
            // applies its own reverb / room effects.
            Vector3 centre = Vector3.zero;
            int n = 0;
            var pts = LevelGenerator.Instance.LevelPathPoints;
            if (pts != null)
                foreach (LevelPoint p in pts)
                    if (p != null) { centre += p.transform.position; n++; }
            if (n > 0) centre /= n;
            else if (PlayerAvatar.instance != null) centre = PlayerAvatar.instance.transform.position;
            centre += Vector3.up * 2f;

            // Played through the game's Sound system: it comes from the middle of the map, gets louder as
            // you walk towards it, picks up room reverb and is muffled by walls. If the game ends the
            // source when the clip finishes, Update restarts it (_musicWanted stays true).
            var go = new GameObject("ChaosMusic");
            go.transform.position = centre;
            _music = ModAudio.Play(_clip, go.transform, centre, MusicVolume.Value, MusicMaxDistance.Value);
            if (_music != null) _music.loop = true;
            Log.LogInfo("Music started at " + centre + ", range " + MusicMaxDistance.Value + " m");
        }

        private static UnityEngine.Audio.AudioMixerGroup FindWorldGroup()
        {
            AudioManager am = AudioManager.instance;
            if (am == null) return null;
            foreach (GameObject prefab in new[] { am.AudioDefault, am.AudioHighFalloff, am.AudioLowFalloff })
            {
                if (prefab == null) continue;
                AudioSource s = prefab.GetComponent<AudioSource>();
                if (s != null && s.outputAudioMixerGroup != null) return s.outputAudioMixerGroup;
            }
            return am.SoundMasterGroup;
        }

        private void EnsureSubscribed()
        {
            LoadBalancingClient c = PhotonNetwork.NetworkingClient;
            if (c == null || c == _subscribed) return;
            if (_subscribed != null) _subscribed.EventReceived -= OnEvent;
            c.EventReceived += OnEvent;
            _subscribed = c;
        }

        private void OnEvent(EventData d)
        {
            if (d.Code != EvChaos) return;
            try
            {
                int token = (int)((object[])d.CustomData)[0];
                if (token == 0) { Deactivate(); _pendingToken = 0; _rolled = true; return; }
                _pendingToken = token;
                _pendingTime = Time.time;
                _rolled = false;
            }
            catch (Exception e) { Log.LogWarning("Chaos event: " + e.Message); }
        }

        private void OnGUI()
        {
            if (!Active) return;

            var style = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter, fontStyle = FontStyle.Bold };

            if (Time.time < _bannerUntil)
            {
                float a = Mathf.Clamp01(_bannerUntil - Time.time);
                style.fontSize = Mathf.RoundToInt(Screen.height * 0.075f);
                Rect r = new Rect(0f, Screen.height * 0.12f, Screen.width, Screen.height * 0.12f);
                string text = "CHAOS LEVEL  -  " + Multiplier.ToString("0") + "x SPAWNS";
                style.normal.textColor = new Color(0f, 0f, 0f, a);
                GUI.Label(new Rect(r.x + 3f, r.y + 3f, r.width, r.height), text, style);
                style.normal.textColor = new Color(1f, 0.1f, 0.1f, a);
                GUI.Label(r, text, style);
            }

            style.fontSize = 16;
            style.alignment = TextAnchor.UpperRight;
            style.normal.textColor = new Color(1f, 0.2f, 0.2f);
            GUI.Label(new Rect(0f, 6f, Screen.width - 10f, 24f), "CHAOS LEVEL x" + Multiplier.ToString("0"), style);
        }
    }
}
