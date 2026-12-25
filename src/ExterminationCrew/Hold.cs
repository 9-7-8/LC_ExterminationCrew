using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace ExterminationCrew
{
    /// <summary>Holds a monster's destination for a short while (the stuck-monster nudge, and a monster hunting a masked). Many AIs
    /// set a destination of their own every AI tick (SCP-939 resends its noise spot every 0.2 s), so while a hold lasts:
    /// - a postfix on the monster's most-derived DoAIInterval (patched once per kind) stops its search and sets the held spot again;
    /// - a prefix on EnemyAI.SetDestinationToPosition answers "done" to every other call for that monster, so its own code can't take the
    ///   spot back mid-hold.
    /// A monster that has a player to chase (targetPlayer, or moving at one) is never held: the hold ends at once. Host's own monsters only.</summary>
    internal static class Hold
    {
        class H { public Vector3 goal; public float until; }
        static readonly Dictionary<EnemyAI, H> held = new Dictionary<EnemyAI, H>();
        static readonly Dictionary<Type, MethodBase> step = new Dictionary<Type, MethodBase>();
        static readonly HashSet<MethodBase> patched = new HashSet<MethodBase>();
        static bool ours, prefixOn;

        internal static bool Has(EnemyAI e) => e != null && held.TryGetValue(e, out var h) && Time.time < h.until;

        /// <summary>Hold <paramref name="e"/> on its way to <paramref name="goal"/> for <paramref name="seconds"/> (again: moves the spot and the end).</summary>
        internal static void Set(EnemyAI e, Vector3 goal, float seconds)
        {
            if (e == null) return;
            Patch(e);
            if (!held.TryGetValue(e, out var h)) held[e] = h = new H();
            h.goal = goal; h.until = Time.time + seconds;
            Go(e, h);
        }

        internal static void Clear(EnemyAI e)
        {
            if (e == null || !held.TryGetValue(e, out var h)) return;
            held.Remove(e);
            if (e.moveTowardsDestination && (e.destination - h.goal).sqrMagnitude < 0.01f) e.moveTowardsDestination = false;   // its own AI picks its next spot
        }

        internal static void ClearAll() => held.Clear();

        static bool Chasing(EnemyAI e) => e.targetPlayer != null || e.movingTowardsTargetPlayer;

        static void Go(EnemyAI e, H h)
        {
            if (e.currentSearch != null && e.currentSearch.inProgress) e.StopSearch(e.currentSearch, false);
            ours = true;
            try { e.SetDestinationToPosition(h.goal, false); } finally { ours = false; }
        }

        static MethodBase Step(Type ty)
        {
            if (!step.TryGetValue(ty, out var m)) step[ty] = m = AccessTools.Method(ty, nameof(EnemyAI.DoAIInterval));
            return m;
        }

        static void Patch(EnemyAI e)
        {
            if (!prefixOn)
            {
                prefixOn = true;
                // Patched (once, when the first hold is asked for) because a monster's AI sets its destination through here many times a second: while held, those calls are refused.
                try { Plugin.Harmony.Patch(AccessTools.Method(typeof(EnemyAI), nameof(EnemyAI.SetDestinationToPosition)), prefix: new HarmonyMethod(typeof(Hold), nameof(Before)) { priority = Priority.First }); }
                catch (Exception x) { Plugin.Log.LogWarning("Monster holds: couldn't watch SetDestinationToPosition: " + x.Message); }
            }
            var m = Step(e.GetType());
            if (m == null || patched.Contains(m)) return;
            patched.Add(m);
            // Patched (once per monster class) because some AIs set the agent's destination directly in their own AI step: the held one is put back after it.
            try { Plugin.Harmony.Patch(m, postfix: new HarmonyMethod(typeof(Hold), nameof(After)) { priority = Priority.Last }); }
            catch (Exception x) { Plugin.Log.LogWarning($"Monster holds: couldn't follow {e.GetType().Name}'s AI: {x.Message}"); }
        }

        static bool Before(EnemyAI __instance, ref bool __result)
        {
            if (ours || held.Count == 0 || __instance == null || !held.TryGetValue(__instance, out var h)) return true;
            if (Time.time >= h.until || Chasing(__instance)) { held.Remove(__instance); return true; }
            __result = true;   // "done": the held spot stays
            return false;
        }

        static void After(EnemyAI __instance, MethodBase __originalMethod)
        {
            if (held.Count == 0 || __instance == null || !held.TryGetValue(__instance, out var h)) return;
            if (Step(__instance.GetType()) != __originalMethod) return;   // the base step inside an override: wait for the monster's last word
            if (Time.time >= h.until || Chasing(__instance) || __instance.isEnemyDead) { Clear(__instance); return; }
            try { Go(__instance, h); } catch (Exception x) { Plugin.Log.LogDebug($"Monster holds: {Names.Describe(__instance)}: {x.Message}"); }
        }
    }
}
