using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using BepInEx;
using Newtonsoft.Json.Linq;

namespace ExterminationCrew
{
    /// <summary>A monster's hand-written numbers for Extermination Crew's monster table (the same fields as monsters.json, plus the
    /// tier, drop and body values). Every field is optional: null (or not given) = Extermination Crew works it out as before.</summary>
    public class MonsterStats
    {
        /// <summary>Hits with a shovel (1 damage each) to kill it. A pack's "Monster health" setting still wins.</summary>
        public int? Health;
        /// <summary>Whether it can die by its own code (Extermination Crew makes every monster killable anyway, by default).</summary>
        public bool? CanDie;
        /// <summary>Whether it can hurt a player. false = tier F: harmless, never counts towards clearing a moon.</summary>
        public bool? CanHurt;
        /// <summary>Whether a hit kills a player outright (counts as 100 damage).</summary>
        public bool? KillsOutright;
        /// <summary>Damage per hit to a player, 1 to 100.</summary>
        public int? Damage;
        /// <summary>Seconds between its hits.</summary>
        public float? Cooldown;
        /// <summary>Walking and chasing speed (NavMeshAgent speed, metres a second). Information only.</summary>
        public float? Speed, ChaseSpeed;
        /// <summary>Danger score, in place of the worked-out one (vanilla: about 1 for a Hoarding bug to 8 for a Jester; see
        /// BepInEx/ExterminationCrew-monster-tiers.txt). Sets where it ranks among the other monsters.</summary>
        public float? Score;
        /// <summary>Danger tier pinned by letter: D, C, B, A or S (S+ and S++ are S). Overrides the score's tier.</summary>
        public string Tier;
        /// <summary>Kill-drop tier, 0 (cheap junk) to 4 (treasure).</summary>
        public int? DropTier;
        /// <summary>Body worth before the multipliers, least and most (as Bodies/BodyValues).</summary>
        public int? BodyMin, BodyMax;
        /// <summary>Body weight in pounds.</summary>
        public float? BodyWeight;
        /// <summary>The body takes both hands to carry.</summary>
        public bool? TwoHanded;
        /// <summary>It can't move at all (it only turns, shoots or reaches from where it was placed, like the Vile Vending Machine): a trap,
        /// not a monster. A trap never counts towards clearing a moon, has no danger tier and leaves no drop or body. false = never a trap.</summary>
        public bool? Trap;
        /// <summary>Free text, shown in the tier table.</summary>
        public string Notes;

        /// <summary>A copy that can be changed without changing this one.</summary>
        public MonsterStats Clone() => (MonsterStats)MemberwiseClone();

        internal static readonly FieldInfo[] Fields = typeof(MonsterStats).GetFields(BindingFlags.Public | BindingFlags.Instance);
        internal IEnumerable<FieldInfo> Given() => Fields.Where(f => f.GetValue(this) != null);
    }

    /// <summary>Extermination Crew's monster table, open to other mods (the owner's ask 2026-12-13: "a public api to EC to allow people to
    /// add their own monsters to its table with their own hand written scores. Like, if they ship a monster with ecstats.json, EC will
    /// automatically see it and add them to the table"). Which numbers win, field by field: the pack's own settings (lines the pack
    /// added or changed), then <see cref="Register"/>, then ecstats.json files, then EC's bundled monsters.json, then what EC reads from
    /// the monster's code, then the game's power level. Soft-depend on "nine78.exterminationcrew" and call this only when it's
    /// installed. Register before the first lobby; danger tiers are worked out at each lobby start, drops and bodies at each kill.</summary>
    public static class MonsterTable
    {
        /// <summary>The ecstats.json schema this version reads.</summary>
        public const int Schema = 1;
        /// <summary>Goes up by one each time the table changes (a Register, an Unregister, or a new set of ecstats.json files).</summary>
        public static int Version { get; private set; }
        /// <summary>The table changed. String: the monster's name, or "" when the ecstats.json files were read again.</summary>
        public static event Action<string> Changed;

        /// <summary>Adds or replaces a monster's hand-written numbers, by the game's enemyName (spaces and capitals don't matter).
        /// Fields left null fall through to ecstats.json, monsters.json and EC's own reading. Bad values are logged and the call ignored.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static bool Register(string enemyName, MonsterStats stats)
        {
            string by = Assembly.GetCallingAssembly().GetName().Name;
            string err = string.IsNullOrWhiteSpace(enemyName) ? "no enemyName" : stats == null ? "no stats" : Check(stats);
            if (err != null) { Plugin.Log?.LogWarning($"MonsterTable.Register(\"{enemyName}\") from {by}: {err}; ignored."); return false; }
            api[Names.Norm(enemyName)] = (stats.Clone(), $"API ({by})");
            Plugin.Log?.LogInfo($"Monster table: {enemyName} registered by {by} ({FieldList(stats)}).");
            Bump(enemyName);
            return true;
        }

