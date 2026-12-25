using System.Linq;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine;

namespace ExterminationCrew
{
    /// <summary>Extermination Crew: every monster you kill drops vanilla scrap, less scrap lies on the floor, monsters stop
    /// spawning at a set hour (10 PM by default, and the day's spawns start earlier to match), and a crew that kills every
    /// monster on a moon gets a reward about the moon's scrap value again, delivered by dropship at the Company.
    /// The host runs the hunt; everyone sees the counts on the terminal (<c>monsters</c>) and at the end of the day.</summary>
    [BepInPlugin(Guid, Name, Version)]
    // the full-clear reward comes as Silver Bars' bars (hard dependency)
    [BepInDependency(SilverBars.Plugin.Guid)]
    [BepInDependency(LethalConfigSupport.Guid, BepInDependency.DependencyFlags.SoftDependency)]
    [BepInDependency(LobbyCompat.Guid, BepInDependency.DependencyFlags.SoftDependency)]
    [BepInDependency(CrewExpendableWeapons.Guid, BepInDependency.DependencyFlags.SoftDependency)]
    [BepInDependency(Punching.HandsGuid, BepInDependency.DependencyFlags.SoftDependency)]
    [BepInDependency(Punching.CrdGuid, BepInDependency.DependencyFlags.SoftDependency)]
    [BepInDependency("imabatby.lethallevelloader", BepInDependency.DependencyFlags.SoftDependency)]
    [BepInDependency(Storage.DawnGuid, BepInDependency.DependencyFlags.SoftDependency)]
    [BepInDependency("org.lethalcompanymodding.shipinventoryupdated", BepInDependency.DependencyFlags.SoftDependency)]
    public class Plugin : BaseUnityPlugin
    {
        /// <summary>The plugin's GUID, for [BepInDependency].</summary>
        public const string Guid = "nine78.exterminationcrew";
        /// <summary>The plugin's name as BepInEx shows it.</summary>
        public const string Name = "Extermination Crew";
        /// <summary>The plugin's version.</summary>
        public const string Version = "0.4.48";
        internal const string Description = "Kill monsters for scrap: every kill drops vanilla scrap and leaves a body to sell, less scrap lies on the floor, monsters stop spawning at 10 PM, and clearing a moon earns a reward delivered at the Company.";
        internal static ManualLogSource Log;
        internal static Plugin Instance;
        internal static ConfigEntry<bool> Enabled, Drops, ShowEndOfDay, TiersByTime;
        internal static ConfigEntry<int> LastSpawnHour, InsideLastSpawnHour, ClearRewardPerPoint;
        internal static ConfigEntry<float> FloorScrap, SpawnAmount;
        internal static ConfigEntry<string> GreyBodies, MoonSpawnHours, InsideMoonSpawnHours, Blacklist, AlwaysCount, NoDrop, RewardItems, EarlyMonsterNames, EarlyTier, OneHitMonsters, MoonLetterRule, MoonLetterOverrides, TrapList, NotTrapList;
        internal static ConfigEntry<int> EarlyMonstersEach, EarlyMonstersChance;
        internal static readonly ConfigEntry<string>[] TierMonsters = new ConfigEntry<string>[5], TierItems = new ConfigEntry<string>[5];
        internal static readonly ConfigEntry<int>[] TierMin = new ConfigEntry<int>[5], TierMax = new ConfigEntry<int>[5];
        internal static ConfigEntry<int> UnknownTier;
        internal static ConfigEntry<string> HarmlessBodyValues, HarmlessDropValues, HarmlessExtra;
        internal static ConfigEntry<bool> BodiesOn, ModdedBodies, MaskedMask, MoonDangerMultiplier, GameScrapMultiplier;
        internal static ConfigEntry<string> NoBody, BodyValues, ModdedBodyValues, BodyWeights, ModdedBodyWeights, TwoHandedBodies, TwoHandedModdedBodies;
        internal static ConfigEntry<bool> MoonListByTier;
        internal static ConfigEntry<float> BodyMultiplier, BodyDelay, BodyMaxSize, CrewWeapons, BodyWeightMultiplier;
        internal static Harmony Harmony;

        internal static bool On => Enabled == null || Enabled.Value;

        /// <summary>A setting whose value is exactly an older version's default (spaces aside) was never chosen by the pack: it takes this
        /// version's default, so a changed default reaches old settings files (the owner's rule: old cfgs pick up new defaults).</summary>
        static void NewDefault(ConfigEntry<string> e, params string[] olds)
        {
            string Flat(string x) => new string((x ?? "").Where(c => !char.IsWhiteSpace(c)).ToArray()).ToLowerInvariant();
            string now = Flat(e.Value);
            if (now == Flat(e.DefaultValue as string) || !olds.Any(o => Flat(o) == now)) return;
            e.Value = (string)e.DefaultValue;
            Log.LogInfo($"Settings: {e.Definition.Section}/{e.Definition.Key} was an older version's default; now this version's: {e.Value}");
        }

