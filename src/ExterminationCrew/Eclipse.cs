using System.Collections;
using System.Collections.Generic;
using System.Linq;
using BepInEx.Configuration;
using HarmonyLib;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.AI;

namespace ExterminationCrew
{
    /// <summary>Eclipsed moons: every monster of the day is out at landing. Her words (2026-12-18): "can we have extermination
    /// crew change it so for eclipsed, it also means EVERY monster that will ever spawn, is already spawned when you land? batch it over a
    /// few frames".
    /// Host only. As the level is handed to the players (RoundManager.RefreshEnemiesList, in FinishGeneratingNewLevelClientRpc, the moment
    /// the ship starts landing), the whole day's spawn steps are run one after another with the game's own methods and the hour set to each
    /// step in turn: daytime and outside (SpawnDaytimeEnemiesOutside, SpawnEnemiesOutside at hours 2, 4 ...), and inside
    /// (PlotOutEnemiesForNextHour at hours 0, 2 ...), whose booked vents are opened at once (SpawnEnemyFromVent), a few a frame. So every
    /// rule the day would have used still holds: the moon's power caps, each monster's MaxCount and diversity, Extermination Crew's last
    /// spawn hours, inside waves, tiers (an eclipse has all the moon's tiers), minus moons, the spawn amount and tier F's own pass. Spots
    /// within 25 m of the ship or 15 m of a door into the building (outside), and vents within 15 m of the main entrance (inside), are not
    /// used. Afterwards the day's natural spawn steps do nothing (Spawning.Before), so nothing else comes; monsters that monsters make
    /// (Masked from players, mods' own spawns) still do. Weed spawns (Kidnapper Foxes from Vain Shrouds) need the day's mold and hour 3,
    /// so they can't come at landing: they are skipped on an eclipsed day too.</summary>
    [HarmonyPatch]
    internal static class Eclipse
    {
        internal static ConfigEntry<bool> AllAtLanding;
        internal static ConfigEntry<int> PerFrame;
        /// <summary>Today's monsters all came at landing: natural spawn steps do nothing for the rest of the day.</summary>
        internal static bool DoneToday { get; private set; }
        /// <summary>The landing pass is running (its own calls to the spawn steps go through).</summary>
        internal static bool Running { get; private set; }
        internal static bool Blocks => DoneToday && !Running;

        const float ShipRadius = 25f, DoorRadius = 15f;
        static readonly List<Vector3> doors = new List<Vector3>();
        static Vector3 ship;
        static System.Random placeRandom;
        static int moved;

        internal static void Bind(ConfigFile cfg)
        {
            AllAtLanding = cfg.Bind("Spawning", "EclipseAllAtLanding", true,
                "On an eclipsed moon, every monster the day would bring (inside, outside and daytime) is already out when you land, spawned a few per frame while the ship lands, by the same rules the day would use (the moon's power limits, each monster's own limit, Extermination Crew's spawn hours and tiers). Nothing more spawns that day, so the moon can be cleared as soon as they're all dead. Nothing spawns near the ship or a door into the building. Off = the monsters come over the day as on any moon. The host's setting counts.");
            PerFrame = cfg.Bind("Spawning", "EclipseSpawnsPerFrame", 3, new ConfigDescription(
                "On an eclipsed moon with EclipseAllAtLanding: how many monsters come out per frame while the ship lands (more = done sooner, but a heavier frame). The host's setting counts.",
                new AcceptableValueRange<int>(1, 20)));
        }

        // Patched because a new day begins here: yesterday's pass is forgotten.
        [HarmonyPrefix, HarmonyPatch(typeof(RoundManager), nameof(RoundManager.LoadNewLevel))]
        static void NewDay() { DoneToday = false; Running = false; }

        /// <summary>Host: the level is ready and the day's spawn counters were just reset: start the pass (next frame, after the rest of the
        /// game's set-up in the same message).</summary>
        [HarmonyPostfix, HarmonyPatch(typeof(RoundManager), "RefreshEnemiesList"), HarmonyPriority(Priority.Low)]
        static void Ready(RoundManager __instance)
        {
            if (!Plugin.On || AllAtLanding == null || !AllAtLanding.Value || Running || DoneToday) return;
            if (NetworkManager.Singleton == null || !NetworkManager.Singleton.IsServer) return;
            var l = __instance?.currentLevel;
            if (l == null || !l.spawnEnemiesAndScrap || l.currentWeather != LevelWeatherType.Eclipsed) return;
            Running = true;
            Ticker.Run(Pass());
        }

