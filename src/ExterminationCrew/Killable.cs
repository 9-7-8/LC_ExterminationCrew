using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using BepInEx.Configuration;
using GameNetcodeStuff;
using HarmonyLib;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;

namespace ExterminationCrew
{
    /// <summary>Every monster can be killed, with Extermination Crew alone (queue 23d, her words 2026-12-12: "The goal is that all monsters
    /// die with just Extermination crew, no other mods"; and, picked: EC replaces Everything Can Die Alternative).
    /// Each monster gets health ("Monster health" settings, one per monster, its own prefab health by default). A hit lands on the hitter's
    /// machine in EnemyAI.HitEnemyOnLocalClient (shovels, knives, shotguns, mines and most modded weapons go through it); the hitter sends
    /// it to the host (named message), the host takes it off the monster's health and, at 0, kills it on every machine
    /// (KillEnemyClientRpc). A monster whose own death doesn't take (it stays up) is removed 2 s later. The game's own enemyHP starts at
    /// the setting (held at a high number instead, it would hide other mods' kill messages). Monsters the game marks "can't die" are marked killable at launch.
    /// When Everything Can Die Alternative is installed, Extermination Crew turns it off (her words 2026-12-12: "code inside of itself to just
    /// turn off everything can die if it detects that everything can die is installed"): all of its Harmony patches (one ID) are removed
    /// at the main menu and again before each lobby, so only one mod ever takes health.</summary>
    [HarmonyPatch]
    internal static class Killable
    {
        const string HitMsg = "ExterminationCrew.Hit";
        const string EcdaGuid = "nwnt.EverythingCanDieAlternative";

        internal static ConfigEntry<bool> AllKillable, UnkillableOn;
        internal static ConfigEntry<float> UnkillableScale;
        internal static ConfigEntry<int> KeepOwnFrom;
        /// <summary>Own health at or above this is a stand-in for "never dies" (99, 100, 1000, 10000), not a real number.</summary>
        internal const int Placeholder = 99;
        /// <summary>Monster kinds the game or their mod shipped unkillable (canDie false), noted before Extermination Crew marks them killable.</summary>
        static readonly HashSet<EnemyType> shippedUnkillable = new HashSet<EnemyType>();
        static readonly Dictionary<string, ConfigEntry<int>> healthSettings = new Dictionary<string, ConfigEntry<int>>();
        static readonly Dictionary<ulong, float> health = new Dictionary<ulong, float>();   // host: by NetworkObjectId
        static bool warned;

        internal static bool EcdaInstalled => BepInEx.Bootstrap.Chainloader.PluginInfos.ContainsKey(EcdaGuid);
        internal static bool Active => Plugin.On && AllKillable != null && AllKillable.Value;

        /// <summary>Turns Everything Can Die Alternative off by removing every patch it made (its Harmony ID). Safe to call again.</summary>
        static void TurnOffEcda()
        {
            if (!Active || !EcdaInstalled) return;
            try
            {
                var patched = Harmony.GetAllPatchedMethods().Count(m => { var i = Harmony.GetPatchInfo(m); return i != null && i.Owners.Contains(EcdaGuid); });
                if (patched == 0) return;
                Harmony.UnpatchID(EcdaGuid);
                if (!warned) { warned = true; Plugin.Log.LogWarning($"Everything Can Die Alternative is installed: Extermination Crew turned it off ({patched} game methods un-patched) and makes every monster killable itself. Turn off \"Monster health/EveryMonsterKillable\" to let that mod do it instead."); }
            }
            catch (Exception e) { Plugin.Log.LogError("Couldn't turn off Everything Can Die Alternative: " + e.Message); }
        }

        // Patched because every mod has loaded by the main menu: Everything Can Die Alternative is turned off there (and again before each lobby).
        [HarmonyPrefix, HarmonyPatch(typeof(MenuManager), "Start")]
        static void AtMenu() => TurnOffEcda();

