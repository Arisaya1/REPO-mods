using BepInEx.Configuration;

namespace ChibiClub
{
    internal static class Cfg
    {
        internal static ConfigEntry<float> YandereChance, ClubChance, SpawnDelay, Volume, ChibiScale, GirlScale;
        internal static ConfigEntry<int> ChibiCount, HealAmount;
        internal static ConfigEntry<bool> CarryHelp;
        internal static ConfigEntry<float> GuideCooldown, AlarmRange, CarryMinMass, CarryMassFactor, HealCooldown;
        internal static ConfigEntry<float> JealousRadius, JealousSeconds, CalmSeconds, ChibiHuntSpeed, PlayerHuntSpeed, HuntSeconds;

        internal static void Bind(ConfigFile c)
        {
            YandereChance = Range(c, "StalkerRoll", "YandereChance", 0.20f, 0f, 1f, "Host: chance per level that the Yandere gets it (read by YandereMod).");
            ClubChance = Range(c, "StalkerRoll", "ClubChance", 0.25f, 0f, 1f, "Host: chance per level that the chibi club and the jealous girl appear.");
            SpawnDelay = Range(c, "StalkerRoll", "SpawnDelay", 6f, 0f, 120f, "Seconds after the level starts before the club appears.");

            ChibiCount = c.Bind("Club", "HelpersPerClub", Models.Variants, new ConfigDescription("Host: helpers per club. The default spawns one of each variant.", new AcceptableValueRange<int>(1, 12)));
            GuideCooldown = Range(c, "Helpers", "GuideCooldown", 30f, 5f, 600f, "Seconds between offers to lead a player to a valuable.");
            AlarmRange = Range(c, "Helpers", "AlarmRange", 11f, 3f, 30f, "Chibis warn about enemies within this many metres of them.");
            CarryHelp = c.Bind("Helpers", "CarryHelp", true, "A chibi beside you lightens a heavy valuable you carry.");
            CarryMinMass = Range(c, "Helpers", "CarryMinMass", 3f, 0.5f, 20f, "Only valuables at least this heavy get help (vanilla: medium 1.5, heavy 4, very heavy 8).");
            CarryMassFactor = Range(c, "Helpers", "CarryMassFactor", 0.65f, 0.2f, 1f, "Mass multiplier while helped.");
            HealAmount = c.Bind("Helpers", "HealAmount", 10, new ConfigDescription("HP in one gift.", new AcceptableValueRange<int>(1, 50)));
            HealCooldown = Range(c, "Helpers", "HealCooldown", 90f, 10f, 900f, "Seconds between heal gifts (whole club).");

            JealousRadius = Range(c, "Girl", "JealousRadius", 3f, 1f, 10f, "Metres from a chibi at which a player makes her jealous.");
            JealousSeconds = Range(c, "Girl", "JealousSeconds", 30f, 5f, 300f, "Seconds of watched closeness until she snaps.");
            CalmSeconds = Range(c, "Girl", "CalmSeconds", 60f, 5f, 600f, "Seconds for full jealousy to fade away.");
            ChibiHuntSpeed = Range(c, "Girl", "ChibiHuntSpeed", 2.3f, 1f, 5f, "Her speed while hunting chibis (m/s).");
            PlayerHuntSpeed = Range(c, "Girl", "PlayerHuntSpeed", 3.4f, 1f, 6f, "Her speed while hunting players (m/s, also capped below sprint speed).");
            HuntSeconds = Range(c, "Girl", "HuntSeconds", 90f, 20f, 600f, "She gives up hunting players after this long.");

            Volume = Range(c, "Audio", "Volume", 1f, 0f, 2f, "Volume of squeaks and grunts.");
            ChibiScale = Range(c, "Visual", "ChibiScale", 1f, 0.2f, 4f, "Scale of chibi models.");
            GirlScale = Range(c, "Visual", "GirlScale", 1f, 0.2f, 3f, "Scale of the girl's model.");
        }

        private static ConfigEntry<float> Range(ConfigFile c, string section, string key, float value, float min, float max, string text) =>
            c.Bind(section, key, value, new ConfigDescription(text, new AcceptableValueRange<float>(min, max)));
    }
}
