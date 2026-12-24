using ExitGames.Client.Photon;
using Photon.Realtime;
using RepoModKit;
using UnityEngine;

namespace YandereMod
{
    /// <summary>Sub-kinds of event 158: pranks and attacks.</summary>
    internal enum FxKind
    {
        TrapSpawn = 1, TrapFire, TrapRemove, Prank, Release, Flashlight, Lights, Jumpscare, Sound, Lock, Unlock, Grip, GripEnd, Blackout, Help,
        Sign, Prompt, Gift, Heart, Music, Burst, Tap, Steps, Look, Helium, Balloon
    }

    /// <summary>What Grip does to the victim.</summary>
    internal enum GripKind { Hug = 0, Drag = 1 }

    /// <summary>Something a player did to her (event 159, to the host).</summary>
    internal enum Act { BrokeFree = 0, Grabbed = 1, Interact = 2 }

    /// <summary>RaiseEvent codes 151-159. The host decides, everyone (host included) plays the result.</summary>
    internal static class Net
    {
        private const byte EvSpawn = 151, EvState = 152, EvShow = 153, EvMood = 154, EvSwing = 155, EvHit = 156, EvSpeech = 157, EvFx = 158, EvAct = 159;

        internal const int FlagCarry = 1, FlagChase = 2, FlagMove = 4, FlagArms = 8, FlagViolent = 16, FlagSweetFace = 32;
        internal const int BaseShift = 8, BaseMask = 31;   // her resting loop, an index into Show.Bases
        internal const int HitBat = 0, HitThrow = 1;

        internal static void Register()
        {
            NetEvents.Register(EvSpawn, d => Director.OnSpawn(V(d, 0), NetEvents.F(d, 3), NetEvents.I(d, 4), NetEvents.I(d, 5)));
            NetEvents.Register(EvState, d => Director.OnState(V(d, 0), NetEvents.F(d, 3), NetEvents.I(d, 4), NetEvents.I(d, 5), NetEvents.I(d, 6)));
            NetEvents.Register(EvShow, d => Director.OnShow(NetEvents.S(d, 0), NetEvents.S(d, 1), NetEvents.S(d, 2), NetEvents.I(d, 3)));
            NetEvents.Register(EvMood, d => Director.OnMood(NetEvents.I(d, 0), NetEvents.I(d, 1), NetEvents.S(d, 2)));
            NetEvents.Register(EvSwing, d => Director.OnSwing(NetEvents.I(d, 0)));
            NetEvents.Register(EvHit, d => Director.OnHit(NetEvents.I(d, 0), V(d, 1), NetEvents.I(d, 4), V(d, 5)));
            NetEvents.Register(EvSpeech, d => Director.OnClientSpeech(NetEvents.I(d, 0), NetEvents.S(d, 1), NetEvents.S(d, 2)));
            NetEvents.Register(EvFx, Director.OnFx);
            NetEvents.Register(EvAct, d => Director.OnAct(NetEvents.I(d, 0), (Act)NetEvents.I(d, 1), NetEvents.I(d, 2)));
        }

        internal static Vector3 V(object[] d, int i) => new Vector3(NetEvents.F(d, i), NetEvents.F(d, i + 1), NetEvents.F(d, i + 2));

        internal static void Spawn(Vector3 p, float yaw, int strikes, int target) =>
            NetEvents.Broadcast(EvSpawn, p.x, p.y, p.z, yaw, strikes, target);

        /// <summary>~10 Hz, unreliable, others only (the host already is the truth).</summary>
        internal static void State(Vector3 p, float yaw, int strikes, int flags, int target) =>
            NetEvents.Raise(EvState, new object[] { p.x, p.y, p.z, yaw, strikes, flags, target }, ReceiverGroup.Others, false);

        internal static void Show(string once, string emote, string sfx, int variant) =>
            NetEvents.Broadcast(EvShow, once, emote, sfx, variant);
        internal static void Mood(int strikes, int previous, string cause) => NetEvents.Broadcast(EvMood, strikes, previous, cause);
        internal static void Swing(int victim) => NetEvents.Broadcast(EvSwing, victim);

        internal static void Hit(int victim, Vector3 dir, int kind, Vector3 at) =>
            NetEvents.Broadcast(EvHit, victim, dir.x, dir.y, dir.z, kind, at.x, at.y, at.z);

        internal static void Speech(int actor, string source, string text) => NetEvents.SendToHost(EvSpeech, actor, source, text);

        // ------------------------------------------------------------------ pranks
        internal static void TrapSpawn(int id, int type, int variant, Vector3 p, float yaw, float size) =>
            NetEvents.Broadcast(EvFx, (int)FxKind.TrapSpawn, id, type, variant, p.x, p.y, p.z, yaw, size);
        internal static void TrapFire(int id) => NetEvents.Broadcast(EvFx, (int)FxKind.TrapFire, id);
        internal static void TrapRemove(int id) => NetEvents.Broadcast(EvFx, (int)FxKind.TrapRemove, id);

