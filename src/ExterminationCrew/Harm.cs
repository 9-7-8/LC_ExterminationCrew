using System;
using System.Collections.Generic;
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
    /// for a modded monster the helper methods it calls in its own mod, two calls deep.</summary>
    internal static class Harm
    {
        static readonly Dictionary<Type, bool> known = new Dictionary<Type, bool>();
        const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

        public static bool CanHurt(EnemyAI e)
        {
            var t = e.GetType();
            if (known.TryGetValue(t, out bool yes)) return yes;
            try { yes = Scan(t, out string why); Plugin.Log.LogInfo($"{e.enemyType?.enemyName} ({t.Name}): {(yes ? "can hurt players (" + why + ")" : "can't hurt players, so it never counts")}"); }
            catch (Exception x) { yes = true; Plugin.Log.LogWarning($"Couldn't read {t.Name}'s code ({x.Message}); it counts as able to hurt players"); }
            known[t] = yes;
            return yes;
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
