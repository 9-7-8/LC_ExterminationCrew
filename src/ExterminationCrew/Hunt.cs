using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using BepInEx.Configuration;
using GameNetcodeStuff;
using HarmonyLib;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;

namespace ExterminationCrew
{
    /// <summary>The day's hunt. The host keeps every monster on the moon in a list from the moment it starts, notices
    /// each one that dies (however it was killed: weapons, traps, other monsters, mods), drops its scrap, counts the ones
    /// that count, and declares the moon cleared once spawning is over and every counted monster is dead. The counts go
    /// to everyone in one small message whenever they change.</summary>
    [HarmonyPatch]
    internal static class Hunt
    {
        internal class Tracked
        {
            public EnemyAI Ai; public string Name; public bool Dead, Counted; public float LastHit = -999f; public Vector3 At;
            public int LastBy = ByNobody;   // who made the last hit: a player's client id, or ByTrap / BySafeTrap / ByMonster
            public bool FromVent;   // came out of a vent (RoundManager.SpawnEnemyFromVent)
        }

        /// <summary>What everyone's screen shows.</summary>
        internal struct Tally
        {
            public int Day, Killed, Left, Reward, Pending, LastHour; public bool OnMoon, SpawningOver, Cleared;
        }

        internal static Tally Now;
        static readonly Dictionary<EnemyAI, Tracked> tracked = new Dictionary<EnemyAI, Tracked>();
        static readonly List<Tracked> ticking = new List<Tracked>();
        static int day, killedCounted, killedAll;
        internal static int DangerSum;   // danger points of today's kills that counted (Reward.Points)
        static bool dirty, active;
        static float nextCount;
        internal static int FloorValue;
        /// <summary>Killing blows only count if something hit the monster this recently (a monster that removes itself,
        /// like a fox with no weeds, isn't a kill).</summary>
        const float HitWindow = 20f;

        // Who killed it (Q77, her answer 2026-12-11: "Yes, but with tolerance if a trap placed by a player killed something. Only despawns should
        // absolutely never count as \"being killed\". Monster-on-monster should be a config setting, because some players may want to count it,
        // others may not."). Her answers 2026-12-12 (Q100): "Monster on monster kills should still drop the body and scrap as usual ... Default
        // should be that all monster deaths other than depsawning drop bodies/scrap", and "No kills of any kind in our mod should
        // "automatically" pay. All kills do is drop scrap and bodies you can later sell". So every death drops scrap and a body; only a
        // monster removed with no hit (a despawn) drops nothing. A server can still turn off drops from monster-on-monster kills.
        internal const int ByTrap = -1, ByMonster = -2, ByNobody = -3, BySafeTrap = -4;   // BySafeTrap: a trap Company R&D made safe
        /// <summary>While a trap's own code runs (a turret's Update, a mine's Detonate, a spike trap's slam), who a hit there counts
        /// as: ByTrap, or BySafeTrap when Company R&amp;D has made that kind of trap safe. 0 = no trap running.</summary>
        internal static int TrapRunning;
        internal static ConfigEntry<bool> VentOnly;
        internal static ConfigEntry<bool> MonsterKillsDrop;
        internal static (string Name, int By, bool Recent, bool Drops) LastDeath;   // read by the self-test
        internal static void Bind(ConfigFile cfg)
        {
            MonsterKillsDrop = cfg.Bind("Drops", "MonsterKilledByMonsterDrops", true,
                "A monster killed by another monster (fights from mods such as Natural Selection) drops scrap and a body like any other kill. Off: only kills by players and by traps or explosions drop them. Monsters removed without a hit drop nothing. Host's setting counts.");
            VentOnly = cfg.Bind("Counting", "VentSpawnsOnly", true,
                "The full clear only needs the monsters that came out of a vent. Offspring, copies and splits (an SCP-1507 flock growing, breeding Vermin, Virox drones), monsters other monsters made, and outside or daytime spawns don't count, aren't on the HUNT list and don't hold up the clear (they still drop what kills drop). Off: every monster that counts must die, as before 0.4.44. Host's setting counts.");
            KillPay.Bind(cfg);
        }

