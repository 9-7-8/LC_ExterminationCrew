using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace ExterminationCrew
{
    /// <summary>Monster Pheromones and Ship Pheromones. While any are out, a monster that has no player to chase (no target, and
    /// nobody in its sight) walks to the nearest pheromones on its side of the facility walls, from any distance, at its own wandering
    /// pace; a player it sees always comes first (its own code decides what to do about them). Ship Pheromones draw outside monsters to
    /// the ship and inside ones to the main entrance.
    ///
    /// How: each monster's own AI step (its most-derived <c>DoAIInterval</c>, patched once per kind when pheromones first come out) only
    /// puts the monster in a queue; <see cref="Tick"/> gives at most OrdersPerFrame of them their destination each frame. A monster's AI
    /// runs on the game that owns it, so this runs on every game for the monsters it owns. Each order looks at the players (for sight)
    /// and the few pheromone spots, never at other monsters: no work grows with monsters times monsters.</summary>
    internal static class Lure
    {
        // the pheromones out now (the host's list, sent to everyone with Gear's state)
        static readonly List<GrabbableObject> items = new List<GrabbableObject>();
        static float shipUntil = -1f;   // Time.time; float.MaxValue = the rest of the day
        internal static bool ShipOn => shipUntil > Time.time;
        internal static bool Any => items.Count > 0 || ShipOn;
        internal static IEnumerable<GrabbableObject> Items => items.Where(i => i != null);
        internal static bool Has(GrabbableObject g) => g != null && items.Contains(g);
        internal static float ShipLeft => ShipOn ? (shipUntil == float.MaxValue ? -1f : shipUntil - Time.time) : 0f;

        // ---------------- host ----------------
        internal static void Release(PheromoneBottle b)
        {
            if (b == null || b.Spent || items.Contains(b)) return;
            b.Spent = true;
            items.Add(b);
            Plugin.Log.LogInfo($"Pheromones released at {b.transform.position} ({(Inside(b) ? "inside" : "outside")}); they last the rest of the day");
            Api.RaisePheromones(b, false);
            Gear.Changed();
        }

        internal static void ShipRelease(float seconds)
        {
            shipUntil = seconds <= 0f ? float.MaxValue : Mathf.Max(shipUntil, Time.time + seconds);
            Plugin.Log.LogInfo($"Ship Pheromones: monsters are drawn to the ship (outside) and the main entrance (inside) {(seconds <= 0f ? "for the rest of the day" : $"for {seconds:0} s")}");
            Api.RaisePheromones(null, true);
        }

        // ---------------- everyone: the state ----------------
        internal static void Set(List<GrabbableObject> now, float shipLeft)
        {
            items.Clear(); items.AddRange(now.Where(i => i != null));
            foreach (var i in items) if (i is PheromoneBottle p) p.Spent = true;
            shipUntil = shipLeft < 0f ? float.MaxValue : shipLeft > 0f ? Time.time + shipLeft : -1f;
        }

        internal static void DayOver() { items.Clear(); shipUntil = -1f; queue.Clear(); queued.Clear(); }

        // ---------------- the monsters' own step ----------------
        static readonly Dictionary<Type, MethodBase> step = new Dictionary<Type, MethodBase>();
        static readonly HashSet<MethodBase> patched = new HashSet<MethodBase>();
        static readonly Queue<EnemyAI> queue = new Queue<EnemyAI>();
        static readonly HashSet<EnemyAI> queued = new HashSet<EnemyAI>();

        static MethodBase Step(Type t)
        {
            if (!step.TryGetValue(t, out var m)) step[t] = m = AccessTools.Method(t, nameof(EnemyAI.DoAIInterval));
            return m;
        }

        static void Patch(EnemyAI e)
        {
            var m = Step(e.GetType());
            if (m == null || patched.Contains(m)) return;
            patched.Add(m);
            // Patched (once per monster class) because the lure has to steer after the monster's own AI step has set its destination.
            try { Plugin.Harmony.Patch(m, postfix: new HarmonyMethod(typeof(Lure), nameof(After)) { priority = Priority.Last }); }
            catch (Exception x) { Plugin.Log.LogWarning($"Pheromones: couldn't follow {e.GetType().Name}'s AI: {x.Message}"); }
        }

        static void After(EnemyAI __instance, MethodBase __originalMethod)
        {
            if (!Any || __instance == null || queued.Contains(__instance)) return;
            // the base EnemyAI step also runs (first) inside every override: act only after the monster's own last word
            if (Step(__instance.GetType()) != __originalMethod) return;
            if (!Wants(__instance)) return;
            queued.Add(__instance); queue.Enqueue(__instance);
        }

        /// <summary>Free to be drawn: alive, ours to move, on a nav mesh, chasing nobody.</summary>
        static bool Wants(EnemyAI e) =>
            e != null && !e.isEnemyDead && e.IsOwner && e.agent != null && e.agent.enabled && e.agent.isOnNavMesh && !e.inSpecialAnimation
            && e.stunNormalizedTimer <= 0f && e.targetPlayer == null && !e.movingTowardsTargetPlayer && !Traps.Is(e) && !MaskedPrey.Hunting(e);

        static float nextLook;
        static readonly List<(Vector3 at, bool inside)> spots = new List<(Vector3, bool)>();

        /// <summary>Every frame (Ticker).</summary>
        internal static void Tick()
        {
            if (!Any) { if (queue.Count > 0) { queue.Clear(); queued.Clear(); } return; }
            if (Time.time >= nextLook)
            {
                nextLook = Time.time + 1f;
                Spots();
                var rm = RoundManager.Instance;
                if (rm != null) foreach (var e in rm.SpawnedEnemies) if (e != null && !e.isEnemyDead) Patch(e);
            }
            int n = Mathf.Max(1, HostRules.Value(Gear.OrdersPerFrame));
            while (n-- > 0 && queue.Count > 0)
            {
                var e = queue.Dequeue(); queued.Remove(e);
                try { Order(e); } catch (Exception x) { Plugin.Log.LogDebug($"Pheromones: {e?.enemyType?.enemyName}: {x.Message}"); }
            }
        }

        static bool Inside(GrabbableObject g) => g.isHeld && g.playerHeldBy != null ? g.playerHeldBy.isInsideFactory : g.isInFactory;

        /// <summary>Where the pheromones are, on the nav mesh, once a second.</summary>
        static void Spots()
        {
            spots.Clear();
            var rm = RoundManager.Instance;
            if (rm == null) return;
            foreach (var g in items) if (g != null) spots.Add((rm.GetNavMeshPosition(g.transform.position, default, 5f), Inside(g)));
            if (ShipOn && StartOfRound.Instance != null)
            {
                var ship = StartOfRound.Instance.shipDoorNode != null ? StartOfRound.Instance.shipDoorNode.position : StartOfRound.Instance.elevatorTransform.position;
                spots.Add((rm.GetNavMeshPosition(ship, default, 10f), false));
                var door = RoundManager.FindMainEntrancePosition(true, false);
                if (door != Vector3.zero) spots.Add((rm.GetNavMeshPosition(door, default, 5f), true));
            }
        }

        static void Order(EnemyAI e)
        {
            if (!Wants(e)) return;
            bool inside = !e.isOutside;
            Vector3 best = Vector3.zero; float bestD = float.MaxValue;
            foreach (var (at, side) in spots)
            {
                if (side != inside) continue;
                float d = (at - e.transform.position).sqrMagnitude;
                if (d < bestD) { bestD = d; best = at; }
            }
            if (bestD == float.MaxValue || bestD < 2.5f * 2.5f) return;   // nothing on its side, or it's there
            if (e.CheckLineOfSightForPlayer(60f, 30, 2) != null) return;    // a player first, always
            if (e.currentSearch != null && e.currentSearch.inProgress) e.StopSearch(e.currentSearch, false);
            e.SetDestinationToPosition(best, false);
        }
    }
}
