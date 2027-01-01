using BepInEx.Configuration;

namespace YandereMod
{
    internal static class Cfg
    {
        // The speech listener, next to the DLL.
        private static readonly string ListenerFolder = System.IO.Path.Combine(
            System.IO.Path.GetDirectoryName(typeof(Cfg).Assembly.Location), "listener");

        internal static ConfigEntry<float> SpawnChance, SpawnDelay, ModelScale, ModelYaw;
        internal static ConfigEntry<float> HearRange, InsultCooldown, ComplimentCooldown, NeglectWarn, NeglectStrike;
        internal static ConfigEntry<int> ComplimentsPerForgive;
        internal static ConfigEntry<string> RivalNames;
        internal static ConfigEntry<float> FollowSpeed, RunSpeed, ChaseSpeed, FollowDistance, TeleportDistance;
        internal static ConfigEntry<float> WarnRange, WarnCooldown, LootCooldown, CartRange, MaxCarryMass;
        internal static ConfigEntry<int> BatDamage, ThrowDamage, ImpactDamage;
        internal static ConfigEntry<float> BatForce, BatUpForce, BatSpin, ThrowKnockback, SwingCooldown, Bounciness;
        internal static ConfigEntry<bool> CanKill, VoiceInput, SingleplayerChat;
        internal static ConfigEntry<int> ListenerPort;
        internal static ConfigEntry<string> ListenerDir, PythonExe;
        internal static ConfigEntry<float> Volume, MusicVolume;
        internal static ConfigEntry<bool> Games;
        internal static ConfigEntry<float> GameEvery, GameOnPraise, SeekSeconds, TagSeconds, TagSpeed, CharadeSeconds, TreasureSeconds, StareSeconds;
        internal static ConfigEntry<float> ImprintRange, JealousCooldown;
        internal static ConfigEntry<float> FakeWarnEvery;
        internal static ConfigEntry<float> StalkMin, StalkMax, CreepEvery;
        internal static ConfigEntry<bool> NeglectPausesAway, Mischief;
        internal static ConfigEntry<float> RageSeconds, CalmSeconds, CalmChance, GambleCooldown, FrenzySeconds, FrenzySpeed, RageExtend;
        internal static ConfigEntry<float> MischiefCooldown, TrapLifetime, FlashlightOff, MaxStealMass;
        internal static ConfigEntry<int> MaxTraps, TrapDamage, MicPort;
        internal static ConfigEntry<float> AbandonDistance, AbandonSeconds, AbandonCooldown, HitSpeed;
        internal static ConfigEntry<int> PraiseForFight, FightDamage, HugPresses, HealAmount, FakeHelpDamage;
        internal static ConfigEntry<float> PraiseWindow, FightRange, FightStun, UsedForget;
        internal static ConfigEntry<float> HugSeconds, HugEvery, DragSeconds, BlackoutSeconds;
        internal static ConfigEntry<float> SightRange, SearchSeconds, LostSeconds, FakeHelpChance;
        internal static ConfigEntry<bool> LockDoors;
        internal static ConfigEntry<float> LockMin, LockMax, LockCooldown, LockAfterCalmChance;

