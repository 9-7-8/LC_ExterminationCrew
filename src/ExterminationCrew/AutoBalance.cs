using System;
using System.Collections.Generic;
using System.Linq;
using BepInEx.Configuration;
using GameNetcodeStuff;
using HarmonyLib;
using Unity.Collections;
using Unity.Netcode;

namespace ExterminationCrew
{
    /// <summary>Auto-balanced damage (the owner's ask 2026-12-20: "an auto-balance setting to monsters as well, which dynamically
    /// changes the attack damage (and only that) of monsters to try to have a more even spread of monsters across all tiers").
    ///
    /// Why only lowering: each side's tiers are an even split of its monsters by score (<see cref="Danger.RateSide"/>), so every tier
    /// starts with the same count. Only two rules bend that: hand-written tiers (no damage can move them) and the one-hit rule, which lifts a
    /// monster that kills in one hit (kills outright, 100 damage, or named in OneHitMonsters) to tier B when its score put it lower. That
    /// rule is what makes the B bulge. Raising a monster's damage only moves it up the score order (a swap; the counts stay) or makes it a
    /// one-hit killer (more B), so it can never fill a sparse top tier; this only lowers.
    ///
    /// What it does, at each lobby, on Spawning/AutoBalanceDamage: the monsters lifted by the one-hit rule because of their damage (they
    /// kill outright or hit for 100; not those named in OneHitMonsters, whose small hits are not the problem, and not hand-tiered ones) may
    /// have their per-hit damage capped at 50, 34 or 25 (two, three or four hits to kill a full-health player). Greedy: the one change that
    /// makes the tier counts most even (sum of squared differences from the mean, inside and outside together, since one monster's damage is
    /// the same on both sides) is kept, then the next, until no change helps; between equally good changes the smaller cut wins. Health,
    /// speed and cooldowns are never touched.
    ///
    /// In game: the cap is the host's and is sent to everyone (named message ExterminationCrew.Balance); a guest uses only the host's.
    /// On the hit player's machine, every hit from that monster's code (PlayerControllerB.DamagePlayer called from it) is at most the cap.
    /// A monster that kills outright (KillPlayer, a Forest Giant or Masked grab) has no damage number of its own: it's only balanced while
    /// the host's NoInstantKills is on, where its kill already becomes InstantKillDamage, and then deals the cap instead (the lower of the
    /// two). With NoInstantKills off a true kill can't be scaled, so those monsters are left out and keep the one-hit rule.</summary>
    [HarmonyPatch]
    internal static class AutoBalance
    {
        const string Msg = "ExterminationCrew.Balance";
        internal static ConfigEntry<bool> On;
        static readonly int[] Caps = { 50, 34, 25 };

        /// <summary>The host's caps by monster name, from the last balance (empty when off or nothing changed).</summary>
        internal static readonly Dictionary<string, int> Table = new Dictionary<string, int>();
        /// <summary>Caps in force on this machine, by the monster's AI class (the host's own, or what the host sent).</summary>
        static readonly Dictionary<Type, int> caps = new Dictionary<Type, int>();
        /// <summary>For the tier table: "inside D10 C8 B13 A10 S10 -> D10 C10 B11 A10 S10".</summary>
        internal static readonly List<string> Summary = new List<string>();

        internal static void Bind(ConfigFile cfg)
        {
            On = cfg.Bind("Spawning", "AutoBalanceDamage", false,
                "Even out the danger tiers by lowering some monsters' damage. A monster that kills in one hit is always tier B or higher, which crowds tier B; with this on, such monsters whose score would put them lower can have their damage per hit cut to 50, 34 or 25 (two, three or four hits to kill), just enough to make the number of monsters in each tier as even as it can, and then take the tier their score gives. Only damage changes, never health, speed or how often they attack. Monsters that kill outright are only changed while NoInstantKills is on. Each change is in the log and in BepInEx/ExterminationCrew-monster-tiers.txt. Takes effect at the next lobby. The host's setting counts.");
        }

        internal static bool Wanted => Plugin.On && On != null && On.Value;

        static float Cost(List<int> used)
        {
            float c = 0f;
            for (int side = 0; side < 2; side++)
            {
                Danger.RateSide(side, used, false);
                var pool = Danger.Pool(side);
                if (pool.Count == 0 || used.Count == 0) continue;
                float mean = pool.Count / (float)used.Count;
                foreach (int u in used) { float d = pool.Count(x => x.Tier[side] == u) - mean; c += d * d; }
            }
            return c;
        }

