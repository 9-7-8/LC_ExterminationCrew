using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Text;
using BepInEx;
using GameNetcodeStuff;
using HarmonyLib;
using UnityEngine;

namespace ExterminationCrew
{
    /// <summary>QUEUE 13 (her design 2026-12-11): every monster's danger score, worked out at launch from its health, the damage
    /// of one hit, and how often it can hit. Nothing in the game holds those numbers, so they're read from each monster's code,
    /// the same way <see cref="Harm"/> does: every call that damages a player (<c>PlayerControllerB.Damage…</c>) has its
    /// damage number followed back to a constant, or to a field whose value is read from the monster's prefab. A call that
    /// kills a player outright (<c>KillPlayer…</c>, an explosion) counts as 100 damage. The time between hits is the smallest
    /// cooldown-like number compared or set next to those calls (a field named like cooldown, timer, timeSince or attack);
    /// 1 second if there is none. Score (Claude's draft, Q88; since 2026-12-12 by time to kill): ln(1 + 100 / seconds to kill a player × hits to kill it with a shovel); a monster
    /// that can't be killed counts as three times the toughest one that can; a monster that can't hurt anyone scores 0; one
    /// whose damage couldn't be read gets its PowerLevel times the median score per PowerLevel of the others.</summary>
    [HarmonyPatch]
    internal static class Danger
    {
        internal class Rating
        {
            public EnemyType Type;
            public string Name, Class, Mod;
            public int Health; public bool CanDie, CanHurt, Kills;
            public int Damage;           // per hit, 100 for an instant kill, 0 unknown
            public float Cooldown = 1f;  // seconds between hits
            public bool CooldownFound, FromEcda;
            public string How = "";
            public string ModVersion = "?", Source = "";   // the monster database (MonsterDatabase.cs)
            public int OwnHealth = 1; public bool OwnCanDie;   // its own numbers, before EverythingCanDie's settings
            public float ChaseSpeed;                           // agent speed while chasing, from the database (0 = unknown)
            public float Speed;                                // NavMeshAgent speed on its prefab, m/s (0 = none)
            public float HandScore = -1f; public int HandTier = -1;   // hand-written score and tier (MonsterTable: API or ecstats.json)
            public int TableHealth = -1;                       // its own health before the hand-written one, for a stale health setting
            public int DefaultHealth;                          // its health setting's default (EC's health for one that ships unkillable)
            // [0] inside, [1] outside (her ask 2026-12-12: "inside-only monsters should have a fully seperate tier-calculation system from
            // the outside-only monsters"; the lists define where a monster can spawn, and one that can spawn on both sides is in both)
            public bool[] On = new bool[2];
            public float[] Score = new float[2];
            public int[] Tier = { -1, -1 };   // 0 = lowest (D); F (-2) = can't hurt players; Trap (-3) = can't move; -1 = doesn't spawn on that side
            public bool Trap;                 // can't move at all (Traps.cs): no tier, never counts
            public int Balanced;              // auto-balanced damage cap (AutoBalance.cs), 0 = none
            public string BalanceNote;        // "damage 100 -> 50 (auto-balance, tier B -> C)"
            /// <summary>Damage per hit as it plays: the auto-balanced cap when there is one.</summary>
            public int Hit => Balanced > 0 ? Math.Min(Balanced, Damage) : Damage;
            /// <summary>Counts as killing in one hit: kills outright (unless auto-balanced) or hits for 100.</summary>
            public bool OneHit => (Kills && Balanced == 0) || Hit >= 100;
            public bool Inside => On[0];
            public int TierInside => Tier[0];
        }

        const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
        static readonly string[] CooldownWords = { "cooldown", "timesince", "timer", "attack", "hitinterval", "delay" };

        internal static Rating Rate(EnemyType type)
        {
            var r = new Rating { Type = type, Name = type.enemyName, CanDie = type.canDie };
            var ai = type.enemyPrefab != null ? type.enemyPrefab.GetComponentInChildren<EnemyAI>(true) : null;
            if (ai == null) { r.How = "no EnemyAI on its prefab"; return r; }
            var t = ai.GetType();
            r.Class = t.Name;
            r.Mod = t.Assembly == typeof(EnemyAI).Assembly ? "the game" : t.Assembly.GetName().Name;
            r.ModVersion = MonsterDatabase.VersionOf(t);
            r.OwnHealth = Math.Max(1, ai.enemyHP); r.OwnCanDie = type.canDie && !Killable.WasMarked(type);   // its own flag, before EC marked it
            var agent = type.enemyPrefab.GetComponentInChildren<UnityEngine.AI.NavMeshAgent>(true);
            if (agent != null) r.Speed = agent.speed;
            // a monster the database has at this very version of its mod takes every number from it (Merge), so its code isn't read
            if (!MonsterDatabase.Checked(r.Name, r.Mod, r.ModVersion))
            {
                r.CanHurt = Harm.CanHurt(ai);
                if (!r.CanHurt) r.How = "can't hurt players";
                else Apply(CodeOf(type, t, ai), r);
            }
            // the shipped database: its numbers when the mod's version matches, or where reading the code failed
            MonsterDatabase.Merge(r);
            // hand-written numbers (MonsterTable: API, then ecstats.json) beat monsters.json and the code reading, field by field
            int before = r.OwnHealth;
            MonsterTable.Apply(r);
            if (r.OwnHealth != before) r.TableHealth = before;
            r.Health = r.OwnHealth; r.CanDie = r.OwnCanDie;
            if (Traps.Why(type, out var trapWhy)) { r.Trap = true; r.How = "a trap, " + trapWhy + "; " + r.How; }
            // a monster that ships unkillable gets EC's health for it by default (its own is often 1); the older defaults move along
            r.DefaultHealth = Killable.DefaultHealth(type, r.OwnHealth, r, out var unkillableWhy);
            if (unkillableWhy != null) r.How += "; " + unkillableWhy;
            if (Killable.TryHealth(type, r.DefaultHealth, out int ecHp, r.TableHealth, r.OwnHealth, MonsterDatabase.Of(type)?.health ?? 0)) { r.CanDie = true; r.Health = ecHp; }
            else if (Killable.EcdaInstalled && EcdaHealth(type.enemyName, out bool killable, out float hp))   // only when EC's own killing is off
            {
                r.CanDie = killable; r.Health = Math.Max(1, Mathf.CeilToInt(hp)); r.FromEcda = true;
            }
            return r;
        }

