using System;
using System.Reflection;
using BepInEx.Bootstrap;
using RepoModKit;

namespace YandereMod
{
    /// <summary>
    /// Soft link to ChibiClub's shared per-level stalker roll, so she and the club never share a level.
    /// Looked up when asked, with no BepInDependency, so plugin load order doesn't matter.
    /// </summary>
    internal static class StalkerLink
    {
        internal const int Her = 1, Club = 2;

        /// <summary>Host only. null = ChibiClub not loaded (her own chance applies), else 0 none, 1 her, 2 the club.</summary>
        internal static int? Winner()
        {
            if (!Chainloader.PluginInfos.TryGetValue("com.owner.chibiclub", out var info) || ReferenceEquals(info.Instance, null)) return null;
            Type type = info.Instance.GetType().Assembly.GetType("ChibiClub.StalkerRoll");
            MethodInfo winner = type?.GetMethod("Winner", BindingFlags.Public | BindingFlags.Static, null, Type.EmptyTypes, null);
            if (winner == null)
            {
                Kit.Warn("ChibiClub is loaded but ChibiClub.StalkerRoll.Winner() was not found; using her own spawn chance");
                return null;
            }
            try { return (int)winner.Invoke(null, null); }
            catch (Exception e)
            {
                // fail closed: better a level without her than both at once
                Kit.Warn("ChibiClub.StalkerRoll.Winner() failed, she stays away: " + e);
                return 0;
            }
        }
    }
}
