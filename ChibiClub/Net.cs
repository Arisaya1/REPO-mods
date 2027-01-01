using System.Collections.Generic;
using ExitGames.Client.Photon;
using Photon.Realtime;
using RepoModKit;
using UnityEngine;

namespace ChibiClub
{
    internal enum Fx { Sound = 1, ChibiDeath, Gift, Kill, GirlGone }

    /// <summary>RaiseEvent codes 111-113. The host decides, everyone (host included) plays the result.</summary>
    internal static class Net
    {
        private const byte EvSpawn = 111, EvState = 112, EvFx = 113;

        internal static void Register()
        {
            NetEvents.Register(EvSpawn, Director.OnSpawn);
            NetEvents.Register(EvState, Director.OnState);
            NetEvents.Register(EvFx, Director.OnFx);
        }

        internal static Vector3 V(object[] d, int i) => new Vector3(NetEvents.F(d, i), NetEvents.F(d, i + 1), NetEvents.F(d, i + 2));

        private static void Add(List<object> to, Vector3 v)
        {
            to.Add(v.x);
            to.Add(v.y);
            to.Add(v.z);
        }

        /// <summary>[girl pos, girl yaw, count, chibi positions...]</summary>
        internal static void Spawn(Vector3 girl, float yaw, List<Vector3> chibis)
        {
            var d = new List<object>();
            Add(d, girl);
            d.Add(yaw);
            d.Add(chibis.Count);
            foreach (Vector3 p in chibis) Add(d, p);
            NetEvents.Broadcast(EvSpawn, d.ToArray());
        }

        /// <summary>~10 Hz, unreliable, others only (the host already is the truth).</summary>
        internal static void State(List<ChibiBrain> chibis, GirlBrain girl)
        {
            var d = new List<object> { chibis.Count };
            foreach (ChibiBrain c in chibis)
            {
                ChibiView v = c.View;
                d.Add(v.Id);
                Add(d, v.transform.position);
                d.Add(v.transform.eulerAngles.y);
                d.Add((int)v.Pose);
                d.Add(v.HasAim ? 1 : 0);
                Add(d, v.Aim);
            }
            d.Add(girl != null ? 1 : 0);
            if (girl != null)
            {
                GirlView v = girl.View;
                Add(d, v.transform.position);
                d.Add(v.transform.eulerAngles.y);
                d.Add((int)v.Pose);
                d.Add(v.HasAim ? 1 : 0);
                Add(d, v.Aim);
            }
            NetEvents.Raise(EvState, d.ToArray(), ReceiverGroup.Others, false);
        }

        /// <summary>A noise from a chibi, or from the girl when id is -1.</summary>
        internal static void Sound(int id, Snd sound) => NetEvents.Broadcast(EvFx, (int)Fx.Sound, id, (int)sound);

        internal static void ChibiDeath(int id, Vector3 floor) =>
            NetEvents.Broadcast(EvFx, (int)Fx.ChibiDeath, id, floor.x, floor.y, floor.z, Random.Range(1, 1000000));

        internal static void Gift(int actor, int amount, Vector3 at) => NetEvents.Broadcast(EvFx, (int)Fx.Gift, actor, amount, at.x, at.y, at.z);

        internal static void Kill(int actor, Vector3 floor) =>
            NetEvents.Broadcast(EvFx, (int)Fx.Kill, actor, floor.x, floor.y, floor.z, Random.Range(1, 1000000));

        internal static void GirlGone(string why) => NetEvents.Broadcast(EvFx, (int)Fx.GirlGone, why);
    }
}
