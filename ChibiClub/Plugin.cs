using System;
using System.IO;
using BepInEx;
using HarmonyLib;
using RepoModKit;
using UnityEngine;

namespace ChibiClub
{
    [BepInPlugin("com.owner.chibiclub", "ChibiClub", "1.0.0")]
    [BepInDependency("com.owner.yanderemod", BepInDependency.DependencyFlags.SoftDependency)]
    public class Plugin : BaseUnityPlugin
    {
        private void Awake()
        {
            Kit.Init(Logger, "ChibiClub");
            Cfg.Bind(Config);
            Kit.Volume = () => Cfg.Volume.Value;

            var patcher = new SafePatcher(new Harmony("com.owner.chibiclub"));
            // the girl's ears: the same noises the game's monsters are sent to investigate
            patcher.Patch(typeof(EnemyDirector), "SetInvestigate", postfix: SafePatcher.M(typeof(Plugin), nameof(NoisePostfix)));
            patcher.Done();
            Net.Register();

            var go = new GameObject("ChibiClubRunner");
            DontDestroyOnLoad(go);
            go.hideFlags = HideFlags.HideAndDontSave;
            go.AddComponent<Runner>().Init(Config);

            try { foreach (string name in Models.Names) Directory.CreateDirectory(Models.Folder(name)); }
            catch (Exception e) { Kit.Warn("could not create the asset folders: " + e.Message); }
            Kit.Info("loaded from " + Kit.PluginDir + "; " + Models.Summary());
        }

        // __0 position, __1 radius, __2 pathfindOnly (not a real noise)
        private static void NoisePostfix(Vector3 __0, float __1, bool __2)
        {
            if (!__2) Director.OnNoise(__0, __1);
        }
    }
}
