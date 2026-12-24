using System.Collections.Generic;
using Photon.Pun;
using Photon.Realtime;
using RepoModKit;
using UnityEngine;
using Hashtable = ExitGames.Client.Photon.Hashtable;

namespace HelpingFromBehind
{
    /// <summary>One running gag. Every client keeps its own copy and plays it locally.</summary>
    internal sealed class Session
    {
        internal PlayerAvatar Healer, Target;   // Target is null in the solo preview
        internal int Seq;
        internal bool Preview;
        internal float Started, LastBeat, Updated;
        internal float Phase;
        internal int Claps;
        internal float Ratio;       // smoothed target health fraction
        internal float Stroke;      // 0 = back, 1 = forward peak
        internal float Intensity;
        internal Vector3 LockForward;   // used on the target's own client
    }

    /// <summary>
    /// The healer's client owns a session: it sees its own heal grab and sends a heartbeat. Everyone else follows
    /// the heartbeat. The target can end it (jump, or any of its own release conditions) for everybody.
    /// </summary>
    internal static class Sessions
    {
        internal const byte EventCode = 163;            // unused: others take 171-174, 181, 191-199
        private const string Magic = "HFB1";
        private const string PropKey = "HFB";           // Photon player property: 1 = has mod and allows it
        private const int Beat = 0, HealerStop = 1, TargetStop = 2;
        private const float BeatEvery = 0.2f, BeatLapse = 0.9f, GrabGrace = 0.15f, PreviewSeconds = 16f;

        internal static readonly List<Session> Active = new List<Session>();
        private static readonly HashSet<long> Ended = new HashSet<long>();

        private static PlayerAvatar _blocked;           // no restart on this player until the grab is let go
        private static StaticGrabObject _lastStatic;    // diagnostics
        private static PhysGrabber.GrabState _lastState;
        private static int _sceneKey, _seq = System.Environment.TickCount & 0xfffff;
        private static float _lastGrabSeen, _nextBeat, _nextAdvertise;

        // ------------------------------------------------------------------ per frame

        internal static void Advertise()
        {
            if (Time.unscaledTime < _nextAdvertise) return;
            _nextAdvertise = Time.unscaledTime + 2f;
            if (!PhotonNetwork.InRoom || PhotonNetwork.LocalPlayer == null) return;
            int want = Plugin.AllowOnMe.Value ? 1 : 0;
            if (PhotonNetwork.LocalPlayer.CustomProperties.TryGetValue(PropKey, out object v) && v is int i && i == want) return;
            PhotonNetwork.LocalPlayer.SetCustomProperties(new Hashtable { { PropKey, want } });
            Kit.Info("advertising mod to the room (allow on me: " + (want == 1) + ")");
        }

        internal static void Tick()
        {
            int key = SceneKey();
            if (key != _sceneKey)
            {
                EndAll("level change");
                Ended.Clear();
                _blocked = null;
                _sceneKey = key;
            }
            if (key == 0) return;

            PlayerAvatar local = SemiFunc.PlayerAvatarLocal();
            if (local == null) return;

            DetectHeal(local);
            CheckEscape(local);

            for (int i = Active.Count - 1; i >= 0; i--)
            {
                if (i >= Active.Count) continue;
                Session s = Active[i];
                string why = WhyEnd(s, local);
                if (why != null) End(s, why, true);
                else Advance(s, local);
            }
        }

        private static int SceneKey()
        {
            LevelGenerator lg = LevelGenerator.Instance;
            if (lg == null || !lg.Generated || SemiFunc.MenuLevel()) return 0;
            GameDirector gd = GameDirector.instance;
            if (gd == null || gd.currentState != GameDirector.gameState.Main) return 0;
            return lg.GetInstanceID();
        }

