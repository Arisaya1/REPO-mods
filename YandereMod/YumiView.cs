using System;
using System.Collections.Generic;
using System.IO;
using RepoModKit;
using UnityEngine;

namespace YandereMod
{
    /// <summary>
    /// What every client sees and hears: model (skinned, else the rigid OBJ, else a placeholder capsule), outfit by
    /// strikes, eye glow, emotes, chase music and heartbeat. On the host the Brain moves this transform; clients
    /// interpolate. Animation is YumiAnim on the same GameObject (the rigid fallback uses YumiWalker).
    /// </summary>
    internal sealed class YumiView : MonoBehaviour
    {
        internal static YumiView Current;

        private static readonly string[] Layers = { "Cardigan", "SleeveL", "SleeveR", "Apron", "Skirt", "HairBow" };
        private static readonly string[] Controlled =
        {
            "Cardigan", "SleeveL", "SleeveR", "Apron", "Skirt", "HairBow", "FaceSweet", "FacePout", "FaceSmirk", "FaceUnhinged",
            "BloodLightHead", "BloodLightBody", "BloodHeavyHead", "BloodHeavyBody", "BloodHeavyArmL", "BloodHeavyArmR", "Knife"
        };
        private static readonly string[][] Outfit =
        {
            new[] { "Cardigan", "SleeveL", "SleeveR", "Apron", "Skirt", "HairBow", "FaceSweet" },
            new[] { "Cardigan", "SleeveL", "SleeveR", "Apron", "Skirt", "HairBow", "FacePout" },
            new[] { "Apron", "Skirt", "HairBow", "FaceSmirk" },
            new[] { "Skirt", "HairBow", "FaceSmirk", "BloodLightHead", "BloodLightBody" },
            new[] { "FaceUnhinged", "BloodLightHead", "BloodLightBody", "BloodHeavyHead", "BloodHeavyBody", "BloodHeavyArmL", "BloodHeavyArmR", "Knife" }
        };

        internal int LevelKey;
        internal int Strikes = -1;
        internal bool Carrying, Chasing, Moving, ArmsOut;
        internal bool Violent;     // red eyes, red subtitles
        internal bool SweetFace;   // wearing her sweet face whatever the strikes say
        internal int TargetActor;
        internal float SwingStarted = -10f;
        internal Transform Mouth;

        internal YumiAnim Anim { get; private set; }

        private readonly Dictionary<string, bool> _outfit = new Dictionary<string, bool>();
        private Renderer _capsule;
        private Transform _placeholderKnife;
        private AnimEyes _eyes;
        private string _lastEmote;
        private float _lastEmoteAt;
        private AudioSource _music, _heart;
        private Vector3 _netPos;
        private float _netYaw;
        private bool _hasNet;

        internal static YumiView Create(Vector3 pos, float yaw)
        {
            var go = new GameObject("Yumi");
            go.SetActive(false);
            go.transform.SetPositionAndRotation(pos, Quaternion.Euler(0f, yaw, 0f));
            YumiView v = go.AddComponent<YumiView>();
            go.SetActive(true);
            v.Build();
            Current = v;
            return v;
        }

        private void Build()
        {
            LevelKey = LevelGenerator.Instance != null ? LevelGenerator.Instance.GetInstanceID() : 0;
            Mouth = new GameObject("Mouth").transform;
            Mouth.SetParent(transform, false);
            Mouth.localPosition = new Vector3(0f, 1.38f * Cfg.ModelScale.Value, 0.1f);
            Anim = gameObject.AddComponent<YumiAnim>();

            if (!BuildSkinned()) BuildRigid();

            _music = Loop("chase_music_loop", 40f);
            _heart = Loop("heartbeat_loop", 20f);
            SetStrikes(0, false);
        }

