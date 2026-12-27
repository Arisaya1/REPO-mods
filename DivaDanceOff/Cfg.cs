using BepInEx.Configuration;
using UnityEngine;

namespace DivaDanceOff
{
    internal static class Cfg
    {
        internal static ConfigEntry<float> ChanceOne, ChanceBoth;
        internal static ConfigEntry<float> Round1, Round2, Round3, Watch, Mimic, Cooldown;
        internal static ConfigEntry<float> RoamSpeed, ChaseSpeed, SightRange, Reach;

        internal static void Bind(ConfigFile c)
        {
            ChanceOne = c.Bind("Spawn", "ChanceOneDancer", 0.25f, "Host: chance per level (0-1) that one dancer appears (50/50 Miku or Teto).");
            ChanceBoth = c.Bind("Spawn", "ChanceBothDancers", 0.05f, "Host: chance per level (0-1) that both appear (rivals).");

            Round1 = c.Bind("Dance", "Round1Seconds", 10f, "Time to pick in round 1.");
            Round2 = c.Bind("Dance", "Round2Seconds", 5f, "Time to pick in round 2.");
            Round3 = c.Bind("Dance", "Round3Seconds", 3f, "Time to pick in round 3.");
            Watch = c.Bind("Dance", "WatchSeconds", 1.5f, "She dances this long before the grid opens (not counted in the pick time). 0 = at once.");
            Mimic = c.Bind("Dance", "MimicSeconds", 3.5f, "How long your character does the emote you picked.");
            Cooldown = c.Bind("Dance", "PlayerCooldownSeconds", 180f, "How long a dancer ignores a player after an encounter.");

            RoamSpeed = c.Bind("Movement", "RoamSpeed", 1.3f, "Walking speed (m/s).");
            ChaseSpeed = c.Bind("Movement", "ChaseSpeed", 3.2f, "Speed when she has seen you (m/s).");
            SightRange = c.Bind("Movement", "SightRange", 22f, "How far she can see a player (m). Walls and doors block it.");
            Reach = c.Bind("Movement", "ReachDistance", 1.9f, "Distance at which she traps you (m).");
        }

        internal static float RoundSeconds(int round)
        {
            float s = round == 0 ? Round1.Value : round == 1 ? Round2.Value : Round3.Value;
            return Mathf.Clamp(s, 1f, 60f);
        }
    }
}
