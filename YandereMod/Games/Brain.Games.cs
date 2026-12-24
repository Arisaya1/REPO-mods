using System.Collections.Generic;
using RepoModKit;
using UnityEngine;
using UnityEngine.AI;

namespace YandereMod
{
    /// <summary>
    /// Mini games, taught without a word: gestures, sounds and symbols over her head. At 0-2 strikes (or after praise) she
    /// sometimes comes over and asks; the interact key accepts. Winning cheers her up (one strike forgotten), losing gets
    /// teased, walking out is a strike or a spiteful prank. Each game is one job; the games are in this folder.
    /// </summary>
    internal sealed partial class Brain
    {
        private enum Game { HideSeek, RedLight, WhichHand, Tag, Charades, CopyMe, HotPotato, Staring, Treasure }

        private const int GameCount = 9;
        private const float AskFor = 11f;

        private MiniGame _game;
        private float _nextGame, _gameEnded = -100f;
        private readonly List<Game> _bag = new List<Game>();   // not yet played this round
        private Game? _lastGame;
        private int _debugGame;

        private abstract class MiniGame
        {
            internal Brain B;
            internal PlayerAvatar Who;
            internal int Actor;
            internal bool Inviting, Over, Closed, KeepSign;
            internal float Started, AskedAt, NextBeckon;

            internal abstract string Name { get; }
            internal abstract string Icon { get; }
            internal virtual float QuitDistance => 30f;    // further than this from the anchor is walking out; 0 = anywhere
            internal virtual float MonsterRadius => 9f;    // a monster this close to them stops the game; 0 = never
            internal virtual Vector3 Anchor => B.transform.position;

            protected Vector3 Them => PlayerUtil.Pos(Who);
            protected float Gap => B.Flat(Them);

            /// <summary>Close enough to touch, with nothing in between.</summary>
            protected bool InReach(float range) => Gap < range && Mathf.Abs(Them.y - B.transform.position.y) < 1.5f &&
                Nav.Clear(B.transform.position + Vector3.up, Them + Vector3.up);

            internal virtual bool Prepare() => true;
            internal virtual void Begin(float now) { }
            internal abstract void Tick(float now);
            internal virtual void Choose(int choice, float now) { }
            internal virtual void Cleanup() { }

            protected void Won(string why) => B.GameWon(this, why);
            protected void Lost(string why) => B.GameLost(this, why);
            protected void Cancel(string why) => B.GameCancel(this, why);

            /// <summary>Stand still and keep her eyes on them.</summary>
            protected void Watch()
            {
                B.Hold();
                B.LookAt(Them);
            }
        }

        private static MiniGame Make(Game kind)
        {
            switch (kind)
            {
                case Game.HideSeek: return new HideSeek();
                case Game.RedLight: return new RedLight();
                case Game.WhichHand: return new WhichHand();
                case Game.Tag: return new Tag();
                case Game.Charades: return new Charades();
                case Game.CopyMe: return new CopyMe();
                case Game.HotPotato: return new HotPotato();
                case Game.Staring: return new Staring();
                default: return new Treasure();
            }
        }

        // ------------------------------------------------------------------ when
        private bool MayPlay() => PlayerUtil.Alive(_her) && !_her.isTumbling && !DoorLock.InSafeZone(_her) &&
            !DoorLock.EnemyNear(PlayerUtil.Pos(_her), 14f) &&
            (RoundDirector.instance == null || !RoundDirector.instance.allExtractionPointsCompleted);

        private void GameDirector(float now, float distance)
        {
            if (!Cfg.Games.Value || _game != null || now < _nextGame || now < _reactUntil || Mood.Strikes > 2) return;
            if (distance > 14f || !MayPlay()) { _nextGame = now + 10f; return; }
            OfferGame();
        }

