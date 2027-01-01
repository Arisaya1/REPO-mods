using System;
using System.IO;
using BepInEx;
using BepInEx.Configuration;
using RepoModKit;
using UnityEngine;

namespace ToiletFrogMod
{
    /// <summary>
    /// Toilet Frog Valuable: a heavy $20,200 valuable (a toilet with a frog creature in it) that turns up in
    /// some levels. One player can only crawl with it, two players carry it properly.
    /// The host rolls, picks the spot and spawns; every client builds the same prefab for Photon's pool.
    /// </summary>
    [BepInPlugin(Guid, "Toilet Frog Valuable", "1.0.0")]
    public class Plugin : BaseUnityPlugin
    {
        internal const string Guid = "com.owner.toiletfrog";

        private static ConfigEntry<float> _chance, _massTwo, _massOne;
        private static ConfigEntry<bool> _forceSpawn;
        private static ConfigEntry<int> _value;

        internal static int DollarValue => Mathf.Max(0, _value.Value);
        internal static float MassTwoPlayers => Mathf.Max(0.1f, _massTwo.Value);
        internal static float MassOnePlayer => Mathf.Max(0.1f, _massOne.Value);

        private DebugKeys _keys;
        private float _nextPool, _nextError;

        private void Awake()
        {
            Kit.Init(Logger, "ToiletFrog");

            _chance = Config.Bind("Spawn", "Chance", 0.5f, "Chance per level (0-1) that the toilet frog appears. Rolled once per level by the host.");
            _forceSpawn = Config.Bind("Spawn", "ForceSpawn", false, "Testing: spawn it in every level.");
            _value = Config.Bind("Valuable", "Value", 20200, "Dollar value. The host's setting applies.");
            _massTwo = Config.Bind("Valuable", "MassTwoPlayers", 8f,
                "Mass while nobody or two or more players hold it. Vanilla reference: piano = 6, heaviest vanilla valuable = 8. Lower this if two players can't move it. The host's setting applies.");
            _massOne = Config.Bind("Valuable", "MassOnePlayer", 24f,
                "Mass while exactly one player holds it (they should only be able to crawl with it). The host's setting applies.");

            NetEvents.Register(ToiletSpawner.EvtSpawn, ToiletSpawner.OnSpawnAnnounced);
            LevelState.OnNewLevel += ToiletSpawner.Reset;
            LevelState.OnLeftLevel += ToiletSpawner.Reset;
            LevelState.OnHostRoll += () => ToiletSpawner.HostRoll(_chance.Value, _forceSpawn.Value);
            _keys = new DebugKeys(Config, () => ToiletTemplate.Ready, ToiletSpawner.ForceStart);

            bool obj = File.Exists(Path.Combine(Kit.PluginDir, ToiletModel.ObjFile));
            bool png = File.Exists(Path.Combine(Kit.PluginDir, ToiletModel.PngFile));
            Kit.Info($"loaded from {Kit.PluginDir} (chance {_chance.Value:0.00}, value ${DollarValue}, mass {MassTwoPlayers}/{MassOnePlayer}, " +
                     $"{ToiletModel.ObjFile} {(obj ? "found" : "MISSING")}, {ToiletModel.PngFile} {(png ? "found" : "MISSING")})");
        }

        private void Update()
        {
            try
            {
                NetEvents.EnsureSubscribed();
                LevelState.Tick();

                if (LevelState.Playable())
                {
                    ToiletTemplate.EnsureBuilt();
                    if (LevelState.IsHost) ToiletSpawner.HostTick();
                }
                if (Time.unscaledTime >= _nextPool)
                {
                    _nextPool = Time.unscaledTime + 2f;
                    ToiletTemplate.EnsureRegistered();   // the pool may be recreated
                }
                _keys.Tick();
            }
            catch (Exception e)
            {
                if (Time.unscaledTime >= _nextError) { _nextError = Time.unscaledTime + 5f; Kit.Error("Update: " + e); }
            }
        }
    }
}
