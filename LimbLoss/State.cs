using System.Collections.Generic;
using Photon.Realtime;
using RepoModKit;
using UnityEngine;

namespace LimbLoss
{
    /// <summary>A part that needs a new world object, with where it came off.</summary>
    internal struct PartSpawn
    {
        public int part;
        public Vector3 pos;
        public Quaternion rot;
    }

    /// <summary>
    /// Per-player state, owned by that player's client and keyed by actor number. Every change is applied
    /// locally first and then raised to the others, with a 2 s heartbeat while anything is missing.
    /// </summary>
    internal static class State
    {
        internal const byte EvtState = 145, EvtRequest = 146;
        private const float HeartbeatEvery = 2f, StaleAfter = 12f;

        private sealed class Entry
        {
            public int state;
            public float seen;
        }

        private static readonly Dictionary<int, Entry> Entries = new Dictionary<int, Entry>();
        private static readonly List<int> Scratch = new List<int>();
        private static float _nextBeat, _nextSweep;

        internal static void Init()
        {
            NetEvents.Register(EvtState, OnState);
            NetEvents.Register(EvtRequest, OnRequest);
        }

        // ------------------------------------------------------------------ queries

        internal static int Of(int actor) => Entries.TryGetValue(actor, out Entry e) ? e.state : 0;

        internal static int LocalId()
        {
            PlayerAvatar av = PlayerAvatar.instance;
            return av != null ? PlayerUtil.ActorOf(av) : PlayerUtil.LocalActor();
        }

        internal static int Local => Of(LocalId());

        /// <summary>Copy of (actor, state) for every player that has something missing.</summary>
        internal static List<KeyValuePair<int, int>> Snapshot()
        {
            var list = new List<KeyValuePair<int, int>>();
            foreach (KeyValuePair<int, Entry> p in Entries)
                if (p.Value.state != 0) list.Add(new KeyValuePair<int, int>(p.Key, p.Value.state));
            return list;
        }

        internal static PlayerAvatar Find(int actor)
        {
            List<PlayerAvatar> all = SemiFunc.PlayerGetAll();
            if (all == null) return null;
            foreach (PlayerAvatar p in all)
                if (p != null && PlayerUtil.ActorOf(p) == actor) return p;
            return null;
        }

        internal static string NameOf(PlayerAvatar p) =>
            p == null ? "?" : (string.IsNullOrEmpty(p.playerName) ? "player " + PlayerUtil.ActorOf(p) : p.playerName);

        private static bool LocalAlive(PlayerAvatar av) =>
            av != null && !av.isDisabled && (av.playerHealth == null || av.playerHealth.health > 0);

        // ------------------------------------------------------------------ damage trigger (local player)

        internal static void OnDamage(PlayerAvatar av, int taken, string source)
        {
            if (!LevelState.Playable()) { Kit.Info($"damage {taken} ({source}) ignored: not in a playable level"); return; }
            if (!LocalAlive(av)) { Kit.Info($"damage {taken} ({source}): player did not survive, no roll"); return; }

            float baseChance = Rules.Chance(taken);
            float mult = Plugin.ChanceMultiplier.Value;
            float chance = Mathf.Clamp01(baseChance * mult);
            float r = Random.value;
            bool hit = chance > 0f && r < chance;
            Kit.Info($"roll: {taken} damage ({source}), health {av.playerHealth.health}, chance {chance:0.000} " +
                     $"(base {baseChance:0.000} x {mult:0.##}), rolled {r:0.000} -> {(hit ? "LOSE A PART" : "no")}");
            if (!hit) return;

            int part = Rules.Pick(Local, Random.value);
            if (part == 0) { Kit.Info("roll hit, but nothing is left to lose"); return; }
            DetachLocal(part, "damage");
        }

        // ------------------------------------------------------------------ local changes