        /// <summary>A kind word can put her in the mood to play.</summary>
        private void GameAfterPraise()
        {
            if (!Cfg.Games.Value || _game != null || Mood.Strikes > 2 || Time.time - _gameEnded < 60f ||
                Random.value > Cfg.GameOnPraise.Value) return;
            Later(2.5f, () =>
            {
                if (_state == S.Follow && _game == null && Mood.Strikes <= 2 && MayPlay()) OfferGame();
            });
        }

        /// <summary>A random game that works here; none comes round again before the others have had a turn.</summary>
        private void OfferGame()
        {
            _nextGame = Time.time + Cfg.GameEvery.Value * Random.Range(0.7f, 1.3f);
            for (int round = 0; round < 2; round++)
            {
                if (_bag.Count == 0 || round == 1)
                {
                    _bag.Clear();
                    for (int i = 0; i < GameCount; i++) _bag.Add((Game)i);
                }
                var order = new List<Game>(_bag);
                while (order.Count > 0)
                {
                    Game kind = order[Random.Range(0, order.Count)];
                    order.Remove(kind);
                    if (kind != _lastGame && StartGame(kind, true)) return;
                }
            }
            Kit.Info("no game is possible here");
        }

        private bool StartGame(Game kind, bool invite)
        {
            MiniGame g = Make(kind);
            g.B = this;
            g.Who = _her;
            g.Actor = PlayerUtil.ActorOf(_her);
            if (!g.Prepare()) { Kit.Info($"game {g.Name}: not possible right now"); return false; }
            if (_state != S.Follow) DropErrand("game time");
            _lastGame = kind;
            _bag.Remove(kind);
            g.Inviting = invite;
            g.Started = Time.time;
            StartJob("playing " + g.Name, GameStep, true);
            _job.End = () => CloseGame(g);
            _game = g;
            Kit.Info($"game {g.Name}: {(invite ? "asking " : "starting with ")}{Director.Name(_her)}");
            if (!invite) g.Begin(Time.time);
            return true;
        }

        // ------------------------------------------------------------------ running
        private bool GameStep(float now)
        {
            MiniGame g = _game;
            if (g == null || g.Over) return true;
            if (!PlayerUtil.Alive(g.Who)) GameCancel(g, "they are gone");
            else if (now > g.Started + 200f) GameCancel(g, "it went on too long");
            else if (RoundDirector.instance != null && RoundDirector.instance.allExtractionPointsCompleted) GameCancel(g, "time to leave");
            else if (g.MonsterRadius > 0f && DoorLock.EnemyNear(PlayerUtil.Pos(g.Who), g.MonsterRadius)) GameCancel(g, "a monster");
            else if (g.Inviting) Invite(g, now);
            else if (DoorLock.InSafeZone(g.Who)) GameQuit(g, "hid in the truck or at an extraction point");
            else if (g.QuitDistance > 0f && PlayerUtil.FlatDist(PlayerUtil.Pos(g.Who), g.Anchor) > g.QuitDistance) GameQuit(g, "walked off");
            else g.Tick(now);
            return g.Over;
        }

        private void Invite(MiniGame g, float now)
        {
            Vector3 p = PlayerUtil.Pos(g.Who);
            if (g.AskedAt <= 0f)
            {
                if (Flat(p) > 2.8f || !Nav.Clear(transform.position + Vector3.up, p + Vector3.up))
                {
                    MoveTo(p, Flat(p) > 8f ? Cfg.RunSpeed.Value : Cfg.FollowSpeed.Value, 2.2f);
                    if (now > g.Started + 15f) { g.Over = true; Kit.Info("could not get to them to ask"); }
                    return;
                }
                g.AskedAt = now;
                g.NextBeckon = now + 3.5f;
                Show.Act("beckon", Emotes.Question, "giggle");
                Show.Sign(g.Icon + "\nE", AskFor);
                Net.Prompt(g.Actor, 1);
            }
            Hold();
            LookAt(p);
            if (now >= g.NextBeckon) { g.NextBeckon = now + 3.5f; Show.Once("beckon"); }
            if (now < g.AskedAt + AskFor) return;
            g.Over = true;
            Show.Act("shake_head", Emotes.Sweat, "sob");
            Kit.Info($"game {g.Name}: no answer");
        }

