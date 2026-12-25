using System;
using System.Linq;
using HarmonyLib;

namespace ExterminationCrew
{
    /// <summary>Mods that do a job Extermination Crew already does are turned off, with a warning so players know (her words 2026-12-12:
    /// "EC should print a warning whenever a redundant mod that it's turning off is detected, just so they know it's happening").
    /// Everything Can Die Alternative (Killable.cs) and Hitmarker (HitMarkers.cs) are handled where their job is; this one is
    /// GetLootForKills (her words 2026-12-12: "we should absorb the kills drop scrap mod into EC, using the drop table we already made"):
    /// both would drop scrap for the same kill.</summary>
    [HarmonyPatch]
    internal static class Redundant
    {
        internal const string GetLootForKillsGuid = "GoldenKitten.GetLootForKills";
        static bool warned;

        // Patched because every mod has loaded and patched by the main menu.
        [HarmonyPrefix, HarmonyPatch(typeof(MenuManager), "Start")]
        static void AtMenu()
        {
            if (!Plugin.On || !Plugin.Drops.Value || !BepInEx.Bootstrap.Chainloader.PluginInfos.ContainsKey(GetLootForKillsGuid)) return;
            try
            {
                int patched = Harmony.GetAllPatchedMethods().Count(m => { var i = Harmony.GetPatchInfo(m); return i != null && i.Owners.Contains(GetLootForKillsGuid); });
                if (patched == 0) return;
                Harmony.UnpatchID(GetLootForKillsGuid);
                if (!warned) { warned = true; Plugin.Log.LogWarning($"GetLootForKills is installed: Extermination Crew turned it off ({patched} game methods un-patched), because kills already drop scrap from Extermination Crew's own drop table. Turn off \"Drops\" in Extermination Crew's settings to let that mod do it instead."); }
            }
            catch (Exception e) { Plugin.Log.LogError("Couldn't turn off GetLootForKills: " + e.Message); }
        }
    }
}