        static string Counts(int side, List<int> used, Func<Danger.Rating, int> tier)
        {
            var pool = Danger.Pool(side);
            return string.Join(" ", used.Select(u => Danger.Letters[u] + pool.Count(x => tier(x) == u)));
        }

        /// <summary>After an unannotated tier pass (both sides): picks the caps. The caller then runs the final pass.</summary>
        internal static void Run(List<int> used)
        {
            Table.Clear(); Summary.Clear();
            if (used.Count < 2) { Summary.Add("only one tier in use: nothing to even out"); Apply(); return; }
            var named = new HashSet<string>(Names.Split(Plugin.OneHitMonsters.Value), StringComparer.OrdinalIgnoreCase);
            var cands = Danger.Ratings.Where(r => r.CanHurt && !r.Trap && r.Damage > 0 && r.HandTier < 0 && !named.Contains(r.Name)
                && (r.On[0] || r.On[1]) && (r.Kills ? NoInstantKills.Active : r.Damage >= 100)).OrderBy(r => r.Name).ToList();
            var before = Danger.Ratings.ToDictionary(r => r, r => new[] { r.Tier[0], r.Tier[1] });
            float best = Cost(used), start = best;
            for (int round = 0; round < 3 * cands.Count + 1; round++)
            {
                Danger.Rating pick = null; int pickCap = 0; float pickCost = best;
                foreach (var r in cands)
                {
                    int keep = r.Balanced;
                    foreach (int cap in new[] { 0 }.Concat(Caps.Where(c => c < Math.Max(r.Damage, 51))))
                    {
                        if (cap == keep) continue;
                        r.Balanced = cap;
                        float c = Cost(used);
                        if (c < pickCost - 0.001f) { pick = r; pickCap = cap; pickCost = c; }
                    }
                    r.Balanced = keep;
                }
                if (pick == null) break;
                pick.Balanced = pickCap; best = pickCost;
            }
            for (int side = 0; side < 2; side++)
            {
                if (!Danger.Pool(side).Any()) continue;
                Danger.RateSide(side, used, false);
                Summary.Add($"{Danger.SideNames[side]} {Counts(side, used, x => before[x][side])} -> {Counts(side, used, x => x.Tier[side])}");
            }
            foreach (var r in Danger.Ratings.Where(x => x.Balanced > 0))
            {
                Table[r.Name] = r.Balanced;
                var moves = Enumerable.Range(0, 2).Where(s => r.On[s] && r.Tier[s] >= 0).Select(s => (s, a: Danger.Letter(before[r][s]), b: Danger.Letter(r.Tier[s]))).ToList();
                string where = moves.Count == 1 ? $"tier {moves[0].a} -> {moves[0].b}" : string.Join(", ", moves.Select(m => $"{Danger.SideNames[m.s]} tier {m.a} -> {m.b}"));
                r.BalanceNote = $"damage {(r.Kills ? "kill " + r.Damage : r.Damage.ToString())} -> {r.Balanced} (auto-balance, {where})";
                Plugin.Log.LogInfo($"{r.Name}: {r.BalanceNote}");
            }
            Plugin.Log.LogInfo($"Auto-balance (Spawning/AutoBalanceDamage): {Table.Count} monster{(Table.Count == 1 ? "" : "s")} changed, unevenness {start:0.#} -> {best:0.#}; " + string.Join("; ", Summary));
            Apply();
        }

        /// <summary>Not balancing (off, or no lobby rated yet): no caps from this machine.</summary>
        internal static void Clear() { Table.Clear(); Summary.Clear(); Apply(); }

        /// <summary>The host: its own table is the one in force; then everyone gets it.</summary>
        static void Apply()
        {
            var nm = NetworkManager.Singleton;
            if (nm != null && nm.IsConnectedClient && !nm.IsServer) return;   // a guest waits for the host's
            Use(Table);
            Send(null);
        }

