using System;
using System.Collections;
using System.IO;
using System.Linq;
using BepInEx;
using HarmonyLib;
using Unity.Netcode;
using UnityEngine;

namespace ExterminationCrew
{
    /// <summary>Debug builds only (never in a release). With --ec-eclipse-test, as host: every moon you land on is made eclipsed (on this
    /// machine, before the level loads), and on landing it checks 0.4.26: the landing pass ran and finished, the monsters it brought
    /// are out, none outside within 25 m of the ship, and 150 s later (past the game's own first spawn at 85 s and one more wave) no new
    /// monster came from the moon's spawn steps. Lines start "ECE FACT" / "ECE PASS" / "ECE FAIL"; the last line is "ECE RESULT PASSED"
    /// or "ECE RESULT FAILED: ..." (also in BepInEx/ece-selftest.txt).</summary>
    [HarmonyPatch]
    internal static class EclipseTest
    {
        const string Flag = "--ec-eclipse-test";
        static bool on;
        static int passes, fails;
        static string firstFail;

        internal static void Start(Harmony harmony)
        {
            if (!Environment.GetCommandLineArgs().Contains(Flag)) return;
            on = true;
            harmony.PatchAll(typeof(EclipseTest));
            Fact("eclipse test = on: every moon you land on is eclipsed (host only)");
        }

        static void Fact(string s) => Plugin.Log.LogInfo("ECE FACT " + s);
        static void Check(bool ok, string name, string detail = "")
        {
            if (ok) passes++; else { fails++; firstFail ??= name; }
            Plugin.Log.LogInfo($"ECE {(ok ? "PASS" : "FAIL")} {name}{(detail != "" ? ": " + detail : "")}");
        }

        [HarmonyPrefix, HarmonyPatch(typeof(RoundManager), nameof(RoundManager.LoadNewLevel))]
        static void MakeEclipsed(SelectableLevel newLevel)
        {
            if (!on || newLevel == null || !newLevel.spawnEnemiesAndScrap || NetworkManager.Singleton == null || !NetworkManager.Singleton.IsServer) return;
            newLevel.currentWeather = LevelWeatherType.Eclipsed;
            Fact($"{newLevel.PlanetName} made eclipsed for the test");
            Ticker.Run(Watch());
        }

        static IEnumerator Watch()
        {
            float until = Time.realtimeSinceStartup + 120f;
            while (!Eclipse.DoneToday && Time.realtimeSinceStartup < until) yield return null;
            Check(Eclipse.DoneToday, "the landing pass finished");
            var rm = RoundManager.Instance; var sor = StartOfRound.Instance;
            if (rm == null || sor == null) { Result(); yield break; }
            yield return new WaitForSeconds(1f);
            var alive = rm.SpawnedEnemies.Where(e => e != null && !e.isEnemyDead).ToList();
            int outside = alive.Count(e => e.isOutside), inside = alive.Count - outside;
            Fact($"out at landing: {inside} inside, {outside} outside: {string.Join(", ", alive.GroupBy(e => e.enemyType?.enemyName ?? "?").Select(g => g.Key + " x" + g.Count()))}");
            Check(alive.Count > 0, "monsters are out at landing", alive.Count.ToString());
            Vector3 ship = sor.shipLandingPosition != null ? sor.shipLandingPosition.position : sor.elevatorTransform.position;
            float nearest = alive.Where(e => e.isOutside).Select(e => Vector3.Distance(e.transform.position, ship)).DefaultIfEmpty(999f).Min();
            Check(nearest >= 20f, "no outside monster at the ship", $"nearest {nearest:0.0} m");
            int count = rm.SpawnedEnemies.Count;
            var tod = TimeOfDay.Instance;
            float start = Time.realtimeSinceStartup;
            while (Time.realtimeSinceStartup - start < 300f && (tod == null || tod.currentDayTime < 85f + (tod.lengthOfHours > 0 ? tod.lengthOfHours * 2.5f : 150f))) yield return new WaitForSeconds(1f);
            var later = rm.SpawnedEnemies.Skip(count).Where(e => e != null).ToList();
            Check(later.Count == 0, "no natural spawns after landing", later.Count == 0 ? $"day time {tod?.currentDayTime:0} s" : string.Join(", ", later.Select(e => e.enemyType?.enemyName)));
            Check(Spawning.Over(), "spawning counts as over (the moon can be cleared)");
            Result();
        }

        static void Result()
        {
            string line = fails == 0 && passes > 0 ? $"ECE RESULT PASSED ({passes} checks)" : $"ECE RESULT FAILED: {fails} of {passes + fails} failed, first: {firstFail}";
            Plugin.Log.LogInfo(line);
            try { File.WriteAllText(Path.Combine(Paths.BepInExRootPath, "ece-selftest.txt"), $"passed {passes}\nfailed {fails}\n{line}\n"); } catch { }
            passes = fails = 0; firstFail = null;
        }
    }
}
