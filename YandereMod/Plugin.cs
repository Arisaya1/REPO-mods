using System.IO;
using BepInEx;
using HarmonyLib;
using RepoModKit;
using UnityEngine;

namespace YandereMod
{
    [BepInPlugin("com.owner.yanderemod", "YandereMod", "3.0.0")]
    public class Plugin : BaseUnityPlugin
    {
        private void Awake()
        {
            Kit.Init(Logger, "Yumi");
            Cfg.Bind(Config);
            Kit.Volume = () => Cfg.Volume.Value;

            var patcher = new SafePatcher(new Harmony("com.owner.yanderemod"));
            Chat.Install(patcher);
            // her ears while hunting: the same noises the game's monsters are sent to investigate
            patcher.Patch(typeof(EnemyDirector), "SetInvestigate", postfix: SafePatcher.M(typeof(Plugin), nameof(NoisePostfix)));
            patcher.Done();
            Net.Register();

            var go = new GameObject("YandereModRunner");
            DontDestroyOnLoad(go);
            go.hideFlags = HideFlags.HideAndDontSave;
            go.AddComponent<Runner>().Init(Config);

            string assets = Path.Combine(Kit.PluginDir, "assets");
            Kit.Info($"loaded from {Kit.PluginDir}; skinned model {File.Exists(Path.Combine(assets, "model", "yumi_skin.json"))}, " +
                     $"rigid model {File.Exists(Path.Combine(assets, "model", "yumi.obj"))}, sfx folder {Directory.Exists(Path.Combine(assets, "sfx"))}");
        }

        // __0 position, __1 radius, __2 pathfindOnly (not a real noise)
        private static void NoisePostfix(Vector3 __0, float __1, bool __2)
        {
            if (!__2) Director.OnNoise(__0, __1);
        }
    }
}
