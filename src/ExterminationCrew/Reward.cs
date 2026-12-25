using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UnityEngine;

namespace ExterminationCrew
{
    /// <summary>Host: the full-clear reward is owed at the Company and comes as silver bars (the owner, 2026-12-13: "EC preventing
    /// other mods from changing scrap values is a problem. Let's instead have EC create a new scrap item, silver bars", then "let's [put] silver
    /// bars into their own small mod and make them a dependency of EC"). Silver Bars (a hard dependency) owns the delivery: the owed queue
    /// saved with the game, the dropship at the Company, several drops for a big reward, the bars' values. EC only owes each payout through
    /// SilverBars.Api.DeliverAtCompany under the reason "full clear", with the thank-you listing the moons cleared since the last
    /// delivery. Older saves' EC-owed reward (ExterminationCrew_Reward, 0.4.8-0.4.22) is moved into Silver Bars' queue once, at load.</summary>
    [HarmonyPatch]
    internal static class Reward
    {
        internal const string Reason = "full clear", Header = "Full-clear reward";
        internal const string CompanyScene = "CompanyBuilding";
        const string OldKey = "ExterminationCrew_Reward", OldMoonsKey = "ExterminationCrew_RewardMoons", MoonsKey = "ExterminationCrew_ClearedMoons";
        /// <summary>Moons cleared whose reward hasn't all come yet, for the thank-you (saved).</summary>
        static readonly List<string> cleared = new List<string>();

        /// <summary>The full-clear reward owed now (host; guests get it from the host's count).</summary>
        internal static int Pending => Hunt.IsServer ? SilverBars.Api.OwedFor(Reason) : 0;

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

        /// <summary>A full clear's payout (or Api.AddReward's credits, with no moon), owed at the Company as bars.</summary>
        internal static void Add(int credits, SelectableLevel moon)
        {
            if (credits <= 0 || !Hunt.IsServer) return;
            if (Pending <= 0) cleared.Clear();   // the earlier clears' reward has all come
            if (moon != null && !string.IsNullOrWhiteSpace(moon.PlanetName)) cleared.Add(moon.PlanetName);
            SilverBars.Api.DeliverAtCompany(credits, Reason, Header, ThanksText(cleared));
        }

        internal static bool AtCompany => StartOfRound.Instance?.currentLevel != null && StartOfRound.Instance.currentLevel.sceneName == CompanyScene;

        /// <summary>Host, at load: the cleared moons for the thank-you, and an older version's owed reward moved to Silver Bars once.</summary>
        internal static void Load()
        {
            cleared.Clear();
            try
            {
                string file = GameNetworkManager.Instance?.currentSaveFileName;
                if (string.IsNullOrEmpty(file)) return;
                if (ES3.KeyExists(MoonsKey, file)) cleared.AddRange((ES3.Load(MoonsKey, file, "") ?? "").Split('\n').Where(x => x.Length > 0));
                if (ES3.KeyExists(OldKey, file))
                {
                    int old = ES3.Load(OldKey, file, 0);
                    var moons = ES3.KeyExists(OldMoonsKey, file) ? (ES3.Load(OldMoonsKey, file, "") ?? "").Split('\n').Select(p => p.IndexOf('@') > 0 ? p.Substring(p.IndexOf('@') + 1) : "").Where(x => x.Length > 0).ToList() : new List<string>();
                    if (old > 0)
                    {
                        cleared.AddRange(moons);
                        SilverBars.Api.DeliverAtCompany(old, Reason, Header, ThanksText(cleared));
                        Plugin.Log.LogInfo($"The ${old} reward an older version owed is now owed as silver bars (Silver Bars' queue)");
                    }
                    ES3.DeleteKey(OldKey, file);
                    if (ES3.KeyExists(OldMoonsKey, file)) ES3.DeleteKey(OldMoonsKey, file);
                }
                if (Pending <= 0) cleared.Clear();
            }
            catch (System.Exception e) { Plugin.Log.LogWarning("Couldn't read the reward's save: " + e.Message); }
            if (Pending > 0) Plugin.Log.LogInfo($"A ${Pending} full-clear reward waits at the Company (in Silver Bars' queue)");
        }

        // Patched so the moons cleared are written with the game's own save (host, in orbit).
        [HarmonyPostfix, HarmonyPatch(typeof(GameNetworkManager), nameof(GameNetworkManager.SaveGame))]
        static void Save(GameNetworkManager __instance)
        {
            if (!Hunt.IsServer || StartOfRound.Instance == null || !StartOfRound.Instance.inShipPhase) return;
            try
            {
                if (Pending <= 0) cleared.Clear();
                string file = __instance.currentSaveFileName;
                if (cleared.Count > 0) ES3.Save(MoonsKey, string.Join("\n", cleared), file);
                else if (ES3.KeyExists(MoonsKey, file)) ES3.DeleteKey(MoonsKey, file);
            }
            catch (System.Exception e) { Plugin.Log.LogWarning("Couldn't save the cleared moons: " + e.Message); }
        }

        // ---------------- the full-clear payout ----------------
        // Her words (2026-12-13): "The full clear payout should also be directly related to how many and how dangerous monsters you had to
        // clear". Each monster that counted and was killed is worth its danger tier + 1 points (D 1, C 2, B 3, A 4, S 5), on the side it was
        // on (inside or outside; the other side's tier if it has none there; 1 if it has no tier). Payout = points x Reward/ClearRewardPerDangerPoint.
        // This is only added when the whole moon is cleared; kills by players and safe traps also earn silver of their own (KillPay).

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
