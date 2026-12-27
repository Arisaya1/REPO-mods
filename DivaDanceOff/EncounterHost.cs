using System.Collections.Generic;
using RepoModKit;
using UnityEngine;

namespace DivaDanceOff
{
    /// <summary>
    /// Host: the dance-off state machine. Gather -> 3 x (Round -> Mimic) -> released, or
    /// wrong/timeout -> KillWait -> Aftermath. Only one can run at a time.
    /// </summary>
    internal static class EncounterHost
    {
        private enum Stage { None, Gather, Round, Mimic, KillWait, Aftermath }
        private const float NetGrace = 1.5f, KillSeconds = 2.8f, AftermathSeconds = 6f;
        private const int Rounds = 3, GridSize = 25;

        private static Stage _stage;
        private static int _id = System.Environment.TickCount & 0xFFFFFF, _actor, _round, _pick, _correct;
        private static PlayerAvatar _victim;
        private static DivaBrain _asked;
        private static bool _acked;
        private static float _deadline, _ackDeadline;
        private static Vector3 _placedFor, _bodyPos;
        private static readonly List<DivaBrain> Dancers = new List<DivaBrain>();
        private static readonly Dictionary<int, float> Cooldowns = new Dictionary<int, float>();
        private static readonly int[] LastEmote = { -1, -1 };

        internal static bool Active => _stage != Stage.None;

        internal static bool OnCooldown(int actor) => Cooldowns.TryGetValue(actor, out float t) && Time.time < t;

        internal static void ClearCooldowns() => Cooldowns.Clear();

        internal static void Reset()
        {
            _stage = Stage.None;
            _victim = null;
            Dancers.Clear();
            Cooldowns.Clear();
        }

        internal static void Begin(DivaBrain reacher, PlayerAvatar victim)
        {
            if (Active || !LevelState.IsHost || victim == null) return;
            _actor = PlayerUtil.ActorOf(victim);
            if (EmoteLibrary.Count <= 0)
            {
                Kit.Error("no emotes loaded, cannot start a dance-off");
                Cooldowns[_actor] = Time.time + 60f;
                return;
            }

            _victim = victim;
            _id++;
            _acked = false;
            Dancers.Clear();
            Dancers.Add(reacher);
            foreach (DivaBrain b in DivaBrain.All)
                if (b != null && b != reacher && b.Spawned && Spawner.Wanted(b.who)) Dancers.Add(b);

            _stage = Stage.Gather;
            _ackDeadline = Time.time + 4f;
            _deadline = Time.time + (Dancers.Count > 1 ? 10f : 3f);
            PlaceDancers();

            int mask = 0;
            foreach (DivaBrain d in Dancers) mask |= 1 << (int)d.who;
            Kit.Info($"encounter {_id}: {reacher.who} trapped {victim.playerName} (actor {_actor}), dancers {Dancers.Count}");
            NetEvents.Broadcast(Net.Start, _id, _actor, mask, _deadline - Time.time, EmoteLibrary.Signature);
        }

        internal static void Tick()
        {
            if (!Active || !LevelState.IsHost || !Plugin.Running()) return;

            if (_stage < Stage.KillWait && !PlayerUtil.Alive(_victim)) { Abort("victim died or left"); return; }
            foreach (DivaBrain d in Dancers)
                if (d == null || !d.Spawned) { Abort("a dancer despawned"); return; }

            if (_stage < Stage.KillWait && PlayerUtil.FlatDist(PlayerUtil.Pos(_victim), _placedFor) > 2.5f)
                PlaceDancers();   // the victim got moved: dance in front of them again

            float now = Time.time;
            switch (_stage)
            {
                case Stage.Gather:
                    if (!_acked)
                    {
                        if (now > _ackDeadline)
                        {
                            int actor = _actor;
                            Abort("the victim's game did not answer (mod missing?)");
                            Cooldowns[actor] = now + 300f;
                        }
                        return;
                    }
                    if (now > _deadline)
                        foreach (DivaBrain d in Dancers) { if (!d.InPlace) d.Warp(); }
                    else
                        foreach (DivaBrain d in Dancers) { if (!d.InPlace) return; }
                    StartRound(0);
                    break;

                case Stage.Round:
                    if (now > _deadline) Fail("no pick in time");
                    break;

                case Stage.Mimic:
                    if (now <= _deadline) return;
                    if (_pick != _correct) Fail("wrong pick");
                    else if (_round + 1 < Rounds) StartRound(_round + 1);
                    else Finish("released after " + Rounds + " right picks", 1, PlayerUtil.Pos(_victim));
                    break;

                case Stage.KillWait:
                    if (now > _deadline) StartAftermath();
                    break;

                case Stage.Aftermath:
                    if (now > _deadline) Finish("done", 2, _bodyPos);
                    break;
            }
        }

