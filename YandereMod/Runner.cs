using System;
using BepInEx.Configuration;
using RepoModKit;
using UnityEngine;

namespace YandereMod
{
    /// <summary>Our own persistent object (the BepInEx one may not survive the game's scene loads).</summary>
    internal sealed class Runner : MonoBehaviour
    {
        internal static Runner Instance;
        private DebugKeys _keys;
        private float _nextError;

        internal void Init(ConfigFile config)
        {
            Instance = this;
            LevelState.RollDelay = Cfg.SpawnDelay.Value;
            LevelState.OnNewLevel += Director.NewLevel;
            LevelState.OnLeftLevel += Director.LeftLevel;
            LevelState.OnHostRoll += Director.HostRoll;

            _keys = new DebugKeys(config, Director.SpawnReady, Director.ForceSpawn, KeyCode.F9, true);
            _keys.AddDebugKey(KeyCode.F10, "add a strike", Director.DebugAddStrike);
            _keys.AddDebugKey(KeyCode.F11, "remove a strike", Director.DebugRemoveStrike);
            _keys.AddDebugKey(KeyCode.F6, "next prank", Director.DebugNextPrank);
            _keys.AddDebugKey(KeyCode.F7, "rig a drop trap", Director.DebugTrap);
            _keys.AddDebugKey(KeyCode.F1, "fight nearby monsters", Director.DebugFight);
            _keys.AddDebugKey(KeyCode.F2, "fake-sweet lure", Director.DebugFakeSweet);
            _keys.AddDebugKey(KeyCode.F3, "lights-off ambush", Director.DebugAmbush);
            _keys.AddDebugKey(KeyCode.F4, "back-hug", Director.DebugHug);
            _keys.AddDebugKey(KeyCode.F5, "drag and lock in", Director.DebugDrag);
            _keys.AddDebugKey(KeyCode.Home, "next mini game", Director.DebugNextGame);
            for (int i = 0; i < 9; i++)
            {
                int game = i;
                _keys.AddDebugKey(KeyCode.Keypad1 + i, "mini game " + (i + 1), () => Director.DebugGame(game));
            }
            gameObject.AddComponent<ClientFx>();
            gameObject.AddComponent<Grip>();

            StartCoroutine(Voice.Load());
            Listener.Start();
            Application.quitting += Listener.Stop;
        }

        private void Update()
        {
            try
            {
                NetEvents.EnsureSubscribed();
                LevelState.Tick();
                _keys.Tick();
                Director.Tick();
                Chat.Tick();
                Listener.Poll();
                DoorLock.HostTick();
                MicReport.Tick();
            }
            catch (Exception e)
            {
                if (Time.unscaledTime < _nextError) return;
                _nextError = Time.unscaledTime + 2f;
                Kit.Error("Update: " + e);
            }
        }

        private void OnGUI() => Chat.DrawBox();   // the player's own type box; she has no subtitles

        private void OnApplicationQuit() => Listener.Stop();
    }
}
