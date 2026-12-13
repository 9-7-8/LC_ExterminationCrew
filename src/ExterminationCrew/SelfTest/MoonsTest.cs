using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using BepInEx;
using HarmonyLib;
using UnityEngine;

namespace ExterminationCrew
{
    /// <summary>Debug builds only (never in a release). With --ec-moons-test, as host in orbit (after 15 s there), it checks 0.4.14-0.4.15:
    /// 1. the moon-letter table and the "Monster numbers by source" line were logged (counters set where they're logged);
    /// 2. "moons" on the terminal: tier headings in D, C, B, A, S, SS, SSS order (none below D), only non-empty ones, moons once below D
    ///    show D- (0.4.16; LethalLevelLoader's "preview difficulty" is used to see it, then put back), each moon under its shown letter
    ///    (S+ under S, A- under A), the Company in the header, every moon of LethalLevelLoader's list (or the game's) shown exactly once;
    /// 3. "sort price": no TIER headings; "sort none": headings back (LethalLevelLoader only);
    /// 4. "route &lt;moon&gt;" for 3 moons: each confirm page is that moon's; then "deny" (never confirm);
    /// also the full-clear payout formula with fixed inputs, and which moons are minus moons (0.4.17); the Company is the first list line, on its own;
    /// 5. a typo'd BepInEx/plugins/ec-test/ecstats.json (placed before launch) gave exactly one "ecstats.json skipped" warning.
    /// Typing goes through the game's own path (the input field's text, then Terminal.OnSubmit), as in Store Sections' self-test.
    /// Lines start "ECM FACT" / "ECM PASS" / "ECM FAIL"; the last line is "ECM RESULT PASSED" or "ECM RESULT FAILED: ...".</summary>
    internal static class MoonsTest
    {
        const string Flag = "--ec-moons-test";
        static int passes, fails;
        static string firstFail;
        static bool done;
        static readonly Regex HeadingLine = new Regex(@"^([A-Z]{1,3}) TIER =====$");

        internal static void Start(GameObject host)
        {
            if (!Environment.GetCommandLineArgs().Contains(Flag)) return;
            host.AddComponent<Runner>();
            Fact("moons test = on; it starts as host in orbit");
        }

        static void Fact(string s) => Plugin.Log.LogInfo("ECM FACT " + s);

        /// <summary>Every page the test read, printed line by line ("ECM FACT page: ...") when any check failed.</summary>
        static readonly List<(string label, string text)> pages = new List<(string, string)>();
        static string Keep(string label, string text) { pages.Add((label, text ?? "")); return text; }
        static void PrintPages()
        {
            foreach (var (label, text) in pages)
            {
                var ls = text.Split('\n');
                Fact($"page: ---- {label} ({ls.Length} lines) ----");
                for (int i = 0; i < ls.Length; i++) Fact($"page: {label} {i:00} | {ls[i].TrimEnd('\r')}");
            }
        }

