using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using UnityEngine;

namespace ExterminationCrew
{
    /// <summary>0.4.43: monsters that hunt players hunt the Masked too. The owner's words (2026-12-23): "as part of EC, all monsters which
    /// target players should target masked".
    ///
    /// Why not through the game's player helpers: TargetClosestPlayer, CheckLineOfSightForPlayer, GetClosestPlayer and the rest return a
    /// PlayerControllerB, and a Masked is an EnemyAI, so no monster's own player code can be handed one without making the Masked a
    /// player for everything else (quota, deaths, players alive, our own player logic). So the Masked stays a monster everywhere, and the
    /// host adds one shared hunt beside each monster's own AI:
    /// - Every 0.5 s, for each of the host's monsters that hunts players (not a trap, not harmless, not a Masked, not still by design as
    ///   in <see cref="Unstick.StillByDesign"/>, not one that already fights other monsters its own way) and is chasing no player: a
    ///   live Masked on its side of the walls, within SightMetres and in its sight (its own CheckLineOfSightForPosition, 120 degrees,
    ///   close by always seen), becomes its prey, unless a player is in its sight within PlayerFirstMetres.
    /// - Stable: it keeps that prey until the prey dies, is out of sight for 5 s, or is 30 m away; it never switches to another Masked
    ///   while it has one. A player always wins: the moment the monster's own AI has a player (targetPlayer, or moving at one), or a
    ///   player comes into its sight within PlayerFirstMetres, the hunt ends at once.
    /// - The chase is a <see cref="Hold"/> on the prey's spot, refreshed each check (its own speed, its own animations).
    /// - The hit: within reach (1.2 m plus both agents' radii, on the same floor), every HitSeconds, the prey takes HitDamage through
    ///   the game's enemy hit (EnemyAI.HitEnemyOnLocalClient, no player, synced to everyone). The Masked dies the usual way; its kill
    ///   counts toward the full clear as any monster's does (a monster's kill).
    /// Left to themselves (they already fight other monsters, Masked included, through the game's threat code or their own): Baboon
    /// hawks, Old Birds, Giant Sapsuckers, SCP-682.</summary>
    internal static class MaskedPrey
    {
        const string S = "Masked prey";
        internal static ConfigEntry<bool> On;
        internal static ConfigEntry<float> SightMetres, PlayerFirstMetres, HitSeconds;
        internal static ConfigEntry<int> HitDamage;
        internal static readonly string[] LiveKeys = { S + "/MonstersHuntMasked", S + "/SightMetres", S + "/PlayerFirstMetres", S + "/HitDamage", S + "/HitSeconds" };

        static readonly HashSet<string> OwnFighters = new HashSet<string> { "BaboonBirdAI", "RadMechAI", "GiantKiwiAI", "SCP682AI", "SandWormAI", "DressGirlAI" };

        internal static void Bind(ConfigFile c)
        {
            On = c.Bind(S, "MonstersHuntMasked", true,
                "Monsters that hunt players also hunt the Masked: one that sees a Masked and has no player to chase walks to it and hits it (it takes damage as from any monster, and dies the usual way). A player in sight always comes first. The Masked still counts as a monster for everything else. Only the host's setting counts.");
            SightMetres = c.Bind(S, "SightMetres", 20f, new ConfigDescription("How far a monster sees a Masked to hunt it.", new AcceptableValueRange<float>(5f, 60f)));
            PlayerFirstMetres = c.Bind(S, "PlayerFirstMetres", 12f, new ConfigDescription("A player in the monster's sight this close stops (or prevents) its hunt for a Masked.", new AcceptableValueRange<float>(0f, 60f)));
            HitDamage = c.Bind(S, "HitDamage", 1, new ConfigDescription("Damage a monster does to the Masked it caught per hit (a Masked has 4 health).", new AcceptableValueRange<int>(1, 10)));
            HitSeconds = c.Bind(S, "HitSeconds", 1f, new ConfigDescription("Seconds between a monster's hits on the Masked it caught.", new AcceptableValueRange<float>(0.3f, 5f)));
        }

        class Hunt { public MaskedPlayerEnemy prey; public float lastSeen, nextHit; }
        static readonly Dictionary<EnemyAI, Hunt> hunts = new Dictionary<EnemyAI, Hunt>();
        static readonly List<MaskedPlayerEnemy> masked = new List<MaskedPlayerEnemy>();
        static readonly List<EnemyAI> drop = new List<EnemyAI>();
        static float next;

        internal static bool Hunting(EnemyAI e) => e != null && hunts.ContainsKey(e);

        /// <summary>The Masked this monster hunts now, or null (host).</summary>
        internal static MaskedPlayerEnemy PreyOf(EnemyAI e) => e != null && hunts.TryGetValue(e, out var h) ? h.prey : null;

        /// <summary>0.4.44: stop this monster's hunt (it was vomited on).</summary>
        internal static void Forget(EnemyAI e) { if (e != null && hunts.ContainsKey(e)) End(e); }