        // ---------------- vent spawns ----------------
        // The owner (2026-12-23): "the crew just needs to kill the monsters that spawn FROM THE VENTS. Once every monster which has spawned
        // from a vent is killed, it counts as a full clear." The game adds a vent's monster to SpawnedEnemies inside SpawnEnemyFromVent
        // (SpawnEnemyOnServer, SpawnEnemyGameObject), before its Start runs; whatever is new in the list when that returns came out of the vent.
        static readonly HashSet<EnemyAI> ventBorn = new HashSet<EnemyAI>();

        // Patched before and after, because what is new in SpawnedEnemies when this returns came out of the vent.
        [HarmonyPrefix, HarmonyPatch(typeof(RoundManager), nameof(RoundManager.SpawnEnemyFromVent))]
        static void VentBefore(RoundManager __instance, out int __state) => __state = __instance.SpawnedEnemies?.Count ?? 0;

        [HarmonyPostfix, HarmonyPatch(typeof(RoundManager), nameof(RoundManager.SpawnEnemyFromVent))]
        static void VentAfter(RoundManager __instance, int __state)
        {
            if (!IsServer || __instance.SpawnedEnemies == null) return;
            for (int i = Mathf.Max(0, __state); i < __instance.SpawnedEnemies.Count; i++)
            {
                var e = __instance.SpawnedEnemies[i];
                if (e == null) continue;
                ventBorn.Add(e);
                if (tracked.TryGetValue(e, out var t)) { t.FromVent = true; dirty = true; }
            }
        }

        /// <summary>Did this monster come out of a vent today? (host)</summary>
        internal static bool FromVent(EnemyAI e) => e != null && (ventBorn.Contains(e) || (tracked.TryGetValue(e, out var t) && t.FromVent));

        /// <summary>Must this monster die for the full clear? It counts (<see cref="Counts"/>) and, with Counting/VentSpawnsOnly, came out of a
        /// vent. The HUNT list, the counts on every screen and the full-clear payout follow this. (host)</summary>
        internal static bool Required(EnemyAI e) => Counts(e) && (VentOnly == null || !VentOnly.Value || FromVent(e));

        /// <summary>On the hitter's machine: who made this hit (a player, another monster's code, or anything else = a trap or explosion).</summary>
        internal static int HitBy(EnemyAI victim, PlayerControllerB player)
        {
            if (player != null) return (int)player.playerClientId;
            if (TrapRunning != 0) return TrapRunning;
            try
            {
                foreach (var f in new StackTrace(1, false).GetFrames() ?? new StackFrame[0])
                {
                    System.Reflection.MethodBase m;
                    try { m = Harmony.GetMethodFromStackframe(f); } catch { m = f.GetMethod(); }
                    for (var t = m?.DeclaringType; t != null; t = t.DeclaringType)
                    {
                        if (t == typeof(EnemyAI) || (victim != null && t == victim.GetType())) break;   // the hit itself, or the monster's own code
                        if (t.FullName == "CompanyRnD.SafeTraps" || (t.DeclaringType != null && t.DeclaringType.FullName == "CompanyRnD.SafeTraps")) return BySafeTrap;   // a safe trap's own shot or blast
                        if (typeof(EnemyAI).IsAssignableFrom(t)) { Plugin.Log.LogDebug($"{victim?.enemyType?.enemyName} was hit by another monster's code ({t.FullName}.{m.Name})"); return ByMonster; }
                    }
                }
            }
            catch { /* a stack that can't be read (another mod's patched frames): counted as a trap's hit, the safe default */ }
            return ByTrap;
        }

        internal static void NoteHit(EnemyAI ai, int by)
        {
            if (!IsServer || !active || ai == null || !tracked.TryGetValue(ai, out var t)) return;
            t.LastHit = Time.time; t.LastBy = by;
        }

