using BepInEx.Configuration;
using UnityEngine;

namespace MattMod
{
    public static class MattConfig
    {
        // Spawning
        public static ConfigEntry<float> SpawnChancePerLevel;
        public static ConfigEntry<int> MaxMattsPerLevel;
        public static ConfigEntry<bool> AddToDifficultyPools;
        public static ConfigEntry<KeyCode> DebugSpawnKey;

        // Matt stats & AI
        public static ConfigEntry<float> MattScale;
        public static ConfigEntry<int> MattHealth;
        public static ConfigEntry<float> VisionRange;
        public static ConfigEntry<float> RoamSpeed;
        public static ConfigEntry<float> WarningDuration;
        public static ConfigEntry<float> ChargeSpeed;
        public static ConfigEntry<float> ChargeTimeout;
        public static ConfigEntry<float> BatHitRange;
        public static ConfigEntry<float> PostHitPlayerCooldown;
        public static ConfigEntry<float> WalkAwayDuration;

        // Pinball ricochet physics
        public static ConfigEntry<float> RicochetDuration;
        public static ConfigEntry<float> PostRicochetGraceDuration;
        public static ConfigEntry<float> InitialLaunchSpeed;
        public static ConfigEntry<float> MinBounceSpeed;
        public static ConfigEntry<float> MaxBounceSpeed;
        public static ConfigEntry<float> BounceSpeedMultiplier;

        // Exponential momentum damage & Friendly Fire
        public static ConfigEntry<float> MinDamageSpeed;
        public static ConfigEntry<float> BaseImpactDamage;
        public static ConfigEntry<float> ExponentialDamageRate;
        public static ConfigEntry<int> MaxImpactDamage;
        public static ConfigEntry<bool> FriendlyFireEnabled;
        public static ConfigEntry<float> FriendlyFireMultiplier;
        public static ConfigEntry<float> ImpactKnockbackForce;

        // Audio
        public static ConfigEntry<float> NiceShotVolume;
        public static ConfigEntry<float> NiceShotRange;
        public static ConfigEntry<float> SfxVolume;

        public static void Bind(ConfigFile cfg)
        {
            SpawnChancePerLevel = cfg.Bind("Spawning", "SpawnChancePerLevel", 0.75f,
                "Probability (0..1) per level that Matt replaces one enemy slot.");
            MaxMattsPerLevel = cfg.Bind("Spawning", "MaxMattsPerLevel", 1,
                "Maximum number of Matts that can spawn in a single level.");
            AddToDifficultyPools = cfg.Bind("Spawning", "AddToDifficultyPools", true,
                "Also register Matt into vanilla EnemyDirector difficulty 1 & 2 pools.");
            DebugSpawnKey = cfg.Bind("Spawning", "DebugSpawnKey", KeyCode.None,
                "Optional hotkey (host/singleplayer only) to spawn Matt ~8m in front of you for testing (e.g. F8). None disables.");

            MattScale = cfg.Bind("Matt", "Scale", 1.0f,
                "Visual scale multiplier for Matt (1.0 = ~1.75m tall).");
            MattHealth = cfg.Bind("Matt", "Health", 250,
                "Matt's maximum hit points.");
            VisionRange = cfg.Bind("Matt", "VisionRange", 22f,
                "Maximum sight range in metres when Matt spots players.");
            RoamSpeed = cfg.Bind("Matt", "RoamSpeed", 2.8f,
                "Matt's walking speed while roaming or walking away (m/s).");
            WarningDuration = cfg.Bind("Matt", "WarningDuration", 3.0f,
                "Seconds after 'Nice shot!' the player has to hide before Matt charges.");
            ChargeSpeed = cfg.Bind("Matt", "ChargeSpeed", 9.5f,
                "Matt's sprint speed when charging a player who failed to hide (m/s).");
            ChargeTimeout = cfg.Bind("Matt", "ChargeTimeout", 10.0f,
                "Seconds Matt will chase before giving up and walking away.");
            BatHitRange = cfg.Bind("Matt", "BatHitRange", 2.5f,
                "Distance in metres at which Matt swings his bat at his target.");
            PostHitPlayerCooldown = cfg.Bind("Matt", "PostHitPlayerCooldown", 12.0f,
                "Seconds Matt ignores a player after batting them.");
            WalkAwayDuration = cfg.Bind("Matt", "WalkAwayDuration", 6.0f,
                "Seconds Matt calmly walks away after hitting a player or losing them.");

            RicochetDuration = cfg.Bind("Pinball", "RicochetDuration", 5.0f,
                "Seconds the batted player ricochets wildly off surfaces.");
            PostRicochetGraceDuration = cfg.Bind("Pinball", "PostRicochetGraceDuration", 1.4f,
                "Extra invincibility seconds after bouncing ends so landing cannot hurt or kill you.");
            InitialLaunchSpeed = cfg.Bind("Pinball", "InitialLaunchSpeed", 20.0f,
                "Initial launch speed off Matt's bat (m/s).");
            MinBounceSpeed = cfg.Bind("Pinball", "MinBounceSpeed", 16.0f,
                "Minimum ricochet speed maintained during the 5s pinball bounce (m/s).");
            MaxBounceSpeed = cfg.Bind("Pinball", "MaxBounceSpeed", 38.0f,
                "Maximum ricochet speed cap (m/s).");
            BounceSpeedMultiplier = cfg.Bind("Pinball", "BounceSpeedMultiplier", 1.12f,
                "Speed multiplier applied on each surface ricochet (>1 builds wild momentum!).");

            MinDamageSpeed = cfg.Bind("Damage", "MinDamageSpeed", 5.0f,
                "Minimum player speed (m/s) required to deal momentum collision damage.");
            BaseImpactDamage = cfg.Bind("Damage", "BaseImpactDamage", 6.0f,
                "Base damage coefficient in formula: Base * exp(Rate * (momentum - MinSpeed)).");
            ExponentialDamageRate = cfg.Bind("Damage", "ExponentialDamageRate", 0.14f,
                "Exponential growth rate per m/s of momentum above MinDamageSpeed.");
            MaxImpactDamage = cfg.Bind("Damage", "MaxImpactDamage", 500,
                "Upper cap on a single pinball collision hit.");
            FriendlyFireEnabled = cfg.Bind("Damage", "FriendlyFireEnabled", true,
                "If true, bouncing into teammates also deals exponential momentum damage and knockback.");
            FriendlyFireMultiplier = cfg.Bind("Damage", "FriendlyFireMultiplier", 1.0f,
                "Damage multiplier applied to friendly-fire impacts.");
            ImpactKnockbackForce = cfg.Bind("Damage", "ImpactKnockbackForce", 14.0f,
                "Knockback impulse applied to enemies and teammates hit by the bouncing player.");

            NiceShotVolume = cfg.Bind("Audio", "NiceShotVolume", 1.0f,
                "Volume of Matt's 'Nice shot!' voice clip.");
            NiceShotRange = cfg.Bind("Audio", "NiceShotRange", 32.0f,
                "3D audible range in metres of Matt's 'Nice shot!' clip.");
            SfxVolume = cfg.Bind("Audio", "SfxVolume", 0.9f,
                "Volume of bat crack, ricochet boing, and body slam SFX.");
        }
    }
}
