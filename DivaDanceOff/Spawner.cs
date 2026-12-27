using RepoModKit;
using UnityEngine;

namespace DivaDanceOff
{
    /// <summary>Host: who is in this level (once-per-level roll or F9) and getting them spawned.</summary>
    internal static class Spawner
    {
        private static int _mask, _cycle = -1;
        private static bool _forced;
        private static readonly float[] NextTry = new float[2];

        /// <summary>True after a force start: she spawns close to the players instead of far away.</summary>
        internal static bool SpawnNear { get; private set; }

        internal static bool Wanted(DivaId id) => (_mask & (1 << (int)id)) != 0;

        internal static void Reset()
        {
            _mask = 0;
            _forced = false;
            SpawnNear = false;
            NextTry[0] = NextTry[1] = 0f;
        }

        internal static void Roll()
        {
            float both = Mathf.Clamp01(Cfg.ChanceBoth.Value), one = Mathf.Clamp01(Cfg.ChanceOne.Value);
            float r = Random.value;
            int mask = r < both ? 3 : r < both + one ? (Random.value < 0.5f ? 1 : 2) : 0;
            Kit.Info($"roll: both {both:0.00}, one {one:0.00}, rolled {r:0.000} -> {Describe(mask)}" + (_forced ? " (ignored, F9 already used)" : ""));
            if (_forced) return;
            _mask = mask;
        }

        internal static void ForceCycle()
        {
            _cycle = (_cycle + 1) % 3;
            EncounterHost.Abort("force start");
            EncounterHost.ClearCooldowns();
            _mask = _cycle + 1;   // 1 = Miku, 2 = Teto, 3 = both
            _forced = true;
            SpawnNear = true;
            NextTry[0] = NextTry[1] = 0f;
            Kit.Info("force start: " + Describe(_mask));
            foreach (DivaBrain b in DivaBrain.All)
                if (b != null && Wanted(b.who) && b.Spawned) { b.StartRoam(); b.Relocate(true); }
            // unwanted ones despawn in their own tick
        }

        internal static void Tick()
        {
            if (_mask == 0 || !LevelState.IsHost || !LevelState.Playable()) return;
            for (int i = 0; i < 2; i++)
            {
                DivaId id = (DivaId)i;
                if (!Wanted(id) || DivaBrain.Get(id) != null || Time.time < NextTry[i]) continue;
                if (!DivaEnemy.Of(id).Ready) continue;
                NextTry[i] = Time.time + 20f;   // the game spawns over several frames
                Kit.Info("spawning " + id);
                DivaEnemy.Of(id).Spawn(SpawnPosition());
            }
        }

        private static Vector3 SpawnPosition()
        {
            LevelGenerator lg = LevelGenerator.Instance;
            if (lg != null && lg.LevelPathPoints != null)
                for (int i = 0; i < 30 && lg.LevelPathPoints.Count > 0; i++)
                {
                    LevelPoint p = lg.LevelPathPoints[Random.Range(0, lg.LevelPathPoints.Count)];
                    if (p != null && !p.Truck) return p.transform.position;
                }
            return Vector3.zero;
        }

        private static string Describe(int mask) => mask == 3 ? "BOTH" : mask == 1 ? "Miku" : mask == 2 ? "Teto" : "nobody";
    }
}