        internal static void Bind(ConfigFile cfg)
        {
            AllKillable = cfg.Bind("Monster health", "EveryMonsterKillable", true, new ConfigDescription(
                "Every monster can be killed, with the health set below for each (made once the monsters are known, at the first lobby). " +
                "Turns Everything Can Die Alternative off when it is installed (only one mod should take health); set this to false to use that mod instead. Host's settings count."));
            // (the owner, 2026-12-23: "monsters which normally have the unkillable flag should by default have a lot of health, because a LOT
            // of mods have given their mobs with the unkillable flag 1 health (cause ordinarily it wouldn't matter)")
            UnkillableOn = cfg.Bind("Monster health", "UnkillableMonstersHealth", true, new ConfigDescription(
                "Monsters that ship unkillable (their game or mod never lets them die, so their own health is often 1 and meant nothing) get Extermination Crew's health for them by default instead: " +
                "from monsters.json (about 8 for a harmless one, 10 to 20 for a small one, 25 to 30 for a deadly person-sized one, 35 to 60 for the big ones), or worked out from its attack for one not in it. " +
                "It's only the default of each monster's own line below, which still wins. Off = their own health, as before 0.4.37. Host's settings count."));
            UnkillableScale = cfg.Bind("Monster health", "UnkillableHealthScale", 1f, new ConfigDescription(
                "Multiplies the health above (unkillable monsters only): 2 = twice as many hits. It works on each such monster's line below while that line is still at its default; a line you changed stays as you set it.", new AcceptableValueRange<float>(0.1f, 10f)));
            KeepOwnFrom = cfg.Bind("Monster health", "UnkillableKeepOwnHealthFrom", 12, new ConfigDescription(
                $"An unkillable monster whose own mod gives it at least this much health keeps its own (the mod meant it), unless it's {Placeholder} or more, a stand-in for \"never dies\".", new AcceptableValueRange<int>(2, 500)));
        }

        /// <summary>Did this kind ship unkillable? The monster table's canDie (API or ecstats.json) decides when given; else the game's own
        /// flag before Extermination Crew changed it, the rating's own canDie (from its code or monsters.json), or monsters.json at any version.</summary>
        internal static bool ShippedUnkillable(EnemyType t, Danger.Rating r = null)
        {
            if (t == null) return false;
            var hand = MonsterTable.For(t);
            if (hand?.CanDie != null) return !hand.CanDie.Value;
            if (shippedUnkillable.Contains(t) || (r != null && !r.OwnCanDie)) return true;
            if (!t.canDie) return true;
            var db = MonsterDatabase.Of(t);
            return db != null && !db.canDie;
        }

        /// <summary>The default of a monster's health setting: its own health, or, for one that ships unkillable, Extermination
        /// Crew's health for it. why = a note for the tier table, or null when it's simply its own.</summary>
        internal static int DefaultHealth(EnemyType t, int own, Danger.Rating r, out string why)
        {
            why = null;
            own = Math.Max(1, own);
            // a monster EC rebalanced (monsters.json balanceHealth) gets that health by default, unless its mod's author or the pack
            // wrote one in the monster table (the owner, 2026-12-23, on Observer's chasers: "taking six shots each to kill ... they definitely
            // need rebalancing within EC")
            if (Active && t != null && !Traps.Is(t) && MonsterTable.For(t)?.Health == null)
            {
                var bal = MonsterDatabase.Of(t);
                if (bal != null && bal.balanceHealth > 0) { why = $"rebalanced by Extermination Crew (own health {own})"; return Mathf.Clamp(bal.balanceHealth, 1, 500); }
            }
            if (!Active || UnkillableOn == null || !UnkillableOn.Value || t == null || Traps.Is(t) || !ShippedUnkillable(t, r)) return own;
            if (MonsterTable.For(t)?.Health != null) return own;   // hand-written health (API or ecstats.json) is the author's
            if (own >= KeepOwnFrom.Value && own < Placeholder) { why = $"ships unkillable; keeps its own health {own}"; return own; }
            var db = MonsterDatabase.Of(t);
            int hp; string from;
            if (db != null && db.ecHealth > 0) { hp = db.ecHealth; from = "monsters.json"; }
            else { hp = Guess(t, r); from = "guessed from its attack"; }
            hp = Mathf.Clamp(hp, 1, 500);
            ecDefaults.Add(Key(t.enemyName));
            why = $"ships unkillable (own health {own}{(own >= Placeholder ? ", a stand-in" : "")}), so {hp} ({from}){(Math.Abs(UnkillableScale.Value - 1f) > 0.001f ? $", times UnkillableHealthScale = {Scaled(hp)}" : "")}";
            return hp;
        }