        /// <summary>The player whose health grab the local player is holding right now, or null.</summary>
        private static PlayerAvatar FindHealTarget(PlayerAvatar local)
        {
            PhysGrabber grabber = PhysGrabber.instance;
            if (grabber == null) return null;

            StaticGrabObject held = grabber.grabbed ? grabber.grabbedStaticGrabObject : null;
            if (held != _lastStatic)
            {
                _lastStatic = held;
                if (held != null)
                    Kit.Info($"local grab on static object '{held.name}', grabState {grabber.grabState}");
            }
            if (grabber.grabState != _lastState)
            {
                _lastState = grabber.grabState;
                if (_lastState == PhysGrabber.GrabState.Heal)
                    Kit.Info($"grabber entered Heal state (grabbed {grabber.grabbed}, static {(held != null ? held.name : "none")})");
            }

            // no beam and nothing held: whatever a grab list still says, the heal is over
            if (!grabber.grabbed && !grabber.physGrabBeamActive) return null;

            List<PlayerAvatar> players = SemiFunc.PlayerGetAll();
            if (players == null) return null;
            foreach (PlayerAvatar p in players)
            {
                if (p == null || p == local || p.healthGrab == null) continue;
                if (grabber.grabbed && grabber.grabbedObjectTransform == p.healthGrab.transform) return p;
                StaticGrabObject grab = p.healthGrab.staticGrabObject;
                if (grab == null) continue;
                if (grab == held || (grab.playerGrabbing != null && grab.playerGrabbing.Contains(grabber))) return p;
            }
            return null;
        }

        private static void DetectHeal(PlayerAvatar local)
        {
            PlayerAvatar target = FindHealTarget(local);
            Session mine = ByHealer(local);

            if (mine != null && mine.Preview)
            {
                if (target == null) return;
                End(mine, "real heal started", false);
                mine = null;
            }

            if (target == null)
            {
                if (Time.time - _lastGrabSeen <= GrabGrace) return;
                if (mine != null) End(mine, "grab ended", true);
                _blocked = null;
                return;
            }
            _lastGrabSeen = Time.time;

            if (mine != null)
            {
                if (mine.Target != target) End(mine, "grab moved to another player", true);
                else if (Time.time >= _nextBeat) Send(Beat, mine, "");
                return;
            }

            if (target == _blocked) return;
            // no chains: I'm being healed myself, or this player is already in a session
            foreach (Session s in Active)
                if (s.Target == local || s.Target == target || s.Healer == target) return;

            if (!HasMod(target))
            {
                _blocked = target;
                Kit.Info($"heal grab on {Name(target)}: they don't have the mod (or don't allow it), vanilla heal only");
                return;
            }
            if (Dead(local) || Dead(target) || Tumbling(local) || Tumbling(target) || FullHealth(target)) return;

            Session started = Start(local, target, ++_seq, local);
            Send(Beat, started, "");
        }

        private static void CheckEscape(PlayerAvatar local)
        {
            InputManager input = InputManager.instance;
            if (input == null) return;
            bool targeted = false;
            foreach (Session s in Active) if (s.Target == local) targeted = true;
            // allowWhenDisabled: the lock disables movement input, the escape must still be read
            if (!targeted || !input.KeyDown(InputKey.Jump, true)) return;
            for (int i = Active.Count - 1; i >= 0; i--)
                if (Active[i].Target == local) End(Active[i], "broke free (jump)", true);
        }

        private static string WhyEnd(Session s, PlayerAvatar local)
        {
            if (s.Healer == null) return "healer disconnected";
            if (Dead(s.Healer)) return "healer died";
            if (Tumbling(s.Healer)) return "healer tumbled";
            if (s.Preview) return Time.time - s.Started > PreviewSeconds ? "preview finished" : null;
            if (s.Target == null) return "target disconnected";
            if (Dead(s.Target)) return "target died";
            if (Tumbling(s.Target)) return "target tumbled";
            if (FullHealth(s.Target)) return "full health";
            if (Time.time - s.Started > Plugin.MaxSessionSeconds.Value) return "safety timeout";
            if (s.Healer != local && Time.time - s.LastBeat > BeatLapse) return "signal lost";
            return null;
        }

