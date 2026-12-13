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
    /// game would put there.
    /// Last (0.4.21): a mod can throw that page away and write its own. DawnLib 0.9.27 does (a MonoMod hook on Terminal.TextPostProcess,
    /// DynamicMoonCatalogue, rebuilds the whole moons page from its own moon list whenever the node is the moons page, so LethalLevelLoader's
    /// catalogue, its sort footer and our headings never reach the screen; seen in the D24 pack's --ec-moons-test). So a postfix on
    /// Terminal.LoadNewNode, after every other mod, looks at what is on the screen: if it is the moons page with no tier headings (and
    /// LethalLevelLoader's sort and filter are NONE), its moon lines, as that mod wrote them, are put under the headings.</summary>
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
            harmony.Patch(AccessTools.Method(typeof(Terminal), nameof(Terminal.LoadNewNode)), postfix: new HarmonyMethod(typeof(MoonList), nameof(OnScreen)) { priority = Priority.Last });
            if (AccessTools.TypeByName("Dawn.MoonRegistrationHandler") != null)
                Plugin.Log.LogInfo("Moons page: DawnLib writes its own moons page (over LethalLevelLoader's); its moon lines are put under the tier headings after it.");
            if (m != null && lllSettings != null)
            {
                harmony.Patch(m, postfix: new HarmonyMethod(typeof(MoonList), nameof(LllPostfix)) { priority = Priority.Low });
                Plugin.Log.LogInfo("Moons page: LethalLevelLoader's catalogue is listed by danger letter while its sort and filter are NONE (Terminal/MoonListByTier).");
                return;
            }
            lllTerminal = null;
            harmony.Patch(AccessTools.Method(typeof(Terminal), nameof(Terminal.TextPostProcess)), prefix: new HarmonyMethod(typeof(MoonList), nameof(VanillaPrefix)));
        }

        /// <summary>LethalLevelLoader's sort and filter are both NONE (or it isn't loaded).</summary>
        static bool Unsorted()
        {
            if (lllSettings == null) return true;
            string sort = AccessTools.Field(lllSettings, "levelPreviewSortType")?.GetValue(null)?.ToString();
            string filter = AccessTools.Field(lllSettings, "levelPreviewFilterType")?.GetValue(null)?.ToString();
            return sort == "None" && filter == "None";
        }

        /// <summary>The page the word "moons" opens: the first keyword "moons", as the game's own parser picks it.</summary>
        internal static TerminalNode MoonsNode(Terminal t) =>
            t?.terminalNodes?.allKeywords?.FirstOrDefault(k => k != null && k.word == "moons")?.specialKeywordResult;

        static readonly System.Text.RegularExpressions.Regex HeadingLine = new System.Text.RegularExpressions.Regex(@"^[A-Z]{1,3} TIER =====$");
        static int unknownSaid;

        /// <summary>After every mod has drawn the page: the moons page on the screen without tier headings gets them.</summary>
        static void OnScreen(Terminal __instance)
        {
            if (!On || __instance == null || __instance.screenText == null) return;
            try
            {
                var moonsNode = MoonsNode(__instance);
                if (moonsNode == null || __instance.currentNode != moonsNode || !Unsorted()) return;
                string text = __instance.screenText.text;
                string done = Regroup(text, StartOfRound.Instance?.levels, out var unknown);
                if (done == null || done == text) return;
                if (unknown.Count > 0 && unknownSaid++ < 3)
                    Plugin.Log.LogInfo("Moons page: lines not matched to a moon, kept after the tiers: " + string.Join(" | ", unknown));
                __instance.screenText.text = done;
                __instance.currentText = done;
                __instance.textAdded = 0;
            }
            catch (Exception x) { Plugin.Log.LogWarning("Moons page: couldn't put the moons under tier headings: " + x.Message); }
        }

        /// <summary>A moons page's text with its moon lines ("* Name ...") under the tier headings; the Company line first on its own, the
        /// header (to its rule line) and the footer (from the first line after the last moon) as they were; other lines between the moons (another mod's
        /// group names, blank lines) go. Null when there is nothing to do (headings already there, or no moon lines).</summary>
        internal static string Regroup(string text, IEnumerable<SelectableLevel> levels, out List<string> unknown)
        {
            unknown = new List<string>();
            if (string.IsNullOrEmpty(text) || levels == null) return null;
            var lines = text.Split('\n').ToList();
            if (lines.Any(l => HeadingLine.IsMatch(l.Trim()))) return null;
            int first = -1, last = -1, company = -1;
            var moons = new List<(SelectableLevel, string)>();
            var unknownAt = new List<int>();
            for (int i = 0; i < lines.Count; i++)
            {
                string l = lines[i].Trim();
                if (!l.StartsWith("* ")) continue;
                string rest = l.Substring(2);
                var hit = (level: Match(rest, levels), name: "");
                bool isCompany = rest.StartsWith("The Company", StringComparison.OrdinalIgnoreCase) || ((object)hit.level != null && (hit.level.levelID == 3 || hit.level.sceneName == "CompanyBuilding"));
                if (isCompany) { if (company < 0) company = i; }
                else if ((object)hit.level != null) moons.Add((hit.level, l));
                else { unknownAt.Add(i); unknown.Add(l); }
                if (first < 0) first = i;
                last = i;
            }
            if (moons.Count == 0) return null;
            var sb = new StringBuilder();
            // the header: up to the rule line above the moons, then one blank line (another mod's group name there goes)
            int rule = lines.FindLastIndex(first, l => l.TrimStart().StartsWith("____"));
            int keep = rule >= 0 ? rule + 1 : first;
            sb.Append(string.Join("\n", lines.Take(keep)));
            if (keep > 0) sb.Append(rule >= 0 ? "\n\n" : "\n");
            if (company >= 0) sb.Append(lines[company].TrimEnd('\r')).Append("\n\n");
            sb.Append(Build(moons));
            if (unknownAt.Count > 0) sb.Append("\n\n").Append(string.Join("\n", unknownAt.Select(i => lines[i].TrimEnd('\r'))));
            var tail = lines.Skip(last + 1).ToList();
            if (tail.Count > 0) sb.Append('\n').Append(string.Join("\n", tail));
            return sb.ToString();
        }

        /// <summary>A moon name for matching (0.4.23): letters only, lower case, so "Outpost 31", "Asteroid-13" and "Secret Labs" match
        /// DawnLib's short names "Outpost", "Asteroid" and "SecretLabs" (digits, number suffixes, spaces, dashes and case don't count).</summary>
        internal static string Key(string name) => new string((name ?? "").Where(char.IsLetter).Select(char.ToLowerInvariant).ToArray());

        /// <summary>The moon a page line is for, from the text after "* ": its full name as the game or LethalLevelLoader writes it
        /// ("Outpost 31 [weather]"), else the longest start of the line, up to a "(" or "[", whose letters match a moon's (DawnLib's
        /// "Asteroid (Foggy)", "SecretLabs (Stormy)"; also LethalLevelLoader's NumberlessPlanetName). Null if none.</summary>
        internal static SelectableLevel Match(string rest, IEnumerable<SelectableLevel> levels)
        {
            var named = levels.Where(l => (object)l != null).Select(l => (level: l, name: Danger.Bare(l.PlanetName))).Where(x => x.name != "")
                .OrderByDescending(x => x.name.Length).ToList();
            var hit = named.FirstOrDefault(x => rest.Equals(x.name, StringComparison.OrdinalIgnoreCase) || rest.StartsWith(x.name + " ", StringComparison.OrdinalIgnoreCase));
            if ((object)hit.level != null) return hit.level;
            var words = rest.Split(' ').TakeWhile(w => !w.StartsWith("(") && !w.StartsWith("[")).ToList();
            for (int n = words.Count; n > 0; n--)
            {
                string k = Key(string.Join(" ", words.Take(n)));
                if (k.Length < 3) continue;
                var m = named.FirstOrDefault(x => Key(x.name) == k || Key(x.level.PlanetName) == k);
                if ((object)m.level != null) return m.level;
            }
            return null;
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
