using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UnityEngine;

namespace ExterminationCrew
{
    /// <summary>Host: the reward for clearing a moon waits for the next landing at the Company, then comes down on the store's
    /// dropship as vanilla scrap (her words: "a dropship land on Gordian and dump it out at whenever you get to Gordian").
    /// It's kept in the save file (written when the game saves, in orbit) and lost only when the crew is fired.
    /// If the dropship leaves before anyone opens it, the reward waits for the next one.</summary>
    [HarmonyPatch]
    internal static class Reward
    {
        internal static int Pending;
        static int aboard;
        const string SaveKey = "ExterminationCrew_Reward", MoonsKey = "ExterminationCrew_RewardMoons";

        // ---------------- what the delivery is made of (0.4.18) ----------------
        // Her words (2026-12-13): "The full clear reward should come in the form of a delivery the next time you get to the [Company]. A delivery
        // ship comes filled with random scrap that adds up to whatever your full clear payout ends up being. This may end up being a lot of
        // pieces of scrap, and that's okay. It should follow the chance table for scrap, just adding new scrap until it hits the full clear
        // payout". Each full clear is owed on its own, with its moon's scrap table (recorded at the clear; by moon name in the save), and
        // all that's owed comes on the next dropship at the Company. Credits added some other way (Api.AddReward, an older save) use
        // Reward/RewardItems as the table.
        internal class Owed { public int Credits; public string Moon; public List<(Item item, int rarity)> Table; }

        // ---------------- the thank-you (0.4.19) ----------------
        // Her words (2026-12-13): "There should also be a pop up notification saying "Thank you for clearing (list of cleared moons)!" so they
        // know why they're getting random scrap". The host sends it to everyone when the delivery comes out; each machine shows the game's own tip.
        internal const string ThanksMsg = "ExterminationCrew.Thanks", ThanksHeader = "Full-clear reward";
        /// <summary>The last thank-you shown on this machine (read by the Debug self-test).</summary>
        internal static string LastThanks;
        /// <summary>The waiting reward on the dropship now (read by the Debug self-test).</summary>
        internal static int Aboard => aboard;
        internal static IEnumerable<Owed> OnBoard => onBoard;

        /// <summary>"Thank you for clearing Experimentation!", "... Experimentation and Rend!", "... Experimentation, Rend and Dine!";
        /// a moon cleared more than once: "Rend ×2". Null with no moons.</summary>
        internal static string ThanksText(IEnumerable<string> moons)
        {
            var names = new List<string>(); var n = new Dictionary<string, int>();
            foreach (var m in moons.Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => Danger.Bare(x)))
            {
                if (!n.ContainsKey(m)) { n[m] = 0; names.Add(m); }
                n[m]++;
            }
            if (names.Count == 0) return null;
            var parts = names.Select(m => n[m] > 1 ? $"{m} ×{n[m]}" : m).ToList();
            string list = parts.Count == 1 ? parts[0] : string.Join(", ", parts.Take(parts.Count - 1)) + " and " + parts.Last();
            return $"Thank you for clearing {list}!";
        }

        internal static void ShowThanks(string text)
        {
            if (string.IsNullOrEmpty(text)) return;
            LastThanks = text;
            try { HUDManager.Instance?.DisplayTip(ThanksHeader, text); } catch (System.Exception e) { Plugin.Log.LogWarning("Couldn't show the thank-you: " + e.Message); }
        }

        /// <summary>Host: the thank-you on every machine.</summary>
        static void SendThanks(string text)
        {
            if (string.IsNullOrEmpty(text)) return;
            ShowThanks(text);
            using (var w = new Unity.Netcode.FastBufferWriter(256, Unity.Collections.Allocator.Temp, 8192))
            {
                w.WriteValueSafe(text);
                Hunt.ToClients(ThanksMsg, w);
            }
            Plugin.Log.LogInfo($"Thank-you shown to everyone: {text}");
        }