        private static void Advance(Session s, PlayerAvatar local)
        {
            float goal = s.Preview ? Mathf.PingPong((Time.time - s.Started) / 8f, 1f) : HealthFraction(s.Target);
            s.Ratio = Mathf.Lerp(s.Ratio, goal, 1f - Mathf.Exp(-3f * Time.deltaTime));

            float min = Plugin.MinHz.Value;
            float max = Mathf.Max(min, Plugin.MaxHz.Value);
            s.Phase += Mathf.Lerp(min, max, s.Ratio) * Time.deltaTime;
            s.Stroke = 0.5f - 0.5f * Mathf.Cos(s.Phase * Mathf.PI * 2f);
            s.Intensity = Mathf.Lerp(0.5f, 1f, s.Ratio);
            s.Updated = Time.time;

            int beat = Mathf.FloorToInt(s.Phase + 0.5f);    // increments at each forward peak
            if (beat > s.Claps)
            {
                s.Claps = beat;
                ClapSound.Play(Effects.ClapPoint(s), s.Intensity);
            }

            if (s.Healer == local)
            {
                if (!s.Preview) Effects.PinHealer(s, local);
                Effects.Bob(s);
            }
            if (s.Target == local) Effects.LockTarget(s);
        }

        // ------------------------------------------------------------------ start / end

        private static Session Start(PlayerAvatar healer, PlayerAvatar target, int seq, PlayerAvatar local, bool preview = false)
        {
            var s = new Session
            {
                Healer = healer,
                Target = target,
                Seq = seq,
                Preview = preview,
                Started = Time.time,
                LastBeat = Time.time,
                Updated = Time.time,
                Ratio = preview ? 0f : HealthFraction(target),
                Intensity = 0.5f
            };
            if (!preview && target == local) s.LockForward = Effects.ViewForward(local);
            Active.Add(s);
            string role = preview ? "preview" : healer == local ? "I am healer" : target == local ? "I am healed" : "watching";
            Kit.Info($"session start: healer={Name(healer)} target={(preview ? "(self preview)" : Name(target))} [{role}] health {Health(target)}");
            return s;
        }

        private static void End(Session s, string why, bool send)
        {
            if (!Active.Remove(s)) return;
            Effects.Release(s.Healer);

            if (!s.Preview)
            {
                PlayerAvatar local = SemiFunc.PlayerAvatarLocal();
                bool iAmHealer = local != null && s.Healer == local;
                bool iAmTarget = local != null && s.Target == local;

                // a watcher that only lost the signal may pick the session up again
                if (iAmHealer || iAmTarget || why != "signal lost") Ended.Add(Id(ViewId(s.Healer), s.Seq));
                if (iAmTarget && why != "level change") Effects.ReleaseTarget(s, local);
                if (send && iAmHealer) Send(HealerStop, s, why);
                else if (send && iAmTarget) Send(TargetStop, s, why);
                if (iAmHealer && why != "grab ended" && why != "grab moved to another player") _blocked = s.Target;
            }

            Kit.Info($"session end: healer={Name(s.Healer)} target={(s.Preview ? "(self preview)" : Name(s.Target))} " +
                     $"reason={why} after {Time.time - s.Started:0.0}s, {s.Claps} claps, health {Health(s.Target)}");
        }

        private static void EndAll(string why)
        {
            for (int i = Active.Count - 1; i >= 0; i--)
                if (i < Active.Count) End(Active[i], why, true);
            Effects.ReleaseAll();
        }

        internal static void TogglePreview()
        {
            PlayerAvatar local = SemiFunc.PlayerAvatarLocal();
            if (local == null || _sceneKey == 0) { Kit.Info("preview: only works with your player loaded in a level or lobby"); return; }
            Session mine = ByHealer(local);
            if (mine != null)
            {
                if (mine.Preview) End(mine, "preview key", false);
                else Kit.Info("preview ignored: a real session is running");
                return;
            }
            Start(local, null, 0, local, true);
        }