        static bool Active => On != null && HostRules.Value(On) && Plugin.On && ExterminationCrew.Hunt.IsServer;

        /// <summary>Every frame (Ticker).</summary>
        internal static void Tick()
        {
            var sor = StartOfRound.Instance;
            if (sor == null || sor.inShipPhase || RoundManager.Instance == null || !Active) { if (hunts.Count > 0) StopAll(); return; }
            if (Time.time < next) return;
            next = Time.time + 0.5f;
            try { Check(); } catch (Exception x) { Plugin.Log.LogDebug("Masked prey: " + x.Message); }
        }

        static void StopAll() { foreach (var e in hunts.Keys) Hold.Clear(e); hunts.Clear(); }

        static void Check()
        {
            masked.Clear();
            foreach (var e in RoundManager.Instance.SpawnedEnemies) if (e is MaskedPlayerEnemy m && !m.isEnemyDead) masked.Add(m);
            drop.Clear();
            foreach (var kv in hunts) if (kv.Key == null || kv.Key.isEnemyDead || !kv.Key.IsOwner) drop.Add(kv.Key);
            foreach (var e in drop) End(e);
            if (masked.Count == 0) { if (hunts.Count > 0) StopAll(); return; }
            float sight = HostRules.Value(SightMetres), first = HostRules.Value(PlayerFirstMetres);
            foreach (var e in RoundManager.Instance.SpawnedEnemies)
            {
                if (e == null || e.isEnemyDead || !e.IsOwner || e is MaskedPlayerEnemy) continue;
                hunts.TryGetValue(e, out var h);
                if (!Hunter(e) || e.targetPlayer != null || e.movingTowardsTargetPlayer || (first > 0f && e.CheckLineOfSightForPlayer(120f, Mathf.CeilToInt(first), 2) != null))
                { if (h != null) End(e); continue; }
                if (h != null)
                {
                    var p = h.prey;
                    if (p == null || p.isEnemyDead || MaskedVomit.Fled(e, p) || p.isOutside != e.isOutside || (p.transform.position - e.transform.position).sqrMagnitude > 30f * 30f) { End(e); continue; }
                    if (Sees(e, p, 30f)) h.lastSeen = Time.time;
                    else if (Time.time - h.lastSeen > 5f) { End(e); continue; }
                    Chase(e, h);
                    continue;
                }
                MaskedPlayerEnemy best = null; float bd = sight * sight;
                foreach (var m in masked)
                {
                    if (m.isOutside != e.isOutside || MaskedVomit.Fled(e, m)) continue;   // 0.4.44: never a Masked it fled from
                    float d = (m.transform.position - e.transform.position).sqrMagnitude;
                    if (d < bd && Sees(e, m, sight)) { bd = d; best = m; }
                }
                if (best == null) continue;
                hunts[e] = h = new Hunt { prey = best, lastSeen = Time.time, nextHit = Time.time + 0.5f };
                Plugin.Log.LogDebug($"Masked prey: {Names.Describe(e)} hunts a Masked {Mathf.Sqrt(bd):0} m away");
                Chase(e, h);
            }
        }

        static void End(EnemyAI e) { if (e != null) Hold.Clear(e); hunts.Remove(e); }

        /// <summary>Hunts players, ours to move, walking.</summary>
        static bool Hunter(EnemyAI e)
        {
            var a = e.agent;
            if (a == null || !a.enabled || !a.isOnNavMesh || e.inSpecialAnimation || e.inSpecialAnimationWithPlayer != null || e.stunNormalizedTimer > 0f) return false;
            if (OwnFighters.Contains(e.GetType().Name) || Traps.Is(e) || Bodies.Harmless(e)) return false;
            return !Unstick.StillByDesign(e);
        }

        static bool Sees(EnemyAI e, EnemyAI m, float range) =>
            e.CheckLineOfSightForPosition(m.transform.position + Vector3.up * 1.2f, 120f, Mathf.CeilToInt(range), 3f);

        static void Chase(EnemyAI e, Hunt h)
        {
            var p = h.prey;
            var at = p.transform.position;
            var rm = RoundManager.Instance;
            Hold.Set(e, rm.GetNavMeshPosition(at, default, 3f), 1.2f);
            var d = at - e.transform.position;
            float reach = 1.2f + (e.agent != null ? e.agent.radius : 0.5f) + (p.agent != null ? p.agent.radius : 0.5f);
            if (Mathf.Abs(d.y) > 2f || new Vector2(d.x, d.z).sqrMagnitude > reach * reach || Time.time < h.nextHit) return;
            h.nextHit = Time.time + HostRules.Value(HitSeconds);
            p.HitEnemyOnLocalClient(Mathf.Max(1, HostRules.Value(HitDamage)), d.normalized, null, true, -1);
            if (p.isEnemyDead || p.enemyHP <= 0) Plugin.Log.LogDebug($"Masked prey: {Names.Describe(e)} killed a Masked");
        }
    }
}