        /// <summary>A route page for this moon: the confirm question for it (the game's own route page isn't marked isConfirmationNode;
        /// it has CONFIRM and DENY options, CONFIRM leading to the page that buys the route to it).</summary>
        static bool IsRouteConfirm(TerminalNode node, SelectableLevel level, string text, out string why)
        {
            why = "no page";
            if (node == null || level == null) return false;
            var confirm = node.terminalOptions?.FirstOrDefault(o => o?.noun != null && o.noun.word == "confirm")?.result;
            bool asks = node.isConfirmationNode || (confirm != null && confirm.buyRerouteToMoon == level.levelID) || (text ?? "").IndexOf("CONFIRM", StringComparison.Ordinal) >= 0;
            why = $"page {node.name}, confirm-marked {node.isConfirmationNode}, CONFIRM option buys {(confirm != null ? confirm.buyRerouteToMoon.ToString() : "none")}, planet {node.displayPlanetInfo} (want {level.levelID})";
            return asks && (node.displayPlanetInfo == level.levelID || (confirm != null && confirm.buyRerouteToMoon == level.levelID));
        }
        static void Check(bool ok, string name, string detail = "")
        {
            if (ok) passes++; else { fails++; firstFail ??= name; }
            Plugin.Log.LogInfo($"ECM {(ok ? "PASS" : "FAIL")} {name}{(detail != "" ? ": " + detail : "")}");
        }
        static void Result(string abort = null)
        {
            if (done) return;
            done = true;
            if (abort != null) { fails++; firstFail ??= abort; }
            string line = fails == 0 && passes > 0 ? $"ECM RESULT PASSED ({passes} checks)"
                : $"ECM RESULT FAILED: {(abort ?? (fails == 0 ? "no checks ran" : $"{fails} of {passes + fails} failed, first: {firstFail}"))}";
            Plugin.Log.LogInfo(line);
            try { File.WriteAllText(Path.Combine(Paths.BepInExRootPath, "ecm-selftest.txt"), $"passed {passes}\nfailed {fails}\n{line}\n"); } catch { }
        }

        static bool Host => GameNetworkManager.Instance != null && GameNetworkManager.Instance.isHostingGame;

        /// <summary>Types the words into the terminal's field as a keyboard would and presses Enter (Store Sections' self-test's way).</summary>
        static string Type(Terminal t, string words)
        {
            string before = t.screenText.text;
            t.screenText.text = before + words;
            if (t.textAdded != words.Length || t.currentText != before + words)
            {
                t.modifyingText = false;
                t.currentText = t.screenText.text;
                t.textAdded = words.Length;
            }
            t.OnSubmit();
            return t.screenText.text;
        }

        /// <summary>The moons the page should show: LethalLevelLoader's catalogue (not hidden), else the game's list. Name → level.</summary>
        static List<(string name, SelectableLevel level, bool locked)> Expected(Terminal t, out bool lll)
        {
            var list = new List<(string, SelectableLevel, bool)>();
            var tm = AccessTools.TypeByName("LethalLevelLoader.TerminalManager");
            lll = tm != null;
            var page = tm != null ? AccessTools.Property(tm, "currentMoonsCataloguePage")?.GetValue(null) : null;
            if (page != null && AccessTools.Property(page.GetType(), "ExtendedLevels")?.GetValue(page) is IEnumerable levels)
            {
                foreach (var ext in levels)
                {
                    if (ext == null) continue;
                    var ty = ext.GetType();
                    if (AccessTools.Property(ty, "IsRouteHidden")?.GetValue(ext) is bool h && h) continue;
                    bool locked = AccessTools.Property(ty, "IsRouteLocked")?.GetValue(ext) is bool k && k;
                    list.Add((AccessTools.Property(ty, "NumberlessPlanetName")?.GetValue(ext) as string,
                              AccessTools.Property(ty, "SelectableLevel")?.GetValue(ext) as SelectableLevel, locked));
                }
                return list;
            }
            foreach (var l in t.moonsCatalogueList ?? new SelectableLevel[0]) if (l != null) list.Add((Danger.Bare(l.PlanetName), l, false));
            return list;
        }

        class Runner : MonoBehaviour
        {
            bool started;
            float orbitSince = -1f, waited;

            void Update()
            {
                if (started || done) return;
                waited += Time.unscaledDeltaTime;
                if (waited > 1200f) { started = true; Result("not in orbit as host with the terminal within 20 minutes"); return; }
                var sor = StartOfRound.Instance;
                var me = sor?.localPlayerController;
                bool calm = sor != null && me != null && !me.isPlayerDead && sor.inShipPhase && !sor.shipIsLeaving && !sor.travellingToNewLevel && !sor.firingPlayersCutsceneRunning;
                if (!calm) { orbitSince = -1f; return; }
                if (orbitSince < 0f) orbitSince = Time.time;
                if (Time.time - orbitSince < 15f) return;
                var t = FindObjectOfType<Terminal>();
                if (t == null || t.terminalNodes == null) return;
                started = true;
                if (!Host) { Result("not the host"); return; }
                StartCoroutine(Run(t));
            }

