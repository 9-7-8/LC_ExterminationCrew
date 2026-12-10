using System.Linq;
using HarmonyLib;
using UnityEngine;

namespace ExterminationCrew
{
    /// <summary>Host: when and how many monsters spawn, and how much scrap lies on the floor.
    /// Her words: the last monster spawns at 10 PM "so you don't get spammed with monsters", and "monsters should also start
    /// spawning earlier in the day". The game reads each moon's spawn curves by the hour (0 at 6 AM, 1 at midnight); while
    /// it plans an hour's spawns, the moon's curve is swapped for one moved earlier by the hours cut off at the end (two
    /// for 10 PM), so the whole day's curve plays out by the last spawn hour, then put back. After that hour nothing new is
    /// planned. Each moon's own curves are never changed for good, so other mods' changes to them still count.</summary>
    [HarmonyPatch]
    internal static class Spawning
    {
        /// <summary>The last spawn hour on this moon (24-hour clock).</summary>
        internal static int LastHour(SelectableLevel level)
        {
            string moon = Names.Moon(level);
            foreach (var part in Names.Split(Plugin.MoonSpawnHours.Value))
            {
                var kv = part.Split('=');
                if (kv.Length == 2 && Names.Norm(kv[0].TrimStart("0123456789 ".ToCharArray())) == moon && int.TryParse(kv[1].Trim(), out int h))
                    return Mathf.Clamp(h, 7, 24);
            }
            return Plugin.LastSpawnHour.Value;
        }

        static bool Changing => Plugin.On && Hunt.IsServer && RoundManager.Instance?.currentLevel != null && RoundManager.Instance.currentLevel.spawnEnemiesAndScrap;
        static int LastIndex => LastHour(RoundManager.Instance.currentLevel) - 6;   // the game's hour count starts at 6 AM

        static int CurrentHour => RoundManager.Instance.currentHour;

        /// <summary>No more monsters will come today: past the last spawn hour, with no vent still holding one.</summary>
        internal static bool Over()
        {
            var rm = RoundManager.Instance;
            if (rm?.currentLevel == null || TimeOfDay.Instance == null) return false;
            if (LastHour(rm.currentLevel) >= 24) return false;
            if (CurrentHour < LastIndex) return false;
            return rm.allEnemyVents == null || !rm.allEnemyVents.Any(v => v != null && v.occupied);
        }

        static float Shift
        {
            get
            {
                int n = TimeOfDay.Instance != null && TimeOfDay.Instance.numberOfHours > 0 ? TimeOfDay.Instance.numberOfHours : 18;
                return Mathf.Clamp01((n - LastIndex) / (float)n);
            }
        }

        /// <summary>The curve the game reads at time t is the moon's own at t + shift, times the spawn amount.</summary>
        internal static AnimationCurve Moved(AnimationCurve c, float shift, float amount)
        {
            if (c == null) return null;
            const int N = 90;   // a multiple of 18: every hour the game reads falls on a sample
            var keys = new Keyframe[N + 1];
            for (int i = 0; i <= N; i++)
            {
                float t = i / (float)N;
                keys[i] = new Keyframe(t, c.Evaluate(Mathf.Min(1f, t + shift)) * amount);
            }
            for (int i = 0; i <= N; i++)
            {
                float a = keys[Mathf.Max(0, i - 1)].value, b = keys[Mathf.Min(N, i + 1)].value;
                float slope = (b - a) / ((Mathf.Min(N, i + 1) - Mathf.Max(0, i - 1)) / (float)N);
                keys[i].inTangent = slope; keys[i].outTangent = slope;
            }
            return new AnimationCurve(keys);
        }

        struct Saved { public AnimationCurve Inside, Outside, Daytime; public bool Swapped; }

        static Saved Swap(bool inside, bool outside, bool daytime)
        {
            var s = new Saved();
            if (!Changing) return s;
            var l = RoundManager.Instance.currentLevel;
            float shift = Shift, amount = Plugin.SpawnAmount.Value;
            if (shift <= 0f && Mathf.Approximately(amount, 1f)) return s;
            s.Swapped = true;
            s.Inside = l.enemySpawnChanceThroughoutDay; s.Outside = l.outsideEnemySpawnChanceThroughDay; s.Daytime = l.daytimeEnemySpawnChanceThroughDay;
            if (inside) l.enemySpawnChanceThroughoutDay = Moved(s.Inside, shift, amount);
            if (outside) l.outsideEnemySpawnChanceThroughDay = Moved(s.Outside, shift, amount);
            if (daytime) l.daytimeEnemySpawnChanceThroughDay = Moved(s.Daytime, shift, amount);
            return s;
        }