        static IEnumerator Pass()
        {
            yield return null;
            var rm = RoundManager.Instance;
            var sor = StartOfRound.Instance;
            if (rm == null || sor == null || rm.currentLevel == null || !rm.IsServer) { Running = false; yield break; }
            float started = Time.realtimeSinceStartup; int startFrame = Time.frameCount;
            int perFrame = Mathf.Max(1, PerFrame.Value), inside = 0, outside = 0, thisFrame = 0;
            int batch = rm.hourTimeBetweenEnemySpawnBatches > 0 ? rm.hourTimeBetweenEnemySpawnBatches : 2;
            int hours = TimeOfDay.Instance != null && TimeOfDay.Instance.numberOfHours > 0 ? TimeOfDay.Instance.numberOfHours : 18;
            placeRandom = new System.Random(sor.randomMapSeed + 7151); moved = 0;
            ship = sor.shipLandingPosition != null ? sor.shipLandingPosition.position : sor.elevatorTransform.position;
            doors.Clear();
            Vector3? mainInside = null;
            foreach (var e in Object.FindObjectsOfType<EntranceTeleport>())
            {
                if (e == null) continue;
                if (e.isEntranceToBuilding) doors.Add(e.transform.position);
                else if (e.entranceId == 0) mainInside = e.transform.position;
            }
            var vents = rm.allEnemyVents ?? new EnemyVent[0];
            var nearDoor = mainInside.HasValue ? vents.Where(v => v != null && Vector3.Distance(v.floorNode != null ? v.floorNode.position : v.transform.position, mainInside.Value) < DoorRadius).ToList() : new List<EnemyVent>();
            if (nearDoor.Count >= vents.Length) nearDoor.Clear();   // every vent is by the door: use them all rather than none
            Plugin.Log.LogInfo($"Eclipse: {rm.currentLevel.PlanetName}'s whole day of monsters comes now, {perFrame} a frame ({vents.Length} vents, {nearDoor.Count} by the main entrance left out; power inside {rm.currentMaxInsidePower:0}, outside {rm.currentMaxOutsidePower:0}).");
            for (int h = 0; h < hours; h += batch)
            {
                rm.currentHour = h;
                if (h > 0)
                {
                    int before = rm.SpawnedEnemies.Count;
                    try { rm.SpawnDaytimeEnemiesOutside(); rm.SpawnEnemiesOutside(); }
                    catch (System.Exception x) { Plugin.Log.LogError($"Eclipse: the outside spawns at hour {h} failed: {x}"); }
                    int n = Mathf.Max(0, rm.SpawnedEnemies.Count - before);
                    outside += n; thisFrame += n;
                    while (thisFrame >= perFrame) { thisFrame -= perFrame; yield return null; }
                }
                if (vents.Length > 0 && rm.currentLevel.maxEnemyPowerCount > 0 && !rm.cannotSpawnMoreInsideEnemies)
                {
                    var held = nearDoor.Where(v => !v.occupied).ToList();
                    foreach (var v in held) v.occupied = true;
                    try { rm.PlotOutEnemiesForNextHour(); }
                    catch (System.Exception x) { Plugin.Log.LogError($"Eclipse: the inside wave at hour {h} failed: {x}"); }
                    finally { foreach (var v in held) v.occupied = false; }
                    foreach (var v in vents)
                    {
                        if (v == null || !v.occupied || held.Contains(v)) continue;
                        try { rm.SpawnEnemyFromVent(v); inside++; }
                        catch (System.Exception x) { v.occupied = false; Plugin.Log.LogError($"Eclipse: a vent's monster couldn't come out: {x}"); }
                        if (++thisFrame >= perFrame) { thisFrame = 0; yield return null; }
                    }
                    rm.enemySpawnTimes.Clear();
                }
            }
            rm.currentHour = 0; rm.currentEnemySpawnIndex = 0; rm.enemySpawnTimes.Clear();
            DoneToday = true; Running = false;
            Plugin.Log.LogInfo($"Eclipse: all of today's monsters are out: {inside} inside, {outside} outside and daytime, in {Time.frameCount - startFrame} frames ({(Time.realtimeSinceStartup - started) * 1000f:0} ms); {moved} outside spots moved away from the ship or a door; doors {(sor.shipDoorsEnabled ? "already open" : "not open yet")}. No more spawns today.");
        }

        /// <summary>During the landing pass: an outside spot by the ship or a door is swapped for the first clear one of the moon's nodes.</summary>
        [HarmonyPostfix, HarmonyPatch(typeof(RoundManager), nameof(RoundManager.PositionWithDenialPointsChecked))]
        static void AwayFromShip(RoundManager __instance, ref Vector3 __result, GameObject[] spawnPoints, EnemyType enemyType)
        {
            if (!Running || Clear(__result) || spawnPoints == null || spawnPoints.Length == 0) return;
            int start = placeRandom.Next(spawnPoints.Length);
            int mask = enemyType != null ? __instance.GetLayermaskForEnemySizeLimit(enemyType) : -1;
            for (int i = 0; i < spawnPoints.Length; i++)
            {
                var node = spawnPoints[(start + i) % spawnPoints.Length];
                if (node == null) continue;
                var p = __instance.GetRandomNavMeshPositionInBoxPredictable(node.transform.position, 10f, default(NavMeshHit), placeRandom, mask, 1f);
                if (Clear(p)) { __result = p; moved++; return; }
            }
        }

        static bool Clear(Vector3 p) => Vector3.Distance(p, ship) >= ShipRadius && doors.All(d => Vector3.Distance(p, d) >= DoorRadius);
    }
}