        /// <summary>Caps by name into caps by AI class. A class two monsters share is only capped when both have the same cap.</summary>
        static void Use(Dictionary<string, int> byName)
        {
            caps.Clear();
            foreach (var g in Danger.Ratings.GroupBy(r => r.Type?.enemyPrefab != null ? r.Type.enemyPrefab.GetComponentInChildren<EnemyAI>(true)?.GetType() : null))
            {
                if (g.Key == null) continue;
                var vals = g.Select(r => byName.TryGetValue(r.Name ?? "", out int c) ? c : 0).Distinct().ToList();
                if (vals.Count == 1 && vals[0] > 0) caps[g.Key] = vals[0];
                else if (vals.Any(v => v > 0)) Plugin.Log.LogWarning($"Auto-balance: {string.Join(", ", g.Select(r => r.Name))} share one monster class ({g.Key.Name}) with different damage; it is left as it is.");
            }
        }

        /// <summary>The cap for this monster code's class (or a class it is nested in), or 0.</summary>
        internal static int CapFor(Type who)
        {
            if (caps.Count == 0 || who == null) return 0;
            for (var t = who; t != null; t = t.DeclaringType)
                for (var b = t; b != null && b != typeof(EnemyAI); b = b.BaseType)
                    if (caps.TryGetValue(b, out int c)) return c;
            return 0;
        }

        // ---------- everyone ----------

        // Patched because a lobby begins here: a guest listens for the host's damage caps.
        [HarmonyPostfix, HarmonyPatch(typeof(StartOfRound), "Start")]
        static void Hook()
        {
            var nm = NetworkManager.Singleton;
            if (nm?.CustomMessagingManager == null || nm.IsServer) return;
            caps.Clear();   // a guest: nothing until the host's arrive
            nm.CustomMessagingManager.RegisterNamedMessageHandler(Msg, (_, r) =>
            {
                r.ReadValueSafe(out int n);
                var got = new Dictionary<string, int>();
                for (int i = 0; i < n; i++) { r.ReadValueSafe(out string name); r.ReadValueSafe(out int cap); got[name] = cap; }
                Use(got);
                Plugin.Log.LogInfo(n == 0 ? "Auto-balance, the host's: no monster's damage changed." : "Auto-balance, the host's: " + string.Join(", ", got.Select(kv => $"{kv.Key} {kv.Value}")));
            });
        }

        // Patched because a lobby ends here: the handler and the caps belong to that lobby.
        [HarmonyPrefix, HarmonyPatch(typeof(StartOfRound), "OnDestroy")]
        static void Unhook()
        {
            NetworkManager.Singleton?.CustomMessagingManager?.UnregisterNamedMessageHandler(Msg);
            caps.Clear();
        }

        /// <summary>Host: the caps to one guest (when it asks for the counts after joining) or to everyone.</summary>
        internal static void Send(ulong? to)
        {
            var nm = NetworkManager.Singleton;
            if (nm?.CustomMessagingManager == null || !nm.IsServer) return;
            using (var w = new FastBufferWriter(256, Allocator.Temp, 65536))
            {
                w.WriteValueSafe(Table.Count);
                foreach (var kv in Table) { w.WriteValueSafe(kv.Key); w.WriteValueSafe(kv.Value); }
                if (to.HasValue) { if (to.Value != NetworkManager.ServerClientId) nm.CustomMessagingManager.SendNamedMessage(Msg, to.Value, w); }
                else Hunt.ToClients(Msg, w);
            }
        }

        /// <summary>The hit player's machine: a hit from a capped monster's code is at most its cap. Not falls, and not the damage
        /// NoInstantKills deals for a kill or a grab (that already uses the cap, <see cref="NoInstantKills.DamageFor"/>).</summary>
        [HarmonyPrefix, HarmonyPatch(typeof(PlayerControllerB), nameof(PlayerControllerB.DamagePlayer)), HarmonyPriority(Priority.High)]
        static void Hit(PlayerControllerB __instance, ref int __0, bool __5)
        {
            if (caps.Count == 0 || __5 || __0 <= 0 || !Plugin.On || __instance == null || !__instance.IsOwner || NoInstantKills.Converting) return;
            try
            {
                int cap = CapFor(NoInstantKills.Monster(true));
                if (cap <= 0 || __0 <= cap) return;
                Plugin.Log.LogInfo($"Auto-balance: a hit on {__instance.playerUsername} for {__0} does {cap}.");
                __0 = cap;
            }
            catch (Exception x) { Plugin.Log.LogWarning("Auto-balance couldn't check a hit: " + x.Message); }
        }
    }
}