        static void Restore(Saved s)
        {
            if (!s.Swapped || RoundManager.Instance?.currentLevel == null) return;
            var l = RoundManager.Instance.currentLevel;
            l.enemySpawnChanceThroughoutDay = s.Inside; l.outsideEnemySpawnChanceThroughDay = s.Outside; l.daytimeEnemySpawnChanceThroughDay = s.Daytime;
        }

        static bool PastLast(bool inside) => Changing && LastHour(RoundManager.Instance.currentLevel) < 24 && (inside ? CurrentHour >= LastIndex : CurrentHour > LastIndex);

        // inside: the game plans each hour's vent spawns here (the first at about 7 AM)
        [HarmonyPrefix, HarmonyPatch(typeof(RoundManager), nameof(RoundManager.PlotOutEnemiesForNextHour))]
        static bool PlanInside(out Saved __state)
        {
            __state = default;
            if (PastLast(true)) { RoundManager.Instance.enemySpawnTimes.Clear(); return false; }
            __state = Swap(true, false, false);
            return true;
        }
        [HarmonyPostfix, HarmonyPatch(typeof(RoundManager), nameof(RoundManager.PlotOutEnemiesForNextHour))]
        static void PlannedInside(Saved __state) => Restore(__state);

        [HarmonyPrefix, HarmonyPatch(typeof(RoundManager), nameof(RoundManager.SpawnEnemiesOutside))]
        static bool PlanOutside(out Saved __state)
        {
            __state = default;
            if (PastLast(false)) return false;
            __state = Swap(false, true, false);
            return true;
        }
        [HarmonyPostfix, HarmonyPatch(typeof(RoundManager), nameof(RoundManager.SpawnEnemiesOutside))]
        static void PlannedOutside(Saved __state) => Restore(__state);

        [HarmonyPrefix, HarmonyPatch(typeof(RoundManager), nameof(RoundManager.SpawnDaytimeEnemiesOutside))]
        static bool PlanDaytime(out Saved __state)
        {
            __state = default;
            if (PastLast(false)) return false;
            __state = Swap(false, false, true);
            return true;
        }
        [HarmonyPostfix, HarmonyPatch(typeof(RoundManager), nameof(RoundManager.SpawnDaytimeEnemiesOutside))]
        static void PlannedDaytime(Saved __state) => Restore(__state);

        [HarmonyPrefix, HarmonyPatch(typeof(RoundManager), nameof(RoundManager.SpawnWeedEnemies))]
        static bool PlanWeeds() => !PastLast(false);

        /// <summary>The spawn amount also raises the moon's cap on monsters (its "power").</summary>
        [HarmonyPostfix, HarmonyPatch(typeof(RoundManager), "RefreshEnemiesList")]
        static void Caps(RoundManager __instance)
        {
            if (!Changing) return;
            float a = Plugin.SpawnAmount.Value;
            if (Mathf.Approximately(a, 1f)) return;
            __instance.currentMaxInsidePower = Mathf.Max(1f, Mathf.Round(__instance.currentMaxInsidePower * a));
            __instance.currentMaxOutsidePower = Mathf.Max(1f, Mathf.Round(__instance.currentMaxOutsidePower * a));
        }

        // ---------------- floor scrap ----------------
        [HarmonyPrefix, HarmonyPatch(typeof(RoundManager), nameof(RoundManager.SpawnScrapInLevel))]
        static void LessScrap(RoundManager __instance, out float __state)
        {
            __state = __instance.scrapAmountMultiplier;
            if (Plugin.On && Hunt.IsServer) __instance.scrapAmountMultiplier *= Plugin.FloorScrap.Value;
        }

        [HarmonyPostfix, HarmonyPatch(typeof(RoundManager), nameof(RoundManager.SpawnScrapInLevel))]
        static void ScrapSpawned(RoundManager __instance, float __state) => __instance.scrapAmountMultiplier = __state;

        /// <summary>The floor scrap's values reach everyone a moment after it spawns, in the game's own message: its sum is
        /// what the moon had on its floor today (the first such message of the day).</summary>
        [HarmonyPrefix, HarmonyPatch(typeof(RoundManager), nameof(RoundManager.SyncScrapValuesClientRpc))]
        static void ScrapValued(RoundManager __instance, int[] allScrapValue)
        {
            if (!Hunt.IsServer || Hunt.FloorValue > 0 || allScrapValue == null || allScrapValue.Length == 0) return;
            Hunt.FloorValue = allScrapValue.Sum();
            Plugin.Log.LogInfo($"Floor scrap: {allScrapValue.Length} pieces worth {Hunt.FloorValue} ({Plugin.FloorScrap.Value:0.##} of the usual amount); last monster spawn {Names.Clock(LastHour(__instance.currentLevel))}");
        }
    }
}