        /// <summary>Takes back a monster registered with <see cref="Register"/>. ecstats.json files are not touched.</summary>
        public static bool Unregister(string enemyName)
        {
            if (!api.Remove(Names.Norm(enemyName))) return false;
            Bump(enemyName);
            return true;
        }

        /// <summary>The hand-written numbers for a monster (API over ecstats.json, field by field), as a copy. False if it has none.
        /// EC's own bundled numbers and the pack's settings are not in this.</summary>
        public static bool TryGet(string enemyName, out MonsterStats stats)
        {
            stats = Get(Names.Norm(enemyName), out _);
            return stats != null;
        }

        /// <summary>Where a monster's hand-written numbers come from: "API (mod)", "ecstats.json (folder/ecstats.json)", or null.</summary>
        public static string SourceOf(string enemyName) { Get(Names.Norm(enemyName), out var src); return src; }

        /// <summary>The ecstats.json files read last time (paths under BepInEx/plugins).</summary>
        public static IReadOnlyList<string> Files => files;

        // ---------------- inside ----------------
        static readonly Dictionary<string, (MonsterStats s, string src)> api = new Dictionary<string, (MonsterStats, string)>();
        static Dictionary<string, (MonsterStats s, string src)> fromFiles = new Dictionary<string, (MonsterStats, string)>();
        static List<string> files = new List<string>();
        /// <summary>Every "ecstats.json skipped" warning since launch: the file (under plugins) and the problem.</summary>
        internal static readonly List<(string file, string error)> Skipped = new List<(string, string)>();
        static string lastScan;

        static void Bump(string name)
        {
            Version++;
            if (Changed == null) return;
            try { Changed(name ?? ""); } catch (Exception x) { Plugin.Log?.LogWarning("A mod listening to MonsterTable.Changed failed: " + x.Message); }
        }

        /// <summary>Merged API over file, field by field; src names both when both gave fields.</summary>
        internal static MonsterStats Get(string norm, out string src)
        {
            src = null;
            if (string.IsNullOrEmpty(norm)) return null;
            bool a = api.TryGetValue(norm, out var fromApi), f = fromFiles.TryGetValue(norm, out var fromFile);
            if (!a && !f) return null;
            if (!f) { src = fromApi.src; return fromApi.s.Clone(); }
            if (!a) { src = fromFile.src; return fromFile.s.Clone(); }
            var m = fromFile.s.Clone();
            foreach (var fi in MonsterStats.Fields) { var v = fi.GetValue(fromApi.s); if (v != null) fi.SetValue(m, v); }
            if (fromApi.s.BodyMin != null) { m.BodyMin = fromApi.s.BodyMin; m.BodyMax = fromApi.s.BodyMax; }
            src = $"{fromApi.src} over {fromFile.src}";
            return m;
        }

        /// <summary>A live monster's entry, by its enemyName or its scan name.</summary>
        internal static MonsterStats For(EnemyAI e) { foreach (var n in Names.Of(e)) { var s = Get(n, out _); if (s != null) return s; } return null; }

        /// <summary>A monster kind's entry, by its enemyName or its prefab's scan name.</summary>
        internal static MonsterStats For(EnemyType t, out string src)
        {
            src = null;
            if (t == null) return null;
            var s = Get(Names.Norm(t.enemyName), out src);
            if (s != null) return s;
            var ai = t.enemyPrefab != null ? t.enemyPrefab.GetComponentInChildren<EnemyAI>(true) : null;
            var scan = ai != null ? ai.GetComponentInChildren<ScanNodeProperties>(true) : null;
            return scan != null && !string.IsNullOrEmpty(scan.headerText) ? Get(Names.Norm(scan.headerText), out src) : null;
        }
        internal static MonsterStats For(EnemyType t) => For(t, out _);

        /// <summary>The tier index (0 = D … 4 = S) a letter stands for, or -1.</summary>
        internal static int TierIndex(string letter)
        {
            letter = (letter ?? "").Trim().ToUpperInvariant().TrimEnd('+');
            return letter == "SS" || letter == "SSS" ? 4 : Array.IndexOf(Danger.Letters, letter);
        }