        /// <summary>A prank tumble. The victim's own client applies it and never lets it kill.</summary>
        internal static void Prank(int victim, Vector3 push, int damage, float seconds, float spin, Vector3 at) =>
            NetEvents.Broadcast(EvFx, (int)FxKind.Prank, victim, push.x, push.y, push.z, damage, seconds, spin, at.x, at.y, at.z);

        internal static void Release(int victim, int viewId) => NetEvents.Broadcast(EvFx, (int)FxKind.Release, victim, viewId);
        internal static void Flashlight(int victim, float seconds) => NetEvents.Broadcast(EvFx, (int)FxKind.Flashlight, victim, seconds);
        internal static void Lights(Vector3 p, float radius, float seconds) =>
            NetEvents.Broadcast(EvFx, (int)FxKind.Lights, p.x, p.y, p.z, radius, seconds);
        internal static void Jumpscare(int victim) => NetEvents.Broadcast(EvFx, (int)FxKind.Jumpscare, victim);
        internal static void Sound(string sfx, Vector3 p, float range) => NetEvents.Broadcast(EvFx, (int)FxKind.Sound, sfx, p.x, p.y, p.z, range);

        /// <summary>Doors are named by their closed position, which every client has.</summary>
        internal static void DoorLock(float seconds, System.Collections.Generic.List<Vector3> rest)
        {
            var payload = new System.Collections.Generic.List<object> { (int)FxKind.Lock, seconds, rest.Count };
            foreach (Vector3 p in rest) { payload.Add(p.x); payload.Add(p.y); payload.Add(p.z); }
            NetEvents.Broadcast(EvFx, payload.ToArray());
        }
        internal static void DoorUnlock(string why) => NetEvents.Broadcast(EvFx, (int)FxKind.Unlock, why);

        // ------------------------------------------------------------------ attacks
        /// <summary>The victim's own client slows them (hug: mash to break free) or holds them down (drag).</summary>
        internal static void Grip(int victim, GripKind kind, float seconds, int presses) =>
            NetEvents.Broadcast(EvFx, (int)FxKind.Grip, victim, (int)kind, seconds, presses);
        internal static void GripEnd(int victim) => NetEvents.Broadcast(EvFx, (int)FxKind.GripEnd, victim);
        internal static void Blackout(Vector3 p, float radius, float seconds) =>
            NetEvents.Broadcast(EvFx, (int)FxKind.Blackout, p.x, p.y, p.z, radius, seconds);
        /// <summary>Positive heals the victim, negative hurts (never kills).</summary>
        internal static void Help(int victim, int amount) => NetEvents.Broadcast(EvFx, (int)FxKind.Help, victim, amount);
        internal static void Act(int actor, Act what, int arg = 0) => NetEvents.SendToHost(EvAct, actor, (int)what, arg);

        // ------------------------------------------------------------------ signs, props and the newer pranks
        internal static void Sign(string text, float seconds) => NetEvents.Broadcast(EvFx, (int)FxKind.Sign, text, seconds);
        internal static void Prompt(int actor, int kind) => NetEvents.Broadcast(EvFx, (int)FxKind.Prompt, actor, kind);
        internal static void Gift(int state, Vector3 p) => NetEvents.Broadcast(EvFx, (int)FxKind.Gift, state, p.x, p.y, p.z);
        internal static void Heart(int mode, int actor, float fuse, Vector3 from) =>
            NetEvents.Broadcast(EvFx, (int)FxKind.Heart, mode, actor, fuse, from.x, from.y, from.z);
        internal static void Music(bool on) => NetEvents.Broadcast(EvFx, (int)FxKind.Music, on ? 1 : 0);
        internal static void Burst(Vector3 p, int kind) => NetEvents.Broadcast(EvFx, (int)FxKind.Burst, p.x, p.y, p.z, kind);
        internal static void Tap(int victim) => NetEvents.Broadcast(EvFx, (int)FxKind.Tap, victim);
        internal static void Steps(int victim, float seconds) => NetEvents.Broadcast(EvFx, (int)FxKind.Steps, victim, seconds);
        internal static void Look(int victim, Vector3 p, float seconds) =>
            NetEvents.Broadcast(EvFx, (int)FxKind.Look, victim, p.x, p.y, p.z, seconds);
        internal static void Helium(int victim, float seconds) => NetEvents.Broadcast(EvFx, (int)FxKind.Helium, victim, seconds);
        internal static void Balloon(int victim, float seconds) => NetEvents.Broadcast(EvFx, (int)FxKind.Balloon, victim, seconds);
    }
}
