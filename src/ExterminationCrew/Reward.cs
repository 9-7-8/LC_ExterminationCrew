using System.Collections.Generic;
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
        const string SaveKey = "ExterminationCrew_Reward";

        internal static bool AtCompany => StartOfRound.Instance?.currentLevel != null && StartOfRound.Instance.currentLevel.sceneName == "CompanyBuilding";

        internal static void Load()
        {
            aboard = 0;
            Pending = 0;
            try
            {
                string file = GameNetworkManager.Instance?.currentSaveFileName;
                if (!string.IsNullOrEmpty(file) && ES3.KeyExists(SaveKey, file)) Pending = ES3.Load(SaveKey, file, 0);
            }
            catch (System.Exception e) { Plugin.Log.LogWarning("Couldn't read the waiting reward from the save: " + e.Message); }
            if (Pending > 0) Plugin.Log.LogInfo($"A ${Pending} reward waits at the Company");
        }

        [HarmonyPostfix, HarmonyPatch(typeof(GameNetworkManager), nameof(GameNetworkManager.SaveGame))]
        static void Save(GameNetworkManager __instance)
        {
            if (!Hunt.IsServer || StartOfRound.Instance == null || !StartOfRound.Instance.inShipPhase) return;
            try { ES3.Save(SaveKey, Pending + aboard, __instance.currentSaveFileName); }
            catch (System.Exception e) { Plugin.Log.LogWarning("Couldn't save the waiting reward: " + e.Message); }
        }

        /// <summary>Fired: the reward goes with everything else.</summary>
        [HarmonyPostfix, HarmonyPatch(typeof(StartOfRound), nameof(StartOfRound.ResetShip))]
        static void Fired() { if (Hunt.IsServer) { Pending = 0; aboard = 0; } }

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
            Plugin.Log.LogInfo($"The reward (${aboard}) is on the dropship");
        }

        [HarmonyPrefix, HarmonyPatch(typeof(ItemDropship), nameof(ItemDropship.OpenShipDoorsOnServer))]
        static void Opening(ItemDropship __instance, out bool __state) => __state = __instance.shipLanded && !__instance.shipDoorsOpened;

        [HarmonyPostfix, HarmonyPatch(typeof(ItemDropship), nameof(ItemDropship.OpenShipDoorsOnServer))]
        static void Opened(ItemDropship __instance, bool __state)
        {
            if (!__state || !Hunt.IsServer || aboard <= 0) return;
            var parts = Split(aboard);
            var spots = __instance.itemSpawnPositions;
            var parent = __instance.playersManager.propsContainer;
            int put = 0, worth = 0;
            foreach (int v in parts)
            {
                var item = Drops.Pick(Plugin.RewardItems.Value) ?? Drops.Pick("Gold bar, Golden cup");
                if (item == null) break;
                var g = Drops.Spawn(item, spots[put++ % spots.Length].position, parent, false, v, false);
                if (g == null) continue;
                g.GetComponent<Unity.Netcode.NetworkObject>().TrySetParent(parent);
                worth += v;
            }
            Plugin.Log.LogInfo($"The dropship brought the reward: {put} pieces of scrap worth {worth}");
            aboard -= worth;
            if (aboard > 0) { Pending += aboard; aboard = 0; }   // whatever couldn't be made waits for the next dropship
            Api.RaiseDelivered(worth);
        }

        [HarmonyPostfix, HarmonyPatch(typeof(ItemDropship), nameof(ItemDropship.ShipLeave))]
        static void Left()
        {
            if (!Hunt.IsServer || aboard <= 0) return;
            Pending += aboard; aboard = 0;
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

        /// <summary>A few pieces, about 150 each, at most 12.</summary>
        internal static List<int> Split(int total)
        {
            var parts = new List<int>();
            if (total <= 0) return parts;
            int n = Mathf.Clamp(Mathf.CeilToInt(total / 150f), 1, 12);
            int each = total / n;
            for (int i = 0; i < n; i++) parts.Add(each);
            parts[0] += total - each * n;
            return parts;
        }
    }
}