        // ---------- EverythingCanDie Alternative (soft) ----------

        static BepInEx.Configuration.ConfigFile ecda;
        static bool ecdaLooked;

        /// <summary>With EverythingCanDie Alternative installed, its settings decide which monsters can die and their health
        /// ([Mobs] NAME.Unimmortal and NAME.Health, NAME = the monster's name in capitals with only letters and digits).</summary>
        static bool EcdaHealth(string enemyName, out bool killable, out float hp)
        {
            killable = false; hp = 0;
            if (!ecdaLooked)
            {
                ecdaLooked = true;
                if (BepInEx.Bootstrap.Chainloader.PluginInfos.TryGetValue("nwnt.EverythingCanDieAlternative", out var info) && info.Instance != null)
                    ecda = info.Instance.Config;
            }
            if (ecda == null || string.IsNullOrEmpty(enemyName)) return false;
            string key = new string(enemyName.ToUpperInvariant().Where(char.IsLetterOrDigit).ToArray());
            var defs = ecda.Keys;
            var killDef = defs.FirstOrDefault(d => d.Section == "Mobs" && d.Key == key + ".Unimmortal");
            var hpDef = defs.FirstOrDefault(d => d.Section == "Mobs" && d.Key == key + ".Health");
            if (killDef != null && hpDef != null)
            {
                killable = ecda[killDef].BoxedValue is bool b && b;
                hp = Convert.ToSingle(ecda[hpDef].BoxedValue, CultureInfo.InvariantCulture);
                return true;
            }
            // not bound yet (it binds a monster's settings when it first sees it): read its settings file
            if (ecdaFile == null)
            {
                ecdaFile = new Dictionary<string, string>();
                try
                {
                    string section = "";
                    foreach (var raw in File.ReadAllLines(ecda.ConfigFilePath))
                    {
                        var line = raw.Trim();
                        if (line.StartsWith("[") && line.EndsWith("]")) { section = line.Trim('[', ']'); continue; }
                        int eq = line.IndexOf('=');
                        if (section == "Mobs" && eq > 0 && !line.StartsWith("#")) ecdaFile[line.Substring(0, eq).Trim()] = line.Substring(eq + 1).Trim();
                    }
                }
                catch (Exception x) { Plugin.Log.LogWarning("Couldn't read EverythingCanDie Alternative's settings file: " + x.Message); }
            }
            if (!ecdaFile.TryGetValue(key + ".Unimmortal", out var k) || !ecdaFile.TryGetValue(key + ".Health", out var h)) return false;
            killable = k.Equals("true", StringComparison.OrdinalIgnoreCase);
            return float.TryParse(h, NumberStyles.Float, CultureInfo.InvariantCulture, out hp);
        }
        static Dictionary<string, string> ecdaFile;

        // ---------- reading the code ----------

        /// <summary>A damage call: 0 = not one, 1 = damage (argument 0 is the amount), 2 = kills.</summary>
        static int DamageKind(MethodBase m)
        {
            var d = m.DeclaringType;
            if (d == null) return 0;
            if (d == typeof(PlayerControllerB) || d.IsSubclassOf(typeof(PlayerControllerB)))
            {
                if (m.Name.StartsWith("KillPlayer")) return 2;
                if (m.Name.StartsWith("DamagePlayer")) { var p = m.GetParameters(); return p.Length > 0 && p[0].ParameterType == typeof(int) ? 1 : 0; }
                return 0;
            }
            return m.Name == "SpawnExplosion" || m.Name == "CreateExplosion" ? 2 : 0;
        }

        /// <summary>What a monster's code says about its hits. Reading it is the slow part of rating (seconds in a big pack), and neither
        /// the code nor the prefab's numbers change while the game runs, so each kind is read once a session, not at every lobby.</summary>
        class CodeRead
        {
            public bool Kills, SomeUnreadable, CooldownFound;
            public int Damage;            // the biggest hit read, at most 100; 0 = none readable
            public float Cooldown = 1f;
            public string Error;          // set when the code couldn't be read at all
        }

        static readonly Dictionary<EnemyType, CodeRead> codeReads = new Dictionary<EnemyType, CodeRead>();
        /// <summary>How many monsters' code was read (not remembered) since the last <see cref="RateAll"/> began.</summary>
        static int codeReadsNow;

        static CodeRead CodeOf(EnemyType type, Type t, EnemyAI prefab)
        {
            if (codeReads.TryGetValue(type, out var c)) return c;
            codeReadsNow++;
            try { c = ReadDamage(t, prefab); }
            catch (Exception x) { c = new CodeRead { Error = x.Message }; }
            return codeReads[type] = c;
        }