        // ------------------------------------------------------------------ network

        private static void Send(int type, Session s, string why)
        {
            if (type == Beat) _nextBeat = Time.time + BeatEvery;
            NetEvents.Raise(EventCode, new object[] { Magic, type, ViewId(s.Healer), ViewId(s.Target), s.Seq, why },
                ReceiverGroup.Others, true);
        }

        internal static void OnNet(object[] d)
        {
            if (d.Length < 6 || NetEvents.S(d, 0) != Magic) return;
            int type = NetEvents.I(d, 1), healerView = NetEvents.I(d, 2), targetView = NetEvents.I(d, 3), seq = NetEvents.I(d, 4);
            if (_sceneKey == 0 || SceneKey() != _sceneKey) return;
            PlayerAvatar local = SemiFunc.PlayerAvatarLocal();
            if (local == null) return;

            Session known = null;
            foreach (Session s in Active)
                if (!s.Preview && s.Seq == seq && ViewId(s.Healer) == healerView) known = s;

            if (type != Beat)
            {
                Ended.Add(Id(healerView, seq));
                if (known != null) End(known, (type == TargetStop ? "target: " : "healer: ") + NetEvents.S(d, 5), false);
                return;
            }

            if (known != null) { known.LastBeat = Time.time; return; }
            if (Ended.Contains(Id(healerView, seq))) return;

            PlayerAvatar healer = ByView(healerView), target = ByView(targetView);
            if (healer == null || target == null || healer == local) return;

            Session old = ByHealer(healer);
            if (old != null) End(old, "replaced by a new grab", false);

            if (target == local)
            {
                if (!Plugin.AllowOnMe.Value)
                {
                    Ended.Add(Id(healerView, seq));
                    Send(TargetStop, new Session { Healer = healer, Target = target, Seq = seq }, "not allowed");
                    return;
                }
                Session mine = ByHealer(local);
                if (mine != null) End(mine, "you are being healed too", true);
            }
            Start(healer, target, seq, local);
        }

        // ------------------------------------------------------------------ player queries

        internal static Session ByHealer(PlayerAvatar healer)
        {
            foreach (Session s in Active) if (s.Healer == healer) return s;
            return null;
        }

        private static long Id(int healerView, int seq) => ((long)healerView << 32) | (uint)seq;

        private static int ViewId(PlayerAvatar p) => p != null && p.photonView != null ? p.photonView.ViewID : 0;

        private static PlayerAvatar ByView(int id)
        {
            List<PlayerAvatar> players = SemiFunc.PlayerGetAll();
            if (players == null || id == 0) return null;
            foreach (PlayerAvatar p in players) if (ViewId(p) == id) return p;
            return null;
        }

        private static bool HasMod(PlayerAvatar p)
        {
            Player owner = p.photonView != null ? p.photonView.Owner : null;
            return owner != null && owner.CustomProperties.TryGetValue(PropKey, out object v) && v is int i && i == 1;
        }

        private static string Name(PlayerAvatar p) => p == null ? "(gone)" : p.playerName;

        private static string Health(PlayerAvatar p) =>
            p != null && p.playerHealth != null ? p.playerHealth.health + "/" + p.playerHealth.maxHealth : "-";

        internal static bool Dead(PlayerAvatar p) => p.isDisabled || p.deadSet;

        internal static bool Tumbling(PlayerAvatar p) => p.isTumbling || (p.tumble != null && p.tumble.isTumbling);

        private static bool FullHealth(PlayerAvatar p) =>
            p.playerHealth != null && p.playerHealth.maxHealth > 0 && p.playerHealth.health >= p.playerHealth.maxHealth;

        private static float HealthFraction(PlayerAvatar p) =>
            p != null && p.playerHealth != null && p.playerHealth.maxHealth > 0
                ? Mathf.Clamp01((float)p.playerHealth.health / p.playerHealth.maxHealth)
                : 0f;
    }
}
