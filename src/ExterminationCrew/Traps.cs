using System.Collections.Generic;
using System.Linq;

namespace ExterminationCrew
{
    /// <summary>Traps (the owner's rule 2026-12-13): "any mob which cannot move at all in any way (such as the vile vending machine)
    /// count as a trap by all of our mods instead of a monster". A mob that only turns, shoots, reaches or attacks from where it was
    /// placed is a trap; one that walks, flies, swims, teleports, burrows or spreads is a monster. A trap never counts towards
    /// clearing a moon (so it adds nothing to the payout), has no danger tier, spawns outside the tiered spawn pass (as tier F does,
    /// so it takes no monster's place), and leaves no drop and no body when killed.
    /// Which wins, first found: Counting/NotTraps, Counting/Traps, the monster table (API or ecstats.json "trap"), monsters.json
    /// "trap", then the AI classes below (checked by hand in their code).</summary>
    internal static class Traps
    {
        /// <summary>AI classes that never change position after they are placed (read in each mod's code, 2026-12-13).</summary>
        internal static readonly HashSet<string> Classes = new HashSet<string>
        {
            "VileVendingMachineServer",   // Vile Vending Machine: placed beside a door at spawn, then never moves
            "SparkTowerAI",               // Lethal Anomalies' Spark Tower: held at its spawn spot; strikes from there
            "TourBusAI",                  // Lethal Anomalies' Tour Bus: a parked bomb
            "DTMEntityAI",                // Don't Touch Me: a button that never moves
            "DoctorBrainAI",              // The Doctor's brain: stays put and sends its corpses
            // growths (0.4.22, the owner's call): they never walk, they spread over the floor; a weed killer clears them, not a hunt
            "CadaverGrowthAI",            // the game's Cadaver Growths
            "AssimilatedGrowth",          // Wesley's Interior Tools' Assimilated growth
        };

        static readonly Dictionary<EnemyType, (bool trap, string why)> known = new Dictionary<EnemyType, (bool, string)>();
        static string seenTraps, seenNot;
        static int seenTable = -1;

        /// <summary>Is this kind of mob a trap?</summary>
        internal static bool Is(EnemyType t) => t != null && Why(t, out _);

        internal static bool Is(EnemyAI e) => e?.enemyType != null && Is(e.enemyType);

        /// <summary>Whether it's a trap, and the reason (for the logs and the tier table).</summary>
        internal static bool Why(EnemyType t, out string why)
        {
            why = "";
            if (t == null) return false;
            if (seenTraps != Plugin.TrapList?.Value || seenNot != Plugin.NotTrapList?.Value || seenTable != MonsterTable.Version)
            { known.Clear(); seenTraps = Plugin.TrapList?.Value; seenNot = Plugin.NotTrapList?.Value; seenTable = MonsterTable.Version; }
            if (!known.TryGetValue(t, out var k)) known[t] = k = Work(t);
            why = k.why;
            return k.trap;
        }

        static (bool, string) Work(EnemyType t)
        {
            var names = NamesOf(t).ToList();
            if (names.Any(Names.Set(Plugin.NotTrapList).Contains)) return (false, "listed in Counting/NotTraps");
            if (names.Any(Names.Set(Plugin.TrapList).Contains)) return (true, "listed in Counting/Traps");
            var s = MonsterTable.For(t, out var src);
            if (s?.Trap != null) return (s.Trap.Value, $"{(s.Trap.Value ? "a trap" : "not a trap")} by the monster table ({src})");
            var ai = t.enemyPrefab != null ? t.enemyPrefab.GetComponentInChildren<EnemyAI>(true) : null;
            string mod = ai == null ? "" : ai.GetType().Assembly == typeof(EnemyAI).Assembly ? "the game" : ai.GetType().Assembly.GetName().Name;
            var e = MonsterDatabase.Find(t.enemyName, mod);
            if (e != null && e.trap) return (true, "can't move (monsters.json)");
            if (ai != null && Classes.Contains(ai.GetType().Name)) return (true, "can't move (its code)");
            return (false, "");
        }

        static IEnumerable<string> NamesOf(EnemyType t)
        {
            yield return Names.Norm(t.enemyName);
            var scan = t.enemyPrefab != null ? t.enemyPrefab.GetComponentInChildren<ScanNodeProperties>(true) : null;
            if (scan != null && !string.IsNullOrEmpty(scan.headerText)) yield return Names.Norm(scan.headerText);
        }
    }
}
