using System.Collections.Generic;
using RepoModKit;
using UnityEngine;
using UnityEngine.AI;
using YandereMod.Logic;

namespace YandereMod
{
    /// <summary>Glue between network events, level lifecycle and the host-side Brain.</summary>
    internal static class Director
    {
        private static bool _wantSpawn;
        private static float _nextTry;
        private static int _tries;

        internal static Brain Brain => YumiView.Current != null ? YumiView.Current.GetComponent<Brain>() : null;

        private static int LevelKey => LevelGenerator.Instance != null ? LevelGenerator.Instance.GetInstanceID() : 0;

        // ------------------------------------------------------------------ level lifecycle
        internal static void NewLevel()
        {
            _wantSpawn = false;
            _tries = 0;
            ResetExtras();
            if (YumiView.Current != null && YumiView.Current.LevelKey != LevelKey) OnDespawn();
        }

        internal static void LeftLevel()
        {
            _wantSpawn = false;
            OnDespawn();
            ResetExtras();
        }

        private static void ResetExtras()
        {
            DoorLock.Reset();
            Traps.Clear();
            if (ClientFx.Instance != null) ClientFx.Instance.ResetAll();
            if (Grip.Instance != null) Grip.Instance.End();
            Balloon.Clear();
        }

        internal static void HostRoll()
        {
            if (YumiView.Current != null) return;
            int? winner = StalkerLink.Winner();
            bool hit;
            if (winner == null) hit = LevelState.Roll(Cfg.SpawnChance.Value, false, "Yumi spawn");
            else
            {
                hit = winner == StalkerLink.Her;
                Kit.Info($"roll Yumi spawn: ChibiClub shared roll, winner {winner} -> {(hit ? "YES" : "no")}");
            }
            if (hit) { _wantSpawn = true; _nextTry = Time.time; }
        }

        internal static void Tick()
        {
            if (!_wantSpawn || Time.time < _nextTry || !LevelState.Playable() || !LevelState.IsHost) return;
            _nextTry = Time.time + 1f;
            if (TrySpawn()) _wantSpawn = false;
            else if (++_tries % 10 == 1) Kit.Info("spawn: no navmesh spot near a player yet, retrying (try " + _tries + ")");
        }

        internal static bool SpawnReady()
        {
            PlayerAvatar p = SemiFunc.PlayerAvatarLocal();
            return p != null && Nav.TryFilter(PlayerUtil.Pos(p), out _);
        }

        /// <summary>F9: spawn now, or bring her to the host.</summary>
        internal static void ForceSpawn()
        {
            Brain b = Brain;
            if (b != null) { b.TeleportNear(SemiFunc.PlayerAvatarLocal(), 3f, 7f, "F9"); return; }
            if (StalkerLink.Winner() == StalkerLink.Club) { Kit.Info("F9 refused: ChibiClub won this level's stalker roll"); return; }
            _wantSpawn = false;
            if (!TrySpawn(SemiFunc.PlayerAvatarLocal())) { _wantSpawn = true; _nextTry = Time.time + 1f; }
        }

        private static bool TrySpawn(PlayerAvatar target = null)
        {
            if (YumiView.Current != null) return true;
            if (target == null)
            {
                var alive = new List<PlayerAvatar>();
                foreach (PlayerAvatar p in SemiFunc.PlayerGetAll()) if (PlayerUtil.Alive(p)) alive.Add(p);
                if (alive.Count == 0) return false;
                target = alive[Random.Range(0, alive.Count)];
            }
            Vector3 at = PlayerUtil.Pos(target);
            if (!Nav.TryFilter(at, out NavMeshQueryFilter filter)) return false;
            if (!Nav.SpotNear(filter, at, 4f, 10f, true, out Vector3 spot) && !Nav.SpotNear(filter, at, 1.5f, 6f, false, out spot)) return false;

            Vector3 look = at - spot; look.y = 0f;
            float yaw = look.sqrMagnitude > 0.01f ? Quaternion.LookRotation(look).eulerAngles.y : 0f;
            YumiView view = YumiView.Create(spot, yaw);

            // agent type must be set while the component is disabled, or Unity tries to place a default agent first
            view.gameObject.SetActive(false);
            NavMeshAgent agent = view.gameObject.AddComponent<NavMeshAgent>();
            agent.enabled = false;
            Brain brain = view.gameObject.AddComponent<Brain>();
            view.gameObject.SetActive(true);
            Stage.For(view);
            brain.Init(agent, filter, spot);

            Kit.Info($"SPAWN at {spot} near {Name(target)} (agentType {filter.agentTypeID}, areaMask {filter.areaMask})");
            Net.Spawn(spot, yaw, brain.Mood.Strikes, PlayerUtil.ActorOf(target));   // she greets whoever becomes her darling
            return true;
        }

        internal static string Name(PlayerAvatar p) => p == null ? "nobody" : (string.IsNullOrEmpty(p.playerName) ? "player" : p.playerName) + "#" + PlayerUtil.ActorOf(p);

