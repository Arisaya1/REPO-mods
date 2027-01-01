using System;
using RepoModKit;
using UnityEngine;

namespace ChibiClub
{
    /// <summary>
    /// The shared per-level roll that keeps the Yandere and the club out of the same level.
    /// Public because YandereMod calls Winner() by reflection (type "ChibiClub.StalkerRoll").
    /// Rolled lazily on the host, once per level, by whoever asks first.
    /// </summary>
    public static class StalkerRoll
    {
        public const int None = 0, Yandere = 1, Club = 2;

        private static bool _has;
        private static int _key, _winner;

        /// <summary>0 = nobody, 1 = Yandere, 2 = club. Always 0 on clients and outside a run level.</summary>
        public static int Winner()
        {
            if (!TryKey(out int key)) return None;
            if (_has && key == _key) return _winner;

            float yandere = Mathf.Clamp01(Cfg.YandereChance.Value);
            float club = Mathf.Clamp01(Cfg.ClubChance.Value);
            float r = UnityEngine.Random.value;
            _winner = r < yandere ? Yandere : r < yandere + club ? Club : None;
            _key = key;
            _has = true;
            Kit.Info($"stalker roll: rolled {r:0.000} (yandere {yandere:0.00}, club {club:0.00}) -> " +
                     (_winner == Yandere ? "1 Yandere" : _winner == Club ? "2 Club" : "0 nobody"));
            return _winner;
        }

        /// <summary>Force start: the club takes this level (records 2), so the Yandere stays out of it.
        /// False if there is no run level to record it for.</summary>
        internal static bool ForceClub()
        {
            if (!TryKey(out int key)) return false;
            _key = key;
            _has = true;
            _winner = Club;
            Kit.Info("stalker roll: forced to 2 Club for this level");
            return true;
        }

        private static bool TryKey(out int key)
        {
            key = 0;
            try
            {
                LevelGenerator level = LevelGenerator.Instance;
                if (level == null || !SemiFunc.IsMasterClientOrSingleplayer()) return false;
                if (!SemiFunc.RunIsLevel() || RunManager.instance == null || RunManager.instance.levelIsShop) return false;
                key = level.GetInstanceID();
                return true;
            }
            catch (Exception e)
            {
                Kit.Warn("stalker roll: level not readable: " + e.Message);
                return false;
            }
        }
    }
}
