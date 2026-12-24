using System;
using RepoModKit;
using UnityEngine;

namespace YandereMod
{
    /// <summary>The floating marks YumiView.Emote knows.</summary>
    internal static class Emotes
    {
        internal const string Heart = "heart", Anger = "anger", Sweat = "sweat", Question = "question", Exclaim = "exclaim";
    }

    /// <summary>Host side: everything she shows. Each call reaches every client, the host included.</summary>
    internal static class Show
    {
        // Resting loops the host can ask for. The index travels in the state flags, so clients can never fall behind.
        // null = automatic (YumiAnim idles to her mood and walks or runs by itself).
        internal static readonly string[] Bases =
        {
            null, "idle_sweet", "idle_pout", "idle_angry", "skip", "sneak", "peek_left", "peek_right", "hide_crouch", "carry",
            "count_eyes_covered", "cry", "tired"
        };

        internal static int BaseIndex(string clip) => Mathf.Max(0, Array.IndexOf(Bases, clip));

        /// <summary>A one-shot gesture, a floating mark and a sound, any of them null.</summary>
        internal static void Act(string once, string emote = null, string sfx = null) =>
            Net.Show(once ?? "", emote ?? "", sfx ?? "", sfx != null ? Voice.Pick(sfx) : -1);

        internal static void Once(string clip) => Act(clip);
        internal static void Emote(string emote) => Act(null, emote);
        internal static void Sound(string sfx) => Act(null, null, sfx);

        /// <summary>A row of symbols over her head (see <see cref="Signs"/>).</summary>
        internal static void Sign(string text, float seconds) => Net.Sign(text, seconds);
        internal static void NoSign() => Net.Sign("", 0f);
    }

    /// <summary>
    /// Every client, on her GameObject: plays what the host shows, keeps her resting loop and gaze, draws the signs and the
    /// mini game props, and sends this player's answer (the interact key) to the host.
    /// </summary>
    internal sealed class Stage : MonoBehaviour
    {
        /// <summary>Length of the last one-shot started on this machine (the host times repeats with it).</summary>
        internal static float LastDuration = 1f;

        private YumiView _view;
        private string _base;
        private GameObject _sign;
        private float _signUntil;
        private AudioSource _music;
        private bool _musicOn;
        private float _nextStep, _nextSob;

        private GiftProp _gift;
        private HeartProp _heart;
        private int _promptActor, _promptKind;
        private float _promptUntil;
        private GameObject _marker;

        internal static Stage For(YumiView v)
        {
            if (v == null) return null;
            Stage s = v.GetComponent<Stage>();
            if (s == null)
            {
                s = v.gameObject.AddComponent<Stage>();
                s._view = v;
            }
            return s;
        }

        internal static Stage Current => For(YumiView.Current);

        private YumiAnim Anim => _view != null ? _view.Anim : null;

        private Vector3 Above => transform.position + Vector3.up * 2.12f * Cfg.ModelScale.Value;

        // ------------------------------------------------------------------ from the host
        internal void SetBase(string clip)
        {
            if (clip == _base || Anim == null) return;
            _base = clip;
            Anim.SetBase(clip);
        }

        internal void Act(string once, string emote, string sfx, int variant)
        {
            if (!string.IsNullOrEmpty(once) && Anim != null) LastDuration = Anim.Play(once);
            if (!string.IsNullOrEmpty(emote) && _view != null) _view.Emote(emote);
            if (!string.IsNullOrEmpty(sfx) && _view != null)
                Voice.PlaySfx(sfx, _view.Mouth, _view.Mouth.position, 1f, 28f, variant);
        }

        internal void Sign(string text, float seconds)
        {
            if (_sign != null) Destroy(_sign);
            _sign = null;
            if (string.IsNullOrEmpty(text) || seconds <= 0f) return;
            _sign = Signs.Build(text, 0.2f);
            _sign.transform.position = Above;
            _signUntil = Time.time + seconds;
            Aim(_sign.transform);
        }

        /// <summary>kind 0 = nothing to answer, 1 = accept her invitation, 2 = pick a hand.</summary>
        internal void Prompt(int actor, int kind)
        {
            _promptActor = actor;
            _promptKind = kind;
            _promptUntil = Time.time + 25f;
            if (kind != 2) HideMarker();
        }

        internal void Music(bool on)
        {
            _musicOn = on;
            if (!on)
            {
                if (_music != null) _music.Stop();
                return;
            }
            AudioClip clip = Voice.Clip("music_box", Voice.Pick("music_box"));
            if (clip == null) return;
            if (_music == null)
            {
                var g = new GameObject("musicBox");
                g.transform.SetParent(transform, false);
                g.transform.localPosition = Vector3.up * 1.3f;
                _music = g.AddComponent<AudioSource>();
                _music.playOnAwake = false;
                _music.loop = true;
                _music.spatialBlend = 1f;
                _music.dopplerLevel = 0f;
                _music.rolloffMode = AudioRolloffMode.Linear;
                _music.minDistance = 3f;
                _music.maxDistance = 30f;
                if (AudioManager.instance != null) _music.outputAudioMixerGroup = AudioManager.instance.SoundMasterGroup;
            }
            _music.clip = clip;
            _music.volume = Mathf.Clamp01(Cfg.Volume.Value);
            _music.Play();
        }