        internal static void DetachLocal(int part, string why)
        {
            PlayerAvatar av = PlayerAvatar.instance;
            if (!LevelState.Playable() || !LocalAlive(av)) { Kit.Info("detach ignored: not alive in a playable level"); return; }

            int old = Local;
            int next = Rules.Detach(old, part, out int spawn);
            if (next == old) { Kit.Info("detach ignored: " + Rules.Name(part) + " already missing"); return; }

            // poses are read before anything is hidden
            var spawns = new List<PartSpawn>();
            foreach (int p in Rules.PartList)
            {
                if ((spawn & p) == 0) continue;
                Body.SpawnPose(av.playerAvatarVisuals, av, p, Rules.Carried(next), out Vector3 pos, out Quaternion rot);
                spawns.Add(new PartSpawn { part = p, pos = pos, rot = rot });
            }
            Kit.Info($"DETACH {Rules.Name(part)} ({why}): {Rules.Describe(old)} -> {Rules.Describe(next)}, " +
                     $"{spawns.Count} object(s)");
            SetLocal(next, why, spawns);
        }

        internal static void ResetLocal(string why)
        {
            if (Local == 0) return;
            Kit.Info("restoring all parts: " + why);
            SetLocal(0, why, null);
        }

        private static void SetLocal(int state, string why, List<PartSpawn> spawns)
        {
            int actor = LocalId();
            var payload = BuildPayload(actor, state, why, spawns);
            Apply(actor, state, why, spawns);
            NetEvents.Raise(EvtState, payload, ReceiverGroup.Others, true);
            _nextBeat = Time.time + HeartbeatEvery;
        }

        private static object[] BuildPayload(int actor, int state, string why, List<PartSpawn> spawns)
        {
            var d = new List<object> { actor, state, why, spawns != null ? spawns.Count : 0 };
            if (spawns != null)
                foreach (PartSpawn s in spawns)
                {
                    d.Add(s.part);
                    d.Add(s.pos.x); d.Add(s.pos.y); d.Add(s.pos.z);
                    d.Add(s.rot.x); d.Add(s.rot.y); d.Add(s.rot.z); d.Add(s.rot.w);
                }
            return d.ToArray();
        }

        private static void Apply(int actor, int state, string why, List<PartSpawn> spawns)
        {
            state = Rules.Sanitize(state);
            if (!Entries.TryGetValue(actor, out Entry e)) Entries[actor] = e = new Entry();
            int old = e.state;
            e.state = state;
            e.seen = Time.time;
            if (old != state)
                Kit.Info($"state actor {actor}: {Rules.Describe(old)} -> {Rules.Describe(state)} [{state}] ({why})");

            if (state == 0) return;
            LimbProps.PrepareNow();     // every client needs the pool template before the host spawns
            if (spawns != null && LevelState.IsHost)
                foreach (PartSpawn s in spawns)
                    LimbProps.QueueSpawn(actor, s.part, s.part == Rules.Torso ? Rules.Carried(state) : 0, s.pos, s.rot);
        }

        private static void OnState(object[] d)
        {
            if (d.Length < 4) { Kit.Warn("state event: bad payload"); return; }
            int actor = NetEvents.I(d, 0), state = NetEvents.I(d, 1), n = NetEvents.I(d, 3);
            string why = NetEvents.S(d, 2) ?? "?";
            if (actor == LocalId()) return;   // we own our own state
            if (state != 0 && !LevelState.Playable()) return;   // the 2 s heartbeat repeats it once we are ready

            var spawns = new List<PartSpawn>();
            for (int i = 0; i < n && 4 + i * 8 + 7 < d.Length; i++)
            {
                int o = 4 + i * 8;
                spawns.Add(new PartSpawn
                {
                    part = NetEvents.I(d, o),
                    pos = new Vector3(NetEvents.F(d, o + 1), NetEvents.F(d, o + 2), NetEvents.F(d, o + 3)),
                    rot = new Quaternion(NetEvents.F(d, o + 4), NetEvents.F(d, o + 5), NetEvents.F(d, o + 6), NetEvents.F(d, o + 7))
                });
            }
            Apply(actor, state, why, spawns);
        }

        // ------------------------------------------------------------------ reattach