            IEnumerator Run(Terminal t)
            {
                // 1. the logs, by the counters set where they're written
                Check(Danger.LetterTablesLogged > 0, "moon_letters_logged", $"moon-letter table logged {Danger.LetterTablesLogged} time(s), {Danger.LetterSource.Count} moons with a source");
                Check(Danger.SourceLinesLogged > 0, "monster_sources_logged", $"\"Monster numbers by source\" logged {Danger.SourceLinesLogged} time(s), {Danger.Ratings.Count} monsters rated");

                // the full-clear payout formula (0.4.17), fixed inputs: tiers D..S are 1..5 points, F or none 1; 2 D + 3 C + 2 B + 1 S = 2+6+6+5 = 19 points
                int pts = 2 * Reward.TierPoints(0) + 3 * Reward.TierPoints(1) + 2 * Reward.TierPoints(2) + Reward.TierPoints(4);
                Check(pts == 19 && Reward.TierPoints(-2) == 1 && Reward.TierPoints(-1) == 1 && Reward.Payout(pts, 20) == 380 && Reward.Payout(pts, 0) == 0,
                    "payout_formula", $"19 points -> {pts}; x20 = {Reward.Payout(pts, 20)} (want 380); setting now {Plugin.ClearRewardPerPoint.Value} a point");
                // the delivery (0.4.18): pieces by the table's weights, normal values x the multiplier, the last trimmed, the sum exact
                var a = ScriptableObject.CreateInstance<Item>(); a.itemName = "test A"; a.minValue = 30; a.maxValue = 90;
                var b = ScriptableObject.CreateInstance<Item>(); b.itemName = "test B"; b.minValue = 200; b.maxValue = 400;
                var table = new List<(Item, int)> { (a, 90), (b, 10) };
                var fill = Reward.Fill(5000, table, 0.4f, new System.Random(1234));
                int na = fill.Count(x => x.item == a);
                bool inRange = fill.Take(fill.Count - 1).All(x => x.value >= (int)(x.item.minValue * 0.4f) && x.value <= (int)(x.item.maxValue * 0.4f));
                Check(fill.Sum(x => x.value) == 5000 && inRange && na > fill.Count / 2 && fill.Count > 50, "delivery_fill",
                    $"5000 in {fill.Count} pieces ({na} of A, weight 90%; {fill.Count - na} of B), sum {fill.Sum(x => x.value)}, values in range {inRange}, last {fill.Last().value}");
                Destroy(a); Destroy(b);

                // minus moons (0.4.17): every moon whose letter ends in "-" (the D- floor ones too) is a minus moon for spawning
                var minus = StartOfRound.Instance.levels.Where(l => l != null && l.spawnEnemiesAndScrap && (l.riskLevel ?? "").Trim().EndsWith("-")).ToList();
                Check(minus.All(Spawning.Minus) && !StartOfRound.Instance.levels.Where(l => l != null && !(l.riskLevel ?? "").Trim().EndsWith("-")).Any(Spawning.Minus),
                    "minus_moons", minus.Count == 0 ? "no minus moon here" : "halved: " + string.Join(", ", minus.Select(l => $"{l.PlanetName} {l.riskLevel.Trim()}")));

                // 5. ecstats.json with a typo (does not need the terminal)
                string testFile = Path.Combine(Paths.PluginPath, "ec-test", "ecstats.json");
                if (!File.Exists(testFile)) Fact("ecstats_typo = skipped: no BepInEx/plugins/ec-test/ecstats.json");
                else
                {
                    var mine = MonsterTable.Skipped.Where(s => string.Equals(s.file, "ec-test/ecstats.json", StringComparison.OrdinalIgnoreCase)).ToList();
                    Check(mine.Count == 1, "ecstats_typo_one_warning", $"{mine.Count} warning(s){(mine.Count > 0 ? ": ecstats.json skipped: ec-test/ecstats.json: " + mine[0].error : "")}; {MonsterTable.Skipped.Count} skipped file(s) in all");
                }

                Fact($"setting MoonListByTier = {Plugin.MoonListByTier.Value}, MoonLetterRule = {Danger.Rule}");
                bool opened = false;
                try { t.BeginUsingTerminal(); opened = true; }
                catch (Exception e) { Result("couldn't open the terminal: " + e.Message); yield break; }
                yield return new WaitForSecondsRealtime(0.5f);
                try { Steps(t); }
                catch (Exception e) { Check(false, "exception", e.GetType().Name + " " + e.Message); Plugin.Log.LogError(e); }
                if (fails > 0) PrintPages();
                if (opened) { try { t.QuitTerminal(); } catch (Exception e) { Fact("quit_terminal_error = " + e.Message); } }
                yield return new WaitForSecondsRealtime(0.5f);
                Result();
            }