        private bool BuildSkinned()
        {
            GameObject model = null;
            try
            {
                model = AnimSkin.Create(transform, Cfg.ModelScale.Value, Cfg.ModelYaw.Value, out SkinData data);
                if (model == null) return false;
                Anim.InitSkin(model, data);

                Transform head = Anim.Bone("Head");
                if (head != null)
                {
                    int i = data.Index("Head");
                    Mouth.SetParent(head, false);
                    Mouth.localPosition = new Vector3(0f, 1.34f - data.Bones[i].Model.y, 0.1f);
                    _eyes = AnimEyes.Add(head, EyeSurface(data, i, -0.04f), EyeSurface(data, i, 0.04f));
                }
                Kit.Info("model parts: " + string.Join(",", Anim.Parts.Keys));
                return true;
            }
            catch (Exception e)
            {
                Kit.Warn("skinned model unavailable, using the rigid one: " + e);
                if (model != null)
                {
                    Mouth.SetParent(transform, false);
                    DestroyImmediate(model);
                }
                DestroyImmediate(Anim);
                Anim = gameObject.AddComponent<YumiAnim>();
                return false;
            }
        }

        /// <summary>The point on her face in front of an eye, in head-bone space.</summary>
        private static Vector3 EyeSurface(SkinData data, int head, float x)
        {
            Vector3 origin = data.Bones[head].Model;
            var at = new Vector3(x, 1.362f, origin.z + 0.1f);   // eye centres of the painted face (rest model space)
            float front = float.MinValue;
            foreach (SkinMesh m in data.Meshes)
            {
                if (!m.Name.StartsWith("Face")) continue;
                foreach (Vector3 v in m.Vertices)
                    if (Mathf.Abs(v.x - at.x) < 0.012f && Mathf.Abs(v.y - at.y) < 0.012f && v.z > front) front = v.z;
            }
            if (front > origin.z) at.z = front + 0.004f;
            return at - origin;
        }

        private void BuildRigid()
        {
            try
            {
                GameObject model = Instantiate(Template(), transform, false);
                model.name = "yumiModel";
                Anim.InitFallback(model.transform, model.GetComponentsInChildren<Renderer>(true));
                YumiWalker walker = model.AddComponent<YumiWalker>();
                walker.faceVelocity = false;
                walker.debugLog = false;
                walker.view = this;
                Kit.Info("model parts: " + string.Join(",", Anim.Parts.Keys));
            }
            catch (Exception e)
            {
                Kit.Warn("model unavailable, using a placeholder capsule: " + e.Message);
                BuildPlaceholder();
            }

            // eye centres on the model: x = +-0.040, y = 1.362, face surface z = 0.089; Head pivot (0, 1.268, -0.008)
            Transform head = Anim.Bone("Head");
            Vector3 centre = head != null ? new Vector3(0f, 0.094f, 0.1005f) : new Vector3(0f, 1.3f, 0.215f);
            _eyes = AnimEyes.Add(head != null ? head : transform, centre + Vector3.left * 0.04f, centre + Vector3.right * 0.04f);
        }

        /// <summary>A small floating mark by her head: heart, anger, sweat, question or exclaim. Local to this client.</summary>
        internal void Emote(string name)
        {
            if (Array.IndexOf(AnimEmoteArt.Names, name) < 0) { Kit.Warn("unknown emote " + name); return; }
            if (name == _lastEmote && Time.time - _lastEmoteAt < 0.5f) return;
            _lastEmote = name;
            _lastEmoteAt = Time.time;
            AnimEmote.Spawn(name, transform, Anim.Bone("Head"));
        }

        /// <summary>Outfit state. Written only when it changes, so YumiAnim.SetMeshVisible holds until it does.</summary>
        private void Wear(string part, bool on)
        {
            if (_outfit.TryGetValue(part, out bool was) && was == on) return;
            if (!Anim.Parts.TryGetValue(part, out Renderer r) || r == null) return;
            _outfit[part] = on;
            r.enabled = on;
        }

        private static readonly string[] Faces = { "FaceSweet", "FacePout", "FaceSmirk", "FaceUnhinged" };

        /// <summary>Face mesh, eye glow and the knife she brings out for a swing.</summary>
        private void ApplyFace()
        {
            if (_eyes != null) _eyes.Level = Violent ? 1f : Strikes >= 3 && !SweetFace ? 0.35f : 0f;
            if (Strikes < 0) return;
            string face = SweetFace ? "FaceSweet" : Violent ? "FaceUnhinged" : null;
            foreach (string name in Faces)
                Wear(name, face != null ? name == face : Array.IndexOf(Outfit[Strikes], name) >= 0);
            Wear("Knife", Strikes >= 4 || Time.time - SwingStarted < 1.2f || Anim.Swinging);
        }