        internal static void GotThanks(Unity.Netcode.FastBufferReader r) { r.ReadValueSafe(out string text); ShowThanks(text); }
        internal static readonly List<Owed> Owing = new List<Owed>();
        /// <summary>The pieces of the last delivery and how many the log line counted (read by the Debug self-test).</summary>
        internal static List<GrabbableObject> LastDelivery = new List<GrabbableObject>();
        internal static int LastDeliveryCount;
        static readonly List<Owed> onBoard = new List<Owed>();

        /// <summary>A full clear's payout, owed with the cleared moon's scrap table.</summary>
        internal static void Add(int credits, SelectableLevel moon)
        {
            if (credits <= 0) return;
            Pending += credits;
            Owing.Add(new Owed { Credits = credits, Moon = moon != null ? moon.PlanetName : "", Table = TableOf(moon) });
        }

        /// <summary>A moon's scrap chance table: its spawnable scrap with rarity above 0 and a prefab.</summary>
        internal static List<(Item, int)> TableOf(SelectableLevel moon)
        {
            var t = new List<(Item, int)>();
            if (moon?.spawnableScrap == null) return t;
            foreach (var s in moon.spawnableScrap)
                if (s?.spawnableItem != null && s.spawnableItem.spawnPrefab != null && s.rarity > 0 && s.spawnableItem.maxValue > 0) t.Add((s.spawnableItem, s.rarity));
            return t;
        }

        /// <summary>Reward/RewardItems as an even table, for credits with no moon.</summary>
        static List<(Item, int)> Fallback()
        {
            var t = Names.Split(Plugin.RewardItems.Value).Select(Names.Item).Where(i => i != null).Select(i => (i, 1)).ToList();
            if (t.Count == 0) t = new[] { "Gold bar", "Golden cup" }.Select(Names.Item).Where(i => i != null).Select(i => (i, 1)).ToList();
            return t;
        }

        /// <summary>Pieces adding up to exactly <paramref name="total"/>: each picked by the table's weights, valued in its normal range times
        /// the game's scrap multiplier (at least 1), added until the total is reached; the last one is trimmed to fit. No cap on the count
        /// (a safety stop at 5000 puts the rest on the last piece).</summary>
        internal static List<(Item item, int value)> Fill(int total, List<(Item item, int rarity)> table, float multiplier, System.Random rng)
        {
            var parts = new List<(Item, int)>();
            if (total <= 0 || table == null || table.Count == 0) return parts;
            int weight = table.Sum(x => x.rarity), sum = 0;
            while (sum < total)
            {
                int r = rng.Next(weight), k = 0;
                while (r >= table[k].rarity) { r -= table[k].rarity; k++; }
                var it = table[k].item;
                int v = Mathf.Max(1, (int)(rng.Next(it.minValue, Mathf.Max(it.minValue, it.maxValue) + 1) * multiplier));
                if (sum + v > total || parts.Count == 4999) v = total - sum;
                parts.Add((it, v)); sum += v;
            }
            return parts;
        }

        internal static bool AtCompany => StartOfRound.Instance?.currentLevel != null && StartOfRound.Instance.currentLevel.sceneName == "CompanyBuilding";

        internal static void Load()
        {
            aboard = 0;
            Pending = 0;
            try
            {
                string file = GameNetworkManager.Instance?.currentSaveFileName;
                if (!string.IsNullOrEmpty(file) && ES3.KeyExists(SaveKey, file)) Pending = ES3.Load(SaveKey, file, 0);
                Owing.Clear(); onBoard.Clear();
                if (!string.IsNullOrEmpty(file) && ES3.KeyExists(MoonsKey, file))
                    foreach (var part in (ES3.Load(MoonsKey, file, "") ?? "").Split('\n'))
                    {
                        int at = part.IndexOf('@');
                        if (at <= 0 || !int.TryParse(part.Substring(0, at), out int c) || c <= 0) continue;
                        string moon = part.Substring(at + 1);
                        var level = StartOfRound.Instance?.levels?.FirstOrDefault(l => l != null && l.PlanetName == moon);
                        Owing.Add(new Owed { Credits = c, Moon = moon, Table = TableOf(level) });
                    }
            }
            catch (System.Exception e) { Plugin.Log.LogWarning("Couldn't read the waiting reward from the save: " + e.Message); }
            if (Pending > 0) Plugin.Log.LogInfo($"A ${Pending} reward waits at the Company");
        }

