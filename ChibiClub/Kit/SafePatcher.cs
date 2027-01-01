using System;
using System.Reflection;
using HarmonyLib;

namespace RepoModKit
{
    /// <summary>
    /// Installs Harmony patches one target at a time, each in try/catch. Attribute PatchAll throws on the
    /// first missing target and drops the whole mod; this logs and skips it instead. Call Done() at the end
    /// for the "N applied, M skipped" line.
    /// Prefix/postfix methods may be private static; pass them as typeof(MyPatches), "Name".
    /// </summary>
    internal sealed class SafePatcher
    {
        private readonly Harmony _h;
        internal int Applied, Skipped;

        internal SafePatcher(Harmony h) { _h = h; }

        internal static MethodInfo M(Type t, string name) =>
            t.GetMethod(name, BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);

        internal bool Patch(Type target, string method, Type[] args = null, MethodInfo prefix = null, MethodInfo postfix = null)
        {
            string label = (target != null ? target.Name : "?") + "." + method;
            try
            {
                MethodInfo m = target == null ? null : (args != null ? AccessTools.Method(target, method, args) : AccessTools.Method(target, method));
                if (m == null) { Skipped++; Kit.Warn("patch skipped: " + label + " not found in this game build"); return false; }
                _h.Patch(m, prefix != null ? new HarmonyMethod(prefix) : null, postfix != null ? new HarmonyMethod(postfix) : null);
                Applied++;
                return true;
            }
            catch (Exception e)
            {
                Skipped++;
                Kit.Warn("patch failed: " + label + ": " + e.Message);
                return false;
            }
        }

        /// <summary>Patch the body of an IEnumerator method (a plain patch only wraps iterator creation).</summary>
        internal bool PatchCoroutine(Type target, string method, MethodInfo prefix = null, MethodInfo postfix = null)
        {
            string label = (target != null ? target.Name : "?") + "." + method + " (MoveNext)";
            try
            {
                MethodInfo outer = target != null ? AccessTools.Method(target, method) : null;
                MethodInfo m = outer != null ? AccessTools.EnumeratorMoveNext(outer) : null;
                if (m == null) { Skipped++; Kit.Warn("patch skipped: " + label + " not found"); return false; }
                _h.Patch(m, prefix != null ? new HarmonyMethod(prefix) : null, postfix != null ? new HarmonyMethod(postfix) : null);
                Applied++;
                return true;
            }
            catch (Exception e) { Skipped++; Kit.Warn("patch failed: " + label + ": " + e.Message); return false; }
        }

        internal void Done() { Kit.Info($"Harmony patches: {Applied} applied, {Skipped} skipped"); }
    }
}
