using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Unity.Netcode;

namespace ExterminationCrew
{
    /// <summary>Host: some monsters can come out of the vents as soon as the day starts (QUEUE 5iv, 2026-12-11 night). Her words: "we need to make
    /// mosnters spawn earlier", "theres not much to do", "Can you make it so hoarding bugs can spawn as soon as the day starts? ... Make a basic
    /// version which fixes this to the best of your guess first, then ask me design questions we can go back and retcon", and "Our Extermination
    /// mod should be the one which controls changing monster spawns".
    /// After the game plans the first batch of the day (RoundManager.PlotOutEnemiesForNextHour with currentHour 0, called by BeginEnemySpawning),
    /// each listed monster that's in the moon's inside list (weight above 0) and still fits (spawning on, under its MaxCount, power left, a free
    /// vent) is booked into a free vent the way the game's own AssignRandomEnemyToVent does it (power, diversity, numberSpawned, the vent's time
    /// synced to clients, the time added to enemySpawnTimes), to come out within the first in-game hour. Monsters the game already booked for
    /// that batch count towards the number. Its own random numbers (from the map seed) leave the game's untouched.</summary>
    [HarmonyPatch]
    internal static class EarlyMonsters
    {
        static List<string> Names() => (Plugin.EarlyMonsterNames.Value ?? "").Split(',').Select(s => s.Trim()).Where(s => s.Length > 0).ToList();

        [HarmonyPatch(typeof(RoundManager), nameof(RoundManager.PlotOutEnemiesForNextHour)), HarmonyPostfix, HarmonyPriority(Priority.Last)]
        static void AfterPlot(RoundManager __instance)
        {
            try
            {
                var rm = __instance;
                if (!Plugin.On || NetworkManager.Singleton == null || !NetworkManager.Singleton.IsServer) return;
                if (rm.currentHour != 0 || rm.currentLevel == null || !rm.currentLevel.spawnEnemiesAndScrap) return;
                if (rm.allEnemyVents == null || rm.allEnemyVents.Length == 0 || Plugin.EarlyMonstersEach.Value <= 0) return;
                var rng = new Random(StartOfRound.Instance.randomMapSeed + 9781);
                float hourLength = rm.timeScript != null ? rm.timeScript.lengthOfHours : TimeOfDay.Instance.lengthOfHours;
                var said = new List<string>();
                bool booked = false;
                foreach (string name in Names())
                {
                    int index = rm.currentLevel.Enemies.FindIndex(s => s?.enemyType != null && s.rarity > 0
                        && string.Equals(s.enemyType.enemyName, name, StringComparison.OrdinalIgnoreCase));
                    if (index < 0) { said.Add($"{name}: not in this moon's inside list"); continue; }
                    if (rng.Next(100) >= Plugin.EarlyMonstersChance.Value) { said.Add($"{name}: not today (chance {Plugin.EarlyMonstersChance.Value}%)"); continue; }
                    var type = rm.currentLevel.Enemies[index].enemyType;
                    int already = rm.allEnemyVents.Count(v => v != null && v.occupied && v.enemyType == type);
                    int added = 0; string why = null;
                    for (int n = already; n < Plugin.EarlyMonstersEach.Value; n++)
                    {
                        if (!Book(rm, index, type, rng, hourLength, out why)) break;
                        added++; booked = true;
                    }
                    said.Add($"{type.enemyName}: {already} already planned by the game, {added} added{(why != null ? $" (stopped: {why})" : "")}");
                }
                if (booked) rm.enemySpawnTimes.Sort();
                if (said.Count > 0)
                    Plugin.Log.LogInfo($"Early monsters on {rm.currentLevel.PlanetName}: {string.Join("; ", said)}. First batch's spawn times: {string.Join(", ", rm.enemySpawnTimes)} s (an in-game hour is {hourLength:0} s).");
            }
            catch (Exception e) { Plugin.Log.LogError($"Booking early monsters went wrong; today's spawns are the game's own: {e}"); }
        }

        static bool Book(RoundManager rm, int index, EnemyType type, Random rng, float hourLength, out string why)
        {
            why = null;
            if (type.spawningDisabled) { why = "its spawning is turned off"; return false; }
            if (type.numberSpawned >= type.MaxCount) { why = $"at its limit of {type.MaxCount}"; return false; }
            if (type.PowerLevel > rm.currentMaxInsidePower - rm.currentEnemyPower) { why = $"not enough power left ({rm.currentEnemyPower}/{rm.currentMaxInsidePower}, it needs {type.PowerLevel})"; return false; }
            var free = rm.allEnemyVents.Where(v => v != null && !v.occupied).ToList();
            if (free.Count == 0) { why = "no free vent"; return false; }
            if (rm.firstTimeSpawningEnemies)
            {
                // the game's first AssignRandomEnemyToVent of the day clears every count; if it booked nothing yet, do that here so ours isn't wiped
                foreach (var s in rm.currentLevel.Enemies) if (s?.enemyType != null) { s.enemyType.numberSpawned = 0; s.enemyType.hasSpawnedAtLeastOne = false; }
                rm.firstTimeSpawningEnemies = false;
            }
            var vent = free[rng.Next(free.Count)];
            int time = rng.Next(10, Math.Max(11, (int)hourLength));
            rm.currentEnemyPower += type.PowerLevel;
            rm.currentEnemyPowerNoDeaths += type.PowerLevel;
            vent.enemyType = type;
            vent.enemyTypeIndex = index;
            vent.occupied = true;
            vent.spawnTime = time;
            vent.SyncVentSpawnTimeClientRpc(time, index);
            if (!type.hasSpawnedAtLeastOne) rm.currentInsideEnemyDiversityLevel += type.DiversityPowerLevel;
            type.numberSpawned++;
            type.hasSpawnedAtLeastOne = true;
            rm.enemySpawnTimes.Add(time);
            return true;
        }
    }
}