        internal static void OnAck(object[] d)
        {
            if (!LevelState.IsHost || !Active) return;
            if (NetEvents.I(d, 0) == _id && NetEvents.I(d, 1) == _actor) _acked = true;
        }

        internal static void OnPick(object[] d)
        {
            if (!LevelState.IsHost || _stage != Stage.Round) return;
            if (NetEvents.I(d, 0) != _id || NetEvents.I(d, 1) != _actor || NetEvents.I(d, 2) != _round) return;
            int emote = NetEvents.I(d, 3);
            if (emote < 0) { Fail("timeout"); return; }

            _pick = emote;
            _stage = Stage.Mimic;
            float seconds = Mathf.Clamp(Cfg.Mimic.Value, 1f, 15f);
            _deadline = Time.time + seconds;
            Kit.Info($"encounter {_id}: round {_round + 1} picked {emote}, right was {_correct}");
            NetEvents.Broadcast(Net.Mimic, _id, _actor, emote, seconds);
        }

        internal static void Abort(string why)
        {
            if (!Active) return;
            Kit.Info($"encounter {_id} aborted: {why}");
            Cooldowns[_actor] = Time.time + 10f;
            _stage = Stage.None;
            NetEvents.Broadcast(Net.End, _id, _actor, 0);
            foreach (DivaBrain d in Dancers)
                if (d != null && d.Spawned) d.StartWalkOff(d.Feet);
            Dancers.Clear();
        }

        internal static void OnBrainLost(DivaBrain brain)
        {
            if (!Active || !Dancers.Contains(brain)) return;
            if (Plugin.Running()) Abort("a dancer was removed");
            else { _stage = Stage.None; Dancers.Clear(); }
        }

        private static void Finish(string why, int reason, Vector3 from)
        {
            Kit.Info($"encounter {_id}: {why}");
            Cooldowns[_actor] = Time.time + Mathf.Max(0f, Cfg.Cooldown.Value);
            _stage = Stage.None;
            NetEvents.Broadcast(Net.End, _id, _actor, reason);
            foreach (DivaBrain d in Dancers)
                if (d != null) d.StartWalkOff(from);
            Dancers.Clear();
        }

        private static void StartRound(int round)
        {
            _round = round;
            _stage = Stage.Round;
            _pick = -1;

            int n = EmoteLibrary.Count;
            int[] dance = { -1, -1 };
            foreach (DivaBrain d in Dancers)
            {
                int i = (int)d.who;
                int emote = Random.Range(0, n);
                for (int t = 0; t < 30 && (emote == LastEmote[i] || emote == dance[1 - i]); t++) emote = Random.Range(0, n);
                dance[i] = LastEmote[i] = emote;
            }
            _asked = Dancers[Random.Range(0, Dancers.Count)];
            _correct = dance[(int)_asked.who];

            float lead = Mathf.Clamp(Cfg.Watch.Value, 0f, 10f);
            float seconds = Cfg.RoundSeconds(round);
            _deadline = Time.time + lead + seconds + NetGrace;
            Kit.Info($"encounter {_id}: round {round + 1}, {seconds:0}s, Miku {dance[0]}, Teto {dance[1]}, asked {_asked.who}");
            NetEvents.Broadcast(Net.Round, _id, _actor, round, lead, seconds, dance[0], dance[1], (int)_asked.who, BuildGrid(n, dance));
        }

        /// <summary>25 emote ids, shuffled, containing every emote being danced.</summary>
        private static int[] BuildGrid(int count, int[] dance)
        {
            var grid = new List<int>(GridSize);
            foreach (int e in dance)
                if (e >= 0 && !grid.Contains(e)) grid.Add(e);

            var pool = new List<int>();
            for (int i = 0; i < count; i++)
                if (!grid.Contains(i)) pool.Add(i);
            Shuffle(pool);
            foreach (int i in pool)
                if (grid.Count < GridSize) grid.Add(i);
            while (grid.Count < GridSize) grid.Add(Random.Range(0, count));   // fewer than 25 emotes: repeats
            Shuffle(grid);
            return grid.ToArray();
        }