        internal static PlayerAvatar ByActor(int actor)
        {
            if (!SemiFunc.IsMultiplayer()) return SemiFunc.PlayerAvatarLocal();
            foreach (PlayerAvatar p in SemiFunc.PlayerGetAll())
                if (PlayerUtil.ActorOf(p) == actor) return p;
            return null;
        }

        // ------------------------------------------------------------------ host: input
        internal static void OnSpeech(PlayerAvatar sender, string text, string source)
        {
            if (!LevelState.IsHost || string.IsNullOrWhiteSpace(text)) return;
            Brain b = Brain;
            if (b == null) { Kit.Info($"{source} from {Name(sender)} ignored, she is not here: \"{text}\""); return; }
            b.Hear(sender, text, source);
        }

        internal static void OnClientSpeech(int actor, string source, string text)
        {
            if (LevelState.IsHost) OnSpeech(ByActor(actor), text, source);
        }

        /// <summary>Anything the game's monsters would hear (impacts, shots, doors): she hears it too.</summary>
        internal static void OnNoise(Vector3 at, float reach)
        {
            Brain b = Brain;
            if (b != null && LevelState.IsHost) b.HeardSound(at, reach);
        }

        /// <summary>A player did something to her (broke out of her arms, grabbed at her).</summary>
        internal static void OnAct(int actor, Act what, int arg)
        {
            Brain b = Brain;
            if (b != null && LevelState.IsHost) b.OnAct(ByActor(actor), what, arg);
        }

        // ------------------------------------------------------------------ everyone: events
        internal static void OnSpawn(Vector3 pos, float yaw, int strikes, int target)
        {
            if (LevelState.IsHost) return;
            EnsureView(pos, yaw);
            YumiView.Current.SetStrikes(strikes, false);
            YumiView.Current.SetNet(pos, yaw, 0, target);
            Kit.Info("spawn event at " + pos);
        }

        internal static void OnState(Vector3 pos, float yaw, int strikes, int flags, int target)
        {
            if (LevelState.IsHost) return;
            EnsureView(pos, yaw);
            YumiView.Current.SetStrikes(strikes, true);
            YumiView.Current.SetNet(pos, yaw, flags, target);
            int resting = (flags >> Net.BaseShift) & Net.BaseMask;
            if (resting < Show.Bases.Length) Stage.Current.SetBase(Show.Bases[resting]);
        }

        private static void EnsureView(Vector3 pos, float yaw)
        {
            if (YumiView.Current != null && YumiView.Current.LevelKey != LevelKey) OnDespawn();
            if (YumiView.Current == null) YumiView.Create(pos, yaw);
        }

        internal static void OnShow(string once, string emote, string sfx, int variant)
        {
            Stage stage = Stage.Current;
            if (stage != null) stage.Act(once, emote, sfx, variant);
        }

        internal static void OnMood(int strikes, int previous, string cause)
        {
            YumiView v = YumiView.Current;
            Kit.Info($"MOOD {previous} -> {strikes} ({cause})");
            if (v == null) return;
            v.SetStrikes(strikes, true);
            if (strikes > previous) Voice.PlaySfx("strike_sting", v.transform, v.transform.position + Vector3.up);
        }

        internal static void OnSwing(int victim)
        {
            Kit.Info("SWING at player #" + victim);
            if (YumiView.Current != null) YumiView.Current.StartSwing();
        }

        internal static void OnHit(int victim, Vector3 dir, int kind, Vector3 at)
        {
            Kit.Info($"HIT player #{victim} with {(kind == Net.HitBat ? "swing" : "thrown loot")} at {at}");
            if (kind == Net.HitBat)
            {
                Voice.PlaySfx("knife_hit", null, at);
                Voice.PlaySfx("bonk", null, at);
                Voice.PlaySfx("splat", null, at, 0.6f);
            }
            else Voice.PlaySfx("bonk", null, at, 0.8f);
            if (victim == PlayerUtil.LocalActor()) Victim.Apply(kind, dir);
        }