        [HarmonyPostfix, HarmonyPatch(typeof(GameNetworkManager), nameof(GameNetworkManager.SaveGame))]
        static void Save(GameNetworkManager __instance)
        {
            if (!Hunt.IsServer || StartOfRound.Instance == null || !StartOfRound.Instance.inShipPhase) return;
            try
            {
                ES3.Save(SaveKey, Pending + aboard, __instance.currentSaveFileName);
                ES3.Save(MoonsKey, string.Join("\n", Owing.Concat(onBoard).Select(o => $"{o.Credits}@{o.Moon}")), __instance.currentSaveFileName);
            }
            catch (System.Exception e) { Plugin.Log.LogWarning("Couldn't save the waiting reward: " + e.Message); }
        }

        /// <summary>Fired: the reward goes with everything else.</summary>
        [HarmonyPostfix, HarmonyPatch(typeof(StartOfRound), nameof(StartOfRound.ResetShip))]
        static void Fired() { if (Hunt.IsServer) { Pending = 0; aboard = 0; Owing.Clear(); onBoard.Clear(); } }

        /// <summary>The game only sends the dropship for its own orders. With only the reward waiting at the Company, run the
        /// same timer (20 s for the first order, otherwise 40 s).</summary>
        [HarmonyPostfix, HarmonyPatch(typeof(ItemDropship), "Update")]
        static void Timer(ItemDropship __instance)
        {
            if (!Hunt.IsServer || Pending <= 0 || !AtCompany || __instance.deliveringOrder) return;
            var term = __instance.terminalScript; var sor = __instance.playersManager;
            if (term == null || sor == null || !sor.shipHasLanded || sor.shipIsLeaving) return;
            if (term.orderedItemsFromTerminal.Count > 0 || term.orderedVehicleFromTerminal != -1) return; // it's coming anyway
            __instance.shipTimer += Time.deltaTime;
            if (__instance.playersFirstOrder) { __instance.playersFirstOrder = false; __instance.shipTimer = 20f; }
            if (__instance.shipTimer > 40f) __instance.LandShipOnServer();
        }

        [HarmonyPostfix, HarmonyPatch(typeof(ItemDropship), nameof(ItemDropship.LandShipOnServer))]
        static void Landing()
        {
            if (!Hunt.IsServer || !AtCompany || Pending <= 0) return;
            aboard += Pending; Pending = 0;
            onBoard.AddRange(Owing); Owing.Clear();
            Plugin.Log.LogInfo($"The reward (${aboard}) is on the dropship");
        }

        [HarmonyPrefix, HarmonyPatch(typeof(ItemDropship), nameof(ItemDropship.OpenShipDoorsOnServer))]
        static void Opening(ItemDropship __instance, out bool __state) => __state = __instance.shipLanded && !__instance.shipDoorsOpened;