        private static void Shuffle(List<int> list)
        {
            for (int i = list.Count - 1; i > 0; i--)
            {
                int j = Random.Range(0, i + 1);
                (list[i], list[j]) = (list[j], list[i]);
            }
        }

        private static void Fail(string why)
        {
            // rivals: the dancer who was NOT named does the kill
            DivaBrain killer = Dancers[0];
            if (Dancers.Count > 1)
                foreach (DivaBrain d in Dancers)
                    if (d != _asked) { killer = d; break; }

            Vector3 pos = PlayerUtil.Pos(_victim);
            Vector3 dir = pos - killer.Feet;
            dir.y = 0f;
            dir = dir.sqrMagnitude > 0.01f ? dir.normalized : Vector3.forward;
            _bodyPos = pos;
            if (killer.SampleNav(pos - dir * 1.1f, 1f, out Vector3 lunge)) killer.Perform(lunge);

            _stage = Stage.KillWait;
            _deadline = Time.time + KillSeconds;
            Kit.Info($"encounter {_id}: {why}, {killer.who} kills {_victim.playerName}");
            NetEvents.Broadcast(Net.Kill, _id, _actor, (int)killer.who, pos.x, pos.y, pos.z, dir.x, dir.y, dir.z);
        }

        private static void StartAftermath()
        {
            _stage = Stage.Aftermath;
            _deadline = Time.time + AftermathSeconds;
            int n = EmoteLibrary.Count;
            for (int i = 0; i < Dancers.Count; i++)
            {
                DivaBrain d = Dancers[i];
                Vector3 away = d.Feet - _bodyPos;
                away.y = 0f;
                away = away.sqrMagnitude > 0.01f ? away.normalized : Vector3.forward;
                // two dancers fan out either side of the body
                if (Dancers.Count > 1) away = Quaternion.Euler(0f, i == 0 ? 50f : -50f, 0f) * away;
                if (d.SampleNav(_bodyPos + away * 1.3f, 1f, out Vector3 spot)) d.Perform(spot);
                NetEvents.Broadcast(Net.Dance, (int)d.who, Random.Range(0, n), AftermathSeconds);
            }
        }

        /// <summary>Spots in front of the victim, side by side for rivals, on the navmesh and in view.</summary>
        private static void PlaceDancers()
        {
            Vector3 v = PlayerUtil.Pos(_victim);
            _placedFor = v;
            Vector3 eyes = Sight.PlayerHead(_victim);
            Vector3 front = Dancers[0].Feet - v;
            front.y = 0f;
            front = front.sqrMagnitude > 0.04f ? front.normalized : Vector3.forward;

            int count = Dancers.Count;
            float dist = count > 1 ? 2.3f : 1.9f;
            var spots = new Vector3[count];
            float[] angles = { 0f, 35f, -35f, 70f, -70f, 120f, -120f, 180f };
            foreach (float angle in angles)
            {
                Vector3 dir = Quaternion.Euler(0f, angle, 0f) * front;
                Vector3 side = Vector3.Cross(Vector3.up, dir) * 0.75f;
                bool ok = true;
                for (int i = 0; i < count && ok; i++)
                {
                    Vector3 want = v + dir * dist + (count > 1 ? (i == 0 ? side : -side) : Vector3.zero);
                    ok = Dancers[i].SampleNav(want, 0.7f, out spots[i])
                         && Mathf.Abs(spots[i].y - v.y) < 1.2f
                         && Sight.Clear(eyes, spots[i] + Vector3.up * 1.3f);
                }
                if (!ok) continue;
                for (int i = 0; i < count; i++) Dancers[i].Perform(spots[i]);
                return;
            }

            // nowhere clean: stay where they are (the second one comes over to the first)
            for (int i = 0; i < count; i++)
                Dancers[i].Perform(i == 0 ? Dancers[0].Feet : Dancers[0].Feet + Vector3.Cross(Vector3.up, front) * 1.2f);
        }
    }
}