        static string Check(MonsterStats s)
        {
            if (s.Health.HasValue && (s.Health < 1 || s.Health > 100000)) return "Health must be 1 or more";
            if (s.Damage.HasValue && (s.Damage < 1 || s.Damage > 100)) return "Damage must be 1 to 100";
            if (s.Cooldown.HasValue && !(s.Cooldown >= 0.05f && s.Cooldown <= 60f)) return "Cooldown must be 0.05 to 60 seconds";
            if (s.Speed.HasValue && !(s.Speed >= 0f && s.Speed <= 100f)) return "Speed must be 0 to 100";
            if (s.ChaseSpeed.HasValue && !(s.ChaseSpeed >= 0f && s.ChaseSpeed <= 100f)) return "ChaseSpeed must be 0 to 100";
            if (s.Score.HasValue && !(s.Score >= 0f && s.Score <= 100f)) return "Score must be 0 to 100";
            if (s.Tier != null && TierIndex(s.Tier) < 0) return "Tier must be D, C, B, A or S";
            if (s.DropTier.HasValue && (s.DropTier < 0 || s.DropTier > 4)) return "DropTier must be 0 to 4";
            if (s.BodyMin.HasValue != s.BodyMax.HasValue) return "BodyMin and BodyMax go together";
            if (s.BodyMin.HasValue && (s.BodyMin < 0 || s.BodyMax < s.BodyMin || s.BodyMax > 10000)) return "BodyMin..BodyMax must be 0 to 10000, least first";
            if (s.BodyWeight.HasValue && !(s.BodyWeight >= 0f && s.BodyWeight <= 1000f)) return "BodyWeight must be 0 to 1000 pounds";
            return null;
        }

        static string JsonName(string field)
        {
            string n = char.ToLowerInvariant(field[0]) + field.Substring(1);
            return n == "bodyMin" ? "bodyValue" : n == "bodyMax" ? null : n;
        }
        internal static string FieldList(MonsterStats s) => string.Join(", ", s.Given().Select(f => JsonName(f.Name)).Where(n => n != null));

        // ---------------- ecstats.json ----------------

        /// <summary>Reads every BepInEx/plugins/**/ecstats.json again if the set of files (or their times) changed. Called at launch and at
        /// each lobby start, so files from mods that load late are seen. Never throws.</summary>
        internal static void Scan()
        {
            try
            {
                string root = Paths.PluginPath;
                if (string.IsNullOrEmpty(root) || !Directory.Exists(root)) return;
                var found = Directory.EnumerateFiles(root, "*.json", SearchOption.AllDirectories)
                    .Where(p => string.Equals(Path.GetFileName(p), "ecstats.json", StringComparison.OrdinalIgnoreCase))
                    .OrderBy(p => p, StringComparer.OrdinalIgnoreCase).ToList();
                string sig = string.Join("|", found.Select(p => p + "@" + File.GetLastWriteTimeUtc(p).Ticks));
                if (sig == lastScan) return;
                lastScan = sig;
                var table = new Dictionary<string, (MonsterStats, string)>();
                var used = new List<string>();
                foreach (var path in found)
                {
                    string rel = Rel(root, path);
                    var entries = new List<(string name, MonsterStats s)>();
                    string err;
                    try { err = ReadFile(File.ReadAllText(path), entries); }
                    catch (Exception x) { err = "not valid JSON (" + x.Message.Split('\n')[0].Trim() + ")"; }
                    if (err != null) { Skipped.Add((rel, err)); Plugin.Log.LogWarning($"ecstats.json skipped: {rel}: {err}"); continue; }
                    used.Add(rel);
                    foreach (var (name, s) in entries)
                    {
                        string key = Names.Norm(name);
                        if (table.TryGetValue(key, out var had)) { Plugin.Log.LogWarning($"ecstats.json: {name} is in {rel} too; the one in {had.Item2} is kept."); continue; }
                        table[key] = (s, $"ecstats.json ({rel})");
                        Plugin.Log.LogInfo($"Monster table: {name} from ecstats.json ({rel}): {FieldList(s)}.");
                    }
                }
                fromFiles = table;
                files = used;
                if (found.Count > 0) Plugin.Log.LogInfo($"ecstats.json: {table.Count} monsters from {used.Count} of {found.Count} files.");
                Bump("");
            }
            catch (Exception x) { Plugin.Log.LogWarning("Couldn't look for ecstats.json files: " + x.Message); }
        }

