using HarmonyLib;
using UnityEngine;

namespace ExterminationCrew
{
    /// <summary><c>monsters</c> on the terminal: how many monsters the crew has killed today, how many are left, whether more
    /// can still come, and any reward waiting at the Company (her Q49 answer). Listed on the terminal's OTHER page.</summary>
    [HarmonyPatch]
    internal static class TerminalCommand
    {
        static TerminalNode node;

        // Patched because the game turns what was typed into a page here: "monsters" gets ours.
        [HarmonyPostfix, HarmonyPatch(typeof(Terminal), nameof(Terminal.ParsePlayerSentence))]
        static void Parse(Terminal __instance, ref TerminalNode __result)
        {
            string typed = Typed(__instance);
            if (typed != "monsters" && typed != "monster") return;
            if (node == null) { node = ScriptableObject.CreateInstance<TerminalNode>(); node.name = "ExterminationCrewMonsters"; node.clearPreviousText = true; node.maxCharactersToType = 25; }
            node.displayText = Text();
            __result = node;
        }

        static string Typed(Terminal t)
        {
            string all = t.screenText != null ? t.screenText.text : "";
            if (t.textAdded <= 0 || t.textAdded > all.Length) return "";
            return all.Substring(all.Length - t.textAdded).Trim().ToLowerInvariant();
        }

        internal static string Text()
        {
            var c = Hunt.Now;
            string s = "\n\n\nEXTERMINATION CREW\n\n";
            if (!Plugin.On) return s + "The hunt is turned off in the host's settings.\n\n";
            if (!c.OnMoon) s += "You aren't on a moon with monsters right now.\n";
            else
            {
                s += $"Monsters killed today: {c.Killed}\nMonsters left: {c.Left}\n";
                if (c.Cleared) s += $"\nMOON CLEARED!{(c.Reward > 0 ? $" A ${c.Reward} reward waits at the Company." : "")}\n";
                else if (c.LastHour >= 24) s += "Monsters keep spawning until midnight here, so this moon can't be cleared.\n";
                else if (c.SpawningOver) s += "No more monsters will come today. Kill the rest to clear the moon.\n";
                else s += $"More can come until {Names.Clock(c.LastHour)}.\n";
            }
            if (c.Pending > 0 && !(c.Cleared && c.Pending == c.Reward)) s += $"\nWaiting at the Company: ${c.Pending} (comes on the dropship when you land there).\n";
            return s + "\n";
        }

        /// <summary>The OTHER page lists the command, under SCAN.</summary>
        [HarmonyPostfix, HarmonyPatch(typeof(Terminal), nameof(Terminal.TextPostProcess))]
        static void List(ref string __result)
        {
            if (__result == null || __result.Contains(">MONSTERS")) return;
            int at = __result.IndexOf(">SCAN");
            if (at < 0) return;
            int end = __result.IndexOf("\n\n", at);
            if (end < 0) return;
            __result = __result.Insert(end + 2, ">MONSTERS\nHow many monsters are left to kill today.\n\n");
        }
    }
}
