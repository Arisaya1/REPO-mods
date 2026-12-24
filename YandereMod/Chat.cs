using System.Collections.Generic;
using RepoModKit;
using UnityEngine;

namespace YandereMod
{
    /// <summary>
    /// Gets chat text to the host. Multiplayer: the chat RPC (runs on the host for every speaker) plus the host's own
    /// confirm. Singleplayer: the confirm/send hooks, and a minimal type box if the game's chat won't open.
    /// </summary>
    internal static class Chat
    {
        private static readonly Dictionary<string, float> Recent = new Dictionary<string, float>();

        // singleplayer fallback
        private static bool _boxOpen, _boxFresh;
        private static int _keyFrame = -1;
        private static string _typed = "";

        internal static void Install(SafePatcher p)
        {
            p.Patch(typeof(ChatManager), "StateSet", prefix: SafePatcher.M(typeof(Chat), nameof(StateSetPrefix)));
            p.Patch(typeof(ChatManager), "StateInactive", postfix: SafePatcher.M(typeof(Chat), nameof(StateInactivePostfix)));
            p.Patch(typeof(PlayerAvatar), "ChatMessageSend", postfix: SafePatcher.M(typeof(Chat), nameof(SendPostfix)));
            p.Patch(typeof(PlayerAvatar), "ChatMessageSendRPC", postfix: SafePatcher.M(typeof(Chat), nameof(RpcPostfix)));
        }

        // Harmony binds by parameter name: _newState / _message must match the game.
        private static void StateSetPrefix(ChatManager __instance, ChatManager.ChatState _newState)
        {
            if (_newState == ChatManager.ChatState.Send && __instance.chatState != ChatManager.ChatState.Possessed)
                Submit(SemiFunc.PlayerAvatarLocal(), __instance.chatMessage, "chat");
        }

        private static void StateInactivePostfix(ChatManager __instance)
        {
            if (!Cfg.SingleplayerChat.Value || SemiFunc.IsMultiplayer() || !LevelState.InLevel()) return;
            if (__instance.chatState == ChatManager.ChatState.Inactive && SemiFunc.InputDown(InputKey.Chat))
            {
                Kit.Info("opening the game chat in singleplayer");
                __instance.StateSet(ChatManager.ChatState.Active);
            }
        }

        private static void SendPostfix(PlayerAvatar __instance, string _message) => Submit(__instance, _message, "chat-send");
        private static void RpcPostfix(PlayerAvatar __instance, string _message) => Submit(__instance, _message, "chat-rpc");

        private static void Submit(PlayerAvatar who, string text, string source)
        {
            try
            {
                if (who == null || string.IsNullOrWhiteSpace(text) || !LevelState.InLevel() || !LevelState.IsHost) return;
                // lines the game forces the player to say don't count
                if (who == SemiFunc.PlayerAvatarLocal() && ChatManager.instance != null && ChatManager.instance.StateIsPossessed()) return;
                // the same message arrives through more than one hook
                string key = PlayerUtil.ActorOf(who) + "|" + text.Trim().ToLowerInvariant();
                if (Recent.TryGetValue(key, out float at) && Time.unscaledTime - at < 2.5f) return;
                if (Recent.Count > 50) Recent.Clear();
                Recent[key] = Time.unscaledTime;
                Director.OnSpeech(who, text.Trim(), source);
            }
            catch (System.Exception e) { Kit.Error("chat hook: " + e); }
        }

        /// <summary>Every frame: open the type box only if the chat key did nothing in singleplayer.</summary>
        internal static void Tick()
        {
            if (!Cfg.SingleplayerChat.Value || SemiFunc.IsMultiplayer() || !LevelState.Playable())
            {
                _boxOpen = false;
                _keyFrame = -1;
                return;
            }
            if (_boxOpen)
            {
                if (PlayerController.instance != null) PlayerController.instance.InputDisable(0.2f);
                return;
            }
            if (_keyFrame < 0)
            {
                if (SemiFunc.InputDown(InputKey.Chat)) _keyFrame = Time.frameCount;
            }
            else if (Time.frameCount >= _keyFrame + 3)
            {
                _keyFrame = -1;
                ChatManager cm = ChatManager.instance;
                if (cm == null || cm.chatState == ChatManager.ChatState.Inactive)
                {
                    Kit.Info("game chat did not open, showing the singleplayer type box");
                    _boxOpen = true;
                    _boxFresh = true;
                    _typed = "";
                }
            }
        }

        internal static void DrawBox()
        {
            if (!_boxOpen) return;
            Event ev = Event.current;
            if (ev.type == EventType.KeyDown && (ev.keyCode == KeyCode.Return || ev.keyCode == KeyCode.KeypadEnter))
            {
                _boxOpen = false;
                ev.Use();
                Submit(SemiFunc.PlayerAvatarLocal(), _typed, "typebox");
                return;
            }
            if (ev.type == EventType.KeyDown && ev.keyCode == KeyCode.Escape) { _boxOpen = false; ev.Use(); return; }

            float w = Screen.width * 0.5f;
            var rect = new Rect((Screen.width - w) * 0.5f, Screen.height * 0.9f, w, 28f);
            GUI.Label(new Rect(rect.x, rect.y - 20f, w, 20f), "Say something (Enter to send, Esc to cancel)");
            GUI.SetNextControlName("YumiSay");
            _typed = GUI.TextField(rect, _typed, 100);
            GUI.FocusControl("YumiSay");
            // the keypress that opened the box must not end up in it
            if (_boxFresh && ev.type == EventType.Repaint) { _boxFresh = false; _typed = ""; }
        }
    }
}
