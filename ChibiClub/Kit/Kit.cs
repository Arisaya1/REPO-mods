using System.IO;
using System.Reflection;
using BepInEx.Logging;

namespace RepoModKit
{
    /// <summary>Kit entry point. Call Kit.Init(Logger, "MyMod") first thing in Awake.</summary>
    internal static class Kit
    {
        internal static ManualLogSource Log;
        internal static string Tag = "Mod";
        /// <summary>Folder the plugin DLL sits in (put obj/png/ogg next to it).</summary>
        internal static string PluginDir;
        /// <summary>Global volume multiplier for ModAudio (bind it to a config entry).</summary>
        internal static System.Func<float> Volume = () => 1f;

        internal static void Init(ManualLogSource log, string tag)
        {
            Log = log;
            Tag = tag;
            PluginDir = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location);
        }

        internal static void Info(string m) { Log?.LogInfo("[" + Tag + "] " + m); }
        internal static void Warn(string m) { Log?.LogWarning("[" + Tag + "] " + m); }
        internal static void Error(string m) { Log?.LogError("[" + Tag + "] " + m); }
    }
}
