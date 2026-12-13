using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;
using HarmonyLib;

namespace ExterminationCrew
{
    /// <summary>The terminal's moons page by danger letter (the owner's words 2026-12-13: "Moons should be explicitly sorted by score by
    /// default, with explicit headings", "Plus or minus don't get their own tier", and "EC needs to work alongside lll and play nice. Our new
    /// moon list is just the new default view, but the sorting and filtering options from lll should stay functional").
    /// Groups, easiest first: D, C, B, A, S, SS, SSS by the letter the moon shows (no + or -; below D there is nothing since 0.4.16; a moon
    /// with no monsters and no letter, or one below D, is listed under D), each under a heading line, only the non-empty ones, moons in a group by scrap for the day; the Company
    /// stays first, on its own: the page's own Company line (its "Buying at" text), a blank line, then the first heading; it's never in a tier group
    /// (0.4.17, her words: "The company moon should always just be on its own at the top of the list"). Only the listing text changes: routing words, prices, weather, hidden moons are untouched.
    /// With LethalLevelLoader: a postfix on its TerminalManager.GetMoonCatalogDisplayListings replaces its listing only while its SORT and
    /// FILTER are both NONE (its default); "sort price", "filter weather" and the rest show LethalLevelLoader's own list, and "sort none"
    /// comes back here. Without it: a prefix on Terminal.TextPostProcess writes the vanilla moons page in this order, with the weather the
    /// game would put there.</summary>
    internal static class MoonList
    {
        const string Rule = "____________________________";
        static Type lllSettings, lllTerminal;

        internal static bool On => Plugin.MoonListByTier != null && Plugin.MoonListByTier.Value;

        internal static void Patch(Harmony harmony)
        {
            lllTerminal = AccessTools.TypeByName("LethalLevelLoader.TerminalManager");
            lllSettings = AccessTools.TypeByName("LethalLevelLoader.Settings");
            var m = lllTerminal != null ? AccessTools.Method(lllTerminal, "GetMoonCatalogDisplayListings") : null;
            if (m != null && lllSettings != null)
            {
                harmony.Patch(m, postfix: new HarmonyMethod(typeof(MoonList), nameof(LllPostfix)) { priority = Priority.Low });
                Plugin.Log.LogInfo("Moons page: LethalLevelLoader's catalogue is listed by danger letter while its sort and filter are NONE (Terminal/MoonListByTier).");
                return;
            }
            lllTerminal = null;
            harmony.Patch(AccessTools.Method(typeof(Terminal), nameof(Terminal.TextPostProcess)), prefix: new HarmonyMethod(typeof(MoonList), nameof(VanillaPrefix)));
        }

        /// <summary>The headings, easiest first. A moon goes under the letter it shows, without + or -. Since 0.4.16 no moon is below D
        /// (fighting moons below D are D-), so there are no E or F headings.</summary>
        internal static readonly string[] Order = { "D", "C", "B", "A", "S", "SS", "SSS" };

        /// <summary>The heading a moon goes under: its shown letter. A moon with no monsters keeps whatever letter it has, but on this page
        /// one with no letter or a letter below D goes under D.</summary>
        internal static string HeadingLetter(SelectableLevel l) { var b = Danger.BaseLetter(l?.riskLevel); return b != null && Array.IndexOf(Order, b) >= 0 ? b : "D"; }

        /// <summary>The heading line, in her format ("D TIER =====").</summary>
        internal static string Heading(string letter) => $"{letter} TIER =====";

        /// <summary>Lines under headings, only the non-empty ones, easiest first; inside a group by scrap for the day, then by name.</summary>
        internal static string Build(IEnumerable<(SelectableLevel level, string line)> moons)
        {
            var sb = new StringBuilder();
            foreach (var g in moons.GroupBy(m => HeadingLetter(m.level)).OrderBy(g => Array.IndexOf(Order, g.Key)))
            {
                if (sb.Length > 0) sb.Append('\n');
                sb.Append(Heading(g.Key)).Append('\n');
                foreach (var m in g.OrderBy(m => Danger.EaseOf(m.level)).ThenBy(m => m.level.PlanetName)) sb.Append(m.line).Append('\n');
            }
            return sb.ToString().TrimEnd('\n');
        }