        private static GameObject _template;

        /// <summary>Parsed once and kept on an inactive holder; each level gets a clone sharing the meshes.</summary>
        private static GameObject Template()
        {
            if (_template != null) return _template;
            var holder = new GameObject("YumiModelTemplate");
            holder.SetActive(false);
            holder.hideFlags = HideFlags.HideAndDontSave;
            DontDestroyOnLoad(holder);
            string dir = Path.Combine(Kit.PluginDir, "assets", "model");
            try { _template = RigModel.Build("yumi", holder.transform, Cfg.ModelScale.Value, Cfg.ModelYaw.Value, dir); }
            catch { Destroy(holder); throw; }
            return _template;
        }

        private void BuildPlaceholder()
        {
            _capsule = Primitive(PrimitiveType.Capsule, new Vector3(0f, 0.765f, 0f), new Vector3(0.45f, 0.765f, 0.35f));
            Primitive(PrimitiveType.Cube, new Vector3(0f, 1.3f, 0.18f), new Vector3(0.22f, 0.06f, 0.06f));
            Renderer knife = Primitive(PrimitiveType.Cube, new Vector3(0.35f, 1.25f, 0.55f), new Vector3(0.05f, 0.25f, 1.4f));
            _placeholderKnife = knife.transform;
        }

        private Renderer Primitive(PrimitiveType type, Vector3 pos, Vector3 scale)
        {
            GameObject g = GameObject.CreatePrimitive(type);
            DestroyImmediate(g.GetComponent<Collider>());
            g.transform.SetParent(transform, false);
            g.transform.localPosition = pos;
            g.transform.localScale = scale;
            Renderer r = g.GetComponent<Renderer>();
            Shader s = Shader.Find("Standard");
            if (s != null) r.material = new Material(s);
            return r;
        }

        private AudioSource Loop(string clip, float range)
        {
            AudioClip c = Voice.Clip(clip);
            if (c == null) return null;
            var g = new GameObject(clip);
            g.transform.SetParent(transform, false);
            g.transform.localPosition = Vector3.up;
            AudioSource a = g.AddComponent<AudioSource>();
            a.clip = c;
            a.loop = true;
            a.playOnAwake = false;
            a.spatialBlend = 1f;
            a.dopplerLevel = 0f;
            a.rolloffMode = AudioRolloffMode.Linear;
            a.minDistance = 3f;
            a.maxDistance = range;
            a.volume = 0f;
            AudioManager am = AudioManager.instance;
            if (am != null) a.outputAudioMixerGroup = am.SoundMasterGroup;
            return a;
        }

        internal void SetStrikes(int strikes, bool fling)
        {
            strikes = Mathf.Clamp(strikes, 0, 4);
            if (strikes == Strikes) return;
            var on = new HashSet<string>(Outfit[strikes]);
            bool ripped = false;
            foreach (string name in Controlled)
            {
                if (!Anim.Parts.TryGetValue(name, out Renderer r) || r == null) continue;
                bool want = on.Contains(name);
                if (fling && r.enabled && !want && Array.IndexOf(Layers, name) >= 0) { Fling(r); ripped = true; }
                Wear(name, want);
            }
            if (_capsule != null)
            {
                Color[] colours = { new Color(1f, 0.65f, 0.8f), new Color(0.75f, 0.55f, 0.9f), new Color(1f, 0.6f, 0.2f), new Color(0.6f, 0.1f, 0.15f), new Color(1f, 0f, 0f) };
                _capsule.material.color = colours[strikes];
                if (_placeholderKnife != null) _placeholderKnife.gameObject.SetActive(strikes >= 4);
            }
            Kit.Info($"outfit: strikes {(Strikes < 0 ? 0 : Strikes)} -> {strikes}{(ripped ? " (layers ripped off)" : "")}");
            Strikes = strikes;
            if (ripped) Voice.PlaySfx("cloth_rip", transform, transform.position + Vector3.up);
        }