        /// <summary>0 = remove, 1 = hidden here, 2 = open it.</summary>
        internal void Gift(int state, Vector3 at)
        {
            if (state == 1)
            {
                if (_gift != null) Destroy(_gift.gameObject);
                _gift = GiftProp.Create(at);
            }
            else if (_gift != null)
            {
                if (state == 2) _gift.Open();
                else Destroy(_gift.gameObject);
                _gift = null;
            }
        }

        /// <summary>0 = remove, 1 = tossed to the player, 2 = handed back to her, 3 = pops.</summary>
        internal void Heart(int mode, int actor, float fuse, Vector3 from)
        {
            if (mode == 1)
            {
                if (_heart != null) Destroy(_heart.gameObject);
                _heart = HeartProp.Create(from, actor, fuse);
                return;
            }
            if (_heart == null) return;
            if (mode == 2 && _view != null) _heart.Return(_view.Mouth);
            else
            {
                if (mode == 3)
                {
                    Burst.Spawn(_heart.transform.position, 1);
                    Voice.PlaySfx("bonk", null, _heart.transform.position);
                }
                Destroy(_heart.gameObject);
            }
            _heart = null;
        }

        // ------------------------------------------------------------------ every frame
        private void Update()
        {
            if (_view == null) return;
            if (Anim != null) Anim.LookTarget = Gaze();

            // sounds that belong to what she is doing
            if (_base == "skip" && _view.Moving && Time.time >= _nextStep)
            {
                _nextStep = Time.time + 0.9f;
                Voice.PlaySfx("footsteps_skip", _view.transform, transform.position, 0.6f, 18f);
            }
            if (_base == "cry" && Time.time >= _nextSob)
            {
                _nextSob = Time.time + 3.5f;
                Voice.PlaySfx("sob", _view.Mouth, _view.Mouth.position, 0.8f, 20f);
            }
            if (_musicOn && _music != null && !_music.isPlaying && _music.clip != null) _music.Play();

            Answer();
        }

        private Transform Gaze()
        {
            PlayerAvatar p = Director.ByActor(_view.TargetActor);
            return p != null && Vector3.Distance(PlayerUtil.Pos(p), transform.position) < 14f ? p.transform : null;
        }

        private void Answer()
        {
            if (_promptKind == 0) return;
            if (Time.time >= _promptUntil) { Prompt(0, 0); return; }
            if (PlayerUtil.LocalActor() != _promptActor) return;
            Camera cam = SemiFunc.MainCamera();
            if (cam == null) return;
            bool near = Vector3.Distance(cam.transform.position, transform.position + Vector3.up) < 4.5f;

            int hand = 0;
            if (_promptKind == 2)
            {
                Vector3 point = Vector3.zero;
                if (near) hand = LookedHand(cam.transform, out point);
                if (hand > 0) ShowMarker(point);
                else HideMarker();
            }

            if (!near || !SemiFunc.InputDown(InputKey.Interact)) return;
            if (_promptKind == 2 && hand == 0) return;
            int kind = _promptKind;
            _promptKind = 0;
            HideMarker();
            Kit.Info(kind == 1 ? "you accepted her game" : "you picked a hand");
            Net.Act(_promptActor, YandereMod.Act.Interact, kind == 1 ? 0 : hand);
        }

        /// <summary>Which of her fists you are looking at: 1 = her left, 2 = her right, 0 = neither.</summary>
        private int LookedHand(Transform cam, out Vector3 point)
        {
            point = Vector3.zero;
            int best = 0;
            float angle = 25f;
            for (int i = 0; i < 2; i++)
            {
                Transform bone = Anim != null ? Anim.Bone(i == 0 ? "HandL" : "HandR") : null;
                Vector3 at = bone != null ? bone.position
                    : transform.position + Vector3.up * 1.05f + transform.forward * 0.3f + transform.right * (i == 0 ? -0.18f : 0.18f);
                float a = Vector3.Angle(cam.forward, at - cam.position);
                if (a >= angle) continue;
                angle = a;
                best = i + 1;
                point = at;
            }
            return best;
        }

        private void ShowMarker(Vector3 at)
        {
            if (_marker == null) _marker = Signs.Build("d", 0.13f);
            _marker.SetActive(true);
            _marker.transform.position = at + Vector3.up * 0.17f;
            Aim(_marker.transform);
        }

        private void HideMarker()
        {
            if (_marker != null) _marker.SetActive(false);
        }

        private static void Aim(Transform t)
        {
            Camera cam = SemiFunc.MainCamera();
            if (cam != null) t.rotation = cam.transform.rotation;
        }

        private void LateUpdate()
        {
            if (_sign == null) return;
            if (Time.time >= _signUntil) { Destroy(_sign); _sign = null; return; }
            _sign.transform.position = Above;
            Aim(_sign.transform);
        }

        private void OnDestroy()
        {
            if (_sign != null) Destroy(_sign);
            if (_marker != null) Destroy(_marker);
            if (_gift != null) Destroy(_gift.gameObject);
            if (_heart != null) Destroy(_heart.gameObject);
        }
    }
}