            static void Steps(Terminal t)
            {
                for (int i = 0; i < 3 && t.currentNode != null && t.currentNode.acceptAnything; i++) Type(t, "help");
                var sor = StartOfRound.Instance;

                // 2. the moons page
                string page = Keep("moons", Type(t, "moons"));
                var lines = page.Split('\n').Select(l => l.TrimEnd('\r')).ToList();
                var expected = Expected(t, out bool lll);
                bool dawn = AccessTools.TypeByName("Dawn.MoonRegistrationHandler") != null;
                Fact($"moons_page = {lines.Count} lines, LethalLevelLoader {(lll ? "yes" : "no")}, DawnLib {(dawn ? "yes (it writes its own moons page)" : "no")}, {expected.Count} moons expected; page node {t.currentNode?.name}, the \"moons\" word's node {MoonList.MoonsNode(t)?.name}");
                int firstHeading = lines.FindIndex(l => HeadingLine.IsMatch(l.Trim()));
                var heads = lines.Select((l, i) => (l: l.Trim(), i)).Where(x => HeadingLine.IsMatch(x.l)).ToList();
                var letters = heads.Select(h => HeadingLine.Match(h.l).Groups[1].Value).ToList();
                Fact("headings = " + string.Join(", ", letters));
                var order = letters.Select(x => Array.IndexOf(MoonList.Order, x)).ToList();
                bool ordered = order.Count > 0 && order.Zip(order.Skip(1), (a, b) => a < b).All(x => x);
                var below = letters.Where(x => Array.IndexOf(MoonList.Order, x) < 0).ToList();
                Check(below.Count == 0, "no_headings_below_d", below.Count == 0 ? "headings only D..SSS" : "headings: " + string.Join(", ", below));
                Check(ordered, "headings_in_order", letters.Count == 0 ? "no TIER headings" : string.Join(" < ", letters));

                // moons under each heading (lines starting "* " until the next heading or the footer rule)
                var under = new Dictionary<string, List<string>>();
                string cur = null;
                int end = lines.FindIndex(Math.Max(0, firstHeading), l => l.StartsWith("____"));
                for (int i = Math.Max(0, firstHeading); i >= 0 && i < (end < 0 ? lines.Count : end); i++)
                {
                    string l = lines[i].Trim();
                    var m = HeadingLine.Match(l);
                    if (m.Success) { cur = m.Groups[1].Value; under[cur] = new List<string>(); continue; }
                    if (cur != null && l.StartsWith("* ")) under[cur].Add(l.Substring(2));
                }
                var empty = under.Where(kv => kv.Value.Count == 0).Select(kv => kv.Key).ToList();
                Check(firstHeading >= 0 && empty.Count == 0, "only_non_empty_headings", empty.Count == 0 ? $"{under.Count} headings, each with moons" : "empty: " + string.Join(", ", empty));

                // the Company (her words 2026-12-13: "The company moon should always just be on its own at the top of the list"): the first
                // "* " line, exactly once on the page, above every heading, with only blank lines between it and the first heading
                var companyLines = lines.Select((l, i) => (l: l.Trim(), i)).Where(x => x.l.StartsWith("* ") && x.l.IndexOf("Company", StringComparison.OrdinalIgnoreCase) >= 0).ToList();
                int firstItem = lines.FindIndex(l => l.Trim().StartsWith("* "));
                bool companyOk = companyLines.Count == 1 && companyLines[0].i == firstItem && firstHeading > firstItem
                    && lines.Skip(firstItem + 1).Take(firstHeading - firstItem - 1).All(l => l.Trim().Length == 0) && firstHeading - firstItem >= 2;
                Check(companyOk, "company_first_on_its_own", companyLines.Count == 0 ? "no Company line"
                    : $"{companyLines.Count} Company line(s); first at line {companyLines[0].i}, first list line {firstItem}, first heading {firstHeading}: \"{companyLines[0].l}\"");

                // every expected moon exactly once, under its shown letter
                var shown = under.SelectMany(kv => kv.Value.Select(v => (letter: kv.Key, line: v))).ToList();
                var counts = new List<string>(); var wrong = new List<string>(); int plusMinus = 0;
                foreach (var (name, level, _) in expected)
                {
                    if (string.IsNullOrEmpty(name)) continue;
                    var hits = shown.Where(s => s.line == name || s.line.StartsWith(name + " ")).ToList();
                    // a longer name that starts with this one ("Vow" / "Vow Prime") is not this moon
                    hits = hits.Where(s => !expected.Any(e => e.name != name && e.name != null && e.name.StartsWith(name) && (s.line == e.name || s.line.StartsWith(e.name + " ")))).ToList();
                    if (hits.Count != 1) { counts.Add($"{name} x{hits.Count}"); continue; }
                    string want = MoonList.HeadingLetter(level);
                    string risk = (level?.riskLevel ?? "").Trim();
                    if (risk.Contains("+") || risk.Contains("-")) { plusMinus++; Fact($"plus_minus_moon = {name} {risk} under {hits[0].letter}"); }
                    if (hits[0].letter != want) wrong.Add($"{name} ({risk}) under {hits[0].letter}, not {want}");
                }
                Check(counts.Count == 0, "every_moon_once", counts.Count == 0 ? $"{expected.Count} moons, each shown once" : "not exactly once: " + string.Join(", ", counts));
                Check(wrong.Count == 0, "moons_under_shown_letter", wrong.Count == 0 ? $"every moon under its own letter ({plusMinus} with + or -)" : string.Join("; ", wrong));
                if (plusMinus == 0) Fact("plus_minus = no moon here has a + or - letter, so S+/A- were not seen");

                // the D floor (0.4.16): every fighting moon that was below D shows D- and is under D
                var floored = expected.Where(e => e.level != null && Danger.Floored.Contains(e.level)).ToList();
                var lowNow = expected.Where(e => e.level != null && e.level.spawnEnemiesAndScrap && Danger.BelowD(e.level.riskLevel)).Select(e => e.name).ToList();
                Check(lowNow.Count == 0, "no_moon_below_d", lowNow.Count == 0 ? "no fighting moon has a letter below D" : "still below D: " + string.Join(", ", lowNow));
                if (floored.Count == 0) Fact("floored = no moon here was below D, so D- was not seen");
                else
                {
                    var bad = floored.Where(e => (e.level.riskLevel ?? "").Trim() != "D-" || !shown.Any(x => x.letter == "D" && (x.line == e.name || x.line.StartsWith(e.name + " ")))).Select(e => $"{e.name} {e.level.riskLevel}").ToList();
                    Check(bad.Count == 0, "floored_moons_d_minus", bad.Count == 0 ? "D- under D TIER: " + string.Join(", ", floored.Select(e => e.name)) : "wrong: " + string.Join(", ", bad));
                    if (lll)
                    {
                        // what a player sees: LethalLevelLoader's difficulty preview prints each moon's letter; put back after
                        string was = AccessTools.Field(AccessTools.TypeByName("LethalLevelLoader.Settings"), "levelPreviewInfoType")?.GetValue(null)?.ToString() ?? "Weather";
                        string diff = Keep("preview difficulty", Type(t, "preview difficulty"));
                        var missing = floored.Where(e => !diff.Split('\n').Any(l => l.Trim().StartsWith("* " + e.name + " ") && l.Contains("(D-)"))).Select(e => e.name).ToList();
                        Check(missing.Count == 0, "floored_moons_show_d_minus", missing.Count == 0 ? "\"(D-)\" on the page for each" : "no (D-) for: " + string.Join(", ", missing));
                        Type(t, "preview " + was.ToLowerInvariant());
                        Fact("preview_put_back = " + was);
                    }
                }

                // 3. LethalLevelLoader's sort keeps working
                if (lll)
                {
                    string sorted = Keep("sort price", Type(t, "sort price"));
                    bool noHeads = !sorted.Split('\n').Any(l => HeadingLine.IsMatch(l.Trim()));
                    // DawnLib writes its own moons page over LethalLevelLoader's, footer and all, so there's no SORT: PRICE with it
                    bool footer = dawn || sorted.Contains("SORT: PRICE");
                    Check(noHeads && footer, "sort_price_lll_list", noHeads ? (sorted.Contains("SORT: PRICE") ? "no TIER headings, SORT: PRICE" : dawn ? "no TIER headings (DawnLib's own page: no SORT footer)" : "no headings but no SORT: PRICE footer") : "TIER headings still shown");
                    string back = Keep("sort none", Type(t, "sort none"));
                    bool headsBack = back.Split('\n').Any(l => HeadingLine.IsMatch(l.Trim()));
                    Check(headsBack, "sort_none_headings_back", headsBack ? "headings back" : "no TIER headings after sort none");
                }
                else Fact("sort = skipped: LethalLevelLoader isn't loaded");

                // 4. routing words: 3 moons, confirm page, then deny
                var route = t.terminalNodes.allKeywords.FirstOrDefault(k => k != null && k.word == "route");
                if (route?.compatibleNouns == null) { Check(false, "route_keyword", "no \"route\" keyword"); return; }
                int startLevel = sor.currentLevel != null ? sor.currentLevel.levelID : -1;
                var picks = expected.Where(e => e.level != null && !e.locked && e.level.levelID != startLevel)
                    .Select(e => (e.name, e.level, noun: route.compatibleNouns.FirstOrDefault(c => c?.result != null && c.noun != null && c.result.displayPlanetInfo == e.level.levelID)))
                    .Where(x => x.noun != null).Take(3).ToList();
                Check(picks.Count == 3, "three_routable_moons", string.Join(", ", picks.Select(p => $"{p.name} (\"{p.noun.noun.word}\")")));
                foreach (var p in picks)
                {
                    Type(t, "moons");
                    string conf = Keep("route " + p.noun.noun.word, Type(t, "route " + p.noun.noun.word));
                    var node = t.currentNode;
                    bool names = conf.IndexOf(p.name, StringComparison.OrdinalIgnoreCase) >= 0;
                    bool right = IsRouteConfirm(node, p.level, conf, out string why) && names;
                    Check(right, "route_confirm_" + p.noun.noun.word, $"{why}, names {p.name}: {names}");
                    Type(t, "deny");
                    bool stayed = !sor.travellingToNewLevel && (sor.currentLevel != null ? sor.currentLevel.levelID : -1) == startLevel;
                    Check(stayed, "route_deny_" + p.noun.noun.word, stayed ? "denied, still at the same moon" : "the ship is travelling or changed moon");
                }
            }
        }
    }
}