        internal static bool IsServer => NetworkManager.Singleton != null && NetworkManager.Singleton.IsServer;
        internal static IEnumerable<Tracked> All => tracked.Values;
        internal static int KilledAll => killedAll;

        const string StateMsg = "ExterminationCrew.State", AskMsg = "ExterminationCrew.Ask", ValueMsg = "ExterminationCrew.Value";

        // ---------------- the day ----------------
        [HarmonyPrefix, HarmonyPatch(typeof(RoundManager), nameof(RoundManager.LoadNewLevel))]
        static void NewDay(SelectableLevel newLevel)
        {
            if (!IsServer) return;
            tracked.Clear(); ventBorn.Clear(); killedCounted = 0; killedAll = 0; FloorValue = 0; DangerSum = 0; KillPay.NewDay();
            active = Plugin.On && newLevel != null && newLevel.spawnEnemiesAndScrap;
            Now = new Tally { Day = ++day, OnMoon = active, Pending = Reward.Pending, LastHour = Spawning.LastHour(newLevel) };
            dirty = true;
        }

        // Patched because the day is over when the ship has left: the count is closed.
        [HarmonyPostfix, HarmonyPatch(typeof(StartOfRound), nameof(StartOfRound.ShipHasLeft))]
        static void DayOver()
        {
            if (!IsServer) return;
            Plugin.Log.LogInfo($"Day over: {killedCounted} monsters killed that count ({killedAll} in all), {Now.Left} left, cleared: {Now.Cleared}");
            active = false;
            KillPay.DayOver(StartOfRound.Instance?.currentLevel);
            tracked.Clear(); ventBorn.Clear();
            Now.OnMoon = false; Now.Pending = Reward.Pending; dirty = true;
        }

        // ---------------- monsters ----------------
        [HarmonyPostfix, HarmonyPatch(typeof(EnemyAI), nameof(EnemyAI.Start))]
        static void Spawned(EnemyAI __instance) { if (IsServer && active) Track(__instance); }

