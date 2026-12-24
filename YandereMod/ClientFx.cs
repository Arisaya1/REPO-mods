using System.Collections;
using System.Collections.Generic;
using RepoModKit;
using UnityEngine;

namespace YandereMod
{
    /// <summary>Pranks that only exist on a client's own machine: flashlight, lamps, grip, jumpscare.</summary>
    internal sealed class ClientFx : MonoBehaviour
    {
        internal static ClientFx Instance;

        private float _darkUntil, _scareUntil, _scareStart, _nextBeat, _blackUntil;
        private readonly Dictionary<PropLight, (bool light, bool halo)> _doused = new Dictionary<PropLight, (bool, bool)>();
        private bool _dark;
        private AudioSource _beat;
        private Texture2D _vignette;

        private void Awake() => Instance = this;

        internal void FlashlightOff(float seconds)
        {
            PlayerAvatar av = SemiFunc.PlayerAvatarLocal();
            if (av == null || av.flashlightController == null) { Kit.Warn("no flashlight to switch off"); return; }
            _darkUntil = Time.time + seconds;
            try { av.FlashlightFlicker(2f); } catch (System.Exception e) { Kit.Warn("flashlight flicker: " + e.Message); }
            Kit.Info($"flashlight off for {seconds:0} s");
        }

        /// <summary>Every lamp around a spot goes out and stays out (held off each frame, then put back).</summary>
        internal void Blackout(Vector3 at, float radius, float seconds)
        {
            if (LightManager.instance == null) return;
            foreach (PropLight p in LightManager.instance.propLights)
                if (p != null && p.lightComponent != null && !_doused.ContainsKey(p) && Vector3.Distance(p.transform.position, at) < radius)
                    _doused[p] = (p.lightComponent.enabled, p.halo != null && p.halo.enabled);
            _blackUntil = Time.time + seconds;
            Kit.Info($"lights out: {_doused.Count} lamps for {seconds:0} s");
        }

        private void HoldBlackout()
        {
            if (_doused.Count == 0) return;
            bool over = Time.time >= _blackUntil;
            foreach (var kv in _doused)
            {
                PropLight p = kv.Key;
                if (p == null) continue;
                if (p.lightComponent != null) p.lightComponent.enabled = over && kv.Value.light;
                if (p.halo != null) p.halo.enabled = over && kv.Value.halo;
            }
            if (!over) return;
            _doused.Clear();
            if (LightManager.instance != null) LightManager.instance.UpdateInstant();
            Kit.Info("lights back on");
        }

        private void LateUpdate()
        {
            HoldBlackout();
            bool dark = Time.time < _darkUntil;
            if (!dark && !_dark) return;
            PlayerAvatar av = SemiFunc.PlayerAvatarLocal();
            FlashlightController lamp = av != null ? av.flashlightController : null;
            _dark = dark;
            if (lamp == null) return;
            bool on = !dark && lamp.LightActive;
            // a short stutter on the way out
            if (dark && _darkUntil - Time.time < 0.6f) on = lamp.LightActive && Random.value > 0.5f;
            if (lamp.spotlight != null) lamp.spotlight.enabled = dark ? on : lamp.LightActive;
            if (lamp.halo != null) lamp.halo.enabled = dark ? on : lamp.LightActive;
        }

        internal void Lights(Vector3 at, float radius, float seconds) => StartCoroutine(Flicker(at, radius, seconds));

        private IEnumerator Flicker(Vector3 at, float radius, float seconds)
        {
            var lamps = new List<(Light light, bool was)>();
            if (LightManager.instance != null)
                foreach (PropLight p in LightManager.instance.propLights)
                    if (p != null && p.lightComponent != null && Vector3.Distance(p.transform.position, at) < radius)
                        lamps.Add((p.lightComponent, p.lightComponent.enabled));
            Kit.Info($"flickering {lamps.Count} lights for {seconds:0} s");
            float end = Time.time + seconds;
            while (Time.time < end)
            {
                foreach (var l in lamps) if (l.light != null) l.light.enabled = l.was && Random.value > 0.55f;
                yield return new WaitForSeconds(Random.Range(0.05f, 0.2f));
            }
            foreach (var l in lamps) if (l.light != null) l.light.enabled = l.was;
        }

        /// <summary>Let go of whatever is held, so it can be slapped or snatched away.</summary>
        internal void ReleaseGrip(int viewId)
        {
            PhysGrabber g = PhysGrabber.instance;
            if (g == null) return;
            bool was = g.grabbed;
            g.OverrideGrabDisable(1.5f);
            if (was) g.ReleaseObject(viewId, 1.5f);
            Kit.Info($"grip released by her (was holding: {was}, view {viewId})");
        }

