using System.Collections.Generic;
using RepoModKit;
using UnityEngine;

namespace DivaDanceOff
{
    /// <summary>
    /// The visible dancer: walks by SetSpeed, emotes and performs the kill. The parent places and turns it (keep it
    /// upright, origin on the floor). Visual only: networking is the caller's job.
    /// </summary>
    public sealed class DivaBody : MonoBehaviour
    {
        /// <summary>Seconds after PlayKill at which the blow lands (call Gore.Kill then).</summary>
        public const float KillHitTime = 0.8f;

        internal static readonly List<DivaBody> All = new List<DivaBody>();

        public DivaId Who { get; private set; }

        private enum Mode { Move, Emote, Kill }

        private DivaRig _rig;
        private readonly HumanPose _target = new HumanPose(), _current = new HumanPose(), _from = new HumanPose();
        private Mode _mode;
        private float _modeStart = -10f, _blendStart = -10f;
        private int _emote = -1;
        private float _speed, _phase;
        private Vector3 _victim;
        private AudioSource _sound;
        private AudioClip _clip;
        private float _replayAt;

        public static DivaBody Create(DivaId who, Transform parent)
        {
            var go = new GameObject("Diva " + who);
            go.transform.SetParent(parent, false);
            var body = go.AddComponent<DivaBody>();
            body.Who = who;
            body._rig = DivaRig.Build(who, go.transform);
            body.AddDressing();
            All.Add(body);
            EmoteLibrary.SampleIdle(0f, body._current);
            body._rig.Apply(body._current);
            Kit.Info($"{who} body created ({(body._rig.Placeholder ? "placeholder" : "model file")})");
            return body;
        }

        private void AddDressing()
        {
            var lamp = new GameObject("Glow").AddComponent<Light>();
            lamp.transform.SetParent(_rig.Root, false);
            lamp.transform.localPosition = new Vector3(0f, 1.6f, 0.7f);
            lamp.type = LightType.Point;
            lamp.color = Who == DivaId.Miku ? new Color(0.6f, 1f, 0.97f) : new Color(1f, 0.7f, 0.75f);
            lamp.range = 3.5f;
            lamp.intensity = 0.9f;
            lamp.shadows = LightShadows.None;

            if (!_rig.Placeholder) return;
            Font font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            if (font == null) return;
            var tag = new GameObject("Name");
            tag.transform.SetParent(_rig.Root, false);
            tag.transform.localPosition = new Vector3(0f, 2.05f, 0f);
            tag.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);   // readable from her front
            var text = tag.AddComponent<TextMesh>();
            text.font = font;
            tag.GetComponent<MeshRenderer>().sharedMaterial = font.material;
            text.text = Who.ToString().ToUpperInvariant();
            text.anchor = TextAnchor.MiddleCenter;
            text.fontSize = 64;
            text.characterSize = 0.025f;
            text.color = Who == DivaId.Miku ? new Color(0.3f, 1f, 0.95f) : new Color(1f, 0.35f, 0.4f);
        }

        public void SetSpeed(float metresPerSec) => _speed = Mathf.Max(0f, metresPerSec);

        public void PlayEmote(int id)
        {
            if (_mode == Mode.Emote && _emote == id) return;
            _emote = id;
            if (_mode != Mode.Kill) Enter(Mode.Emote);   // during a kill it starts when the kill ends
        }

        public void StopEmote()
        {
            _emote = -1;
            if (_mode == Mode.Emote) Enter(Mode.Move);
        }

        public void PlayKill(Vector3 victimPos)
        {
            _victim = victimPos;
            _emote = -1;
            Enter(Mode.Kill);
        }

        private void Enter(Mode mode)
        {
            _from.CopyFrom(_current);
            _blendStart = Time.time;
            _modeStart = Time.time;
            _mode = mode;
            StopSound();
            _clip = mode == Mode.Emote ? EmoteLibrary.Sound(_emote) : null;
            PlaySound();
        }

        private void PlaySound()
        {
            if (_clip == null) return;
            _sound = ViewAudio.Play(_clip, transform, transform.position, 1f, 25f, 1f, true);
            _replayAt = Time.time + _clip.length;
        }

        private void StopSound()
        {
            ViewAudio.Stop(_sound);
            _sound = null;
        }

        private void LateUpdate()
        {
            if (_rig == null) return;
            float t = Time.time - _modeStart;
            if (_mode == Mode.Kill && t >= EmoteLibrary.KillLength)
            {
                Enter(_emote >= 0 ? Mode.Emote : Mode.Move);
                t = 0f;
            }

            // the game may recycle its sound object when the clip ends, so start it again
            if (_mode == Mode.Emote && _clip != null && Time.time >= _replayAt && (_sound == null || !_sound.isPlaying)) PlaySound();

            float kill = 0f;
            if (_mode == Mode.Emote) EmoteLibrary.Sample(_emote, t, _target);
            else if (_mode == Mode.Kill)
            {
                EmoteLibrary.SampleKill(t, _target);
                kill = Mathf.Clamp01(t / 0.2f) * Mathf.Clamp01((EmoteLibrary.KillLength - t) / 0.3f);
            }
            else if (_speed > 0.1f)
            {
                _phase = Mathf.Repeat(_phase + Time.deltaTime * _speed / Mathf.Max(0.3f, EmoteLibrary.WalkStride), 1f);
                EmoteLibrary.SampleWalk(_phase, Mathf.Clamp01(_speed / 1.2f), _target);
            }
            else EmoteLibrary.SampleIdle(Time.time + (int)Who * 1.7f, _target);

            float w = Mathf.Clamp01((Time.time - _blendStart) / 0.2f);
            if (w < 1f) _current.Blend(_from, _target, w);
            else _current.CopyFrom(_target);

            // the kill turns towards the victim and lunges a little, visually only
            Vector3 flat = _victim - transform.position;
            flat.y = 0f;
            if (kill > 0f && flat.sqrMagnitude > 0.01f)
            {
                _rig.Root.rotation = Quaternion.Slerp(transform.rotation, Quaternion.LookRotation(flat), kill);
                _rig.Root.position = transform.position + flat.normalized * Mathf.Clamp(flat.magnitude - 0.65f, 0f, 0.9f) * kill;
            }
            else
            {
                _rig.Root.localRotation = Quaternion.identity;
                _rig.Root.localPosition = Vector3.zero;
            }
            _rig.Apply(_current);
        }

        private void OnDisable() => StopSound();

        private void OnDestroy()
        {
            All.Remove(this);
            StopSound();
        }
    }
}