        /// <summary>Called on the holder's client. The part's owner decides.</summary>
        internal static void RequestReattach(int owner, int part, Vector3 objectPos)
        {
            int me = LocalId();
            var d = new object[] { owner, part, me, objectPos.x, objectPos.y, objectPos.z };
            Kit.Info($"reattach request: {Rules.Name(part)} of actor {owner} (holder actor {me})");
            if (owner == me) OnRequest(d);
            else NetEvents.Raise(EvtRequest, d, ReceiverGroup.Others, true);
        }

        private static void OnRequest(object[] d)
        {
            if (d.Length < 6) { Kit.Warn("reattach request: bad payload"); return; }
            int owner = NetEvents.I(d, 0), part = NetEvents.I(d, 1), holder = NetEvents.I(d, 2);
            if (owner != LocalId()) return;
            var pos = new Vector3(NetEvents.F(d, 3), NetEvents.F(d, 4), NetEvents.F(d, 5));

            PlayerAvatar av = PlayerAvatar.instance;
            if (!LocalAlive(av)) { Kit.Info("reattach refused: owner is dead"); return; }
            int state = Local;
            if (!Rules.CanReattach(state, part, holder == owner, out string reason))
            {
                Kit.Info($"reattach refused: {Rules.Name(part)} by actor {holder}: {reason}");
                return;
            }
            float dist = Body.DistanceToBody(av, pos);
            if (dist > Plugin.ReattachDistance.Value + 1f)     // slack for network lag
            {
                Kit.Info($"reattach refused: {Rules.Name(part)} is {dist:0.00} m from the body");
                return;
            }
            int next = Rules.Reattach(state, part);
            Kit.Info($"REATTACH {Rules.Name(part)} by actor {holder} at {dist:0.00} m: " +
                     $"{Rules.Describe(state)} -> {Rules.Describe(next)}");
            SetLocal(next, "reattach", null);
        }

        // ------------------------------------------------------------------ lifecycle

        /// <summary>Death or revive seen on this client for any avatar.</summary>
        internal static void ResetPlayer(PlayerAvatar p, string why)
        {
            if (p == null) return;
            int actor = PlayerUtil.ActorOf(p);
            if (actor == LocalId()) { ResetLocal(why); return; }
            if (Of(actor) != 0) Apply(actor, 0, why, null);
        }

        /// <summary>Level change / left the level: every client clears everything itself.</summary>
        internal static void ClearAll(string why)
        {
            int me = LocalId(), mine = Of(me);
            if (Entries.Count > 0) Kit.Info("clearing all limb state: " + why);
            Entries.Clear();
            if (mine != 0) NetEvents.Raise(EvtState, BuildPayload(me, 0, why, null), ReceiverGroup.Others, true);
        }

        internal static void Tick()
        {
            PlayerAvatar av = PlayerAvatar.instance;
            int me = LocalId(), mine = Of(me);
            if (mine != 0 && av != null && !LocalAlive(av)) { ResetLocal("died"); mine = 0; }

            if (mine != 0 && Time.time >= _nextBeat)
            {
                _nextBeat = Time.time + HeartbeatEvery;
                NetEvents.Raise(EvtState, BuildPayload(me, mine, "sync", null), ReceiverGroup.Others, true);
            }

            if (Time.time < _nextSweep) return;
            _nextSweep = Time.time + 0.5f;
            if (Entries.Count == 0) return;     // also keeps the menu (no player list) quiet
            List<PlayerAvatar> all = SemiFunc.PlayerGetAll();
            if (all == null || all.Count == 0) return;

            Scratch.Clear();
            foreach (KeyValuePair<int, Entry> p in Entries)
                if (p.Key != me && p.Value.state != 0) Scratch.Add(p.Key);
            foreach (int actor in Scratch)
            {
                PlayerAvatar owner = Find(actor);
                if (owner == null) { Apply(actor, 0, "left the game", null); Entries.Remove(actor); }
                else if (owner.isDisabled) Apply(actor, 0, "died", null);
                else if (Time.time - Entries[actor].seen > StaleAfter) Apply(actor, 0, "no heartbeat", null);
            }
        }
    }
}
