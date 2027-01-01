using System;
using System.Reflection;
using BepInEx.Bootstrap;
using RepoModKit;

namespace ChibiClub
{
    /// <summary>Soft look at YandereMod (no dependency), so F9 never puts the club on top of her.</summary>
    internal static class YandereLink
    {
        private const string Guid = "com.owner.yanderemod";
        private const BindingFlags Statics = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static;

        private static Assembly Plugin()
        {
            return Chainloader.PluginInfos.TryGetValue(Guid, out var info) && !ReferenceEquals(info.Instance, null)
                ? info.Instance.GetType().Assembly : null;
        }

        internal static bool Installed => Plugin() != null;

        /// <summary>She is in the level, or queued to appear.</summary>
        internal static bool Active()
        {
            try
            {
                Assembly a = Plugin();
                if (a == null) return false;
                Type view = a.GetType("YandereMod.YumiView");
                if (view == null) Kit.Warn("YandereMod.YumiView not found, cannot tell whether she is out");
                object current = view?.GetField("Current", Statics)?.GetValue(null);
                if (current is UnityEngine.Object o && o != null) return true;
                object queued = a.GetType("YandereMod.Director")?.GetField("_wantSpawn", Statics)?.GetValue(null);
                return queued is bool b && b;
            }
            catch (Exception e)
            {
                Kit.Warn("YandereMod check failed: " + e.Message);
                return false;
            }
        }
    }
}