        // ---------------- LethalLevelLoader ----------------
        static void LllPostfix(ref string __result)
        {
            if (!On || __result == null) return;
            try
            {
                string sort = AccessTools.Field(lllSettings, "levelPreviewSortType")?.GetValue(null)?.ToString();
                string filter = AccessTools.Field(lllSettings, "levelPreviewFilterType")?.GetValue(null)?.ToString();
                if (sort != "None" || filter != "None") return;   // a player's sort or filter: LethalLevelLoader's own list
                var page = AccessTools.Property(lllTerminal, "currentMoonsCataloguePage")?.GetValue(null);
                if (!(AccessTools.Property(page?.GetType(), "ExtendedLevels")?.GetValue(page) is IEnumerable levels)) return;
                var preview = AccessTools.Method(lllTerminal, "GetExtendedLevelPreviewInfo");
                var moons = new List<(SelectableLevel, string)>();
                foreach (var ext in levels)
                {
                    if (ext == null) continue;
                    var t = ext.GetType();
                    if (AccessTools.Property(t, "IsRouteHidden")?.GetValue(ext) is bool hidden && hidden) continue;
                    var sel = AccessTools.Property(t, "SelectableLevel")?.GetValue(ext) as SelectableLevel;
                    string name = AccessTools.Property(t, "NumberlessPlanetName")?.GetValue(ext) as string;
                    if (sel == null || name == null) return;   // not the LethalLevelLoader this was written for: leave its page alone
                    string info = preview?.Invoke(null, new[] { ext }) as string ?? "";
                    if (sel.levelID == 3 || sel.sceneName == "CompanyBuilding") continue;   // the Company is on its own above the tiers (the page's header line)
                    moons.Add((sel, "* " + name + " " + info));
                }
                if (moons.Count == 0) return;
                int foot = __result.LastIndexOf("\n" + Rule, StringComparison.Ordinal);
                string footer = foot >= 0 ? __result.Substring(foot) : "\n";
                __result = Build(moons) + footer.Replace("| SORT: NONE |", "| SORT: NONE (BY TIER) |");
            }
            catch (Exception x) { Plugin.Log.LogWarning("Moons page: couldn't list LethalLevelLoader's moons by tier, its own list is shown: " + x.Message); }
        }

        // ---------------- the game alone ----------------
        /// <summary>The vanilla page: "* Moon [planetTime]" lines, filled in TextPostProcess in moonsCatalogueList order. The lines are
        /// written here with the weather already in, in tier order; the header (with the Company) and anything after stay.</summary>
        static void VanillaPrefix(Terminal __instance, ref string modifiedDisplayText)
        {
            if (!On || modifiedDisplayText == null || !modifiedDisplayText.Contains("[planetTime]")) return;
            try
            {
                var list = __instance.moonsCatalogueList;
                if (list == null || list.Length == 0) return;
                var lines = modifiedDisplayText.Split('\n');
                int first = Array.FindIndex(lines, l => l.Contains("[planetTime]")), last = Array.FindLastIndex(lines, l => l.Contains("[planetTime]"));
                var moons = new List<(SelectableLevel, string)>();
                foreach (var l in list)
                {
                    if (l == null || l.levelID == 3 || l.sceneName == "CompanyBuilding") continue;   // the Company stays in the header, on its own
                    string weather = GameNetworkManager.Instance != null && GameNetworkManager.Instance.isDemo && l.lockedForDemo ? "(Locked)"
                        : l.currentWeather != LevelWeatherType.None ? "(" + l.currentWeather + ")" : "";
                    moons.Add((l, "* " + Danger.Bare(l.PlanetName) + " " + weather));
                }
                modifiedDisplayText = string.Join("\n", lines.Take(first)) + "\n" + Build(moons) + "\n" + string.Join("\n", lines.Skip(last + 1));
            }
            catch (Exception x) { Plugin.Log.LogWarning("Moons page: couldn't list the moons by tier, the game's own list is shown: " + x.Message); }
        }
    }
}