        static string Rel(string root, string path)
        {
            string r = path.StartsWith(root, StringComparison.OrdinalIgnoreCase) ? path.Substring(root.Length) : Path.GetFileName(path);
            return r.TrimStart('/', '\\').Replace('\\', '/');
        }

        static readonly HashSet<string> TopKeys = new HashSet<string> { "schema", "monsters", "mod", "notes" };
        // fields copied from monsters.json / BepInEx/ExterminationCrew-monsters.json that are information only
        static readonly HashSet<string> InfoKeys = new HashSet<string> { "schema", "mod", "modVersion", "aiClass", "source", "powerLevel", "maxCount" };

        /// <summary>One file: {"schema":1, "monsters":[...]} or one monster {"schema":1, "enemyName":...}. Null, or the first problem.</summary>
        internal static string ReadFile(string text, List<(string, MonsterStats)> into)
        {
            var root = JToken.Parse(text) as JObject;
            if (root == null) return "the file must be one JSON object";
            var schema = root["schema"];
            if (schema == null) return "field \"schema\" is missing (use \"schema\": 1)";
            if (schema.Type != JTokenType.Integer || (long)schema != Schema) return $"field \"schema\" is {schema.ToString(Newtonsoft.Json.Formatting.None)}; this Extermination Crew reads schema {Schema}";
            if (root["monsters"] != null)
            {
                foreach (var p in root.Properties()) if (!TopKeys.Contains(p.Name)) return $"field \"{p.Name}\" isn't known here (top level: schema, monsters, mod, notes)";
                if (!(root["monsters"] is JArray list)) return "field \"monsters\" must be a list";
                for (int i = 0; i < list.Count; i++)
                {
                    if (!(list[i] is JObject o)) return $"monsters[{i}] must be an object";
                    var err = ReadEntry(o, $"monsters[{i}].", out var name, out var s);
                    if (err != null) return err;
                    into.Add((name, s));
                }
                if (list.Count == 0) return "field \"monsters\" is empty";
                return null;
            }
            var e = ReadEntry(root, "", out var n1, out var s1);
            if (e != null) return e;
            into.Add((n1, s1));
            return null;
        }

        static string ReadEntry(JObject o, string at, out string name, out MonsterStats s)
        {
            name = null; s = new MonsterStats();
            int? bodyMin = null, bodyMax = null;
            foreach (var p in o.Properties())
            {
                string f = p.Name, where = $"field \"{at}{f}\"";
                var v = p.Value;
                if (v.Type == JTokenType.Null || InfoKeys.Contains(f)) continue;
                switch (f)
                {
                    case "enemyName":
                    case "name":
                        if (v.Type != JTokenType.String || string.IsNullOrWhiteSpace((string)v)) return where + " must be the monster's enemyName";
                        name = ((string)v).Trim(); break;
                    case "health": if (!Int(v, 1, 100000, out var hp)) return where + " must be a whole number, 1 or more"; s.Health = hp; break;
                    case "damage": if (!Int(v, 1, 100, out var dmg)) return where + " must be a whole number from 1 to 100"; s.Damage = dmg; break;
                    case "dropTier": if (!Int(v, 0, 4, out var dt)) return where + " must be 0 to 4"; s.DropTier = dt; break;
                    case "canDie": if (v.Type != JTokenType.Boolean) return where + " must be true or false"; s.CanDie = (bool)v; break;
                    case "canHurt": if (v.Type != JTokenType.Boolean) return where + " must be true or false"; s.CanHurt = (bool)v; break;
                    case "killsOutright": if (v.Type != JTokenType.Boolean) return where + " must be true or false"; s.KillsOutright = (bool)v; break;
                    case "twoHanded": if (v.Type != JTokenType.Boolean) return where + " must be true or false"; s.TwoHanded = (bool)v; break;
                    case "trap": if (v.Type != JTokenType.Boolean) return where + " must be true or false"; s.Trap = (bool)v; break;
                    case "cooldown": if (!Num(v, 0.05f, 60f, out var cd)) return where + " must be a number of seconds from 0.05 to 60"; s.Cooldown = cd; break;
                    case "speed": if (!Num(v, 0f, 100f, out var sp)) return where + " must be a number from 0 to 100"; s.Speed = sp; break;
                    case "chaseSpeed": if (!Num(v, 0f, 100f, out var cs)) return where + " must be a number from 0 to 100"; s.ChaseSpeed = cs; break;
                    case "score": if (!Num(v, 0f, 100f, out var sc)) return where + " must be a number from 0 to 100"; s.Score = sc; break;
                    case "bodyWeight": if (!Num(v, 0f, 1000f, out var bw)) return where + " must be pounds, 0 to 1000"; s.BodyWeight = bw; break;
                    case "tier":
                        if (v.Type != JTokenType.String || TierIndex((string)v) < 0) return where + " must be \"D\", \"C\", \"B\", \"A\" or \"S\"";
                        s.Tier = ((string)v).Trim().ToUpperInvariant(); break;
                    case "bodyValue":
                        if (!Range(v, out int lo, out int hi)) return where + " must be \"least-most\" (for example \"120-160\") or one number, 0 to 10000";
                        bodyMin = lo; bodyMax = hi; break;
                    case "notes":
                        if (v.Type != JTokenType.String) return where + " must be text";
                        s.Notes = (string)v; break;
                    default: return where + " isn't known here (see docs/ecstats.example.json)";
                }
            }
            if (name == null) return $"field \"{at}enemyName\" is missing";
            s.BodyMin = bodyMin; s.BodyMax = bodyMax;
            return null;
        }

