using System;
using System.Collections.Generic;
using Photon.Pun;
using RepoModKit;
using UnityEngine;

namespace SemiBotCurves
{
    /// <summary>
    /// Only the four slider values travel over Photon (event 164). Each client simulates the springs itself.
    /// A remote avatar gets attachments only after its owner has sent settings, i.e. has the mod.
    /// </summary>
    internal static class CurveSync
    {
        internal const byte EventCode = 164;

        private const float DebounceSeconds = 0.35f;
        private const float RefreshSeconds = 10f;

        private static readonly Dictionary<int, CurveSettings> Cache = new Dictionary<int, CurveSettings>();
        private static string _room;
        private static int _players;
        private static float _sendAt = -1f, _changedAt = -1f, _nextRefresh;
        private static int _rejected;

        internal static void Install() => NetEvents.Register(EventCode, OnEvent, anyTime: true);

        /// <summary>A local slider moved: send once it has been still for a moment.</summary>
        internal static void SettingsChanged() => _changedAt = Time.unscaledTime;

        /// <summary>Send soon (discovery, joining, a new player).</summary>
        internal static void RequestSend(float delay)
        {
            float at = Time.unscaledTime + delay;
            if (_sendAt < 0f || at < _sendAt) _sendAt = at;
        }

        internal static bool TryGet(int actor, bool local, out CurveSettings settings)
        {
            if (local) { settings = Plugin.LocalSettings; return true; }   // config only; events never touch it
            return Cache.TryGetValue(actor, out settings);
        }

        internal static void Tick()
        {
            bool inRoom = GameManager.instance != null && SemiFunc.IsMultiplayer()
                          && PhotonNetwork.InRoom && PhotonNetwork.CurrentRoom != null;
            string room = inRoom ? PhotonNetwork.CurrentRoom.Name : null;
            if (room != _room)
            {
                // actor numbers only mean something inside one room. Clear on the way out, not on the way in:
                // another player's settings can arrive before this frame notices we joined.
                if (_room != null) Cache.Clear();
                _room = room;
                _players = 0;
                if (room != null) RequestSend(0.5f);
            }
            if (!inRoom) { _sendAt = -1f; _changedAt = -1f; return; }

            int players = PhotonNetwork.CurrentRoom.PlayerCount;
            if (players > _players) RequestSend(1f);
            _players = players;

            float now = Time.unscaledTime;
            bool due = (_changedAt >= 0f && now - _changedAt >= DebounceSeconds)
                       || (_sendAt >= 0f && now >= _sendAt)
                       || now >= _nextRefresh;
            if (!due) return;

            _changedAt = -1f;
            _sendAt = -1f;
            _nextRefresh = now + RefreshSeconds;
            NetEvents.Broadcast(EventCode, Plugin.LocalSettings.ToPayload(PlayerUtil.LocalActor()));
        }

        private static void OnEvent(object[] d)
        {
            if (!CurveSettings.TryParse(d, out int actor, out CurveSettings s, out string why))
            {
                if (_rejected++ < 5) Kit.Warn("ignored event " + EventCode + ": " + why);
                return;
            }
            if (actor == PlayerUtil.LocalActor()) return;   // our own local copy, or someone claiming to be us

            bool isNew = !Cache.TryGetValue(actor, out CurveSettings old);
            Cache[actor] = s;
            if (isNew) RequestSend(1f);                     // answer a newcomer without waiting for the refresh
            if (isNew || !old.Equals(s)) Kit.Info($"settings from actor {actor} ({NameOf(actor)}): {s}");
        }

        private static string NameOf(int actor)
        {
            try
            {
                List<PlayerAvatar> all = SemiFunc.PlayerGetAll();
                if (all != null)
                    foreach (PlayerAvatar p in all)
                        if (p != null && p.photonView != null && p.photonView.OwnerActorNr == actor)
                            return p.playerName;
            }
            catch (Exception e) { Kit.Warn("player lookup failed: " + e.Message); }
            return "avatar not spawned yet";
        }
    }
}