        private void Fling(Renderer source)
        {
            Mesh mesh, baked = null;
            Vector3 position = source.transform.position, scale = source.transform.lossyScale;
            Quaternion rotation = source.transform.rotation;
            if (source is SkinnedMeshRenderer skin)
            {
                // the layer leaves in the pose it was worn in
                mesh = baked = AnimSkin.Bake(skin, out position);
                rotation = Quaternion.identity;
                scale = Vector3.one;
            }
            else
            {
                MeshFilter mf = source.GetComponent<MeshFilter>();
                if (mf == null || mf.sharedMesh == null) return;
                mesh = mf.sharedMesh;
            }
            var g = new GameObject("flung " + source.name);
            g.transform.SetPositionAndRotation(position, rotation);
            g.transform.localScale = scale;
            g.AddComponent<MeshFilter>().sharedMesh = mesh;
            g.AddComponent<MeshRenderer>().sharedMaterial = source.sharedMaterial;
            FlungPiece piece = g.AddComponent<FlungPiece>();
            piece.owned = baked;
            Vector2 side = UnityEngine.Random.insideUnitCircle.normalized;
            piece.velocity = new Vector3(side.x * 2.2f, UnityEngine.Random.Range(2f, 3.5f), side.y * 2.2f);
            piece.spin = UnityEngine.Random.onUnitSphere * 420f;
        }

        internal void SetNet(Vector3 pos, float yaw, int flags, int target)
        {
            _netPos = pos;
            _netYaw = yaw;
            if (!_hasNet) { transform.position = pos; _hasNet = true; }
            Carrying = (flags & Net.FlagCarry) != 0;
            Chasing = (flags & Net.FlagChase) != 0;
            Moving = (flags & Net.FlagMove) != 0;
            ArmsOut = (flags & Net.FlagArms) != 0;
            Violent = (flags & Net.FlagViolent) != 0;
            SweetFace = (flags & Net.FlagSweetFace) != 0;
            TargetActor = target;
        }

        internal void StartSwing()
        {
            SwingStarted = Time.time;
            Anim.PlaySwing();
            Voice.PlaySfx("knife_swing", transform, transform.position + Vector3.up);
        }

        private void Update()
        {
            float dt = Time.deltaTime;
            if (!LevelState.IsHost && _hasNet)
            {
                transform.position = Vector3.Distance(transform.position, _netPos) > 4f ? _netPos
                    : Vector3.Lerp(transform.position, _netPos, 1f - Mathf.Exp(-12f * dt));
                transform.rotation = Quaternion.Slerp(transform.rotation, Quaternion.Euler(0f, _netYaw, 0f), 1f - Mathf.Exp(-12f * dt));
            }

            Anim.SetState(Mathf.Max(0, Strikes), Violent, SweetFace, Carrying, Chasing, ArmsOut);
            ApplyFace();
            bool chase = Strikes >= 4 && Chasing;
            Camera cam = SemiFunc.MainCamera();
            float dist = cam != null ? Vector3.Distance(cam.transform.position, transform.position) : 999f;
            Fade(_music, chase, Cfg.MusicVolume.Value, dt);
            Fade(_heart, chase && TargetActor == PlayerUtil.LocalActor() && dist < 14f, Cfg.MusicVolume.Value, dt);
            // duck the level music so the chase track is heard
            if (chase && _music != null && dist < 25f && LevelMusic.instance != null) LevelMusic.instance.Interrupt(5f);
        }

        private static void Fade(AudioSource a, bool on, float volume, float dt)
        {
            if (a == null) return;
            a.volume = Mathf.MoveTowards(a.volume, on ? volume : 0f, dt * 1.5f);
            if (on && !a.isPlaying) a.Play();
            else if (!on && a.isPlaying && a.volume <= 0.001f) a.Stop();
        }

        private void OnDestroy()
        {
            if (Current == this) Current = null;
        }
    }

    /// <summary>A ripped-off clothing layer: purely cosmetic, no physics, gone after a couple of seconds.</summary>
    internal sealed class FlungPiece : MonoBehaviour
    {
        internal Vector3 velocity, spin;
        internal Mesh owned;   // baked for this piece only
        private float _age;

        private void Update()
        {
            float dt = Time.deltaTime;
            _age += dt;
            velocity += Vector3.down * 7f * dt;
            transform.position += velocity * dt;
            transform.Rotate(spin * dt, Space.World);
            if (_age > 2.2f) Destroy(gameObject);
        }

        private void OnDestroy()
        {
            if (owned != null) Destroy(owned);
        }
    }
}