        static bool Int(JToken v, int lo, int hi, out int x)
        {
            x = 0;
            if (v.Type == JTokenType.Integer) { long l = (long)v; if (l < lo || l > hi) return false; x = (int)l; return true; }
            if (v.Type == JTokenType.Float) { double d = (double)v; if (d != Math.Floor(d) || d < lo || d > hi) return false; x = (int)d; return true; }
            return false;
        }

        static bool Num(JToken v, float lo, float hi, out float x)
        {
            x = 0;
            if (v.Type != JTokenType.Integer && v.Type != JTokenType.Float) return false;
            x = (float)(double)v;
            return x >= lo && x <= hi;
        }

        static bool Range(JToken v, out int lo, out int hi)
        {
            lo = hi = 0;
            if (v.Type == JTokenType.Integer || v.Type == JTokenType.Float) { if (!Int(v, 0, 10000, out lo)) return false; hi = lo; return true; }
            if (v.Type != JTokenType.String) return false;
            var parts = ((string)v).Split('-');
            if (parts.Length > 2 || !int.TryParse(parts[0].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out lo)) return false;
            hi = lo;
            if (parts.Length == 2 && !int.TryParse(parts[1].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out hi)) return false;
            return lo >= 0 && hi >= lo && hi <= 10000;
        }

        // ---------------- into a danger rating ----------------

        /// <summary>Puts the hand-written numbers into a rating (after monsters.json and the code reading), and notes which fields and
        /// where they came from in its Source.</summary>
        internal static void Apply(Danger.Rating r)
        {
            var s = For(r.Type, out var src);
            if (s == null) return;
            if (s.CanHurt.HasValue) r.CanHurt = s.CanHurt.Value;
            if (s.KillsOutright.HasValue) r.Kills = s.KillsOutright.Value;
            if (s.Damage.HasValue) r.Damage = s.Damage.Value;
            if (r.Kills && (s.KillsOutright == true || s.Damage == 100)) r.Damage = NoInstantKills.Active ? Math.Min(100, NoInstantKills.Damage) : 100;
            if (s.Cooldown.HasValue) { r.Cooldown = s.Cooldown.Value; r.CooldownFound = true; }
            if (s.Health.HasValue) r.OwnHealth = s.Health.Value;
            if (s.CanDie.HasValue) r.OwnCanDie = s.CanDie.Value;
            if (s.Speed.HasValue) r.Speed = s.Speed.Value;
            if (s.ChaseSpeed.HasValue) r.ChaseSpeed = s.ChaseSpeed.Value;
            r.HandScore = s.Score ?? -1f;
            r.HandTier = s.Tier != null ? TierIndex(s.Tier) : -1;
            r.Source = $"{FieldList(s)} hand-written, {src}; the rest {r.Source}";
            r.How = !r.CanHurt ? "can't hurt players" : r.Kills ? $"kills outright, every {r.Cooldown.ToString("0.##", CultureInfo.InvariantCulture)} s"
                : r.Damage > 0 ? $"hits for {r.Damage}, every {r.Cooldown.ToString("0.##", CultureInfo.InvariantCulture)} s" : r.How;
            if (!string.IsNullOrEmpty(s.Notes)) r.How += "; " + s.Notes;
        }
    }
}