        static void Apply(CodeRead c, Rating r)
        {
            if (c.Error != null) { r.How = "couldn't read its code: " + c.Error; return; }
            r.Kills = c.Kills;
            if (c.Kills) r.Damage = NoInstantKills.Active ? Math.Min(100, NoInstantKills.Damage) : 100;   // an instant kill = its damage (queue 24)
            else r.Damage = c.Damage;
            if (c.CooldownFound) { r.Cooldown = c.Cooldown; r.CooldownFound = true; }
            r.How = (c.Kills ? "kills outright" : c.Damage > 0 ? $"hits for {r.Damage}" : "damage not readable")
                + (c.SomeUnreadable && !c.Kills && c.Damage > 0 ? " (some hits not readable)" : "")
                + (r.CooldownFound ? $", every {r.Cooldown.ToString("0.##", CultureInfo.InvariantCulture)} s" : ", no cooldown found (1 s)");
        }

        static CodeRead ReadDamage(Type t, EnemyAI prefab)
        {
            var r = new CodeRead();
            var game = typeof(EnemyAI).Assembly;
            var todo = new Queue<(MethodBase m, int depth)>();
            for (var c = t; c != null && c != typeof(EnemyAI); c = c.BaseType)
                foreach (var k in new[] { c }.Concat(Nested(c)))
                    foreach (var m in k.GetMethods(All).Cast<MethodBase>().Concat(k.GetConstructors(All)))
                        todo.Enqueue((m, 0));
            var seen = new HashSet<MethodBase>();
            var damages = new List<int>();
            var cooldowns = new List<float>();
            var typeCooldowns = new List<float>();
            while (todo.Count > 0)
            {
                var (m, depth) = todo.Dequeue();
                if (!seen.Add(m) || m.IsAbstract || m.GetMethodBody() == null) continue;
                List<KeyValuePair<OpCode, object>> body;
                try { body = PatchProcessor.ReadMethodBody(m).ToList(); }
                catch { continue; }
                bool hitsHere = false;
                var stack = new List<object>();
                for (int i = 0; i < body.Count; i++)
                {
                    var (op, arg) = (body[i].Key, body[i].Value);
                    if (arg is MethodBase callee)
                    {
                        int kind = DamageKind(callee);
                        if (kind == 2) { r.Kills = true; hitsHere = true; }
                        else if (kind == 1)
                        {
                            hitsHere = true;
                            int n = callee.GetParameters().Length;
                            object amount = stack.Count >= n ? stack[stack.Count - n] : null;
                            int? v = Value(amount, prefab);
                            if (v.HasValue && v.Value > 0) damages.Add(v.Value); else r.SomeUnreadable = true;
                        }
                        else if (depth < 2 && callee.DeclaringType != null && callee.DeclaringType.Assembly == t.Assembly && t.Assembly != game)
                            todo.Enqueue((callee, depth + 1));
                    }
                    Step(stack, op, arg);
                }
                foreach (var c in Cooldowns(body)) (hitsHere ? cooldowns : typeCooldowns).Add(c);
            }
            if (damages.Count > 0) r.Damage = Math.Min(100, damages.Max());
            var cds = cooldowns.Count > 0 ? cooldowns : typeCooldowns;
            if (cds.Count > 0) { r.Cooldown = cds.Min(); r.CooldownFound = true; }
            return r;
        }

        /// <summary>A stack slot's int value: a constant, or a field read from the prefab (or a static field).</summary>
        static int? Value(object slot, EnemyAI prefab)
        {
            if (slot is int i) return i;
            if (slot is FieldInfo f && (f.FieldType == typeof(int) || f.FieldType == typeof(float)))
            {
                try
                {
                    object o = f.IsStatic ? f.GetValue(null) : f.DeclaringType != null && f.DeclaringType.IsInstanceOfType(prefab) ? f.GetValue(prefab) : null;
                    if (o is int iv) return iv;
                    if (o is float fv) return Mathf.RoundToInt(fv);
                }
                catch { /* a field that can't be read on the prefab (a getter-backed or half-built one): the amount stays unknown */ }
            }
            return null;
        }

        /// <summary>Numbers a cooldown-like field is compared with or set to: "ldfld F; ldc.r4 X; compare" and "ldc.r4 X; stfld F".</summary>
        static IEnumerable<float> Cooldowns(List<KeyValuePair<OpCode, object>> body)
        {
            for (int i = 0; i + 1 < body.Count; i++)
            {
                if (body[i].Key == OpCodes.Ldfld && Cool(body[i].Value as FieldInfo) && body[i + 1].Key == OpCodes.Ldc_R4 && i + 2 < body.Count && Compare(body[i + 2].Key))
                {
                    float x = (float)body[i + 1].Value;
                    if (x >= 0.1f && x <= 10f) yield return x;
                }
                else if (body[i].Key == OpCodes.Ldc_R4 && body[i + 1].Key == OpCodes.Stfld && Cool(body[i + 1].Value as FieldInfo))
                {
                    float x = (float)body[i].Value;
                    if (x >= 0.1f && x <= 10f) yield return x;
                }
            }
        }

        static bool Cool(FieldInfo f)
        {
            if (f == null || f.FieldType != typeof(float)) return false;
            string n = f.Name.ToLowerInvariant();
            return CooldownWords.Any(n.Contains);
        }

        static bool Compare(OpCode o) =>
            o == OpCodes.Blt || o == OpCodes.Blt_S || o == OpCodes.Bgt || o == OpCodes.Bgt_S || o == OpCodes.Ble || o == OpCodes.Ble_S
            || o == OpCodes.Bge || o == OpCodes.Bge_S || o == OpCodes.Blt_Un || o == OpCodes.Blt_Un_S || o == OpCodes.Bgt_Un || o == OpCodes.Bgt_Un_S
            || o == OpCodes.Ble_Un || o == OpCodes.Ble_Un_S || o == OpCodes.Bge_Un || o == OpCodes.Bge_Un_S
            || o == OpCodes.Clt || o == OpCodes.Cgt || o == OpCodes.Clt_Un || o == OpCodes.Cgt_Un;

        /// <summary>A rough evaluation stack: int constants and int/float fields are kept, everything else is "unknown" (null).
        /// Straight-line only: an unconditional jump or return empties it.</summary>
        static void Step(List<object> s, OpCode op, object arg)
        {
            object push = null;
            int pops, pushes;
            if (op == OpCodes.Ldc_I4 || op == OpCodes.Ldc_I4_S) { s.Add(Convert.ToInt32(arg)); return; }
            if (op == OpCodes.Ldc_I4_0) { s.Add(0); return; }
            if (op == OpCodes.Ldc_I4_1) { s.Add(1); return; }
            if (op == OpCodes.Ldc_I4_2) { s.Add(2); return; }
            if (op == OpCodes.Ldc_I4_3) { s.Add(3); return; }
            if (op == OpCodes.Ldc_I4_4) { s.Add(4); return; }
            if (op == OpCodes.Ldc_I4_5) { s.Add(5); return; }
            if (op == OpCodes.Ldc_I4_6) { s.Add(6); return; }
            if (op == OpCodes.Ldc_I4_7) { s.Add(7); return; }
            if (op == OpCodes.Ldc_I4_8) { s.Add(8); return; }
            if (op == OpCodes.Ldc_I4_M1) { s.Add(-1); return; }
            if (op == OpCodes.Ldfld) { Pop(s, 1); s.Add(arg as FieldInfo); return; }
            if (op == OpCodes.Ldsfld) { s.Add(arg as FieldInfo); return; }
            if (op == OpCodes.Dup) { s.Add(s.Count > 0 ? s[s.Count - 1] : null); return; }
            if (op == OpCodes.Br || op == OpCodes.Br_S || op == OpCodes.Ret || op == OpCodes.Throw || op == OpCodes.Leave || op == OpCodes.Leave_S) { s.Clear(); return; }
            if (arg is MethodBase mb && (op == OpCodes.Call || op == OpCodes.Callvirt || op == OpCodes.Newobj))
            {
                pops = mb.GetParameters().Length + (!mb.IsStatic && op != OpCodes.Newobj ? 1 : 0);
                pushes = op == OpCodes.Newobj || (mb is MethodInfo mi && mi.ReturnType != typeof(void)) ? 1 : 0;
            }
            else
            {
                pops = PopCount(op.StackBehaviourPop);
                pushes = PushCount(op.StackBehaviourPush);
            }
            Pop(s, pops);
            for (int k = 0; k < pushes; k++) s.Add(push);
        }

        static void Pop(List<object> s, int n) { n = Math.Min(n, s.Count); s.RemoveRange(s.Count - n, n); }

        static int PopCount(StackBehaviour b)
        {
            switch (b)
            {
                case StackBehaviour.Pop0: case StackBehaviour.Varpop: return 0;
                case StackBehaviour.Pop1: case StackBehaviour.Popi: case StackBehaviour.Popref: return 1;
                case StackBehaviour.Popi_popi_popi:
                case StackBehaviour.Popref_popi_popi:
                case StackBehaviour.Popref_popi_popi8:
                case StackBehaviour.Popref_popi_popr4:
                case StackBehaviour.Popref_popi_popr8:
                case StackBehaviour.Popref_popi_popref:
                case StackBehaviour.Popref_popi_pop1: return 3;
                default: return 2;
            }
        }

        static int PushCount(StackBehaviour b) => b == StackBehaviour.Push0 || b == StackBehaviour.Varpush ? 0 : b == StackBehaviour.Push1_push1 ? 2 : 1;

        static IEnumerable<Type> Nested(Type t)
        {
            foreach (var n in t.GetNestedTypes(All)) { yield return n; foreach (var nn in Nested(n)) yield return nn; }
        }

        // ---------- scores and tiers ----------

        /// <summary>The moon risk letters, lowest first. S+ and S++ are S (her words: "the plus just means how early in the day
        /// these moons max out the danger level").</summary>
        internal static readonly string[] Letters = { "D", "C", "B", "A", "S" };

        /// <summary>Tier F (her ask 2026-12-12): every monster that can't hurt a player. Left out of the danger math and the tiers'
        /// sizes, and spawned by the game's own rules (Spawning.cs), "because usually they're more ambient than anything".</summary>
        internal const int F = -2;
        internal static readonly HashSet<EnemyType> Harmless = new HashSet<EnemyType>();
        internal static bool IsF(EnemyType t) => t != null && Harmless.Contains(t);
        /// <summary>A trap (Traps.cs): can't move, so it has no tier and isn't a monster.</summary>
        internal const int Trap = -3;
        /// <summary>Spawned outside the tiered pass: tier F and traps.</summary>
        internal static bool Untiered(EnemyType t) => IsF(t) || Traps.Is(t);
        internal static string Letter(int tier) => tier == F ? "F" : tier == Trap ? "Trap" : tier >= 0 && tier < Letters.Length ? Letters[tier] : "?";

        /// <summary>A moon's tier (0 = D), or -1 for the Company and moons with no fighting. A moon with no letter gets the lowest
        /// letter the other moons use (her words 2026-12-12: "If a moon doesn't come with a danger level, try to give it one of whatever
        /// the least danger levels we have between D, C, B, A, and S"); <see cref="LabelMoons"/> also writes that letter on the moon.</summary>
        internal static int MoonTier(SelectableLevel l)
        {
            if (l == null || !l.spawnEnemiesAndScrap) return -1;
            int i = OwnTier(l);
            return i >= 0 ? i : LowestInUse;
        }

        /// <summary>The tier from the moon's own risk letter, or -1 if it has none we know.</summary>
        static int OwnTier(SelectableLevel l) => OwnTierOf(l.riskLevel);

        /// <summary>The lowest tier any lettered moon uses (D if none has a letter).</summary>
        internal static int LowestInUse;

        /// <summary>The game's own moons (number left off), which keep their own letters.</summary>
        internal static readonly HashSet<string> VanillaMoons = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            { "Experimentation", "Assurance", "Vow", "Gordion", "March", "Adamance", "Rend", "Dine", "Offense", "Titan", "Artifice", "Embrion", "Liquidation" };

        internal static string Bare(string planet) => System.Text.RegularExpressions.Regex.Replace(planet ?? "", @"^\s*\d+\s*", "").Trim();

        /// <summary>How big a moon's day is, from things that don't depend on its monsters (her note 2026-12-12: using the monster lists
        /// would be a circular dependency, since the tiers come from the letters): its average scrap value for the day, times
        /// (1 + half its interior size), and its own author's letter to break ties.</summary>
        internal static float EaseOf(SelectableLevel l) => l == null ? 0f : Ease(l);
        static float Ease(SelectableLevel l) => ScrapForDay(l) * (1f + 0.5f * Mathf.Max(0f, l.factorySizeMultiplier));

        /// <summary>The moon's scrap for a day: its own total-value range; a moon that leaves those at 0 (38 Crest, D24 run 2026-12-12) is
        /// estimated from its scrap count and its scrap list (rarity-weighted average item value, times the game's 0.4).</summary>
        static float ScrapForDay(SelectableLevel l)
        {
            float own = (l.minTotalScrapValue + l.maxTotalScrapValue) * 0.5f;
            if (own > 0f || l.spawnableScrap == null) return own;
            float w = 0f, v = 0f;
            foreach (var s in l.spawnableScrap)
                if (s?.spawnableItem != null && s.rarity > 0) { w += s.rarity; v += s.rarity * (s.spawnableItem.minValue + s.spawnableItem.maxValue) * 0.5f; }
            if (w <= 0f) return 0f;
            return (l.minScrap + l.maxScrap) * 0.5f * (v / w) * 0.4f;
        }

        /// <summary>The moon-letter rule in use: Authored (default), Spread or Keep.</summary>
        internal static string Rule
        {
            get
            {
                string v = (Plugin.MoonLetterRule?.Value ?? "").Trim();
                return v.Equals("Spread", StringComparison.OrdinalIgnoreCase) ? "Spread" : v.Equals("Even", StringComparison.OrdinalIgnoreCase) ? "Even" : v.Equals("Keep", StringComparison.OrdinalIgnoreCase) ? "Keep" : "Authored";
            }
        }

        /// <summary>Each fighting moon's letter and where it came from, from the last <see cref="LabelMoons"/> (for the terminal and the log).</summary>
        internal static readonly Dictionary<SelectableLevel, string> LetterSource = new Dictionary<SelectableLevel, string>();

        /// <summary>Moon letters. Spawning/MoonLetterRule:
        /// Authored (the default; the owner's words 2026-12-13: "EC should, to the best of its ability, respect the original difficulty
        /// level of modded moons, if it exists"): the game's moons keep their letters; a modded moon whose own (author's) letter is a real one
        /// keeps it; a moon without one gets the letter whose moons are nearest it in scrap for the day (<see cref="Ease"/>, compared as
        /// log(1 + Ease) against the median of each letter's lettered moons, game's and modded alike).
        /// Spread (her answer 2026-12-12, D23 night): the game's moons keep theirs; every modded moon is ranked by Ease and given
        /// D, C, B, A, S in equal shares, its own letter only breaking ties.
        /// Both skip LethalLevelLoader's own reassignment (AssignCalculatedRiskLevels, see <see cref="SkipLll"/>), which scores moons by their
        /// monster lists and so would be circular. Keep = each moon's letter as it loads (LethalLevelLoader's if it changed it).
        /// Then Spawning/MoonLetterOverrides pins moons by name, and any moon still with no letter gets the lowest letter in use.</summary>
        internal static void LabelMoons(StartOfRound sor)
        {
            var fighting = sor.levels.Where(x => x != null && x.spawnEnemiesAndScrap).ToList();
            string rule = Rule;
            LetterSource.Clear();
            if (rule != "Keep")
            {
                // start from each moon's letter as it first loaded, so a second lobby doesn't rank by our own letters
                foreach (var l in fighting) { if (!Original.TryGetValue(l, out var o)) Original[l] = o = l.riskLevel ?? ""; l.riskLevel = o; }
                var modded = fighting.Where(l => !VanillaMoons.Contains(Bare(l.PlanetName))).ToList();
                foreach (var l in fighting.Except(modded)) LetterSource[l] = "the game's own";
                if (rule == "Even")
                {
                    // her ask 2026-12-20: "ignore the provided difficulty tier of modded moons, and rebalance the scheme so there's about
                    // an equal number of moons in every category". The game's moons keep theirs; the modded ones (ranked by Ease as in
                    // Spread) fill the letters so each letter ends up with as near the same number of moons, all moons counted.
                    var count = new int[Letters.Length];
                    foreach (var l in fighting.Except(modded)) { int t = OwnTierOf(Original[l]); if (t >= 0) count[Math.Min(t, Letters.Length - 1)]++; }
                    var add = new int[Letters.Length];
                    for (int n = 0; n < modded.Count; n++)
                    {
                        int best = 0;
                        for (int i = 1; i < Letters.Length; i++) if (count[i] + add[i] < count[best] + add[best]) best = i;
                        add[best]++;
                    }
                    var ranked = modded.OrderBy(Ease).ThenBy(l => { int t = OwnTierOf(Original[l]); return t < 0 ? 99 : t; }).ThenBy(l => l.PlanetName).ToList();
                    int at = 0;
                    for (int i = 0; i < Letters.Length; i++)
                        for (int n = 0; n < add[i]; n++, at++)
                        {
                            var l = ranked[at];
                            l.riskLevel = Letters[i];
                            LetterSource[l] = $"even split by scrap {Ease(l):0}, its own letter {(Original[l].Trim().Length > 0 ? Original[l].Trim() : "none")}";
                        }
                    Plugin.Log.LogInfo("Moon letters, even split: " + string.Join(", ", Enumerable.Range(0, Letters.Length).Select(i => $"{Letters[i]} {count[i] + add[i]} ({count[i]} the game's)")));
                }
                else if (rule == "Spread")
                {
                    var ranked = modded.OrderBy(Ease).ThenBy(l => { int t = OwnTierOf(Original[l]); return t < 0 ? 99 : t; }).ThenBy(l => l.PlanetName).ToList();
                    for (int i = 0; i < ranked.Count; i++)
                    {
                        var l = ranked[i];
                        l.riskLevel = Letters[Math.Min(Letters.Length - 1, i * Letters.Length / ranked.Count)];
                        LetterSource[l] = $"spread by scrap {Ease(l):0}, its own letter {(Original[l].Trim().Length > 0 ? Original[l].Trim() : "none")}";
                    }
                }
                else
                {
                    // the letters' scrap medians, from every moon that has a real letter of its own
                    var medians = fighting.Where(l => OwnTierOf(Original[l]) >= 0).GroupBy(l => OwnTierOf(Original[l]))
                        .ToDictionary(g => g.Key, g => { var v = g.Select(l => Mathf.Log(1f + Ease(l))).OrderBy(x => x).ToList(); return v.Count % 2 == 1 ? v[v.Count / 2] : (v[v.Count / 2 - 1] + v[v.Count / 2]) * 0.5f; });
                    int ByScrap(SelectableLevel l)
                    {
                        if (medians.Count == 0) return 0;
                        float x = Mathf.Log(1f + Ease(l));
                        return medians.OrderBy(kv => Mathf.Abs(kv.Value - x)).ThenBy(kv => kv.Key).First().Key;
                    }
                    foreach (var l in modded)
                    {
                        int own = OwnTierOf(Original[l]), guess = ByScrap(l);
                        if (own >= 0)
                            LetterSource[l] = $"its own letter{(guess != own ? $"; scrap {Ease(l):0} says {Letters[guess]}" : "")}";
                        else
                        {
                            l.riskLevel = Letters[guess];
                            LetterSource[l] = $"no letter of its own ({(Original[l].Trim().Length > 0 ? Original[l].Trim() : "none")}): scrap {Ease(l):0} is nearest the {Letters[guess]} moons";
                        }
                    }
                }
            }
            foreach (var kv in Names.Split(Plugin.MoonLetterOverrides.Value))
            {
                int eq = kv.IndexOf('=');
                if (eq <= 0) continue;
                string name = kv.Substring(0, eq).Trim(), letter = kv.Substring(eq + 1).Trim().ToUpperInvariant();
                var l = fighting.FirstOrDefault(x => string.Equals(Bare(x.PlanetName), Bare(name), StringComparison.OrdinalIgnoreCase) || string.Equals(x.PlanetName, name, StringComparison.OrdinalIgnoreCase));
                if (l == null || OwnTierOf(letter) < 0) { Plugin.Log.LogWarning($"MoonLetterOverrides: \"{kv}\" doesn't name a moon here and a letter D, C, B, A or S (S+ and S++ allowed)."); continue; }
                l.riskLevel = letter;
                LetterSource[l] = "MoonLetterOverrides";
            }
            var own2 = fighting.Select(OwnTier).Where(x => x >= 0).ToList();
            LowestInUse = own2.Count > 0 ? own2.Min() : 0;
            foreach (var l in fighting)
                if (OwnTier(l) < 0)
                {
                    LetterSource[l] = $"no letter ({(string.IsNullOrWhiteSpace(l.riskLevel) ? "none" : l.riskLevel.Trim())}), the lowest in use";
                    l.riskLevel = Letters[LowestInUse];
                }
                else if (!LetterSource.ContainsKey(l)) LetterSource[l] = "as it loaded";
            // the floor (the owner, 2026-12-13): "the lowest danger tier a moon can have is D. Below D, I think moons wouldn't spawn enough
            // monsters to have enough scrap to be worth playing, we risk empty moons. Any moon below a d just gets set to D-"
            Floored.Clear();
            foreach (var l in fighting)
                if (BelowD(l.riskLevel))
                {
                    LetterSource[l] = $"{LetterSource[l]}; was {l.riskLevel.Trim()} → D-";
                    l.riskLevel = "D-";
                    Floored.Add(l);
                }
            LetterTablesLogged++;
            Plugin.Log.LogInfo($"Moon letters (MoonLetterRule {rule}): " + string.Join("; ", fighting.OrderBy(OwnTier).ThenBy(l => l.PlanetName)
                .Select(l => $"{l.PlanetName} {l.riskLevel.Trim()} ({LetterSource[l]})")));
        }

        /// <summary>Each moon's letter as it first loaded, so a second lobby doesn't rank by our own letters.</summary>
        static readonly Dictionary<SelectableLevel, string> Original = new Dictionary<SelectableLevel, string>();

        /// <summary>The tier of a real risk letter, or -1: D, C, B, A with any + or - after it, S/SS/SSS with any pluses (all S), and E or F
        /// (below D, so D). "Unknown", empty and words are not letters.</summary>
        internal static int OwnTierOf(string risk)
        {
            string k = BaseLetter(risk);
            if (k == null) return -1;
            return k.StartsWith("S") ? 4 : Math.Max(0, Array.IndexOf(Letters, k));   // below D counts as D
        }

        /// <summary>A real risk letter without its pluses and minuses ("S+" → "S", "A-" → "A", "SS+" → "SS", "F" → "F"), or null.
        /// Any single letter counts; E and the letters after it (but S) are below D.</summary>
        internal static string BaseLetter(string risk)
        {
            var m = System.Text.RegularExpressions.Regex.Match((risk ?? "").Trim().ToUpperInvariant(), @"^(S{1,3}|[A-Z])[+\-]*$");
            return m.Success ? m.Groups[1].Value : null;
        }

        /// <summary>A letter below D: E, F or any later single letter (not S).</summary>
        internal static bool BelowD(string risk) { var b = BaseLetter(risk); return b != null && b.Length == 1 && b[0] > 'D' && b != "S"; }

        /// <summary>Fighting moons whose letter was below D and is now D- (the floor).</summary>
        internal static readonly HashSet<SelectableLevel> Floored = new HashSet<SelectableLevel>();

        /// <summary>LethalLevelLoader (soft) gives every modded moon a letter from its own difficulty sum each time a lobby loads, which uses
        /// the moon's monster lists. With MoonLetterRule = Authored or Spread that step is skipped, so the letters are ours alone.</summary>
        internal static void SkipLll(Harmony harmony)
        {
            var t = TypeFinder.Find("LethalLevelLoader.LevelManager");
            var m = t != null ? AccessTools.Method(t, "AssignCalculatedRiskLevels") : null;
            if (m == null) return;
            // Patched because this is where LethalLevelLoader writes its own letter on every modded moon.
            harmony.Patch(m, prefix: new HarmonyMethod(typeof(Danger), nameof(LllPrefix)));
            Plugin.Log.LogInfo("LethalLevelLoader found: its own letters for modded moons are skipped while Spawning/MoonLetterRule is Authored or Spread.");
        }

        static bool LllPrefix() => Rule == "Keep";

        /// <summary>How many times the moon-letter table and the "Monster numbers by source" line were logged (read by the Debug self-test).</summary>
        internal static int LetterTablesLogged, SourceLinesLogged;

        internal static List<Rating> Ratings = new List<Rating>();
        internal static Dictionary<EnemyType, Rating> ByType = new Dictionary<EnemyType, Rating>();
        internal static int TierCount;

        internal static readonly string[] SideNames = { "inside", "outside" };

        /// <summary>The lists of one side on a moon: inside = Enemies; outside = OutsideEnemies and DaytimeEnemies.</summary>
        internal static IEnumerable<SpawnableEnemyWithRarity> SideList(SelectableLevel l, int side) =>
            (side == 0 ? new[] { l.Enemies } : new[] { l.OutsideEnemies, l.DaytimeEnemies }).Where(x => x != null).SelectMany(x => x).Where(e => e?.enemyType != null);

        /// <summary>Rates every monster the moons know, then scores and tiers the inside and the outside monsters each on their own.</summary>
        internal static void RateAll(StartOfRound sor)
        {
            MonsterTable.Scan();   // ecstats.json files from mods that came in late
            LabelMoons(sor);
            var types = new HashSet<EnemyType>();
            foreach (var l in sor.levels)
                if (l != null) for (int side = 0; side < 2; side++) foreach (var e in SideList(l, side)) types.Add(e.enemyType);
            codeReadsNow = 0;
            var clock = System.Diagnostics.Stopwatch.StartNew();
            Ratings = types.Select(Rate).OrderBy(x => x.Name).ToList();
            ByType = Ratings.ToDictionary(x => x.Type);
            Plugin.Log.LogInfo($"Monster numbers: {Ratings.Count} monsters rated in {clock.ElapsedMilliseconds} ms; code read for {codeReadsNow} (the rest come from monsters.json or were read earlier this session).");
            SourceLinesLogged++;
            Plugin.Log.LogInfo("Monster numbers by source: " + string.Join("; ", Ratings.GroupBy(x => x.Source.Contains("hand-written") ? "hand-written (API or ecstats.json)"
                : x.Source.StartsWith("database") ? "monsters.json" : x.CanHurt && x.Damage == 0 ? "power-level guess" : "read from code")
                .Select(g => $"{g.Key} {g.Count()}" + (g.Key.StartsWith("hand") ? ": " + string.Join(", ", g.Select(x => x.Name)) : ""))));
            foreach (var r in Ratings.Where(x => x.Source.Contains("hand-written"))) Plugin.Log.LogInfo($"Monster table: {r.Name}: {r.Source}");
            foreach (var l in sor.levels)
                if (l != null)
                    for (int side = 0; side < 2; side++)
                        foreach (var e in SideList(l, side)) ByType[e.enemyType].On[side] = true;

            Harmless.Clear();
            foreach (var r in Ratings.Where(x => x.Trap)) for (int side = 0; side < 2; side++) if (r.On[side]) r.Tier[side] = Trap;
            foreach (var r in Ratings.Where(x => !x.CanHurt && !x.Trap)) { Harmless.Add(r.Type); for (int side = 0; side < 2; side++) if (r.On[side]) r.Tier[side] = F; }
            if (Ratings.Any(x => x.Trap)) Plugin.Log.LogInfo("Traps (can't move; no tier, never count): " + string.Join(", ", Ratings.Where(x => x.Trap).Select(x => x.Name)));
            var used = sor.levels.Select(MoonTier).Where(x => x >= 0).Distinct().OrderBy(x => x).ToList();
            TierCount = used.Count == 0 ? 1 : used.Count;
            // Spawning/AutoBalanceDamage lowers some one-hit monsters' damage to even out the tiers (AutoBalance.cs)
            bool balance = AutoBalance.Wanted;
            for (int side = 0; side < 2; side++) RateSide(side, used, !balance);
            if (balance)
            {
                AutoBalance.Run(used);
                for (int side = 0; side < 2; side++) RateSide(side, used, true);
                foreach (var r in Ratings.Where(x => x.BalanceNote != null)) r.How += "; " + r.BalanceNote;
            }
            else AutoBalance.Clear();
        }

        /// <summary>One side's tiered monsters: on that side, able to hurt a player, not a trap.</summary>
        internal static List<Rating> Pool(int side) => Ratings.Where(x => x.On[side] && x.CanHurt && !x.Trap).ToList();

        /// <summary>One side's monsters only: the toughest killable one, the per-power median and the tier split all come from that side.
        /// Tier F (can't hurt) and traps (can't move) stay out of all of it. notes: add the "why" notes to each monster's How (the final
        /// pass; the auto-balance tries many passes without them).</summary>
        internal static void RateSide(int side, List<int> used, bool notes = true)
        {
            var pool = Pool(side);
            var killable = pool.Where(x => x.CanDie).Select(x => x.Health).DefaultIfEmpty(10).Max();
            foreach (var r in pool.Where(x => x.Damage > 0))
            {
                float tough = r.CanDie ? r.Health : 3f * killable;
                // how fast it kills a player from full health (her catch 2026-12-12: the Jester and the Ghost Girl kill in one hit, but the old
                // damage-per-second came out low for them because their hits are 5 s apart): the first hit after 1 s, then one per cooldown
                int hits = Mathf.CeilToInt(100f / r.Hit);
                float kill = 1f + (hits - 1) * Mathf.Max(0.1f, r.Cooldown);
                r.Score[side] = Mathf.Log(1f + 100f / kill * tough);
            }
            var known = pool.Where(x => x.Damage > 0 && x.Type.PowerLevel > 0).Select(x => x.Score[side] / x.Type.PowerLevel).OrderBy(x => x).ToList();
            float perPower = known.Count > 0 ? known[known.Count / 2] : 1f;
            foreach (var r in pool.Where(x => x.Damage == 0))
            {
                r.Score[side] = Mathf.Max(0.01f, r.Type.PowerLevel) * perPower;
                string note = $"; scored from PowerLevel {r.Type.PowerLevel.ToString("0.##", CultureInfo.InvariantCulture)}";
                if (notes && !r.How.Contains(note)) r.How += note;
            }
            // hand-written scores (MonsterTable) take the place of the worked-out ones
            foreach (var r in pool.Where(x => x.HandScore >= 0f)) r.Score[side] = r.HandScore;
            // as many tiers as the moons use, each moon tier taking an equal share of this side's dangerous monsters
            var ranked = pool.OrderBy(x => x.Score[side]).ToList();
            for (int i = 0; i < ranked.Count; i++) ranked[i].Tier[side] = used.Count == 0 ? 0 : used[Math.Min(used.Count - 1, i * used.Count / ranked.Count)];
            // hand-written tiers (MonsterTable): the highest tier in use at or below the letter given, else the lowest in use
            foreach (var r in pool.Where(x => x.HandTier >= 0))
                r.Tier[side] = used.Count == 0 ? 0 : used.Where(u => u <= r.HandTier).DefaultIfEmpty(used.Min()).Max();
            // her rule (2026-12-12, D22 play night): "No one-shot creatures should be in tier D or C (nothing that deals 100 damage)"
            int b = used.Where(x => x >= 2).DefaultIfEmpty(used.Count > 0 ? used.Max() : 0).Min();
            // plus the monsters named in Spawning/OneHitMonsters: they kill from full health in a moment even with small hits
            // (her D22 play night: "I also just got one shot by a giant pair of teeth", BigMouth, 5 damage a bite)
            var named = new HashSet<string>(Names.Split(Plugin.OneHitMonsters.Value), StringComparer.OrdinalIgnoreCase);
            foreach (var r in pool.Where(x => (x.OneHit || named.Contains(x.Name)) && x.Tier[side] < b))
            {
                r.Tier[side] = b;
                if (notes && !r.How.Contains("one hit")) r.How += named.Contains(r.Name) && !r.OneHit
                    ? "; listed in OneHitMonsters, so tier B or higher" : "; kills in one hit, so tier B or higher";
            }
        }

        internal static string Report(StartOfRound sor)
        {
            var sb = new StringBuilder();
            var inv = CultureInfo.InvariantCulture;
            sb.AppendLine($"Extermination Crew: monster danger scores and tiers ({DateTime.Now:yyyy-MM-dd HH:mm})");
            sb.AppendLine("Score = ln(1 + 100 / seconds to kill a player from 100 health x hits to kill it with a shovel). The first hit lands after 1 s, then one per cooldown; an instant kill counts as 100 damage. Tier F = can't hurt a player, left out of the math. Trap = can't move at all: not a monster, no tier, never counts.");
            sb.AppendLine($"Moon tiers in use: {string.Join(", ", sor.levels.Select(MoonTier).Where(x => x >= 0).Distinct().OrderBy(x => x).Select(x => Letters[x]))}");
            if (AutoBalance.Wanted)
                sb.AppendLine($"Auto-balanced damage (Spawning/AutoBalanceDamage): {(AutoBalance.Table.Count == 0 ? "no monster changed" : string.Join("; ", Ratings.Where(r => r.Balanced > 0).Select(r => r.Name + ": " + r.BalanceNote)))}. Tier counts: {string.Join("; ", AutoBalance.Summary)}.");
            sb.AppendLine();
            for (int side = 0; side < 2; side++)
            {
                sb.AppendLine($"{(side == 0 ? "INSIDE" : "OUTSIDE (outside and daytime lists)")} monsters, tiered on their own");
                sb.AppendLine("Tier | Score | Monster | Health | Damage | Every (s) | Speed | Mod | Version | How it was read | Numbers from");
                foreach (var r in Ratings.Where(x => x.On[side]).OrderBy(x => x.Tier[side]).ThenBy(x => x.Score[side]))
                    sb.AppendLine($"{Letter(r.Tier[side])} | {r.Score[side].ToString("0.00", inv)} | {r.Name} | {(r.CanDie ? r.Health.ToString(inv) : "can't die")}{(r.FromEcda ? " (ECDA)" : "")} | {(r.Damage > 0 ? r.Hit.ToString(inv) + (r.Balanced > 0 ? $" (auto-balanced, was {(r.Kills ? "kill " : "")}{r.Damage.ToString(inv)})" : "") : "-")} | {r.Cooldown.ToString("0.##", inv)} | {(r.Speed > 0 ? r.Speed.ToString("0.#", inv) : "-")} | {r.Mod} | {r.ModVersion} | {r.How} | {r.Source}");
                sb.AppendLine();
            }
            sb.AppendLine("Moon | Risk | Tier | Inside monsters above its tier | Outside monsters above its tier (would not spawn there; tier F always can)");
            foreach (var l in sor.levels.Where(x => x != null))
            {
                int mt = MoonTier(l);
                if (mt < 0) continue;
                var cols = new string[2];
                for (int side = 0; side < 2; side++)
                    cols[side] = string.Join(", ", SideList(l, side).Where(e => e.rarity > 0).Select(e => ByType.TryGetValue(e.enemyType, out var r) ? r : null)
                        .Where(r => r != null && r.Tier[side] > mt).Select(r => r.Name).Distinct().OrderBy(x => x));
                sb.AppendLine($"{l.PlanetName} | {l.riskLevel} | {Letters[mt]} | {cols[0]} | {cols[1]}");
            }
            return sb.ToString();
        }

        // Patched last because every mod has added its monsters and moons by the end of StartOfRound.Start: they are rated here.
        [HarmonyPatch(typeof(StartOfRound), nameof(StartOfRound.Start)), HarmonyPostfix, HarmonyPriority(Priority.Last)]
        static void AtLobbyStart(StartOfRound __instance)
        {
            try
            {
                RateAll(__instance);
                string file = Path.Combine(Paths.BepInExRootPath, "ExterminationCrew-monster-tiers.txt");
                File.WriteAllText(file, Report(__instance));
                MonsterDatabase.Export(Ratings);
                Plugin.Log.LogInfo($"Monster tiers: {Ratings.Count} monsters in {TierCount} tiers; the table is in BepInEx/{Path.GetFileName(file)}");
            }
            catch (Exception x) { Plugin.Log.LogError("Couldn't work out the monster tiers: " + x); }
        }
    }
}