        /// <summary>Their interact key: 0 accepts her invitation, 1 or 2 picks a hand.</summary>
        internal void OnInteract(PlayerAvatar who, int choice)
        {
            MiniGame g = _game;
            if (g == null || g.Over || who != g.Who) return;
            if (choice == 0 && g.Inviting)
            {
                g.Inviting = false;
                g.Started = Time.time;
                Net.Prompt(g.Actor, 0);
                Show.NoSign();
                Show.Act("clap", Emotes.Heart, "giggle");
                Kit.Info($"game {g.Name}: accepted");
                g.Begin(Time.time);
            }
            else if (choice > 0 && !g.Inviting) g.Choose(choice, Time.time);
        }

        // ------------------------------------------------------------------ how it ends
        private void GameWon(MiniGame g, string why)
        {
            g.Over = g.KeepSign = true;
            int before = Mood.Strikes;
            if (Mood.Please(Time.time)) Net.Mood(Mood.Strikes, before, "game");
            _happyUntil = Time.time + 30f;
            React(Feel.Win);
            Net.Sound("sparkle", transform.position + Vector3.up, 20f);
            Show.Sign("H H H", 3f);
            Kit.Info($"game {g.Name} WON ({why}), strikes {before} -> {Mood.Strikes}");
        }

        private void GameLost(MiniGame g, string why)
        {
            g.Over = g.KeepSign = true;
            Mood.Attend(Time.time, 60f);   // she enjoyed it all the same
            React(Feel.Lose);
            Show.Sign("x", 2.5f);
            Kit.Info($"game {g.Name} lost ({why})");
        }

        private void GameQuit(MiniGame g, string why)
        {
            g.Over = g.KeepSign = true;
            Show.Sign("b", 3f);
            Kit.Info($"game {g.Name} QUIT ({why})");
            PlayerAvatar who = g.Who;
            if (Mood.Strikes < 1 || Random.value < 0.5f) Later(0.5f, () => Offence(who, "walked out on her game"));
            else Later(1.5f, SpitePrank);
        }

        private void GameCancel(MiniGame g, string why)
        {
            g.Over = true;
            Show.Act(null, Emotes.Sweat, "gasp");
            Kit.Info($"game {g.Name} called off ({why})");
        }

        private void SpitePrank()
        {
            if (_state != S.Follow || Mood.Strikes > 3 || !PlayerUtil.Alive(_her)) return;
            var spite = new List<Prank> { Prank.PhantomSteps, Prank.Flashlight, Prank.Popper, Prank.ShoulderTap, Prank.Lights, Prank.Jumpscare };
            _forced = Mood.Strikes < 2;
            while (spite.Count > 0)
            {
                Prank k = spite[Random.Range(0, spite.Count)];
                spite.Remove(k);
                if (TryPrank(k)) break;
            }
            if (_state == S.Follow) _forced = false;
        }

        private void CloseGame(MiniGame g)
        {
            if (g == null || g.Closed) return;
            g.Closed = g.Over = true;
            g.Cleanup();
            Net.Prompt(g.Actor, 0);
            Net.Music(false);
            if (!g.KeepSign) Show.NoSign();
            if (_game == g) _game = null;
            _gameEnded = Time.time;
            _nextGame = Mathf.Max(_nextGame, Time.time + 90f);   // not another one straight away
            _nextMischief = Mathf.Max(_nextMischief, Time.time + 20f);
        }

        private void EndGame() => CloseGame(_game);

        // ------------------------------------------------------------------ debug keys
        internal void DebugNextGame()
        {
            for (int i = 0; i < GameCount; i++)
                if (DebugGame(_debugGame++ % GameCount)) return;
            Kit.Info("Home: no game is possible here");
        }