        /// <summary>Health settings whose default is Extermination Crew's health for an unkillable monster: while one is still at its default,
        /// UnkillableHealthScale multiplies it (so the scale works on settings files that already have the lines).</summary>
        static readonly HashSet<string> ecDefaults = new HashSet<string>();
        static int Scaled(int hp) => Mathf.Clamp(Mathf.RoundToInt(hp * (UnkillableScale?.Value ?? 1f)), 1, 500);

        /// <summary>Health for an unkillable monster not in monsters.json: 8 if it can't hurt anyone, 25 if a hit does 50 or more (or kills),
        /// else 15; half as much again for one the game rates 3 or more in power.</summary>
        static int Guess(EnemyType t, Danger.Rating r)
        {
            float hp = r == null ? 15f : !r.CanHurt ? 8f : (r.Kills || r.Damage >= 50) ? 25f : 15f;
            if (t.PowerLevel >= 3f) hp *= 1.5f;
            return Mathf.RoundToInt(hp);
        }

        static string Key(string name) => new string((name ?? "").Where(c => char.IsLetterOrDigit(c) || c == ' ' || c == '-').ToArray()).Trim();

        /// <summary>The health setting for a monster, made the first time it's asked for (default: <see cref="DefaultHealth"/>).</summary>
        /// <param name="olds">Defaults an older run would have written (its own health before a hand-written one existed, or before 0.4.37
        /// gave unkillable monsters Extermination Crew's health): a setting still at one of them was never changed by the pack, so it moves to the new one.</param>
        internal static int HealthOf(EnemyType t, int own, params int[] olds)
        {
            if (t == null) return Math.Max(1, own);
            string key = Key(t.enemyName);
            if (key.Length == 0) return Math.Max(1, own);
            if (!healthSettings.TryGetValue(key, out var e))
            {
                e = Plugin.Instance.Config.Bind("Monster health", key, Math.Max(1, own), new ConfigDescription(
                    $"Hits with a shovel (1 each) to kill {t.enemyName}. Default: its own health (a monster that ships unkillable: Extermination Crew's health for it, see UnkillableMonstersHealth).", new AcceptableValueRange<int>(1, 500)));
                healthSettings[key] = e;
                int was = e.Value;
                if (was != Math.Max(1, own) && olds != null && olds.Any(o => o > 0 && Math.Min(500, o) == was))
                {
                    e.Value = Math.Max(1, own);
                    Plugin.Log.LogInfo($"Monster health/{key}: {was} was an older version's default; now {e.Value}, this version's.");
                }
            }
            int v = Math.Max(1, e.Value);
            return ecDefaults.Contains(key) && v == (int)e.DefaultValue ? Scaled(v) : v;
        }

        /// <summary>The default health of a live monster's kind: from its rating, or (a kind no moon lists) its prefab's, with the unkillable rule.</summary>
        static int OwnHealth(EnemyAI ai)
        {
            var r = Danger.Ratings.FirstOrDefault(x => x.Type == ai.enemyType);
            if (r != null) return r.DefaultHealth > 0 ? r.DefaultHealth : r.OwnHealth;
            int own = Math.Max(1, ai.enemyType?.enemyPrefab?.GetComponentInChildren<EnemyAI>(true)?.enemyHP ?? 3);
            return DefaultHealth(ai.enemyType, own, null, out _);
        }

