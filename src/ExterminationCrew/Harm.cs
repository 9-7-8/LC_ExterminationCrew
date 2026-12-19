using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using GameNetcodeStuff;
using HarmonyLib;

namespace ExterminationCrew
{
    /// <summary>Can this kind of monster hurt a player? Her rule: monsters that can't deal damage never count. Nothing marks
    /// that in the game, so this reads the monster's own code once per kind: any call that damages or kills a player
    /// (<see cref="PlayerControllerB"/>'s Damage…/Kill… methods) or sets off an explosion. It looks in the monster's
    /// class, the classes it inherits from up to <see cref="EnemyAI"/>, their nested classes (coroutines, lambdas), and
    /// for a modded monster the helper methods it calls in its own mod, two calls deep.
    /// The verdicts are kept in BepInEx/cache/ExterminationCrew-harm.txt (0.4.34): reading 160 monsters' code took about 10 s of the
    /// freeze while hosting, every session. A verdict is used again only for the very same builds of the monster's mod, the mods its
    /// class inherits from, the game and this mod.</summary>
    internal static class Harm
    {
        static readonly Dictionary<Type, bool> known = new Dictionary<Type, bool>();
        const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

        public static bool CanHurt(EnemyAI e)
        {
            var t = e.GetType();
            if (known.TryGetValue(t, out bool yes)) return yes;
            string key = Key(t);
            if (key != null && Saved.TryGetValue(key, out yes)) { known[t] = yes; return yes; }
            try { yes = Scan(t, out string why); Save(key, yes); Plugin.Log.LogInfo($"{e.enemyType?.enemyName} ({t.Name}): {(yes ? "can hurt players (" + why + ")" : "can't hurt players, so it never counts")}"); }
            catch (Exception x) { yes = true; Plugin.Log.LogWarning($"Couldn't read {t.Name}'s code ({x.Message}); it counts as able to hurt players"); }
            known[t] = yes;
            return yes;
        }

        static string CacheFile => Path.Combine(BepInEx.Paths.CachePath, "ExterminationCrew-harm.txt");
        static Dictionary<string, bool> saved;
        static Dictionary<string, bool> Saved
        {
            get
            {
                if (saved != null) return saved;
                saved = new Dictionary<string, bool>();
                try
                {
                    if (File.Exists(CacheFile))
                        foreach (var line in File.ReadAllLines(CacheFile))
                            if (line.Length > 2 && line[1] == ' ' && (line[0] == '1' || line[0] == '0')) saved[line.Substring(2)] = line[0] == '1';
                    if (saved.Count > 5000) { File.Delete(CacheFile); saved.Clear(); }   // years of old versions
                    if (saved.Count > 0) Plugin.Log.LogInfo($"Which monsters can hurt players: {saved.Count} answers remembered from earlier sessions (BepInEx/cache).");
                }
                catch (Exception x) { Plugin.Log.LogWarning("The remembered answers couldn't be read, so every monster's code is read again: " + x.Message); }
                return saved;
            }
        }

        /// <summary>The class and the builds its verdict rests on, or null when they can't be told (then it isn't kept).</summary>
        static string Key(Type t)
        {
            try
            {
                var builds = new List<string>();
                for (var c = t; c != null && c != typeof(EnemyAI); c = c.BaseType) builds.Add(c.Assembly.ManifestModule.ModuleVersionId.ToString("N"));
                builds.Add(typeof(EnemyAI).Assembly.ManifestModule.ModuleVersionId.ToString("N"));
                builds.Add(typeof(Harm).Assembly.ManifestModule.ModuleVersionId.ToString("N"));
                return t.FullName + "|" + string.Join("|", builds.Distinct());
            }
            catch { return null; }
        }

        static void Save(string key, bool yes)
        {
            if (key == null) return;
            Saved[key] = yes;
            try { Directory.CreateDirectory(BepInEx.Paths.CachePath); File.AppendAllText(CacheFile, (yes ? "1 " : "0 ") + key + "\n"); }
            catch { /* only a cache: next session reads the code again */ }
        }

        static bool Hurts(MethodBase m)
        {
            var d = m.DeclaringType;
            if (d == null) return false;
            if (d == typeof(PlayerControllerB) || d.IsSubclassOf(typeof(PlayerControllerB)))
                return m.Name.Contains("Damage") || m.Name.StartsWith("KillPlayer");
            return m.Name == "SpawnExplosion" || m.Name == "CreateExplosion";
        }

        static bool Scan(Type t, out string why)
        {
            why = "";
            var game = typeof(EnemyAI).Assembly;
            var todo = new Queue<(MethodBase m, int depth)>();
            for (var c = t; c != null && c != typeof(EnemyAI); c = c.BaseType)
                foreach (var k in new[] { c }.Concat(Nested(c)))
                    foreach (var m in k.GetMethods(All).Cast<MethodBase>().Concat(k.GetConstructors(All)))
                        todo.Enqueue((m, 0));
            var seen = new HashSet<MethodBase>();
            while (todo.Count > 0)
            {
                var (m, depth) = todo.Dequeue();
                if (!seen.Add(m) || m.IsAbstract || m.GetMethodBody() == null) continue;
                List<KeyValuePair<System.Reflection.Emit.OpCode, object>> body;
                try { body = PatchProcessor.ReadMethodBody(m).ToList(); }
                catch { continue; }
                foreach (var op in body)
                {
                    if (!(op.Value is MethodBase callee)) continue;
                    if (Hurts(callee)) { why = $"{m.DeclaringType?.Name}.{m.Name} calls {callee.DeclaringType?.Name}.{callee.Name}"; return true; }
                    // a modded monster's helpers in its own mod (never the game's or other mods' code)
                    if (depth < 2 && callee.DeclaringType != null && callee.DeclaringType.Assembly == t.Assembly && t.Assembly != game)
                        todo.Enqueue((callee, depth + 1));
                }
            }
            return false;
        }

        static IEnumerable<Type> Nested(Type t)
        {
            foreach (var n in t.GetNestedTypes(All))
            {
                yield return n;
                foreach (var nn in Nested(n)) yield return nn;
            }
        }
    }
}