        internal void Jumpscare()
        {
            _scareStart = Time.time;
            _scareUntil = Time.time + 3.5f;
            _nextBeat = Time.time;
            if (AudioScare.instance != null) AudioScare.instance.PlayImpact();
            AudioClip beat = Voice.Clip("heartbeat_loop");
            if (beat == null) return;
            if (_beat == null)
            {
                _beat = gameObject.AddComponent<AudioSource>();
                _beat.playOnAwake = false;
                _beat.spatialBlend = 0f;
                _beat.loop = true;
                if (AudioManager.instance != null) _beat.outputAudioMixerGroup = AudioManager.instance.SoundMasterGroup;
            }
            _beat.clip = beat;
            _beat.volume = Mathf.Clamp01(Cfg.Volume.Value);
            _beat.Play();
        }

        private void Update()
        {
            if (Time.time < _scareUntil && Time.time >= _nextBeat)
            {
                _nextBeat = Time.time + 0.55f;
                SemiFunc.CameraShake(2.5f, 0.15f);
            }
            if (_beat != null && _beat.isPlaying && Time.time >= _scareUntil)
            {
                _beat.volume = Mathf.MoveTowards(_beat.volume, 0f, Time.deltaTime);
                if (_beat.volume <= 0.001f) _beat.Stop();
            }
        }

        /// <summary>Red edges pulsing like a heartbeat during a jumpscare.</summary>
        private void OnGUI()
        {
            if (Time.time >= _scareUntil || Event.current.type != EventType.Repaint) return;
            if (_vignette == null)
            {
                const int n = 64;
                _vignette = new Texture2D(n, n, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
                for (int y = 0; y < n; y++)
                    for (int x = 0; x < n; x++)
                    {
                        float dx = x / (n - 1f) * 2f - 1f, dy = y / (n - 1f) * 2f - 1f;
                        float a = Mathf.Clamp01((Mathf.Sqrt(dx * dx + dy * dy) - 0.55f) / 0.75f);
                        _vignette.SetPixel(x, y, new Color(0.55f, 0f, 0.02f, a));
                    }
                _vignette.Apply();
            }
            float fade = Mathf.Clamp01((_scareUntil - Time.time) / 1.2f);
            float pulse = 0.55f + 0.45f * Mathf.Pow(Mathf.Abs(Mathf.Sin((Time.time - _scareStart) * Mathf.PI / 0.55f)), 4f);
            Color old = GUI.color;
            GUI.color = new Color(1f, 1f, 1f, fade * pulse);
            GUI.DrawTexture(new Rect(0f, 0f, Screen.width, Screen.height), _vignette, ScaleMode.StretchToFill);
            GUI.color = old;
        }

        // ------------------------------------------------------------------ the newer pranks
        /// <summary>A tap on the shoulder.</summary>
        internal void Tap()
        {
            SemiFunc.CameraShake(2.5f, 0.15f);
            Camera cam = SemiFunc.MainCamera();
            if (cam != null) Voice.PlaySfx("bonk", null, cam.transform.position - cam.transform.forward * 0.4f, 0.35f, 6f);
        }

        /// <summary>Skipping footsteps circling behind you, then a giggle right at your back. Nobody is there.</summary>
        internal void Steps(float seconds) => StartCoroutine(Phantom(seconds));

        private IEnumerator Phantom(float seconds)
        {
            float start = Time.time, side = Random.value < 0.5f ? 1f : -1f;
            while (Time.time < start + seconds)
            {
                Camera cam = SemiFunc.MainCamera();
                if (cam == null) yield break;
                float k = (Time.time - start) / Mathf.Max(0.1f, seconds);
                Vector3 back = -cam.transform.forward;
                back.y = 0f;
                Vector3 dir = Quaternion.AngleAxis(Mathf.Lerp(-100f, 100f, k) * side, Vector3.up) * back.normalized;
                Voice.PlaySfx("footsteps_skip", null, cam.transform.position + dir * 2.2f + Vector3.down * 1.3f, 0.9f, 14f);
                yield return new WaitForSeconds(0.55f);
            }
            Camera last = SemiFunc.MainCamera();
            if (last != null) Voice.PlaySfx("giggle", null, last.transform.position - last.transform.forward * 0.8f, 1f, 10f);
        }

        /// <summary>Your view is tugged towards her for a moment (you can still pull away).</summary>
        internal void Look(Vector3 at, float seconds)
        {
            if (CameraAim.Instance != null) CameraAim.Instance.AimTargetSoftSet(at, seconds, 6f, 12f, gameObject, 10);
        }

        /// <summary>A squeaky voice for a while, heard by everyone.</summary>
        internal void Helium(PlayerAvatar who, float seconds)
        {
            PlayerVoiceChat voice = who != null ? who.voiceChat : null;
            if (voice == null) { Kit.Info("helium: no voice chat on that player"); return; }
            voice.OverridePitch(1.65f, 0.2f, 0.5f, seconds, 0f, 0f);
        }

        internal void ResetAll()
        {
            StopAllCoroutines();
            _darkUntil = 0f; _scareUntil = 0f; _blackUntil = 0f;
            HoldBlackout();
            if (_beat != null) _beat.Stop();
        }
    }
}