        internal static void OnFx(object[] d)
        {
            int me = PlayerUtil.LocalActor();
            ClientFx fx = ClientFx.Instance;
            Stage stage = Stage.Current;
            switch ((FxKind)NetEvents.I(d, 0))
            {
                case FxKind.Sign: if (stage != null) stage.Sign(NetEvents.S(d, 1), NetEvents.F(d, 2)); break;
                case FxKind.Prompt: if (stage != null) stage.Prompt(NetEvents.I(d, 1), NetEvents.I(d, 2)); break;
                case FxKind.Gift: if (stage != null) stage.Gift(NetEvents.I(d, 1), Net.V(d, 2)); break;
                case FxKind.Heart:
                    if (stage != null) stage.Heart(NetEvents.I(d, 1), NetEvents.I(d, 2), NetEvents.F(d, 3), Net.V(d, 4));
                    break;
                case FxKind.Music: if (stage != null) stage.Music(NetEvents.I(d, 1) != 0); break;
                case FxKind.Burst: Burst.Spawn(Net.V(d, 1), NetEvents.I(d, 4)); break;
                case FxKind.Tap: if (NetEvents.I(d, 1) == me && fx != null) fx.Tap(); break;
                case FxKind.Steps: if (NetEvents.I(d, 1) == me && fx != null) fx.Steps(NetEvents.F(d, 2)); break;
                case FxKind.Look: if (NetEvents.I(d, 1) == me && fx != null) fx.Look(Net.V(d, 2), NetEvents.F(d, 5)); break;
                case FxKind.Helium: if (fx != null) fx.Helium(ByActor(NetEvents.I(d, 1)), NetEvents.F(d, 2)); break;
                case FxKind.Balloon: Balloon.Tie(ByActor(NetEvents.I(d, 1)), NetEvents.F(d, 2)); break;
                case FxKind.TrapSpawn:
                    Traps.Spawn(NetEvents.I(d, 1), (TrapType)NetEvents.I(d, 2), NetEvents.I(d, 3), Net.V(d, 4), NetEvents.F(d, 7), NetEvents.F(d, 8));
                    break;
                case FxKind.TrapFire: Traps.Fire(NetEvents.I(d, 1)); break;
                case FxKind.TrapRemove: Traps.Remove(NetEvents.I(d, 1)); break;
                case FxKind.Prank:
                    Kit.Info($"PRANK hit on player #{NetEvents.I(d, 1)}");
                    Voice.PlaySfx("bonk", null, Net.V(d, 8), 0.8f);
                    if (NetEvents.I(d, 1) == me) Victim.Prank(Net.V(d, 2), NetEvents.I(d, 5), NetEvents.F(d, 6), NetEvents.F(d, 7));
                    break;
                case FxKind.Release: if (NetEvents.I(d, 1) == me && fx != null) fx.ReleaseGrip(NetEvents.I(d, 2)); break;
                case FxKind.Flashlight: if (NetEvents.I(d, 1) == me && fx != null) fx.FlashlightOff(NetEvents.F(d, 2)); break;
                case FxKind.Lights: if (fx != null) fx.Lights(Net.V(d, 1), NetEvents.F(d, 4), NetEvents.F(d, 5)); break;
                case FxKind.Jumpscare: if (NetEvents.I(d, 1) == me && fx != null) fx.Jumpscare(); break;
                case FxKind.Lock:
                    var rest = new List<Vector3>();
                    for (int i = 0; i < NetEvents.I(d, 2); i++) rest.Add(Net.V(d, 3 + i * 3));
                    DoorLock.HoldLocal(NetEvents.F(d, 1), rest);
                    break;
                case FxKind.Unlock:
                    Kit.Info("doors released: " + NetEvents.S(d, 1));
                    DoorLock.OpenLocal();
                    break;
                case FxKind.Grip:
                    if (NetEvents.I(d, 1) == me && Grip.Instance != null)
                        Grip.Instance.Begin((GripKind)NetEvents.I(d, 2), NetEvents.F(d, 3), NetEvents.I(d, 4));
                    break;
                case FxKind.GripEnd: if (NetEvents.I(d, 1) == me && Grip.Instance != null) Grip.Instance.End(); break;
                case FxKind.Blackout: if (fx != null) fx.Blackout(Net.V(d, 1), NetEvents.F(d, 4), NetEvents.F(d, 5)); break;
                case FxKind.Help: if (NetEvents.I(d, 1) == me) Victim.Help(NetEvents.I(d, 2)); break;
                case FxKind.Sound:
                    Voice.PlaySfx(NetEvents.S(d, 1), null, Net.V(d, 2), 1f, NetEvents.F(d, 5));
                    break;
            }
        }

        internal static void OnDespawn()
        {
            YumiView v = YumiView.Current;
            if (v == null) return;
            YumiView.Current = null;
            Object.Destroy(v.gameObject);
            Kit.Info("despawned");
        }

        // ------------------------------------------------------------------ debug keys
        private static void Debug(string key, System.Action<Brain> act)
        {
            Brain b = Brain;
            if (b != null) act(b);
            else Kit.Info(key + ": she is not spawned");
        }

        internal static void DebugAddStrike() => Debug("F10", b => b.DebugStrike(true));
        internal static void DebugRemoveStrike() => Debug("F11", b => b.DebugStrike(false));
        internal static void DebugNextPrank() => Debug("F6", b => b.DebugPrank());
        internal static void DebugTrap() => Debug("F7", b => b.DebugDropTrap());
        internal static void DebugFight() => Debug("F1", b => b.DebugFight());
        internal static void DebugFakeSweet() => Debug("F2", b => b.DebugFakeSweet());
        internal static void DebugAmbush() => Debug("F3", b => b.DebugAmbush());
        internal static void DebugHug() => Debug("F4", b => b.DebugHug());
        internal static void DebugDrag() => Debug("F5", b => b.DebugDrag());
        internal static void DebugNextGame() => Debug("Home", b => b.DebugNextGame());
        internal static void DebugGame(int index) => Debug("Keypad" + (index + 1), b => b.DebugGame(index));
    }
}