        /// <summary>Was this kind marked killable by Extermination Crew (it shipped with canDie false)?</summary>
        internal static bool WasMarked(EnemyType t) => t != null && shippedUnkillable.Contains(t);

        /// <summary>Notes a kind as shipped unkillable and marks it killable.</summary>
        static void MarkKillable(EnemyType t) { shippedUnkillable.Add(t); t.canDie = true; }

        // ---------- launch: every monster type the moons know is marked killable (on every machine, so the game's KillEnemy runs) ----------
        [HarmonyPrefix, HarmonyPatch(typeof(StartOfRound), "Start")]
        static void BeforeLobby() => TurnOffEcda();

        // Patched first: at lobby start the monsters the game marks "can't die" are made killable before other mods' code reads them,
        // and the hit message is listened for.
        [HarmonyPostfix, HarmonyPatch(typeof(StartOfRound), "Start"), HarmonyPriority(Priority.First)]
        static void AtLobby(StartOfRound __instance)
        {
            health.Clear();
            if (!Active) return;
            int marked = 0;
            foreach (var l in __instance.levels)
                if (l != null)
                    foreach (var list in new[] { l.Enemies, l.OutsideEnemies, l.DaytimeEnemies })
                        if (list != null)
                            foreach (var s in list)
                                if (s?.enemyType != null && !s.enemyType.canDie && !Traps.Is(s.enemyType)) { MarkKillable(s.enemyType); marked++; }
            if (marked > 0) Plugin.Log.LogInfo($"Every monster can be killed: {marked} monster types the game marked \"can't die\" are now killable.");
            var msg = NetworkManager.Singleton?.CustomMessagingManager;
            if (msg != null && NetworkManager.Singleton.IsServer)
                msg.RegisterNamedMessageHandler(HitMsg, (from, r) =>
                {
                    r.ReadValueSafe(out ulong id); r.ReadValueSafe(out int force);
                    int by = Hunt.ByTrap; try { r.ReadValueSafe(out by); } catch { }   // older Extermination Crew on a guest sends no hitter
                    if (NetworkManager.Singleton.SpawnManager.SpawnedObjects.TryGetValue(id, out var no) && no != null)
                        Take(no.GetComponent<EnemyAI>(), force, by);
                });
        }

        // Patched because a lobby ends here: the handler and the health table belong to that lobby.
        [HarmonyPrefix, HarmonyPatch(typeof(StartOfRound), "OnDestroy")]
        static void Unhook()
        {
            NetworkManager.Singleton?.CustomMessagingManager?.UnregisterNamedMessageHandler(HitMsg);
            health.Clear();
        }

        // ---------- each monster: the game's own health starts at the setting on every machine , so mods that read it (Hitmarker's
        // kill messages, health bars) see the real number (held at 10000, it hid every kill message) ----------
        [HarmonyPostfix, HarmonyPatch(typeof(EnemyAI), nameof(EnemyAI.Start)), HarmonyPriority(Priority.Last)]
        static void Spawned(EnemyAI __instance)
        {
            if (!Active || __instance == null || __instance.enemyType == null) return;
            // Traps (can't move: the Vile Vending Machine, Spark Tower...) keep the game's own rules: "killing" the vending machine left it
            // half-working, with errors each time it took an item (her report 2026-12-20: "it should be dealt with as other traps are")
            if (Traps.Is(__instance)) return;
            if (!__instance.enemyType.canDie) MarkKillable(__instance.enemyType);   // types added after launch
            int hp = HealthOf(__instance.enemyType, OwnHealth(__instance));
            __instance.enemyHP = hp;
            Plugin.Instance.StartCoroutine(KeepSetting(__instance, hp));
        }