        internal bool DebugGame(int index)
        {
            if (Mood.Strikes >= 4) { Kit.Info("debug game: not while she is snapped"); return false; }
            if (_her == null) Imprint(SemiFunc.PlayerAvatarLocal(), "debug key");
            if (_game != null) { EndGame(); Go(S.Follow, "debug: another game"); }
            else if (_state != S.Follow) DropErrand("debug game");
            if (_state != S.Follow || !PlayerUtil.Alive(_her)) return false;
            if (Flat(PlayerUtil.Pos(_her)) > 14f) TeleportNear(_her, 3f, 6f, "debug game");
            return StartGame((Game)index, false);
        }

        // ------------------------------------------------------------------ shared by the games
        /// <summary>Walk to a spot `distance` in front of them. True once she is there.</summary>
        private bool ComeBefore(PlayerAvatar who, float distance)
        {
            Vector3 p = PlayerUtil.Pos(who);
            bool clear = Nav.Sample(_filter, p + Nav.ViewForward(who) * distance, 0.8f, out Vector3 spot) &&
                         Nav.Clear(p + Vector3.up, spot + Vector3.up);
            if (clear ? Flat(spot) > 0.45f : Flat(p) > distance)
            {
                MoveTo(clear ? spot : p, Flat(p) > 6f ? Cfg.RunSpeed.Value : Cfg.FollowSpeed.Value, clear ? 0.2f : distance);
                return false;
            }
            Hold();
            LookAt(p);
            return true;
        }

        private Vector3 HandPosition(string bone)
        {
            Transform hand = _view.Anim != null ? _view.Anim.Bone(bone) : null;
            return hand != null ? hand.position : transform.position + Vector3.up * 1.1f + transform.forward * 0.35f;
        }

        private float WalkDistance(Vector3 from, Vector3 to) =>
            Nav.Sample(_filter, from, 2f, out Vector3 a) && Walk(a, to, out float length) ? length : Vector3.Distance(from, to);

        /// <summary>Loot from somewhere out of sight turns up at their feet; hurt, or with none to take, they are healed.</summary>
        private void GivePrize(PlayerAvatar who)
        {
            Vector3 me = PlayerUtil.Pos(who);
            bool hurt = who.playerHealth != null && who.playerHealth.health < 60;
            if (!hurt && ValuableDirector.instance != null)
            {
                PhysGrabObject best = null;
                float value = 0f;
                foreach (ValuableObject v in ValuableDirector.instance.valuableList)
                {
                    if (v == null || v.dollarValueCurrent <= value) continue;
                    PhysGrabObject o = v.physGrabObject;
                    if (!Usable(o) || o == _stolen || o.rb.mass > Cfg.MaxCarryMass.Value ||
                        (v.volumeType != ValuableVolume.Type.Tiny && v.volumeType != ValuableVolume.Type.Small) ||
                        (o.impactDetector != null && o.impactDetector.inCart) ||
                        Vector3.Distance(o.transform.position, me) < 8f || Nav.Seen(o.transform.position)) continue;
                    RoomVolumeCheck room = v.roomVolumeCheck;
                    if (room != null && (room.inTruck || room.inExtractionPoint)) continue;
                    best = o;
                    value = v.dollarValueCurrent;
                }
                if (best != null)
                {
                    Vector3 feet = me + Nav.ViewForward(who) * 0.8f;
                    feet = Ground.Ray(feet + Vector3.up, 4f, out RaycastHit hit, transform) ? hit.point : me;
                    PutDown(best, feet, "a prize");
                    Net.Burst(feet + Vector3.up * 0.4f, 1);
                    Net.Sound("sparkle", feet + Vector3.up * 0.3f, 20f);
                    Kit.Info($"prize: {best.name} (value {value:0}) for {Director.Name(who)}");
                    return;
                }
            }
            Net.Help(PlayerUtil.ActorOf(who), Cfg.HealAmount.Value);
            Net.Sound("sparkle", me + Vector3.up, 20f);
            Kit.Info($"prize: a heal for {Director.Name(who)}");
        }
    }
}
