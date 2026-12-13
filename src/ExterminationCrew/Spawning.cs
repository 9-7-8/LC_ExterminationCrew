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
            return rm.allEnemyVents == null || !rm.allEnemyVents.Any(v => v != null && v.occupied && !Danger.Untiered(v.enemyType));   // tier F and traps keep spawning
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
            float shift = Shift, amount = Plugin.SpawnAmount.Value * (Minus(l) ? MinusShare : 1f);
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

        // ---------------- tier F: the game's own rules ----------------
        // Her ask (2026-12-12): harmless monsters "spawn according to vanilla rules ... our code shouldn't change the spawning patterns of
        // F tier monsters". Each spawn step runs twice. Our pass (moved curves, the last spawn hour, the spawn amount) can pick only monsters
        // that can hurt, with F's weights set to 0 for the call. Then the F pass runs the same game method on the moon's own curve with
        // every other monster's weight at 0. Each of its slots goes ahead only with F's share of the moon's weights at that hour (otherwise
        // the slot passes, empty), so F comes out about as often as the game alone would make it. Weights are put back after each call.
        enum Kind { Inside, Outside, Daytime, Weed }
        static Kind? FPass;
        static float FShare;
        static int FSlots, FWent;
        static System.Random FRandom;
        static int FSeed = int.MinValue;

        static System.Collections.Generic.List<SpawnableEnemyWithRarity> ListOf(Kind k)
        {
            var rm = RoundManager.Instance; var l = rm.currentLevel;
            return k == Kind.Inside ? l.Enemies : k == Kind.Outside ? l.OutsideEnemies : k == Kind.Daytime ? l.DaytimeEnemies : rm.WeedEnemies;
        }

        /// <summary>Sets to 0 the weights of tier F (keepF false) or of everyone else (keepF true); returns what to put back.</summary>
        static System.Collections.Generic.List<(SpawnableEnemyWithRarity s, int r)> Hide(Kind k, bool keepF)
        {
            var back = new System.Collections.Generic.List<(SpawnableEnemyWithRarity, int)>();
            var list = ListOf(k);
            if (list == null) return back;
            foreach (var s in list)
                if (s?.enemyType != null && s.rarity != 0 && Danger.Untiered(s.enemyType) != keepF) { back.Add((s, s.rarity)); s.rarity = 0; }
            return back;
        }
        // ---------------- danger tiers by moon and time of day (QUEUE 13 step 2, 2026-12-12) ----------------
        // Her design 2026-12-11 night: a moon spawns monsters of its risk tier and below; from landing to the last spawn hour the day
        // unlocks the tiers in even steps, so "even the dangerous moons start out only really spawning hoarding bugs"; S+ and S++ reach
        // their top tier sooner ("the plus just means how early in the day these moons max out"); eclipsed = 10 PM from landing.
        // Tier F (harmless) is not touched here. Monsters with no rating (added after launch) are left alone.

        /// <summary>The highest tier that may spawn now on this side, or int.MaxValue for no limit.</summary>
        internal static int AllowedTier(out string why)
        {
            why = "";
            var l = RoundManager.Instance?.currentLevel;
            int mt = Danger.MoonTier(l);
            if (!Plugin.TiersByTime.Value || mt < 0 || Danger.ByType.Count == 0) return int.MaxValue;
            if (l.currentWeather == LevelWeatherType.Eclipsed) { why = "eclipsed: all of the moon's tiers"; return mt; }
            string risk = l.riskLevel ?? "";
            int plus = risk.Count(c => c == '+');
            float reach = Mathf.Max(1f, LastIndex * (plus >= 2 ? 0.5f : plus == 1 ? 0.75f : 1f));   // hours after 6 AM when the top tier opens
            var tod = TimeOfDay.Instance;
            float h = tod != null ? tod.normalizedTimeOfDay * (tod.numberOfHours > 0 ? tod.numberOfHours : 18) : CurrentHour;
            int a = Mathf.Clamp(Mathf.FloorToInt((h + 0.5f) * (mt + 1) / (reach + 1f)), 0, mt);
            why = $"{Names.Clock(6 + Mathf.FloorToInt(h))}, moon {risk.Trim()} (top tier {Danger.Letters[mt]} from {Names.Clock(6 + Mathf.CeilToInt(reach))})";
            return a;
        }

        /// <summary>Sets to 0 the weights of monsters above the tier allowed now; adds them to what to put back.</summary>
        static void HideAbove(Kind k, System.Collections.Generic.List<(SpawnableEnemyWithRarity s, int r)> back)
        {
            int allowed = AllowedTier(out string why);
            if (allowed == int.MaxValue) return;
            int side = k == Kind.Inside ? 0 : 1;
            var list = ListOf(k);
            if (list == null) return;
            var held = new System.Collections.Generic.List<string>();
            foreach (var s in list)
            {
                if (s?.enemyType == null || s.rarity == 0 || Danger.Untiered(s.enemyType)) continue;
                if (!Danger.ByType.TryGetValue(s.enemyType, out var r) || r.Tier[side] < 0 || r.Tier[side] <= allowed) continue;
                back.Add((s, s.rarity)); s.rarity = 0; held.Add(s.enemyType.enemyName);
            }
            string key = $"{k}|{allowed}|{RoundManager.Instance.currentLevel.PlanetName}";
            if (key != lastSaid)
            {
                lastSaid = key;
                Plugin.Log.LogInfo($"Danger tiers, {k.ToString().ToLowerInvariant()}: up to tier {Danger.Letter(allowed)} at {why}; held back: {(held.Count > 0 ? string.Join(", ", held.Distinct()) : "none")}.");
            }
        }
        static string lastSaid;

        static void Unhide(System.Collections.Generic.List<(SpawnableEnemyWithRarity s, int r)> back)
        {
            if (back != null) foreach (var (s, r) in back) s.rarity = r;
        }

        /// <summary>F's share of the moon's weights at this hour, the way the game weighs them (rarity x the monster's own curve).</summary>
        static float ShareOfF(Kind k)
        {
            var rm = RoundManager.Instance; var list = ListOf(k);
            if (list == null || rm.timeScript == null) return 0f;
            float t = rm.timeScript.lengthOfHours * rm.currentHour / Mathf.Max(1f, rm.timeScript.totalTime);
            float f = 0f, all = 0f;
            foreach (var s in list)
            {
                if (s?.enemyType == null || s.rarity <= 0) continue;
                float w = s.rarity * (s.enemyType.probabilityCurve != null ? Mathf.Max(0f, s.enemyType.probabilityCurve.Evaluate(t)) : 1f);
                all += w; if (Danger.Untiered(s.enemyType)) f += w;
            }
            return all > 0f ? f / all : 0f;
        }

        // ---------------- minus moons (0.4.17) ----------------
        // Her words (2026-12-13): "we've established what plusses mean for EC, but we also need to establish minuses: I think it would work if
        // a minus just has half as many d+ tier monsters? So it's easier to full clear, but you get less scrap at the end". A moon whose letter
        // ends in "-" (A-, D- and the D- floor moons) runs our pass, the one that picks only monsters of tier D and up, at half: its spawn curve
        // times 0.5, and the moon's power cap halved for that pass only (put back before the tier F pass, so harmless monsters are unchanged).
        // The plus sign stays as it was: how early in the day the top tier opens (AllowedTier).
        const float MinusShare = 0.5f;
        internal static bool Minus(SelectableLevel l) => l != null && (l.riskLevel ?? "").Trim().EndsWith("-");
        static string minusSaid;

        static void HalveCap(Kind k, ref State st)
        {
            var rm = RoundManager.Instance;
            if (!Minus(rm.currentLevel) || (k != Kind.Inside && k != Kind.Outside)) return;
            st.CapKind = k; st.Cap = k == Kind.Inside ? rm.currentMaxInsidePower : rm.currentMaxOutsidePower;
            float half = Mathf.Max(1f, Mathf.Round(st.Cap * MinusShare));
            if (k == Kind.Inside) rm.currentMaxInsidePower = half; else rm.currentMaxOutsidePower = half;
            st.CapSet = true;
            string key = $"{StartOfRound.Instance?.randomMapSeed}|{rm.currentLevel.PlanetName}|{k}";
            if (key != minusSaid)
            {
                minusSaid = key;
                Plugin.Log.LogInfo($"Minus moon: D+ monsters halved ({rm.currentLevel.PlanetName} {rm.currentLevel.riskLevel.Trim()}, {k.ToString().ToLowerInvariant()}: cap {st.Cap:0} → {half:0}, spawn curve x{MinusShare:0.#}); tier F unchanged.");
            }
        }

        static void PutCapBack(State st)
        {
            if (!st.CapSet || RoundManager.Instance == null) return;
            if (st.CapKind == Kind.Inside) RoundManager.Instance.currentMaxInsidePower = st.Cap; else RoundManager.Instance.currentMaxOutsidePower = st.Cap;
        }

        struct State { public Saved Curves; public System.Collections.Generic.List<(SpawnableEnemyWithRarity, int)> Back; public bool CapSet; public Kind CapKind; public float Cap; }

        static bool Before(Kind k, bool past, out State st)
        {
            st = default;
            if (!Changing) return true;
            if (FPass == k) { st.Back = Hide(k, true); return true; }   // the F pass: the moon's own curve, only tier F
            st.Back = Hide(k, false);
            HideAbove(k, st.Back);
            if (past) { if (k == Kind.Inside) RoundManager.Instance.enemySpawnTimes.Clear(); return false; }
            if (k != Kind.Weed) st.Curves = Swap(k == Kind.Inside, k == Kind.Outside, k == Kind.Daytime);
            HalveCap(k, ref st);
            return true;
        }

        static void After(Kind k, State st, System.Action again)
        {
            Restore(st.Curves);
            PutCapBack(st);
            Unhide(st.Back);
            if (!Changing || FPass != null || (Danger.Harmless.Count == 0 && !Danger.Ratings.Any(x => x.Trap))) return;
            var rm = RoundManager.Instance;
            float share = ShareOfF(k);
            if (share <= 0f) return;
            if (FSeed != StartOfRound.Instance.randomMapSeed) { FSeed = StartOfRound.Instance.randomMapSeed; FRandom = new System.Random(FSeed + 6131); }
            var times = k == Kind.Inside ? new System.Collections.Generic.List<int>(rm.enemySpawnTimes) : null;
            FShare = share; FPass = k; FSlots = FWent = 0;
            try { again(); }
            catch (System.Exception e) { Plugin.Log.LogError($"Tier F's own spawn pass went wrong: {e}"); }
            finally { FPass = null; }
            if (FSlots > 0) Plugin.Log.LogInfo($"Tier F, {k.ToString().ToLowerInvariant()} at hour {rm.currentHour}: {FWent} of {FSlots} picks went ahead (F's share {share:0.00}).");
            if (times != null) { rm.enemySpawnTimes.AddRange(times); rm.enemySpawnTimes.Sort(); }
        }

        /// <summary>In the F pass, a slot goes ahead with F's share; otherwise it passes empty (true = "go on with the next slot").</summary>
        static bool Slot(Kind k, ref bool __result)
        {
            if (FPass != k) return true;
            FSlots++;
            if (FRandom.NextDouble() < FShare) { FWent++; return true; }
            __result = true;
            return false;
        }

        // inside: the game plans each hour's vent spawns here (the first at about 7 AM)
        [HarmonyPrefix, HarmonyPatch(typeof(RoundManager), nameof(RoundManager.PlotOutEnemiesForNextHour))]
        static bool PlanInside(out State __state) => Before(Kind.Inside, PastLast(true), out __state);
        [HarmonyPostfix, HarmonyPatch(typeof(RoundManager), nameof(RoundManager.PlotOutEnemiesForNextHour)), HarmonyPriority(Priority.High)]
        static void PlannedInside(State __state) => After(Kind.Inside, __state, () => RoundManager.Instance.PlotOutEnemiesForNextHour());
        [HarmonyPrefix, HarmonyPatch(typeof(RoundManager), "AssignRandomEnemyToVent")]
        static bool SlotInside(ref bool __result) => Slot(Kind.Inside, ref __result);

        [HarmonyPrefix, HarmonyPatch(typeof(RoundManager), nameof(RoundManager.SpawnEnemiesOutside))]
        static bool PlanOutside(out State __state) => Before(Kind.Outside, PastLast(false), out __state);
        [HarmonyPostfix, HarmonyPatch(typeof(RoundManager), nameof(RoundManager.SpawnEnemiesOutside))]
        static void PlannedOutside(State __state) => After(Kind.Outside, __state, () => RoundManager.Instance.SpawnEnemiesOutside());
        [HarmonyPrefix, HarmonyPatch(typeof(RoundManager), "SpawnRandomOutsideEnemy")]
        static bool SlotOutside(ref bool __result) => Slot(Kind.Outside, ref __result);

        [HarmonyPrefix, HarmonyPatch(typeof(RoundManager), nameof(RoundManager.SpawnDaytimeEnemiesOutside))]
        static bool PlanDaytime(out State __state) => Before(Kind.Daytime, PastLast(false), out __state);
        [HarmonyPostfix, HarmonyPatch(typeof(RoundManager), nameof(RoundManager.SpawnDaytimeEnemiesOutside))]
        static void PlannedDaytime(State __state) => After(Kind.Daytime, __state, () => RoundManager.Instance.SpawnDaytimeEnemiesOutside());
        [HarmonyPrefix, HarmonyPatch(typeof(RoundManager), "SpawnRandomDaytimeEnemy")]
        static bool SlotDaytime(ref bool __result) => Slot(Kind.Daytime, ref __result);

        [HarmonyPrefix, HarmonyPatch(typeof(RoundManager), nameof(RoundManager.SpawnWeedEnemies))]
        static bool PlanWeeds(out State __state) => Before(Kind.Weed, PastLast(false), out __state);
        [HarmonyPostfix, HarmonyPatch(typeof(RoundManager), nameof(RoundManager.SpawnWeedEnemies))]
        static void PlannedWeeds(State __state) => After(Kind.Weed, __state, () => RoundManager.Instance.SpawnWeedEnemies());
        [HarmonyPrefix, HarmonyPatch(typeof(RoundManager), nameof(RoundManager.SpawnRandomWeedEnemy))]
        static bool SlotWeed(ref bool __result) => Slot(Kind.Weed, ref __result);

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
            if (__instance.currentLevel != null && __instance.currentLevel.levelID == 3) return;   // the Company: its one prop isn't floor scrap
            Hunt.FloorValue = allScrapValue.Sum();
            Plugin.Log.LogInfo($"Floor scrap: {allScrapValue.Length} pieces worth {Hunt.FloorValue} ({Plugin.FloorScrap.Value:0.##} of the usual amount); last monster spawn {Names.Clock(LastHour(__instance.currentLevel))}");
        }
    }
}