        /// <summary>Another mod raising a monster's health just after it spawns (a Hoarding bug came out at 4 instead of 3 in the pack,
        /// 2026-12-12) is put back to the setting, once the next frame and once a second later. Lower is left alone: that's hits.</summary>
        static IEnumerator KeepSetting(EnemyAI ai, int hp)
        {
            yield return null;
            if (ai != null && !ai.isEnemyDead && ai.enemyHP > hp) ai.enemyHP = hp;
            yield return new WaitForSeconds(1f);
            if (ai != null && !ai.isEnemyDead && ai.enemyHP > hp) ai.enemyHP = hp;
        }

        // ---------- a hit, on the machine of whoever made it ----------
        [HarmonyPrefix, HarmonyPatch(typeof(EnemyAI), nameof(EnemyAI.HitEnemyOnLocalClient))]
        static void Hit(EnemyAI __instance, int force, PlayerControllerB playerWhoHit)
        {
            try
            {
                if (!Active || __instance == null || __instance.isEnemyDead || force <= 0 || Traps.Is(__instance)) return;
                var nm = NetworkManager.Singleton;
                if (nm == null || !__instance.IsSpawned) return;
                int by = Hunt.HitBy(__instance, playerWhoHit);
                if (nm.IsServer) { Take(__instance, force, by); return; }
                using (var w = new FastBufferWriter(24, Allocator.Temp))
                {
                    w.WriteValueSafe(__instance.NetworkObjectId); w.WriteValueSafe(force); w.WriteValueSafe(by);
                    nm.CustomMessagingManager.SendNamedMessage(HitMsg, NetworkManager.ServerClientId, w);
                }
            }
            catch (Exception e) { Plugin.Log.LogError("A monster hit couldn't be counted: " + e.Message); }
        }

        /// <summary>Host: takes a hit off the monster's health; at 0 it dies on every machine.</summary>
        static void Take(EnemyAI ai, int force, int by)
        {
            if (ai == null || ai.isEnemyDead || !ai.IsSpawned || Traps.Is(ai)) return;   // a guest on 0.4.34 still sends trap hits
            Hunt.NoteHit(ai, by);
            ulong id = ai.NetworkObjectId;
            if (!health.TryGetValue(id, out float hp)) hp = HealthOf(ai.enemyType, OwnHealth(ai));
            hp -= force;
            health[id] = hp;
            try { HitMarkers.HitBack(ai, force, by, hp); } catch (Exception e) { Plugin.Log.LogWarning("Damage line not sent: " + e.Message); }
            if (hp > 0f) return;
            health.Remove(id);
            Plugin.Log.LogInfo($"{ai.enemyType.enemyName} killed (its health ran out).");
            try { ai.KillEnemyClientRpc(false); }
            catch (Exception e) { Plugin.Log.LogWarning($"{ai.enemyType.enemyName}'s own death failed ({e.Message}); removing it."); }
            Plugin.Instance.StartCoroutine(MakeSure(ai));
        }

        /// <summary>A monster whose own death doesn't take is removed (its body and drop come from the kill being noticed first).</summary>
        static IEnumerator MakeSure(EnemyAI ai)
        {
            yield return new WaitForSeconds(2f);
            if (ai == null || ai.isEnemyDead || !ai.IsSpawned) yield break;
            Plugin.Log.LogWarning($"{ai.enemyType.enemyName} didn't die on its own; removing it.");
            try { ai.isEnemyDead = true; ai.thisNetworkObject.Despawn(true); }
            catch (Exception e) { Plugin.Log.LogError($"Couldn't remove {ai.enemyType.enemyName}: {e.Message}"); }
        }

        /// <summary>For the danger table: a monster's health in this game (Extermination Crew's setting, when it's in charge).</summary>
        internal static bool TryHealth(EnemyType t, int own, out int hp, params int[] olds)
        {
            hp = 0;
            if (!Active) return false;
            hp = HealthOf(t, own, olds);
            return true;
        }
    }
}