        static Tracked Track(EnemyAI e)
        {
            if (e == null) return null;
            if (tracked.TryGetValue(e, out var t)) return t;
            t = new Tracked { Ai = e, Name = Names.Describe(e), At = e.transform.position, Dead = e.isEnemyDead, FromVent = ventBorn.Contains(e) };
            tracked[e] = t;
            if (!t.Dead) Plugin.Log.LogInfo($"Monster on the moon: {t.Name}{(Required(e) ? " (counts)" : Traps.Is(e) ? " (a trap: doesn't count)" : Counts(e) ? " (not from a vent: doesn't count)" : " (doesn't count)")}");
            dirty = true;
            return t;
        }

        /// <summary>Does this monster count towards clearing the moon? Her rules: not on the never-count list, able to hurt
        /// someone (or on the always-count list), and killable at all (read live: Everything Can Die and similar mods
        /// decide that while the game runs).</summary>
        internal static bool Counts(EnemyAI e)
        {
            if (e?.enemyType == null || Names.In(e, Plugin.Blacklist)) return false;
            if (Traps.Is(e)) return false;   // a trap (can't move) is not a monster to clear (the owner's rule 2026-12-13)
            if (!e.enemyType.canDie && !Api.KillableAnyway(e)) return false;
            return Names.In(e, Plugin.AlwaysCount) || Api.CountsAnyway(e) || (Danger.ByType.ContainsKey(e.enemyType) ? !Danger.IsF(e.enemyType) : MonsterTable.For(e)?.CanHurt ?? Harm.CanHurt(e));
            // tier F never counts for the clear (her rule 2026-12-12: "they should not be required to kill F-tier monsters, only D-tier and above"); the
            // tier comes from the checked numbers (monster database), and a monster not rated yet falls back to reading its code
        }

        // Patched because every hit on a monster comes through here: the host notes who hit it last, for the kill.
        [HarmonyPostfix, HarmonyPatch(typeof(EnemyAI), nameof(EnemyAI.HitEnemy))]
        static void Hit(EnemyAI __instance, PlayerControllerB playerWhoHit)
        {
            if (!IsServer || !active || !tracked.TryGetValue(__instance, out var t)) return;
            if (Killable.Active && Time.time - t.LastHit < 0.5f) return;   // Extermination Crew's own hit already said who
            t.LastHit = Time.time; t.LastBy = HitBy(__instance, playerWhoHit);
        }

        /// <summary>Host: a monster that dies in its own code and removes itself without the game's kill (the Urchin shrinks for 2 s,
        /// then despawns; her report 2026-12-12: "urchins weren't dropping their dead body") is a kill if something hit it in the last
        /// 5 s. It still exists here, so its drop and body are made as for any kill.</summary>
        [HarmonyPrefix, HarmonyPatch(typeof(EnemyAI), nameof(EnemyAI.OnDestroy))]
        static void Removed(EnemyAI __instance)
        {
            try
            {
                if (!IsServer || !active || __instance == null || __instance.isEnemyDead) return;
                if (!tracked.TryGetValue(__instance, out var t) || t.Dead || Time.time - t.LastHit > 5f) return;
                t.At = __instance.transform.position;
                Plugin.Log.LogInfo($"{t.Name} removed itself just after a hit: counted as a kill.");
                Died(t);
            }
            catch (System.Exception e) { Plugin.Log.LogWarning("A monster's own death couldn't be counted: " + e.Message); }
        }

        /// <summary>The game calls this on the host for every kill (also the ones that remove the body at once).</summary>
        [HarmonyPrefix, HarmonyPatch(typeof(EnemyAI), nameof(EnemyAI.KillEnemy))]
        static void Killing(EnemyAI __instance, bool destroy)
        {
            if (!IsServer || !active || __instance == null || __instance.isEnemyDead) return;
            var t = Track(__instance);
            if (t == null || t.Dead) return;
            if (TrapRunning != 0) { t.LastHit = Time.time; t.LastBy = TrapRunning; }   // a spike trap kills without a hit
            var type = __instance.enemyType;
            if (destroy && type.canBeDestroyed)
            {
                // removed: a kill only if something hit it just now (Everything Can Die removes bodies this way)
                if (Time.time - t.LastHit <= HitWindow) Died(t);
                else { t.Dead = true; t.Counted = false; dirty = true; Plugin.Log.LogInfo($"{t.Name} left the moon (not a kill)"); }
            }
            else if (type.canDie) Died(t);
        }

        internal static string PlayerName(int id)
        {
            var all = StartOfRound.Instance?.allPlayerScripts;
            return all != null && id < all.Length && all[id] != null ? all[id].playerUsername : "player " + id;
        }

        static void Died(Tracked t)
        {
            if (t.Dead) return;
            t.Dead = true;
            if (t.Ai != null) t.At = t.Ai.transform.position;
            t.Counted = t.Ai != null && Required(t.Ai);
            killedAll++;
            if (t.Counted) { killedCounted++; DangerSum += Reward.Points(t.Ai); }
            bool recent = Time.time - t.LastHit <= HitWindow;
            bool byMonster = recent && t.LastBy == ByMonster;
            bool drops = !byMonster || MonsterKillsDrop == null || MonsterKillsDrop.Value;
            string by = !recent ? "" : t.LastBy >= 0 ? $" by {PlayerName(t.LastBy)}" : t.LastBy == ByMonster ? " by another monster" : t.LastBy == BySafeTrap ? " by a safe trap" : " by a trap or explosion";
            Plugin.Log.LogInfo($"Killed: {t.Name}{by}{(t.Counted ? " (counts)" : "")}; {killedCounted} killed that count today{(drops ? "" : "; no drop (Drops/MonsterKilledByMonsterDrops is off)")}");
            LastDeath = (t.Name, t.LastBy, recent, drops);
            if (t.Ai != null && drops) { Drops.For(t); Bodies.For(t); }
            if (t.Ai != null && recent && (t.LastBy >= 0 || t.LastBy == BySafeTrap)) KillPay.For(t);   // a player's kill, or a safe trap's
            Api.RaiseKilled(t.Ai, t.Counted);
            int left = tracked.Values.Count(x => !x.Dead && x.Ai != null && !x.Ai.isEnemyDead && Required(x.Ai));
            try { HitMarkers.Killed(t.Name, t.LastBy, recent, left, !Spawning.Over()); } catch (Exception e) { Plugin.Log.LogWarning("Kill line not sent: " + e.Message); }
            dirty = true;
        }

        /// <summary>Host, every frame: deaths that skipped KillEnemy (a monster's own death code), monsters gone without
        /// dying, the counts, and the moment the moon is cleared.</summary>
        internal static void Tick()
        {
            if (IsServer && active)
            {
                var rm = RoundManager.Instance;
                if (rm != null) foreach (var e in rm.SpawnedEnemies) if (e != null && !tracked.ContainsKey(e)) Track(e);
                // a copy, since a death's drops and other mods' handlers can add monsters; one list reused, not a new one each frame
                ticking.Clear(); ticking.AddRange(tracked.Values);
                foreach (var t in ticking)
                {
                    if (t.Dead) continue;
                    if (t.Ai == null) { t.Dead = true; dirty = true; Plugin.Log.LogInfo($"{t.Name} is gone (not a kill)"); continue; }
                    t.At = t.Ai.transform.position;
                    if (t.Ai.isEnemyDead) Died(t);
                }
                ticking.Clear();
                if (Time.time < nextCount) goto send;
                nextCount = Time.time + 0.5f;
                int left = tracked.Values.Count(t => !t.Dead && t.Ai != null && Required(t.Ai));
                bool over = Spawning.Over();
                if (left != Now.Left || over != Now.SpawningOver || killedCounted != Now.Killed) { Now.Left = left; Now.SpawningOver = over; Now.Killed = killedCounted; dirty = true; }
                if (!Now.Cleared && over && left == 0 && killedCounted > 0 && StartOfRound.Instance != null && StartOfRound.Instance.shipHasLanded && !StartOfRound.Instance.shipIsLeaving)
                    Clear();
            }
        send:
            if (dirty && IsServer) { dirty = false; Now.Pending = Reward.Pending; Send(null); Gear.Changed(); }   // the hunt list follows
            AskOnce();
            Values.Tick();
            DropWeight.Tick();
        }

        static void Clear()
        {
            Now.Cleared = true;
            Now.Reward = Reward.Payout(DangerSum, Plugin.ClearRewardPerPoint.Value);
            Reward.Add(Now.Reward, StartOfRound.Instance?.currentLevel);
            Plugin.Log.LogInfo($"Full clear: {killedCounted} monsters, danger sum {DangerSum} → payout {Now.Reward} ({Plugin.ClearRewardPerPoint.Value} a point; floor scrap today {FloorValue}); waiting at the Company: {Reward.Pending}");
            Api.RaiseCleared(Now.Reward);
            dirty = true;
        }

        // ---------------- messages ----------------
        static bool hooked, asked;
        static float askAt;

        // Patched because a lobby begins here: the host answers and a guest asks for the day's count.
        [HarmonyPostfix, HarmonyPatch(typeof(StartOfRound), "Start")]
        static void Hook()
        {
            var nm = NetworkManager.Singleton;
            var msg = nm?.CustomMessagingManager;
            if (msg == null) return;
            hooked = true; asked = false; askAt = Time.time + 2f;
            if (nm.IsServer)
            {
                Reward.Load();
                Now = new Tally { Day = day, Pending = Reward.Pending };
                MaskedVomit.Hook();
                msg.RegisterNamedMessageHandler(AskMsg, (c, _) => { HostRules.Send(c); Gear.Send(c); Gear.PlaceAll(c); Send(c); DropWeight.SendAll(c); NoInstantKills.SendRules(c); AutoBalance.Send(c); });
                Bodies.Hook(true);
                DropWeight.Hook(true);
                HostRules.Hook(true);
            }
            else
            {
                Now = new Tally();
                MaskedVomit.Hook();
                msg.RegisterNamedMessageHandler(StateMsg, (_, r) => Got(Read(r)));
                msg.RegisterNamedMessageHandler(ValueMsg, (_, r) => Values.Got(r));
                Bodies.Hook(false);
                DropWeight.Hook(false);
                HostRules.Hook(false);
            }
        }

        // Patched because a lobby ends here: the handlers and everything counted belong to that lobby.
        [HarmonyPrefix, HarmonyPatch(typeof(StartOfRound), "OnDestroy")]
        static void Unhook()
        {
            var msg = NetworkManager.Singleton?.CustomMessagingManager;
            if (msg != null) foreach (var m in new[] { AskMsg, StateMsg, ValueMsg }) msg.UnregisterNamedMessageHandler(m);
            Bodies.Unhook();
            MaskedVomit.Unhook();
            DropWeight.Unhook();
            HostRules.Unhook();
            MonsterBody.Reweigh();   // back to our own settings
            hooked = false; tracked.Clear(); active = false; Now = new Tally();
        }

        static void AskOnce()
        {
            if (!hooked || asked || IsServer || Time.time < askAt) return;
            var nm = NetworkManager.Singleton;
            if (nm == null || !nm.IsConnectedClient) return;
            asked = true;
            using (var w = new FastBufferWriter(4, Allocator.Temp)) nm.CustomMessagingManager.SendNamedMessage(AskMsg, NetworkManager.ServerClientId, w);
        }

        static void Send(ulong? to)
        {
            var nm = NetworkManager.Singleton;
            if (nm?.CustomMessagingManager == null || !nm.IsServer) return;
            Got(Now);   // the host's own screen
            using (var w = new FastBufferWriter(64, Allocator.Temp))
            {
                w.WriteValueSafe(Now.Day); w.WriteValueSafe(Now.Killed); w.WriteValueSafe(Now.Left); w.WriteValueSafe(Now.Reward);
                w.WriteValueSafe(Now.Pending); w.WriteValueSafe(Now.LastHour); w.WriteValueSafe(Now.OnMoon); w.WriteValueSafe(Now.SpawningOver); w.WriteValueSafe(Now.Cleared);
                if (to.HasValue) { if (to.Value != NetworkManager.ServerClientId) nm.CustomMessagingManager.SendNamedMessage(StateMsg, to.Value, w); }
                else ToClients(StateMsg, w);
            }
        }

        /// <summary>Host: a message to every other player (never to itself).</summary>
        internal static void ToClients(string name, FastBufferWriter w)
        {
            var nm = NetworkManager.Singleton;
            if (nm?.CustomMessagingManager == null || !nm.IsServer) return;
            foreach (var id in nm.ConnectedClientsIds.ToList())
                if (id != NetworkManager.ServerClientId) nm.CustomMessagingManager.SendNamedMessage(name, id, w);
        }

        static Tally Read(FastBufferReader r)
        {
            var c = new Tally();
            r.ReadValueSafe(out c.Day); r.ReadValueSafe(out c.Killed); r.ReadValueSafe(out c.Left); r.ReadValueSafe(out c.Reward);
            r.ReadValueSafe(out c.Pending); r.ReadValueSafe(out c.LastHour); r.ReadValueSafe(out c.OnMoon); r.ReadValueSafe(out c.SpawningOver); r.ReadValueSafe(out c.Cleared);
            return c;
        }

        static int shownClearedDay = -1;

        /// <summary>Everyone: new counts. The moment a moon is cleared, a tip on every screen.</summary>
        static void Got(Tally c)
        {
            if (!IsServer) Now = c;
            if (c.Cleared && c.Day != shownClearedDay && c.OnMoon)
            {
                shownClearedDay = c.Day;
                HUDManager.Instance?.DisplayTip("Moon cleared!", c.Reward > 0
                    ? $"Every monster here is dead. A ${c.Reward} reward waits for the crew at the Company."
                    : "Every monster here is dead.");
            }
        }
    }
}