        // The Friends Pack drop table she approved (Question 34, 2026-12-08), by the monsters' own names
        // (friends-pack/getlootforkills-draft-2026-12-05.cfgblock): five tiers by how dangerous a monster is.
        // The owner, 2026-12-23: the monsters that ship unkillable got real health, so most moved up a tier by their new danger
        // score (docs/unkillable-health.md); the 0.4.36 lists are Tiers0436 below, and a tier list still exactly at them updates by itself
        // Chicken Jockey (tier 1), Shiba (tier 2), Beacon angler (tier 3)
        static readonly string[] DefaultTiers =
        {
            "Horse, Urchin, CleaningDrone, SCP2006, Assimilatedgrowth, DocileLocustBees, Manticoil, TulipSnake, Rock, Vermin, Boombird, Leafboy, Scary",
            "BellCrab, KamikazieBug, MysteryButton, SCP939, scp1507Alpha, scp1507, BigMouth, Peeper, ButlerBees, LavaStingray, AquaStingray, Honeystinger, OilStingray, CryoStingray, Baboonhawk, CadaverGrowths, Centipede, Hoardingbug, Lasso, Stingray, Cleaner, BabyLurker, ScrapBunny, ChickenJockey",
            "BagpipeGhost, HarpGhost, EnforcerGhost, Nemo, MantisShrimp, MobileTurret, SCP106, SCP3231, SCP4271, SCP682, BloodWitch, Skull, Menstalker, SoulDevourerInside, SoulDevourer, VoodooEnemy, Arachnohead, Creaker, InfectedBunkerSpider, CosmicFlowerman, Snatcher, Masked, BushWolf, Butler, CadaverBloom, Maneater, Crawler, Flowerman, GiantKiwi, MouthDog, Nutcracker, Redpill, BunkerSpider, CoilCrab, Aloe, WalkerTurret, Blob, CorpseCrawler, Puffer, RedLocustBees, Prototax, HuggyWuggy, SCP3166, Roller, GhostKnight, Knight, DoctorsCorpse, Shiba",
            "TheFiend, NutSlayer, VileVendingMachine, Shyguy, Cabinet, Floatinghead, Hailey, Assimilatedemployee, Emma, Elder, Girl, ForestGiant, Jester, Feiopar, RadMech, EarthLeviathan, Ogopogo, ClaySurgeon, DarkSpring, IceLeviathan, Spring, BigEyes, CountryRoadCreature, Football, Herobrine, ImmortalSnail, SirenHead, Locker, BoxyBoo, MissDelight, scp173, RollingGiant, SCP053, SlendermanEnemy, Bruce, Chair, Thing, Enforcer, EyeSecurity, DroopMan, Gildedjester, Smile, Tourist, BeaconAngler",
            "",   // Surfaced's Scary (it never hurts anyone) moved to tier 0; it was alone here and dropped gold bars
        };
        // the 0.4.37-0.4.44 lists; a tier list still exactly at them updates by itself
        static readonly string[] Tiers0444 =
        {
            "Horse, Urchin, CleaningDrone, SCP2006, Assimilatedgrowth, DocileLocustBees, Manticoil, TulipSnake, Rock, Vermin, Boombird, Leafboy, Scary",
            "BellCrab, KamikazieBug, MysteryButton, SCP939, scp1507Alpha, scp1507, BigMouth, Peeper, ButlerBees, LavaStingray, AquaStingray, Honeystinger, OilStingray, CryoStingray, Baboonhawk, CadaverGrowths, Centipede, Hoardingbug, Lasso, Stingray, Cleaner, BabyLurker, ScrapBunny",
            "BagpipeGhost, HarpGhost, EnforcerGhost, Nemo, MantisShrimp, MobileTurret, SCP106, SCP3231, SCP4271, SCP682, BloodWitch, Skull, Menstalker, SoulDevourerInside, SoulDevourer, VoodooEnemy, Arachnohead, Creaker, InfectedBunkerSpider, CosmicFlowerman, Snatcher, Masked, BushWolf, Butler, CadaverBloom, Maneater, Crawler, Flowerman, GiantKiwi, MouthDog, Nutcracker, Redpill, BunkerSpider, CoilCrab, Aloe, WalkerTurret, Blob, CorpseCrawler, Puffer, RedLocustBees, Prototax, HuggyWuggy, SCP3166, Roller, GhostKnight, Knight, DoctorsCorpse",
            "TheFiend, NutSlayer, VileVendingMachine, Shyguy, Cabinet, Floatinghead, Hailey, Assimilatedemployee, Emma, Elder, Girl, ForestGiant, Jester, Feiopar, RadMech, EarthLeviathan, Ogopogo, ClaySurgeon, DarkSpring, IceLeviathan, Spring, BigEyes, CountryRoadCreature, Football, Herobrine, ImmortalSnail, SirenHead, Locker, BoxyBoo, MissDelight, scp173, RollingGiant, SCP053, SlendermanEnemy, Bruce, Chair, Thing, Enforcer, EyeSecurity, DroopMan, Gildedjester, Smile, Tourist",
            "",
        };
        static readonly string[] Tiers0436 =
        {
            "Horse, Urchin, CleaningDrone, SCP2006, Assimilatedgrowth, DocileLocustBees, Manticoil, TulipSnake, Rock, Vermin, Boombird, Leafboy, Scary",
            "BellCrab, KamikazieBug, MysteryButton, SCP939, scp1507Alpha, scp1507, SCP3166, Roller, BigMouth, Peeper, ButlerBees, LavaStingray, AquaStingray, Honeystinger, OilStingray, CryoStingray, CorpseCrawler, Baboonhawk, Blob, CadaverGrowths, Centipede, RedLocustBees, Hoardingbug, Lasso, Puffer, Stingray, Prototax, Cleaner",
            "Chair, Locker, BagpipeGhost, HarpGhost, EnforcerGhost, Bruce, Nemo, MantisShrimp, Spring, MobileTurret, RollingGiant, SCP106, SCP3231, SCP4271, SCP053, scp173, SCP682, BloodWitch, Skull, Menstalker, SoulDevourerInside, SoulDevourer, CountryRoadCreature, Tourist, VoodooEnemy, BigEyes, Thing, DroopMan, IceLeviathan, Arachnohead, Smile, Creaker, InfectedBunkerSpider, Gildedjester, CosmicFlowerman, Snatcher, Masked, DarkSpring, BushWolf, Butler, CadaverBloom, Maneater, ClaySurgeon, Crawler, Flowerman, GiantKiwi, MouthDog, Nutcracker, Redpill, BunkerSpider, CoilCrab, Aloe, WalkerTurret",
            "TheFiend, NutSlayer, VileVendingMachine, Shyguy, Cabinet, Floatinghead, Hailey, Assimilatedemployee, Emma, Elder, Girl, ForestGiant, Jester, Feiopar, RadMech, EarthLeviathan, Ogopogo",
            "",
        };
        static readonly string[] OldTiers = { "Horse, Urchin, CleaningDrone, SCP2006, Assimilatedgrowth, DocileLocustBees, Manticoil, TulipSnake, Rock, Vermin, Boombird, Leafboy", null, null, null, "Scary" };
        // Vanilla scrap only (her words: "entirely consists of vanilla scrap"), cheap junk at the bottom, treasure at the top.
        static readonly string[] DefaultItems =
        {
            "Rubber Ducky, Toothpaste, Pill bottle, Plastic fish, Whoopie cushion, Hair brush",
            "Teeth, Big bolt, Metal sheet, Bottles, Egg beater, Dust pan, Toy cube",
            "Large axle, V-type engine, Chemical jug, Laser pointer, Magnifying glass, Old phone, Steering wheel",
            "Golden cup, Fancy lamp, Painting, Perfume bottle, Ring, Cash register",
            "Gold bar, Golden cup, Fancy lamp",
        };
        // about 5, 20, 50, 95 and 175 credits a kill, as in Question 34
        static readonly int[] DefaultMin = { 15, 30, 50, 85, 140 }, DefaultMax = { 30, 50, 85, 140, 240 };