        [HarmonyPostfix, HarmonyPatch(typeof(ItemDropship), nameof(ItemDropship.OpenShipDoorsOnServer))]
        static void Opened(ItemDropship __instance, bool __state)
        {
            if (!__state || !Hunt.IsServer || aboard <= 0) return;
            var spots = __instance.itemSpawnPositions;
            var parent = __instance.playersManager.propsContainer;
            float mult = RoundManager.Instance != null ? RoundManager.Instance.scrapValueMultiplier : 0.4f;
            var rng = new System.Random(System.Environment.TickCount);
            // each full clear with its own moon's table; anything else owed (no moon) with Reward/RewardItems
            var owed = onBoard.ToList();
            if (owed.Sum(o => o.Credits) > aboard) owed.Clear();   // the waiting credits were changed some other way: all of it by RewardItems
            int rest = aboard - owed.Sum(o => o.Credits);
            if (rest > 0) owed.Add(new Owed { Credits = rest, Moon = "", Table = null });
            int put = 0, worth = 0;
            var delivered = new List<GrabbableObject>();
            int loggedPieces = 0;
            foreach (var o in owed)
            {
                var table = o.Table != null && o.Table.Count > 0 ? o.Table : Fallback();
                var parts = Fill(o.Credits, table, mult, rng);
                int n = 0, got = 0;
                foreach (var (item, v) in parts)
                {
                    // every piece goes in: around the dropship's own item spots, a little apart so they can be picked up
                    var at = Names.Jitter(spots[put % spots.Length].position, Mathf.Min(0.6f, 0.15f * (put / spots.Length)));
                    put++;
                    var g = Drops.Spawn(item, at, parent, false, v, false);
                    if (g == null) continue;
                    g.GetComponent<Unity.Netcode.NetworkObject>().TrySetParent(parent);
                    delivered.Add(g);
                    n++; got += v;
                }
                worth += got; loggedPieces += n;
                string from = o.Table != null && o.Table.Count > 0 ? $"moon {o.Moon}'s table" : "Reward/RewardItems";
                Plugin.Log.LogInfo($"Full-clear delivery: {got} credits in {n} pieces ({from})" + (got != o.Credits ? $"; {o.Credits - got} couldn't be made" : ""));
            }
            Plugin.Log.LogInfo($"The dropship brought the reward: {delivered.Count} pieces of scrap worth {worth}");
            LastDelivery = delivered; LastDeliveryCount = loggedPieces;
            if (worth > 0) SendThanks(ThanksText(owed.Where(o => o.Table != null && o.Table.Count > 0).Select(o => o.Moon)));
            onBoard.Clear();
            aboard -= worth;
            if (aboard > 0) { Pending += aboard; aboard = 0; }   // whatever couldn't be made waits for the next dropship (with RewardItems)
            Api.RaiseDelivered(worth);
        }

        [HarmonyPostfix, HarmonyPatch(typeof(ItemDropship), nameof(ItemDropship.ShipLeave))]
        static void Left()
        {
            if (!Hunt.IsServer || aboard <= 0) return;
            Pending += aboard; aboard = 0;
            Owing.InsertRange(0, onBoard); onBoard.Clear();
            Plugin.Log.LogInfo($"The dropship left with the reward still on it; it comes back next time (${Pending})");
        }

        // ---------------- the full-clear payout (0.4.17) ----------------
        // Her words (2026-12-13): "The full clear payout should also be directly related to how many and how dangerous monsters you had to
        // clear". Each monster that counted and was killed is worth its danger tier + 1 points (D 1, C 2, B 3, A 4, S 5), on the side it was
        // on (inside or outside; the other side's tier if it has none there; 1 if it has no tier). Payout = points x Reward/ClearRewardPerDangerPoint.
        // Kills still never pay by themselves (her rule 2026-12-12): this is only added when the whole moon is cleared.

        /// <summary>A killed monster's danger points.</summary>
        internal static int Points(EnemyAI e)
        {
            if (e?.enemyType == null || !Danger.ByType.TryGetValue(e.enemyType, out var r)) return 1;
            int side = e.isOutside ? 1 : 0;
            int tier = r.Tier[side] >= 0 ? r.Tier[side] : r.Tier[1 - side];
            return TierPoints(tier);
        }

        /// <summary>Tier 0 (D) = 1 point ... tier 4 (S) = 5; no tier (or F) = 1.</summary>
        internal static int TierPoints(int tier) => tier >= 0 ? tier + 1 : 1;

        /// <summary>The full-clear payout for a danger sum.</summary>
        internal static int Payout(int dangerSum, int perPoint) => Mathf.Max(0, dangerSum) * Mathf.Max(0, perPoint);
    }
}
