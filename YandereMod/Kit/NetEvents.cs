using System;
using System.Collections.Generic;
using ExitGames.Client.Photon;
using Photon.Pun;
using Photon.Realtime;

namespace RepoModKit
{
    /// <summary>
    /// Photon RaiseEvent wrapper. Register(code, handler) per event; call EnsureSubscribed() every frame.
    /// Taken codes across the user's mods: 171-174 PoopMod, 181 LoudMouthMod, 191-196 MattMod,
    /// 151-159 YandereMod, 197-199 CleanupBoss. MattMod and PoopMod once BOTH used 171-174 (81 OverflowExceptions), so pick unused
    /// codes (1-199) per mod, add them here, and read payloads with F()/I()/S() instead of raw casts.
    ///   Broadcast  : handle locally + send to Others (never All + local, that runs twice). Works in singleplayer.
    ///   SendToHost : host/singleplayer handles directly, clients raise to MasterClient.
    /// Events received outside a level are dropped unless the handler was registered with anyTime=true.
    /// </summary>
    internal static class NetEvents
    {
        private struct H { public Action<object[]> fn; public bool anyTime; }
        private static readonly Dictionary<byte, H> Handlers = new Dictionary<byte, H>();
        private static LoadBalancingClient _sub;

        internal static void Register(byte code, Action<object[]> handler, bool anyTime = false)
        {
            Handlers[code] = new H { fn = handler, anyTime = anyTime };
        }

        internal static void EnsureSubscribed()
        {
            LoadBalancingClient c = PhotonNetwork.NetworkingClient;
            if (c == null || c == _sub) return;
            if (_sub != null) { try { _sub.EventReceived -= OnEvent; } catch { } }
            c.EventReceived += OnEvent;
            _sub = c;
            Kit.Info("subscribed to Photon events");
        }

        private static void OnEvent(EventData e)
        {
            if (e == null || !Handlers.ContainsKey(e.Code)) return;
            Dispatch(e.Code, e.CustomData as object[]);
        }

        private static void Dispatch(byte code, object[] d)
        {
            if (d == null || !Handlers.TryGetValue(code, out H h)) return;
            if (!h.anyTime && !LevelState.InLevel()) { Kit.Info("event " + code + " ignored (not in a level)"); return; }
            try { h.fn(d); } catch (Exception ex) { Kit.Error("event " + code + " failed: " + ex); }
        }

        internal static void Broadcast(byte code, params object[] payload)
        {
            Dispatch(code, payload);
            Raise(code, payload, ReceiverGroup.Others, true);
        }

        internal static void SendToHost(byte code, params object[] payload)
        {
            if (SemiFunc.IsMasterClientOrSingleplayer()) { Dispatch(code, payload); return; }
            Raise(code, payload, ReceiverGroup.MasterClient, true);
        }

        // Type-safe payload readers: a clashing mod's payload logs instead of throwing.
        internal static float F(object[] d, int i) { try { return Convert.ToSingle(d[i]); } catch { Kit.Warn("payload[" + i + "] not a float"); return 0f; } }
        internal static int I(object[] d, int i) { try { return Convert.ToInt32(d[i]); } catch { Kit.Warn("payload[" + i + "] not an int"); return 0; } }
        internal static string S(object[] d, int i) { return d != null && i < d.Length ? d[i] as string : null; }

        internal static void Raise(byte code, object[] payload, ReceiverGroup group, bool reliable)
        {
            if (!SemiFunc.IsMultiplayer() || !PhotonNetwork.InRoom) return;
            try
            {
                PhotonNetwork.RaiseEvent(code, payload, new RaiseEventOptions { Receivers = group },
                    reliable ? SendOptions.SendReliable : SendOptions.SendUnreliable);
            }
            catch (Exception e) { Kit.Warn("RaiseEvent " + code + " failed: " + e.Message); }
        }
    }
}
