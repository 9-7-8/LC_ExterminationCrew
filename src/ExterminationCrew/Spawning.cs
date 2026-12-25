using System.Collections.Generic;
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
        /// <summary>The last hour any monster spawns on this moon (24-hour clock): the later of the outside and inside hours.</summary>
        internal static int LastHour(SelectableLevel level) => Mathf.Max(OutsideLastHour(level), InsideLastHour(level));

        /// <summary>The last outside (and daytime) spawn hour on this moon (LastSpawnHour, LastSpawnHourPerMoon).</summary>
        internal static int OutsideLastHour(SelectableLevel level) => PerMoon(level, Plugin.MoonSpawnHours) ?? Plugin.LastSpawnHour.Value;

        /// <summary>The hour by which every inside monster has come out (InsideLastSpawnHour, InsideLastSpawnHourPerMoon).</summary>
        internal static int InsideLastHour(SelectableLevel level) => PerMoon(level, Plugin.InsideMoonSpawnHours) ?? Plugin.InsideLastSpawnHour?.Value ?? Plugin.LastSpawnHour.Value;

        static int? PerMoon(SelectableLevel level, BepInEx.Configuration.ConfigEntry<string> setting)
        {
            if (setting == null) return null;
            string moon = Names.Moon(level);
            foreach (var part in Names.Split(setting.Value))
            {
                var kv = part.Split('=');
                if (kv.Length == 2 && Names.Norm(kv[0].TrimStart("0123456789 ".ToCharArray())) == moon && int.TryParse(kv[1].Trim(), out int h))
                    return Mathf.Clamp(h, 7, 24);
            }
            return null;
        }

        static bool Changing => Plugin.On && Hunt.IsServer && RoundManager.Instance?.currentLevel != null && RoundManager.Instance.currentLevel.spawnEnemiesAndScrap;
        // the game's hour count starts at 6 AM
        static int OutIndex => OutsideLastHour(RoundManager.Instance.currentLevel) - 6;
        static int InIndex => InsideLastHour(RoundManager.Instance.currentLevel) - 6;
        static int Hours => TimeOfDay.Instance != null && TimeOfDay.Instance.numberOfHours > 0 ? TimeOfDay.Instance.numberOfHours : 18;
        static int Batch => RoundManager.Instance != null && RoundManager.Instance.hourTimeBetweenEnemySpawnBatches > 0 ? RoundManager.Instance.hourTimeBetweenEnemySpawnBatches : 2;

        static int CurrentHour => RoundManager.Instance.currentHour;

        /// <summary>No more monsters will come today: past the last spawn hour (outside and inside), with no vent still holding one.</summary>
        internal static bool Over()
        {
            var rm = RoundManager.Instance;
            if (rm?.currentLevel == null || TimeOfDay.Instance == null) return false;
            bool ventsEmpty = rm.allEnemyVents == null || !rm.allEnemyVents.Any(v => v != null && v.occupied && !Danger.Untiered(v.enemyType));   // tier F and traps keep spawning
            if (Eclipse.DoneToday) return ventsEmpty;   // an eclipsed moon's monsters all came at landing
            if (LastHour(rm.currentLevel) >= 24) return false;
            if (CurrentHour < Mathf.Max(OutIndex, InIndex)) return false;
            return ventsEmpty;
        }

        /// <summary>Outside and daytime: the curve is read this much later in the day, so the whole day plays out by LastSpawnHour.</summary>
        static float Shift => Mathf.Clamp01((Hours - OutIndex) / (float)Hours);

        // ---------------- inside: the day's count in fewer waves ----------------
        // The game plans inside monsters in waves every 2 hours (batch hour 0, 2, 4 ... 16), each wave's size read from the moon's curve at
        // that hour. Moving the curve earlier (as outside) would drop the first waves and so monsters when the inside hour is early (by 4 PM:
        // 5 waves for the game's 9). Instead the game's waves are shared out over ours (wave k takes the game's waves v with v * K / N = k)
        // and our wave's curve value is set so its expected size, worked out the way the game rolls it (PlotOutEnemiesForNextHour:
        // round(lerp(c - 1 + |days to deadline - 3| / 1.6 - range, c - 1 + range)), kept between minEnemiesToSpawn and 20), equals the sum
        // of the expected sizes of the game's waves it carries. The day's expected inside count stays the game's; the moon's power, each
        // monster's own limit and the free vents (a wave can't use more vents than there are) cap it as they cap the game's.

        /// <summary>The expected number of monsters the game plans in one inside wave at curve value c (its own roll, averaged).</summary>
        internal static float WaveSize(float c, float deadline, float range, int min, bool challenge)
        {
            float m = c - 1f + (challenge ? 1f : 0f);
            float lo = m + deadline - range, hi = m + range, sum = 0f;
            const int S = 64;
            for (int i = 0; i < S; i++)
            {
                float x = Mathf.Lerp(lo, hi, (i + 0.5f) / S);
                sum += Mathf.RoundToInt(Mathf.Clamp(x, min, 20f));
            }
            return sum / S;
        }

        /// <summary>The curve value whose expected wave size is this (WaveSize is never falling in c).</summary>
        internal static float ValueFor(float size, float deadline, float range, int min, bool challenge)
        {
            float a = -25f, b = 45f;
            if (WaveSize(b, deadline, range, min, challenge) <= size) return b;
            if (WaveSize(a, deadline, range, min, challenge) >= size) return a;
            for (int i = 0; i < 40; i++) { float mid = (a + b) / 2f; if (WaveSize(mid, deadline, range, min, challenge) < size) a = mid; else b = mid; }
            return (a + b) / 2f;
        }

        /// <summary>The inside curve for our waves: at each wave's batch hour, the value that carries the game's waves it stands for.
        /// expectedGame and expectedOurs are the day's expected inside counts (before the moon's power cap and vents).</summary>
        internal static AnimationCurve Squeezed(AnimationCurve c, float amount, int lastIndex, int hours, int batch, float deadline, float range, int min, bool challenge,
            out float expectedGame, out float expectedOurs, out int ourWaves, out int gameWaves)
        {
            gameWaves = Mathf.Max(1, (hours + batch - 1) / batch);                          // the game's: batch hours 0, 2 ... below the day's end
            ourWaves = Mathf.Clamp(lastIndex / batch, 1, gameWaves);                     // ours: each wave over by lastIndex
            var targets = new float[ourWaves];
            expectedGame = 0f;
            for (int v = 0; v < gameWaves; v++)
            {
                float size = WaveSize(c.Evaluate(Mathf.Min(1f, v * batch / (float)hours)) * amount, deadline, range, min, challenge);
                targets[v * ourWaves / gameWaves] += size;
                expectedGame += size;
            }
            var keys = new List<Keyframe>();
            expectedOurs = 0f;
            float[] values = new float[ourWaves];
            for (int k = 0; k < ourWaves; k++) { values[k] = ValueFor(targets[k], deadline, range, min, challenge); expectedOurs += WaveSize(values[k], deadline, range, min, challenge); }
            for (int h = 0; h <= hours; h++)
            {
                int k = Mathf.Min(ourWaves - 1, h / batch);
                keys.Add(new Keyframe(h / (float)hours, values[k], 0f, 0f));
            }
            return new AnimationCurve(keys.ToArray());
        }

        static string squeezeSaid;
        static int insideBooked;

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
            var rm = RoundManager.Instance; var l = rm.currentLevel;
            float shift = Shift, amount = Plugin.SpawnAmount.Value * (Minus(l) ? MinusShare : 1f);
            bool squeeze = inside && InIndex < Hours;
            if (!squeeze && shift <= 0f && Mathf.Approximately(amount, 1f)) return s;
            s.Swapped = true;
            s.Inside = l.enemySpawnChanceThroughoutDay; s.Outside = l.outsideEnemySpawnChanceThroughDay; s.Daytime = l.daytimeEnemySpawnChanceThroughDay;
            if (inside && s.Inside != null)
            {
                if (!squeeze) l.enemySpawnChanceThroughoutDay = Moved(s.Inside, 0f, amount);
                else
                {
                    var tod = TimeOfDay.Instance;
                    float deadline = tod != null ? Mathf.Abs(tod.daysUntilDeadline - 3) / 1.6f : 0f;
                    bool challenge = StartOfRound.Instance != null && StartOfRound.Instance.isChallengeFile;
                    l.enemySpawnChanceThroughoutDay = Squeezed(s.Inside, amount, InIndex, Hours, Batch, deadline, l.spawnProbabilityRange, rm.minEnemiesToSpawn, challenge,
                        out float game, out float ours, out int waves, out int gameWaves);
                    string key = $"{StartOfRound.Instance?.randomMapSeed}|{l.PlanetName}";
                    if (key != squeezeSaid)
                    {
                        squeezeSaid = key; insideBooked = 0;
                        Plugin.Log.LogInfo($"Inside spawns by {Names.Clock(InsideLastHour(l))}: {waves} waves carry the game's {gameWaves}; expected inside monsters today {ours:0.0} (the game's own timing: {game:0.0}), before the moon's power cap ({rm.currentMaxInsidePower:0}) and free vents ({rm.allEnemyVents?.Length ?? 0}).");
                    }
                }
            }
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

        // inside: a wave planned at batch hour h comes out by h + 2, so the last wave is the one that ends by the inside hour
        static bool PastLast(bool inside) => Changing && (inside ? InIndex < Hours && CurrentHour + Batch > InIndex : OutsideLastHour(RoundManager.Instance.currentLevel) < 24 && CurrentHour > OutIndex);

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

        /// <summary>The highest tier that may spawn now on this side, or int.MaxValue for no limit. Outside: by the clock, the top tier
        /// opening at LastSpawnHour. Inside: by the wave being planned (its batch hour), the top tier opening with the last wave
        /// before InsideLastSpawnHour (S+ and S++ sooner, as outside).</summary>
        internal static int AllowedTier(bool inside, out string why)
        {
            why = "";
            var l = RoundManager.Instance?.currentLevel;
            int mt = Danger.MoonTier(l);
            if (!Plugin.TiersByTime.Value || mt < 0 || Danger.ByType.Count == 0) return int.MaxValue;
            if (l.currentWeather == LevelWeatherType.Eclipsed) { why = "eclipsed: all of the moon's tiers"; return mt; }
            string risk = l.riskLevel ?? "";
            int plus = risk.Count(c => c == '+');
            float share = plus >= 2 ? 0.5f : plus == 1 ? 0.75f : 1f;
            float h, reach;   // hours after 6 AM: now, and when the top tier opens
            if (inside)
            {
                reach = Mathf.Max(1f, (Mathf.Min(InIndex, Hours) - Batch) * share);   // the last wave's batch hour
                h = CurrentHour;
            }
            else
            {
                reach = Mathf.Max(1f, OutIndex * share);
                var tod = TimeOfDay.Instance;
                h = tod != null ? tod.normalizedTimeOfDay * (tod.numberOfHours > 0 ? tod.numberOfHours : 18) : CurrentHour;
            }
            int a = Mathf.Clamp(Mathf.FloorToInt((h + 0.5f) * (mt + 1) / (reach + 1f)), 0, mt);
            why = $"{(inside ? "the wave at " : "")}{Names.Clock(6 + Mathf.FloorToInt(h))}, moon {risk.Trim()} (top tier {Danger.Letters[mt]} from {(inside ? "the wave at " : "")}{Names.Clock(6 + Mathf.CeilToInt(reach))})";
            return a;
        }

        /// <summary>Sets to 0 the weights of monsters above the tier allowed now; adds them to what to put back.</summary>
        static void HideAbove(Kind k, System.Collections.Generic.List<(SpawnableEnemyWithRarity s, int r)> back)
        {
            int allowed = AllowedTier(k == Kind.Inside, out string why);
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

        // ---------------- minus moons ----------------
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

        struct State { public Saved Curves; public System.Collections.Generic.List<(SpawnableEnemyWithRarity, int)> Back; public bool CapSet; public Kind CapKind; public float Cap; public bool Past, Blocked; }

        static bool Before(Kind k, bool past, out State st)
        {
            st = default;
            if (!Changing) return true;
            if (Eclipse.Blocks) { st.Blocked = true; if (k == Kind.Inside) RoundManager.Instance.enemySpawnTimes.Clear(); return false; }   // eclipse: all came at landing
            if (FPass == k) { st.Back = Hide(k, true); return true; }   // the F pass: the moon's own curve, only tier F
            st.Back = Hide(k, false);
            HideAbove(k, st.Back);
            if (past) { st.Past = true; if (k == Kind.Inside) RoundManager.Instance.enemySpawnTimes.Clear(); return false; }
            if (k != Kind.Weed) st.Curves = Swap(k == Kind.Inside, k == Kind.Outside, k == Kind.Daytime);
            HalveCap(k, ref st);
            return true;
        }

        static void After(Kind k, State st, System.Action again)
        {
            if (st.Blocked) return;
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
        static void PlannedInside(State __state)
        {
            bool ours = Changing && FPass == null && !__state.Past && !__state.Blocked;
            int before = ours ? RoundManager.Instance.enemySpawnTimes.Count : 0;
            After(Kind.Inside, __state, () => RoundManager.Instance.PlotOutEnemiesForNextHour());
            if (!ours) return;
            var rm = RoundManager.Instance;
            insideBooked += before;
            if (rm.currentHour + 2 * Batch > InIndex && InIndex < Hours)
                Plugin.Log.LogInfo($"Inside spawns: last wave planned (batch hour {Names.Clock(6 + rm.currentHour)}, out by {Names.Clock(InsideLastHour(rm.currentLevel))}); {insideBooked} inside monsters booked today, power {rm.currentEnemyPower:0.#} of {rm.currentMaxInsidePower:0}.");
        }
        [HarmonyPrefix, HarmonyPatch(typeof(RoundManager), "AssignRandomEnemyToVent")]
        static bool SlotInside(ref bool __result) => Slot(Kind.Inside, ref __result);

        // Outside, daytime and weed monsters: the game plans each kind's hour in one method and picks each monster in another;
        // both are patched, for the same reasons as inside.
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

        // Patched to put the game's own scrap multiplier back once the floor scrap is out.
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