        void Awake()
        {
            Log = Logger; Instance = this;
            Enabled = Config.Bind("General", "Enabled", true,
                "Everything this mod does. Off: kills drop nothing, scrap and spawns are the game's own, and nothing is counted. The host's setting counts.");
            ShowEndOfDay = Config.Bind("General", "ShowOnEndOfDayScreen", true,
                "Show how many monsters the crew killed on the end-of-day screen.");

            FloorScrap = Config.Bind("Scrap", "FloorScrap", 0.5f, new ConfigDescription(
                "How much scrap lies on the floor of a moon, as a share of the game's own amount (0.5 = half; kills make up the rest). 1 = the game's own. The host's setting counts.",
                new AcceptableValueRange<float>(0f, 2f)));
            Drops = Config.Bind("Scrap", "KillsDropScrap", true, "Every monster killed drops one piece of vanilla scrap, worth more the more dangerous the monster (tiers below).");

            LastSpawnHour = Config.Bind("Spawning", "LastSpawnHour", 22, new ConfigDescription(
                "The last hour of the day outside monsters spawn (24-hour clock: 22 = 10 PM), so every moon has a set number of monsters to kill. The day's outside spawns are moved earlier to match: with 22 they come two hours sooner than usual. 24 = the game's own (spawns until midnight, and a moon can't be cleared). Inside monsters have their own hour (InsideLastSpawnHour). The host's setting counts.",
                new AcceptableValueRange<int>(8, 24)));
            MoonSpawnHours = Config.Bind("Spawning", "LastSpawnHourPerMoon", "",
                "LastSpawnHour for single moons, which beats the one above. Moon name = hour, separated by commas, e.g. \"Experimentation = 20, Titan = 23\".");
            // (the owner, 2026-12-18: "we need to move it up so that by 4pm, every interior monster has spawned (controlled by config)")
            InsideLastSpawnHour = Config.Bind("Spawning", "InsideLastSpawnHour", 16, new ConfigDescription(
                "Every inside monster of the day has come out of the vents by this hour (24-hour clock: 16 = 4 PM). The whole day's inside monsters still come, in fewer, bigger waves: the game's own count for the day is kept, only squeezed into the shorter time (the moon's monster power, each monster's own limit and the free vents still cap it, as in the game). Inside danger tiers unlock towards this hour. Outside monsters keep LastSpawnHour. 24 = the game's own inside timing. The host's setting counts.",
                new AcceptableValueRange<int>(8, 24)));
            InsideMoonSpawnHours = Config.Bind("Spawning", "InsideLastSpawnHourPerMoon", "",
                "InsideLastSpawnHour for single moons, which beats the one above. Moon name = hour, separated by commas, e.g. \"Experimentation = 14, Titan = 18\".");
            SpawnAmount = Config.Bind("Spawning", "SpawnAmount", 1f, new ConfigDescription(
                "How many monsters spawn, as a share of the game's own amount (1 = the game's own, 2 = about twice as many). The host's setting counts.",
                new AcceptableValueRange<float>(0.25f, 4f)));

            TiersByTime = Config.Bind("Spawning", "DangerTiers", true,
                "Monsters spawn by danger tier (the table is in BepInEx/ExterminationCrew-monster-tiers.txt): a moon only spawns monsters of its own risk tier and below, and the day unlocks the tiers in steps, only tier D at landing and the moon's own tier near the last spawn hour. S+ and S++ moons reach their top tier earlier in the day; an eclipsed moon has all its tiers from landing. A monster that can kill in one hit is tier B or higher. Harmless monsters (tier F) spawn as usual. Off = the moon's own lists all day. The host's setting counts.");
            // a new key (was MoonLetters, default Spread), so settings files from earlier versions get the new default; an old MoonLetters line does nothing
            MoonLetterRule = Config.Bind("Spawning", "MoonLetterRule", "Authored", new ConfigDescription(
                "Moon danger letters (they set which monster tiers a moon spawns). Authored: the game's own moons keep their letters, and so does every modded moon that comes with a real letter of its own (D, C, B, A, S, S+ and so on); a moon without one gets the letter of the moons nearest it in scrap value for the day. Spread: the game's own moons keep their letters, and every modded moon is ranked from easiest (least scrap value for the day, smallest interior) to hardest and given D, C, B, A and S in equal shares, whatever its own letter. Even: the game's own moons keep their letters, and the modded moons, ranked the same way and whatever their own letters, fill D, C, B, A and S so that each letter has about the same number of moons, the game's included. All three skip LethalLevelLoader's own reworking of modded moons' letters. Keep: each moon's letter as it loads (LethalLevelLoader's if it changed it). The table is in the log (\"Moon letters\"), with where each letter came from. Everyone's game works it out the same way; the host's setting counts.",
                new AcceptableValueList<string>("Authored", "Spread", "Even", "Keep")));
            MoonLetterOverrides = Config.Bind("Spawning", "MoonLetterOverrides", "",
                "Pin moons to a letter, after MoonLetterRule: Name=Letter pairs separated by commas, the moon's name with or without its number (for example: Crystallum=S+, 7 Dine=A). Letters D, C, B, A, S, S+ or S++ (the pluses make the top tier open earlier in the day). Empty = none.");
            OneHitMonsters = Config.Bind("Spawning", "OneHitMonsters", "BigMouth",
                "Monsters (by name, separated by commas) that count as killing in one hit even though their own hits are smaller, so they are tier B or higher. Monsters that kill outright or deal 100 damage in a hit are always counted, with no need to list them. The host's setting counts.");
            EarlyTier = Config.Bind("Spawning", "EarlyTier", "D",
                "Inside monsters of this danger tier and below (D, C, B, A or S; the tier table is in BepInEx/ExterminationCrew-monster-tiers.txt) can come out of the vents as soon as the day starts, so there may be something to hunt from the first hour. On each day, with EarlyMonstersChance, the moon's own inside list picks from them by its own weights. Empty = none. The host's setting counts.");
            EarlyMonsterNames = Config.Bind("Spawning", "EarlyMonsters", "",
                "Named inside monsters that can also come out as soon as the day starts, each on its own chance (names as the game or the bestiary calls them, separated by commas). Only on moons that have them inside, and they count against the moon's monster power and their own limit like any spawn. Empty (default) = none.");
            EarlyMonstersEach = Config.Bind("Spawning", "EarlyMonstersEach", 3, new ConfigDescription(
                "How many come out early when the chance comes up: that many separate picks from EarlyTier (each one monster, by the moon's weights), and that many of each named monster (the game's own early ones count towards those). They still need the moon's monster power and a free vent. 0 = none.",
                new AcceptableValueRange<int>(0, 10)));
            EarlyMonstersChance = Config.Bind("Spawning", "EarlyMonstersChance", 100, new ConfigDescription(
                "The chance each day that an early monster comes (percent): once for the tier pick, and once for each named monster.",
                new AcceptableValueRange<int>(0, 100)));

            Blacklist = Config.Bind("Counting", "NeverCount", "Red Locust Bees, Butler Bees",
                "Monsters that never count towards clearing a moon (they still drop scrap when killed). Names as the game or their mod calls them, or as their scan says, separated by commas; spaces and capitals don't matter. Monsters that can't hurt anyone, and monsters that can't be killed, never count anyway.");
            AlwaysCount = Config.Bind("Counting", "AlwaysCount", "",
                "Monsters that count even though this mod thinks they can't hurt anyone (it reads each monster's code for attacks on players). They still have to be killable.");

            // The owner's rule 2026-12-13: a mob that can't move at all is a trap, not a monster
            TrapList = Config.Bind("Counting", "Traps", "",
                "Extra mobs to treat as traps, not monsters: they never count towards clearing a moon, have no danger tier, spawn outside the tiered spawn pass and leave no drop or body. Mobs that can't move at all (the Vile Vending Machine, Spark Tower, Tour Bus) are traps already. Names separated by commas.");
            NotTrapList = Config.Bind("Counting", "NotTraps", "",
                "Mobs that are never traps, even if Extermination Crew or the monster table says they can't move. Names separated by commas.");

            // a new key (was ClearRewardPercent, a share of the day's floor scrap); an old ClearRewardPercent line does nothing
            ClearRewardPerPoint = Config.Bind("Reward", "ClearRewardPerDangerPoint", 20, new ConfigDescription(
                "Kill every monster on a moon and the crew earns a reward for the monsters it had to clear: each one that counted is worth danger points by its tier (D = 1, C = 2, B = 3, A = 4, S = 5), and the reward is the sum times this many credits. It arrives as vanilla scrap by dropship the next time you land at the Company. Kills don't pay by themselves; this is the only reward. 0 = no reward. The host's setting counts.",
                new AcceptableValueRange<int>(0, 500)));
            // (the owner, 2026-12-13: "We can also do multiple scrap deliveries, if necessary")
            RewardItems = Config.Bind("Reward", "RewardItems", "Gold bar, Golden cup, Fancy lamp, Painting, Ring, Perfume bottle",
                "Unused since 0.4.23: the reward comes as Silver Bars' silver bars (bars per drop: Silver Bars' Delivery/PiecesPerDrop). Kept so older settings files still read.");

            NoDrop = Config.Bind("Drops", "NoDrop", "Dingu, TourBus, SparkTower, Duck",
                "Monsters that drop nothing (pets and hazards).");
            HarmlessDropValues = Config.Bind("Drops", "HarmlessDropValues", "2-6",
                "What the scrap a harmless monster drops is worth (tier F and Bodies/HarmlessMonsters), instead of its tier's range: least-most.");
            UnknownTier = Config.Bind("Drops", "UnknownMonsterTier", -1, new ConfigDescription(
                "Tier for a monster in none of the lists. -1 = from the game's own danger rating (its power level).",
                new AcceptableValueRange<int>(-1, 4)));
            for (int t = 0; t < 5; t++)
            {
                string s = "Drops - Tier " + t;
                TierMonsters[t] = Config.Bind(s, "Monsters", DefaultTiers[t], $"Monsters in tier {t} (0 = harmless, 4 = the deadliest).");
                TierItems[t] = Config.Bind(s, "Items", DefaultItems[t], "Vanilla scrap a kill in this tier can drop (one of them, at random).");
                TierMin[t] = Config.Bind(s, "MinValue", DefaultMin[t], new ConfigDescription("Least a drop is worth.", new AcceptableValueRange<int>(0, 2000)));
                TierMax[t] = Config.Bind(s, "MaxValue", DefaultMax[t], new ConfigDescription("Most a drop is worth.", new AcceptableValueRange<int>(0, 2000)));
                NewDefault(TierMonsters[t], new[] { OldTiers[t], Tiers0436[t], Tiers0444[t] }.Where(x => x != null).ToArray());
            }

            const string B = "Bodies";
            BodiesOn = Config.Bind(B, "KillsLeaveBodies", false,
                "A killed monster leaves its body, which you can carry back to the ship and sell. The body is the monster's own model, shrunk to a size a person can carry. It comes on top of the scrap the kill drops. Off by default since 0.4.44: kills are paid in silver at the Company instead (Kill payout/SilverForKills). The host's setting counts.");
            NoBody = Config.Bind(B, "NoBody", "Dingu, TourBus, SparkTower, Duck",
                "Monsters that leave no body. Names as the game or their mod calls them, or as their scan says, separated by commas.");
            ModdedBodies = Config.Bind(B, "UnlistedMonstersLeaveBodies", true,
                "Monsters without their own line in BodyValues (most monsters from other mods) leave a body too, valued by how dangerous the game rates them (UnlistedBodyValues).");
            MaskedMask = Config.Bind(B, "MaskedLeaveMask", true,
                "A killed Masked leaves the mask it wore (Comedy or Tragedy) instead of a body, and the mask comes off its face.");
            BodyValues = Config.Bind(B, "BodyValues", Bodies.DefaultValues,
                "What each monster's body is worth before the multipliers: name = least-most, separated by commas (Sell Bodies' prices).");
            ModdedBodyValues = Config.Bind(B, "UnlistedBodyValues", Bodies.DefaultModdedValues,
                "Worth of other monsters' bodies by the game's danger rating (power level): 1 = 1 or less, 2 = 2, 3 = 3 or more.");
            BodyWeights = Config.Bind(B, "BodyWeights", Bodies.DefaultWeights,
                "How heavy each monster's body is, in pounds: name = pounds, separated by commas.");
            ModdedBodyWeights = Config.Bind(B, "UnlistedBodyWeights", Bodies.DefaultModdedWeights,
                "Weight in pounds of other monsters' bodies by danger rating (1, 2, 3 as above).");
            // (the owner, 2026-12-23: "can we halve the weight of all corpses")
            BodyWeightMultiplier = Config.Bind(B, "BodyWeightMultiplier", 0.5f, new ConfigDescription(
                "Every monster body weighs its weight (BodyWeights, UnlistedBodyWeights, the monster table) times this. 0.5 = half: a 50 lb Hoarding bug body weighs 25 lb. The scrap a kill drops keeps its own weight (Drops/DropWeightShare works from the full body weight). A body someone is holding when this changes takes its new weight at once, and so does what they carry. The host's setting counts.",
                new AcceptableValueRange<float>(0.01f, 2f)));
            TwoHandedBodies = Config.Bind(B, "TwoHandedBodies", Bodies.DefaultTwoHanded,
                "Monsters whose body takes both hands to carry. Others are carried in one hand.");
            TwoHandedModdedBodies = Config.Bind(B, "TwoHandedUnlistedBodies", "",
                "Danger ratings (1, 2, 3) whose unlisted monsters' bodies take both hands, e.g. \"3\" or \"2, 3\".");
            HarmlessBodyValues = Config.Bind(B, "HarmlessBodyValues", "4-10",
                "What the body of a harmless monster is worth (tier F: can't hurt a player, plus HarmlessMonsters), instead of BodyValues and without the multipliers: least-most.");
            // Horse is Surfaced's: its launch can hurt a little, so unlisted it would be priced as a monster (bodies 88-119)
            HarmlessExtra = Config.Bind(B, "HarmlessMonsters", "Urchin, Cleaning Drone, Tulip Snake, Manticoil, Docile Locust Bees, Horse",
                "Monsters priced as harmless (bodies and drops) even if they can hurt a little, because they're everywhere or multiply. Names, comma-separated.");
            BodyMultiplier = Config.Bind(B, "ValueMultiplier", 1f, new ConfigDescription(
                "Every body's worth is multiplied by this. 1 = as in BodyValues.", new AcceptableValueRange<float>(0f, 10f)));
            MoonDangerMultiplier = Config.Bind(B, "MoonDangerMultiplier", true,
                "Bodies are worth more on moons where more monsters can spawn (the moon's total power: 1% more per point above 10).");
            GameScrapMultiplier = Config.Bind(B, "GameScrapMultiplier", true,
                "Bodies follow the game's scrap value setting (changed by some mods), as scrap does: 1x at the game's own setting.");
            BodyDelay = Config.Bind(B, "BodyDelay", 4f, new ConfigDescription(
                "Seconds after a kill before the body can be picked up (the monster's death plays out first). Many kills at once: their bodies come out one a frame after this.", new AcceptableValueRange<float>(0f, 30f)));
            BodyMaxSize = Config.Bind(B, "BodyMaxSize", 1.3f, new ConfigDescription(
                "The longest side of a body, in metres: bigger monsters are shrunk to this. Smaller ones keep their size.", new AcceptableValueRange<float>(0.3f, 5f)));
            GreyBodies = Config.Bind(B, "GreyBodies", "Urchin",
                "Monsters whose bodies are drawn grey, so a dead one can't be mistaken for a live one (names, comma-separated). Your own setting.");
            CrewWeapons = Config.Bind("Other mods", "CrewExpendableWeapons", 3f, new ConfigDescription(
                "With Crew Expendable (0.3.0 or later): how much more often its dead crews carry a weapon (shovel, stun grenade, zap gun, shotgun, knife), so a facility usually has at least one to find even when the crew can't buy any. 1 = as Crew Expendable has it. 3 (the default) gives at least one weapon in about 9 of 10 facilities whose bodies carry 6 pieces of gear. Only the host's setting counts.", new AcceptableValueRange<float>(1f, 10f)));
            MoonListByTier = Config.Bind("Terminal", "MoonListByTier", true,
                "The terminal's moons page lists the moons by the danger letter they show, easiest first (D, C, B, A, S, SS, SSS; no moon is below D; pluses and minuses go under the plain letter), under a heading for each (\"D TIER =====\"), with the Company first. With LethalLevelLoader this is only its default view: its own sort and filter commands still show their own lists. Off = the page as the game or LethalLevelLoader makes it. Your own setting.");
            // a list whose value is still an older version's default (never changed by the pack) takes the new default
            NewDefault(HarmlessExtra, "Urchin, Cleaning Drone, Tulip Snake, Manticoil, Docile Locust Bees");
            NewDefault(BodyWeights, Bodies.OldDefaultWeights);
            HostRules.Add(BodyWeightMultiplier);
            HostRules.Changed += MonsterBody.Reweigh;
            BodyWeights.SettingChanged += (_, __) => MonsterBody.Reweigh();
            ModdedBodyWeights.SettingChanged += (_, __) => MonsterBody.Reweigh();
            Killable.Bind(Config);
            NoInstantKills.Bind(Config);
            AutoBalance.Bind(Config);
            Eclipse.Bind(Config);
            DropWeight.Bind(Config);
            Gear.Bind(Config);
            Hunt.Bind(Config);
            HitMarkers.Bind(Config);
            Punching.Bind(Config);
            Unstick.Bind(Config);
            MaskedPrey.Bind(Config);
            MaskedTraps.Bind(Config);
            Variety.Bind(Config);
            ExterminationCrew.MonsterBody.Create();
            Gear.Start();   // the Witchstone and Pheromones, and Company R&D's projects (in Awake, as it asks)
            MonsterTable.Scan();   // BepInEx/plugins/**/ecstats.json (again at each lobby, for late mods)
            Storage.RegisterWithDawn();

            LethalConfigSupport.TryRegister(Config, Description, Logger, Gear.LiveKeys.Concat(Unstick.LiveKeys).Concat(MaskedPrey.LiveKeys).Concat(MaskedTraps.LiveKeys).Concat(Variety.LiveKeys).Concat(new[] {
                "General/ShowOnEndOfDayScreen", "Scrap/KillsDropScrap", "Counting/NeverCount", "Counting/AlwaysCount", "Counting/Traps", "Counting/NotTraps", "Drops/NoDrop", "Bodies/GreyBodies", "Drops/UnknownMonsterTier",
                "Reward/RewardItems", "Spawning/LastSpawnHour", "Spawning/LastSpawnHourPerMoon", "Spawning/InsideLastSpawnHour", "Spawning/InsideLastSpawnHourPerMoon", "Spawning/EclipseAllAtLanding", "Spawning/EclipseSpawnsPerFrame", "Spawning/SpawnAmount", "Spawning/DangerTiers", "Spawning/MoonLetterRule", "Terminal/MoonListByTier", "Spawning/MoonLetterOverrides", "Spawning/EarlyTier", "Spawning/OneHitMonsters", "Spawning/AutoBalanceDamage", "Spawning/EarlyMonsters", "Spawning/EarlyMonstersEach", "Spawning/EarlyMonstersChance", "Scrap/FloorScrap", "Reward/ClearRewardPerDangerPoint",
                "Drops - Tier 0/Monsters", "Drops - Tier 1/Monsters", "Drops - Tier 2/Monsters", "Drops - Tier 3/Monsters", "Drops - Tier 4/Monsters",
                "Drops - Tier 0/Items", "Drops - Tier 1/Items", "Drops - Tier 2/Items", "Drops - Tier 3/Items", "Drops - Tier 4/Items",
                "Drops - Tier 0/MinValue", "Drops - Tier 1/MinValue", "Drops - Tier 2/MinValue", "Drops - Tier 3/MinValue", "Drops - Tier 4/MinValue",
                "Bodies/KillsLeaveBodies", "Kill payout/SilverForKills", "Kill payout/SilverMultiplier", "Counting/VentSpawnsOnly", "Bodies/NoBody", "Bodies/UnlistedMonstersLeaveBodies", "Bodies/MaskedLeaveMask", "Bodies/BodyValues",
                "Bodies/UnlistedBodyValues", "Bodies/BodyWeights", "Bodies/UnlistedBodyWeights", "Bodies/BodyWeightMultiplier", "Bodies/TwoHandedBodies", "Bodies/TwoHandedUnlistedBodies",
                "Bodies/HarmlessBodyValues", "Bodies/HarmlessMonsters", "Drops/HarmlessDropValues", "Bodies/ValueMultiplier", "Bodies/MoonDangerMultiplier", "Bodies/GameScrapMultiplier", "Bodies/BodyDelay", "Bodies/BodyMaxSize",
                "Drops - Tier 0/MaxValue", "Drops - Tier 1/MaxValue", "Drops - Tier 2/MaxValue", "Drops - Tier 3/MaxValue", "Drops - Tier 4/MaxValue",
                "Other mods/CrewExpendableWeapons", "Monster health/EveryMonsterKillable", "Monster damage/NoInstantKills", "Monster damage/InstantKillDamage", "Monster damage/GrabCooldown", "Monster damage/KillGraceSeconds", "Drops/MonsterKilledByMonsterDrops", "Drops/DropWeightFollowsMonster", "Drops/DropWeightShare", "Hit markers/HitMarker", "Hit markers/HitSound", "Hit markers/DamageLine", "Hit markers/KillLines", "Hit markers/LineSeconds",
                "Punching/EmptyHandPunch", "Punching/PunchDamage", "Punching/PunchTime", "Punching/StunSecondsPerLevel", "Punching/KnockbackMetresPerLevel" }).ToArray());
            LobbyCompat.TryRegister(Logger);
            SilverBars.Api.Delivered += Api.RaiseDelivered;   // the delivery is Silver Bars'
            var harmony = Harmony = new Harmony(Guid);
            harmony.PatchAll(typeof(Hunt));
            harmony.PatchAll(typeof(HitMarkers));
            harmony.PatchAll(typeof(Redundant));
            harmony.PatchAll(typeof(Spawning));
            harmony.PatchAll(typeof(EarlyMonsters));
            harmony.PatchAll(typeof(Eclipse));
            harmony.PatchAll(typeof(Danger));
            Danger.SkipLll(harmony);
            MoonList.Patch(harmony);
            harmony.PatchAll(typeof(Killable));
            harmony.PatchAll(typeof(NoInstantKills));
            harmony.PatchAll(typeof(AutoBalance));
            harmony.PatchAll(typeof(Reward));
            harmony.PatchAll(typeof(TerminalCommand));
            harmony.PatchAll(typeof(EndOfDay));
            harmony.PatchAll(typeof(Bodies));
            Storage.PatchShipInventory(harmony);
            harmony.PatchAll(typeof(DropWeight));
            harmony.PatchAll(typeof(Gear));
            harmony.PatchAll(typeof(MaskedTraps));
            harmony.PatchAll(typeof(Variety));
            DropWeight.Patch(harmony);
            var go = new GameObject("ExterminationCrew") { hideFlags = HideFlags.HideAndDontSave };
            DontDestroyOnLoad(go);
            go.AddComponent<Ticker>();
            CrewExpendableWeapons.Start();
            Punching.Start(harmony);
#if DEBUG
            SelfTest.Start(go);
            ReloadTest.Start(go);
            ShotsTest.Start(go);
            MoonsTest.Start(go);
            EclipseTest.Start(harmony);
#endif
            Log.LogInfo($"{Name} {Version} loaded{(On ? "" : "; it's turned off in the settings")}");
        }
    }

    /// <summary>Runs every frame: the host watches the monsters.</summary>
    internal class Ticker : MonoBehaviour
    {
        static Ticker me;
        void Awake() { me = this; }
        public static void Run(System.Collections.IEnumerator c) { if (me != null) me.StartCoroutine(c); }
        void Update() { Hunt.Tick(); Bodies.Tick(); Punching.Tick(); Gear.Tick(); Unstick.Tick(); MaskedPrey.Tick(); MaskedTraps.Tick(); MaskedVomit.Tick(); }
    }
}
