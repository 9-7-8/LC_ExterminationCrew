using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace ExterminationCrew
{
    /// <summary>The day's spawn picks spread over the moon's list. The owner (2026-12-23): "right now it seems to just be spawning
    /// scp 939 and scp 1507 and barely anything else", then "make sure that the same monster cannot spawn twice in a row".
    /// The game picks each new monster with one weighted roll (RoundManager.GetRandomWeightedIndex) inside AssignRandomEnemyToVent (inside,
    /// a vent), SpawnRandomOutsideEnemy and SpawnRandomDaytimeEnemy. While one of those runs on the host, its roll's weights (one per entry
    /// of the moon's Enemies / OutsideEnemies / DaytimeEnemies list, modded monsters included) are reshaped before the roll:
    /// - each type already picked today in that group weighs DecayPerPick^(times picked) as much (at least 1 while it can spawn);
    /// - a type picked MaxPerTypePerDay times in that group is out for the day;
    /// - with NoRepeat, the type of that group's previous pick is out for this roll.
    /// When that leaves nothing, the cap is lifted first (other types still can't repeat); a repeat happens only when it's the only type
    /// the game would spawn at all; and with nothing at all left the game's own weights are used, so it never spawns less than it would.
    /// Only these picks count: a monster making copies of itself, offspring, splits (an SCP-1507 flock growing, Vermin breeding) and
    /// monsters other mods spawn directly never touch the counts, as they never touch the vent-only full clear. Early monsters
    /// (EarlyMonsters, booked into vents by EC itself) count as inside picks. Host only.</summary>
    [HarmonyPatch]
    internal static class Variety
    {
        const string S = "Spawn variety";
        internal static ConfigEntry<bool> On, NoRepeat;
        internal static ConfigEntry<int> MaxPerType;
        internal static ConfigEntry<float> Decay;
        internal static ConfigEntry<string> MaxAlive;
        internal static readonly string[] LiveKeys = { S + "/SpreadPicks", S + "/NoRepeat", S + "/MaxPerTypePerDay", S + "/DecayPerPick", S + "/MaxAlive" };

        internal enum Group { None = -1, Inside = 0, Outside = 1, Daytime = 2 }
        static readonly Dictionary<EnemyType, int>[] picks = { new Dictionary<EnemyType, int>(), new Dictionary<EnemyType, int>(), new Dictionary<EnemyType, int>() };
        static readonly EnemyType[] last = new EnemyType[3];
        static Group ctx = Group.None;

        internal static void Bind(ConfigFile c)
        {
            On = c.Bind(S, "SpreadPicks", true,
                "Spread the day's spawns over the moon's whole monster list: each type already picked today is less likely to be picked again (DecayPerPick), and a type picked MaxPerTypePerDay times is out for the day. Inside (vents), outside and daytime spawns are counted apart. Copies, offspring and splits a monster makes itself don't count. Works for modded monsters too. Host's setting counts.");
            NoRepeat = c.Bind(S, "NoRepeat", true,
                "The same monster type is never picked twice in a row (inside, outside and daytime each remember their own last pick), unless it's the only type that can spawn. Needs SpreadPicks. Host's setting counts.");
            MaxPerType = c.Bind(S, "MaxPerTypePerDay", 5, new ConfigDescription(
                "Most times one monster type can be picked in a day, in each of inside, outside and daytime (0 = no cap). When every type has reached it, the cap is lifted for that pick rather than nothing spawning.", new AcceptableValueRange<int>(0, 50)));
            Decay = c.Bind(S, "DecayPerPick", 0.5f, new ConfigDescription(
                "Each time a type is picked today, its weight for the next picks is multiplied by this (1 = no change, 0.5 = half each time).", new AcceptableValueRange<float>(0.05f, 1f)));
            MaxAlive = c.Bind(S, "MaxAlive", "Observer:2",
                "Most of a monster type alive at once (counting ones waiting in a vent), as name:number, comma-separated (the game's or the scan's name; spaces and capitals don't matter). A type at its limit isn't picked unless nothing else can spawn. Empty = no limits.");
        }

        static bool Active => On != null && On.Value && Plugin.On && Hunt.IsServer;

        static List<SpawnableEnemyWithRarity> ListOf(Group g)
        {
            var l = RoundManager.Instance?.currentLevel;
            if (l == null) return null;
            return g == Group.Inside ? l.Enemies : g == Group.Outside ? l.OutsideEnemies : g == Group.Daytime ? l.DaytimeEnemies : null;
        }

        // Patched because a new day begins here: yesterday's picks are forgotten.
        [HarmonyPrefix, HarmonyPatch(typeof(RoundManager), nameof(RoundManager.LoadNewLevel))]
        static void NewDay()
        {
            foreach (var d in picks) d.Clear();
            for (int i = 0; i < last.Length; i++) last[i] = null;
            ctx = Group.None;
        }

        // The game's three pickers are patched (a prefix in, a finalizer out, so an error can't leave it set) to know which list
        // the weighted roll below is for.
        [HarmonyPrefix, HarmonyPatch(typeof(RoundManager), "AssignRandomEnemyToVent")] static void InsideStart() => ctx = Group.Inside;
        [HarmonyPrefix, HarmonyPatch(typeof(RoundManager), "SpawnRandomOutsideEnemy")] static void OutsideStart() => ctx = Group.Outside;
        [HarmonyPrefix, HarmonyPatch(typeof(RoundManager), "SpawnRandomDaytimeEnemy")] static void DaytimeStart() => ctx = Group.Daytime;

        [HarmonyFinalizer, HarmonyPatch(typeof(RoundManager), "AssignRandomEnemyToVent")] static Exception InsideEnd(Exception __exception) { ctx = Group.None; return __exception; }
        [HarmonyFinalizer, HarmonyPatch(typeof(RoundManager), "SpawnRandomOutsideEnemy")] static Exception OutsideEnd(Exception __exception) { ctx = Group.None; return __exception; }
        [HarmonyFinalizer, HarmonyPatch(typeof(RoundManager), "SpawnRandomDaytimeEnemy")] static Exception DaytimeEnd(Exception __exception) { ctx = Group.None; return __exception; }

        // Patched because every spawn pick is this weighted roll: the weights are reshaped just before it, and the pick noted after.
        [HarmonyPrefix, HarmonyPatch(typeof(RoundManager), nameof(RoundManager.GetRandomWeightedIndex))]
        static void Shape(int[] weights)
        {
            if (ctx == Group.None || weights == null || !Active) return;
            try
            {
                var list = ListOf(ctx);
                if (list == null || list.Count != weights.Length) return;
                var w = Reshape(weights, list, (int)ctx);
                if (w != null) Array.Copy(w, weights, weights.Length);
            }
            catch (Exception x) { Plugin.Log.LogDebug("Spawn variety: " + x.Message); }
        }

        [HarmonyPostfix, HarmonyPatch(typeof(RoundManager), nameof(RoundManager.GetRandomWeightedIndex))]
        static void Picked(int[] weights, int __result)
        {
            if (ctx == Group.None) return;
            var g = ctx;
            ctx = Group.None;   // only the group's own roll
            if (!Active) return;
            var list = ListOf(g);
            if (list == null || weights == null || list.Count != weights.Length || __result < 0 || __result >= list.Count) return;
            Note(g, list[__result]?.enemyType);
        }

        /// <summary>Count a pick (also EarlyMonsters' own bookings).</summary>
        internal static void Note(Group g, EnemyType t)
        {
            if (t == null || g == Group.None) return;
            var d = picks[(int)g];
            d.TryGetValue(t, out int n);
            d[t] = n + 1;
            last[(int)g] = t;
            Plugin.Log.LogDebug($"Spawn variety: {g} pick {t.enemyName} (#{n + 1} today)");
        }

        static string limitsText; static Dictionary<string, int> limitsParsed = new Dictionary<string, int>();

        static Dictionary<string, int> Limits()
        {
            string v = MaxAlive?.Value ?? "";
            if (v == limitsText) return limitsParsed;
            limitsText = v; limitsParsed = new Dictionary<string, int>();
            foreach (var part in v.Split(','))
            {
                int c = part.LastIndexOf(':');
                if (c <= 0 || !int.TryParse(part.Substring(c + 1).Trim(), out int lim) || lim < 0) continue;
                limitsParsed[Names.Norm(part.Substring(0, c))] = lim;
            }
            return limitsParsed;
        }

        /// <summary>Is this type at its MaxAlive limit (alive now, plus waiting in a vent)?</summary>
        static bool AtLimit(EnemyType t, Dictionary<string, int> limits)
        {
            if (t == null || limits.Count == 0 || !limits.TryGetValue(Names.Norm(t.enemyName), out int lim)) return false;
            var rm = RoundManager.Instance;
            int n = 0;
            if (rm?.SpawnedEnemies != null) foreach (var e in rm.SpawnedEnemies) if (e != null && !e.isEnemyDead && e.enemyType == t) n++;
            if (rm?.allEnemyVents != null) foreach (var v in rm.allEnemyVents) if (v != null && v.occupied && v.enemyType == t) n++;
            return n >= lim;
        }

        /// <summary>The weights to roll with, or null to leave the game's.</summary>
        internal static int[] Reshape(int[] orig, List<SpawnableEnemyWithRarity> list, int g)
        {
            int n = orig.Length, max = MaxPerType.Value;
            float decay = Mathf.Clamp(Decay.Value, 0.05f, 1f);
            bool noRepeat = NoRepeat.Value;
            var prev = last[g];
            var full = new int[n]; var capped = new int[n];
            var limits = Limits();
            bool otherEligible = false;
            for (int i = 0; i < n; i++)
            {
                if (orig[i] <= 0) continue;
                var t = list[i]?.enemyType;
                int k = 0;
                if (t != null) picks[g].TryGetValue(t, out k);
                int w = k <= 0 || decay >= 1f ? orig[i] : Mathf.Max(1, (int)(orig[i] * Mathf.Pow(decay, k)));
                full[i] = w;
                capped[i] = (max > 0 && k >= max) || AtLimit(t, limits) ? 0 : w;
                if (t != prev) otherEligible = true;
            }
            int[] Without(int[] a)
            {
                if (!noRepeat || prev == null) return a;
                var b = (int[])a.Clone();
                for (int i = 0; i < n; i++) if (list[i]?.enemyType == prev) b[i] = 0;
                return b;
            }
            long Sum(int[] a) { long s = 0; foreach (var x in a) s += x; return s; }
            var pick = Without(capped);
            if (Sum(pick) > 0) return pick;
            if (otherEligible)
            {
                pick = Without(full);   // every other type is at the cap: lift it, still no repeat
                if (Sum(pick) > 0) { Plugin.Log.LogDebug("Spawn variety: every type is at the day's cap; lifted for this pick"); return pick; }
            }
            if (Sum(full) > 0) return full;   // the only type that can spawn: a repeat is allowed
            return null;
        }
    }
}