        internal static void Bind(ConfigFile c)
        {
            SpawnChance = c.Bind("Spawn", "SpawnChancePerLevel", 0.2f, "Chance per level (0-1) that Yumi shows up. Ignored while ChibiClub is installed: its shared roll decides.");
            SpawnDelay = c.Bind("Spawn", "SpawnDelay", 6f, "Seconds into a level before she spawns.");
            ModelScale = c.Bind("Spawn", "ModelScale", 1f, "Model scale.");
            ModelYaw = c.Bind("Spawn", "ModelYawOffset", 0f, "Extra model yaw if she walks sideways/backwards.");

            HearRange = c.Bind("Mood", "HearRange", 30f, "Chat/mic counts within this many metres (any distance while she chases).");
            InsultCooldown = c.Bind("Mood", "InsultCooldown", 8f, "Seconds before another insult can add a strike.");
            ComplimentCooldown = c.Bind("Mood", "ComplimentCooldown", 2f, "Seconds before another compliment counts towards forgiveness.");
            NeglectWarn = c.Bind("Mood", "NeglectWarnSeconds", 70f, "She sulks (a warning) after this long without a compliment.");
            NeglectStrike = c.Bind("Mood", "NeglectStrikeSeconds", 100f, "Strike after this long without a compliment.");
            ComplimentsPerForgive = c.Bind("Mood", "ComplimentsPerForgive", 2, "Compliments needed to remove one strike (strikes 1-3).");
            RivalNames = c.Bind("Mood", "RivalNames", "", "Comma separated names that make her jealous when mentioned.");

            FollowSpeed = c.Bind("Movement", "FollowSpeed", 2.2f, "m/s when following.");
            RunSpeed = c.Bind("Movement", "CatchUpSpeed", 4.8f, "m/s when more than 6 m behind.");
            ChaseSpeed = c.Bind("Movement", "ChaseSpeed", 4.3f, "m/s while chasing. Keep a bit under player sprint (LogOutput shows the observed sprint speed).");
            FollowDistance = c.Bind("Movement", "FollowDistance", 5.5f, "How far you can get before she follows, while sweet (0 strikes).");
            TeleportDistance = c.Bind("Movement", "TeleportDistance", 25f, "She teleports out of view when further than this.");

            WarnRange = c.Bind("Help", "WarnRange", 15f, "Enemy warning radius around you.");
            WarnCooldown = c.Bind("Help", "WarnCooldownPerEnemy", 120f, "She warns once per monster; after it has gone, not again before this many seconds.");
            LootCooldown = c.Bind("Help", "LootCooldown", 20f, "Seconds between loot errands.");
            CartRange = c.Bind("Help", "CartRange", 10f, "A cart this close to you gets the loot.");
            MaxCarryMass = c.Bind("Help", "MaxCarryMass", 2.5f, "Heaviest valuable she carries or throws.");

            BatDamage = c.Bind("Combat", "BatDamage", 20, "Damage of the knife swing (it bats, it does not slash).");
            ThrowDamage = c.Bind("Combat", "ThrowDamage", 5, "Damage of thrown loot.");
            ImpactDamage = c.Bind("Combat", "BounceImpactDamage", 0, "Extra damage per wall impact while tumbling from her swing (0 keeps the total at BatDamage).");
            BatForce = c.Bind("Combat", "BatForce", 18f, "Horizontal launch force of the swing.");
            BatUpForce = c.Bind("Combat", "BatUpForce", 9f, "Upward launch force of the swing.");
            BatSpin = c.Bind("Combat", "BatSpin", 18f, "Tumble spin from the swing.");
            ThrowKnockback = c.Bind("Combat", "ThrowKnockback", 4f, "Knockback force of thrown loot.");
            SwingCooldown = c.Bind("Combat", "SwingCooldown", 6f, "Seconds between swings, so you can run.");
            Bounciness = c.Bind("Combat", "Bounciness", 0.9f, "How bouncy the victim is while tumbling (0-1).");
            CanKill = c.Bind("Combat", "CanKill", false, "Whether her damage can kill (false leaves you at 1 hp).");

            VoiceInput = c.Bind("Voice", "VoiceInput", true, "Run the local speech-to-text listener.");
            ListenerPort = c.Bind("Voice", "ListenerPort", 47655, "UDP port the listener sends to.");
            ListenerDir = c.Bind("Voice", "ListenerDir", ListenerFolder, "Folder with listen.py.");
            PythonExe = c.Bind("Voice", "PythonExe", ListenerFolder + @"\.venv\Scripts\python.exe", "Python that runs listen.py.");
            SingleplayerChat = c.Bind("Voice", "SingleplayerChat", true, "Make the chat key work in singleplayer.");
            MicPort = c.Bind("Voice", "MicDevicePort", 47656, "UDP port the listener is told the game's microphone on.");

            Volume = c.Bind("Audio", "Volume", 1f, "Volume of her sounds and effects.");
            MusicVolume = c.Bind("Audio", "MusicVolume", 0.7f, "Chase music and heartbeat volume.");

            ImprintRange = c.Bind("Darling", "ImprintRange", 4f, "The first living player this close (or the first to talk to her) is her darling for the level.");
            JealousCooldown = c.Bind("Darling", "JealousRemarkCooldown", 90f, "Seconds between remarks when your darling hangs around others (never a strike).");
            NeglectPausesAway = c.Bind("Darling", "NeglectPausesWhileApart", true, "The neglect clock stops while she is further than HearRange from her darling.");

            FakeWarnEvery = c.Bind("Mischief", "FakeWarningEverySeconds", 300f, "Average gap between fake monster warnings at 2 strikes.");

            Games = c.Bind("Games", "Games", true, "At 0-2 strikes (or after praise) she sometimes asks to play a mini game.");
            GameEvery = c.Bind("Games", "GameEverySeconds", 210f, "Average gap between games she asks for by herself.");
            GameOnPraise = c.Bind("Games", "GameAfterPraiseChance", 0.35f, "Chance a compliment makes her want to play (0-1).");
            SeekSeconds = c.Bind("Games", "HideAndSeekSeconds", 45f, "Stay hidden this long to win hide and seek.");
            TagSeconds = c.Bind("Games", "TagSeconds", 30f, "Time to catch her back in tag.");
            TagSpeed = c.Bind("Games", "TagSpeed", 4.1f, "Her running speed in tag (keep under your sprint).");
            CharadeSeconds = c.Bind("Games", "CharadesSeconds", 90f, "Time to bring what she mimes, or to look at the monster.");
            TreasureSeconds = c.Bind("Games", "TreasureSeconds", 90f, "Time to find the present she hid.");
            StareSeconds = c.Bind("Games", "StaringSeconds", 15f, "Keep looking at her this long to win the staring contest.");

            StalkMin = c.Bind("Stalking", "MinDistance", 6f, "At 1-3 strikes: nearest she trails you (a bit closer at 3).");
            StalkMax = c.Bind("Stalking", "MaxDistance", 14f, "Farthest she trails you before moving up.");
            CreepEvery = c.Bind("Stalking", "CreepBehindEverySeconds", 75f, "Average gap between silently turning up right behind you.");

            RageSeconds = c.Bind("Rage", "RageSeconds", 60f, "Seconds of chasing before she gets bored and tired.");
            CalmSeconds = c.Bind("Rage", "CalmSeconds", 45f, "After a rage, neglect only counts again after this long.");
            CalmChance = c.Bind("Rage", "CalmChance", 0.5f, "Chance a compliment during a rage calms her (otherwise it provokes her).");
            GambleCooldown = c.Bind("Rage", "ComplimentTryCooldown", 12f, "Seconds between compliment attempts during a rage.");
            FrenzySeconds = c.Bind("Rage", "FrenzySeconds", 20f, "How long a failed compliment makes her faster and meaner.");
            FrenzySpeed = c.Bind("Rage", "FrenzySpeedMultiplier", 1.25f, "Chase speed multiplier while provoked.");
            RageExtend = c.Bind("Rage", "RageExtendSeconds", 20f, "A failed compliment adds this to the rage timer.");

            Mischief = c.Bind("Mischief", "Mischief", true, "Pranks and traps at 2-3 strikes.");
            MischiefCooldown = c.Bind("Mischief", "CooldownSeconds", 32f, "Average gap between pranks at 2 strikes (about 30% shorter at 3).");
            MaxTraps = c.Bind("Mischief", "MaxTraps", 2, "Traps waiting at the same time.");
            TrapDamage = c.Bind("Mischief", "DropTrapDamage", 10, "Damage of the dropped object (never kills).");
            TrapLifetime = c.Bind("Mischief", "TrapLifetimeSeconds", 150f, "Untriggered traps vanish after this.");
            FlashlightOff = c.Bind("Mischief", "FlashlightOffSeconds", 7f, "How long your flashlight stays off.");
            MaxStealMass = c.Bind("Mischief", "MaxStealMass", 4f, "Heaviest valuable she steals.");

            LockDoors = c.Bind("Doors", "LockDoors", true, "At 2-3 strikes she may slam doors and hold them shut for a while.");
            LockMin = c.Bind("Doors", "LockMinSeconds", 15f, "Shortest time doors stay shut (never more than 30).");
            LockMax = c.Bind("Doors", "LockMaxSeconds", 20f, "Longest time doors stay shut (never more than 30).");
            LockCooldown = c.Bind("Doors", "LockCooldownSeconds", 90f, "Gap between door locks.");
            LockAfterCalmChance = c.Bind("Doors", "LockInAfterCalmChance", 0.5f, "Chance she shuts you in with her after being sweet-talked out of a rage.");

            AbandonDistance = c.Bind("Actions", "RunAwayDistance", 16f, "Further than this from her (or sprinting away) counts as leaving her.");
            AbandonSeconds = c.Bind("Actions", "RunAwaySeconds", 35f, "This much leaving her is a strike (warning at 60%).");
            AbandonCooldown = c.Bind("Actions", "RunAwayCooldownSeconds", 90f, "Gap between run-away strikes.");
            HitSpeed = c.Bind("Actions", "HitSpeed", 5f, "A thrown object, swung weapon or diving player faster than this (m/s) through her is a hit.");

            PraiseForFight = c.Bind("Praise", "ComplimentsForFight", 3, "Counted compliments at 0 strikes that make her go after nearby monsters.");
            PraiseWindow = c.Bind("Praise", "ComplimentWindowSeconds", 45f, "Those compliments have to come within this time.");
            FightRange = c.Bind("Praise", "FightRange", 15f, "Monsters this close to you (never the difficulty 3 ones) are attacked.");
            FightDamage = c.Bind("Praise", "FightDamage", 30, "Damage to each monster she hits (two at most).");
            FightStun = c.Bind("Praise", "FightStunSeconds", 5f, "Stun on each monster she hits; it leaves soon after.");
            UsedForget = c.Bind("Praise", "FeelsUsedForgetSeconds", 300f, "Second fight inside this time: warning. Third: strike.");

            HugPresses = c.Bind("Attacks", "BackHugPresses", 10, "Jump presses needed to break out of a back-hug.");
            HugSeconds = c.Bind("Attacks", "BackHugMaxSeconds", 8f, "She lets go by herself after this long.");
            HugEvery = c.Bind("Attacks", "BackHugCooldownSeconds", 150f, "Gap between back-hugs she starts while following.");
            DragSeconds = c.Bind("Attacks", "DragSeconds", 4f, "How long she drags you.");
            BlackoutSeconds = c.Bind("Attacks", "LightsOutSeconds", 20f, "How long the lights stay off for an ambush.");

            SightRange = c.Bind("Hunt", "SightRange", 24f, "How far she sees while hunting (40% of it if you are crouched or crawling).");
            SearchSeconds = c.Bind("Hunt", "SearchSeconds", 14f, "How long she searches where she last saw or heard you.");
            LostSeconds = c.Bind("Hunt", "LostSeconds", 20f, "After losing you this long she comes to her senses.");
            HealAmount = c.Bind("Hunt", "ApologyHeal", 20, "Health she gives back when she apologises.");
            FakeHelpChance = c.Bind("Hunt", "FakeHelpChance", 0.25f, "Chance the offered help hurts instead.");
            FakeHelpDamage = c.Bind("Hunt", "FakeHelpDamage", 10, "Damage of the fake help (never kills).");
        }
    }
}
