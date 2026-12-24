using BepInEx.Configuration;
using UnityEngine;

namespace ExterminationCrew
{
    /// <summary>0.4.44: the Company pays for kills in silver. The owner's words (2026-12-23): "every kill by a player (or by a trap that has
    /// been researched to be safe by a player but attacks a monster and kills it) gets paid out with silver by the company the next time the
    /// party arrives in gordion. This is controlled by a config".
    /// - Which kills: a player's (the last hit, within the kill window, was a player's), or a safe trap's (Company R&D's Safe Turrets, Safe
    ///   Landmines, Safe Spike Traps and the safe modded traps). Kills by other monsters, by traps nobody made safe, and despawns pay nothing;
    ///   a Masked's vomit is never a kill. Traps (mobs that can't move) pay nothing.
    /// - How much: what the monster's body would sell for (Bodies.Price: the BodyValues tables, the harmless values, the moon and game
    ///   multipliers), times SilverMultiplier. Bodies don't have to be on for this.
    /// - When: the day's total is owed through Silver Bars (reason "extermination") once the ship leaves the moon, so the dropship brings
    ///   it at the next Company landing. Host only.</summary>
    internal static class KillPay
    {
        internal const string Reason = "extermination", Header = "Extermination pay";
        const string S = "Kill payout";
        internal static ConfigEntry<bool> On;
        internal static ConfigEntry<float> Multiplier;
        static int today, kills;

        internal static void Bind(ConfigFile c)
        {
            On = c.Bind(S, "SilverForKills", true,
                "Every kill by a player, or by a trap Company R&D made safe, earns silver bars worth what the monster's body would sell for. The day's total is delivered by the Company's dropship the next time the crew lands at the Company (Silver Bars). Kills by other monsters, by unsafe traps and despawns pay nothing. Host's setting counts.");
            Multiplier = c.Bind(S, "SilverMultiplier", 1f, new ConfigDescription("The silver a kill earns, as a share of its body's price.", new AcceptableValueRange<float>(0f, 10f)));
        }

        internal static void NewDay() { today = 0; kills = 0; }

        internal static void For(Hunt.Tracked t)
        {
            var e = t.Ai;
            if (On == null || !On.Value || e?.enemyType == null || Traps.Is(e)) return;
            int v = Mathf.RoundToInt(Bodies.Price(e, e.enemyType.enemyName, e.enemyType.PowerLevel) * Mathf.Max(0f, Multiplier.Value));
            if (v <= 0) return;
            today += v; kills++;
            Plugin.Log.LogInfo($"Kill pay: {t.Name} earns ${v} in silver ({kills} paid kills today, ${today})");
        }

        /// <summary>The ship left: the day's kill pay is owed at the Company.</summary>
        internal static void DayOver(SelectableLevel moon)
        {
            if (today <= 0 || !Hunt.IsServer) { NewDay(); return; }
            string where = moon != null && !string.IsNullOrWhiteSpace(moon.PlanetName) ? " on " + Danger.Bare(moon.PlanetName) : "";
            try { SilverBars.Api.DeliverAtCompany(today, Reason, Header, $"The Company pays for {kills} kill{(kills == 1 ? "" : "s")}{where}: ${today}."); }
            catch (System.Exception x) { Plugin.Log.LogWarning("Kill pay couldn't be owed: " + x.Message); }
            NewDay();
        }
    }
}
