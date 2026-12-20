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
    /// the setting (0.4.5; it was held at 10000 before, which hid other mods' kill messages). Monsters the game marks "can't die" are marked killable at launch.
    /// When Everything Can Die Alternative is installed, Extermination Crew turns it off (her words 2026-12-12: "code inside of itself to just
    /// turn off everything can die if it detects that everything can die is installed"): all of its Harmony patches (one ID) are removed
    /// at the main menu and again before each lobby, so only one mod ever takes health.</summary>
    [HarmonyPatch]
    internal static class Killable
    {
        const string HitMsg = "ExterminationCrew.Hit";
        const string EcdaGuid = "nwnt.EverythingCanDieAlternative";

        internal static ConfigEntry<bool> AllKillable;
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

        [HarmonyPrefix, HarmonyPatch(typeof(MenuManager), "Start")]
        static void AtMenu() => TurnOffEcda();

        internal static void Bind(ConfigFile cfg)
        {
            AllKillable = cfg.Bind("Monster health", "EveryMonsterKillable", true, new ConfigDescription(
                "Every monster can be killed, with the health set below for each (made once the monsters are known, at the first lobby). " +
                "Turns Everything Can Die Alternative off when it is installed (only one mod should take health); set this to false to use that mod instead. Host's settings count."));
        }

        static string Key(string name) => new string((name ?? "").Where(c => char.IsLetterOrDigit(c) || c == ' ' || c == '-').ToArray()).Trim();

        /// <summary>The health setting for a monster, made the first time it's asked for (default: its own health from the database or prefab).</summary>
        /// <param name="oldDefault">The default an older run would have written before a hand-written health (MonsterTable) existed: a
        /// setting still at that number was never changed by the pack, so it moves to the hand-written one.</param>
        internal static int HealthOf(EnemyType t, int own, int oldDefault = -1)
        {
            if (t == null) return Math.Max(1, own);
            string key = Key(t.enemyName);
            if (key.Length == 0) return Math.Max(1, own);
            if (!healthSettings.TryGetValue(key, out var e))
            {
                e = Plugin.Instance.Config.Bind("Monster health", key, Math.Max(1, own), new ConfigDescription(
                    $"Hits with a shovel (1 each) to kill {t.enemyName}. Default: its own health.", new AcceptableValueRange<int>(1, 500)));
                healthSettings[key] = e;
                if (oldDefault > 0 && oldDefault != own && e.Value == oldDefault)
                {
                    e.Value = Math.Max(1, own);
                    Plugin.Log.LogInfo($"Monster health/{key}: {oldDefault} was the old default (its own health); now {e.Value}, its hand-written health.");
                }
            }
            return Math.Max(1, e.Value);
        }

        static int OwnHealth(EnemyAI ai)
        {
            var r = Danger.Ratings.FirstOrDefault(x => x.Type == ai.enemyType);
            return r != null ? r.OwnHealth : Math.Max(1, ai.enemyType?.enemyPrefab?.GetComponentInChildren<EnemyAI>(true)?.enemyHP ?? 3);
        }

        // ---------- launch: every monster type the moons know is marked killable (on every machine, so the game's KillEnemy runs) ----------
        [HarmonyPrefix, HarmonyPatch(typeof(StartOfRound), "Start")]
        static void BeforeLobby() => TurnOffEcda();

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
                                if (s?.enemyType != null && !s.enemyType.canDie && !Traps.Is(s.enemyType)) { s.enemyType.canDie = true; marked++; }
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

        [HarmonyPrefix, HarmonyPatch(typeof(StartOfRound), "OnDestroy")]
        static void Unhook()
        {
            NetworkManager.Singleton?.CustomMessagingManager?.UnregisterNamedMessageHandler(HitMsg);
            health.Clear();
        }

        // ---------- each monster: the game's own health starts at the setting on every machine (since 0.4.5), so mods that read it (Hitmarker's
        // kill messages, health bars) see the real number; 0.4.2 to 0.4.4 held it at 10000, which hid every kill message ----------
        [HarmonyPostfix, HarmonyPatch(typeof(EnemyAI), nameof(EnemyAI.Start)), HarmonyPriority(Priority.Last)]
        static void Spawned(EnemyAI __instance)
        {
            if (!Active || __instance == null || __instance.enemyType == null) return;
            // Traps (can't move: the Vile Vending Machine, Spark Tower...) keep the game's own rules: "killing" the vending machine left it
            // half-working, with errors each time it took an item (her report 2026-12-20: "it should be dealt with as other traps are")
            if (Traps.Is(__instance)) return;
            if (!__instance.enemyType.canDie) __instance.enemyType.canDie = true;   // types added after launch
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
        internal static bool TryHealth(EnemyType t, int own, out int hp, int oldDefault = -1)
        {
            hp = 0;
            if (!Active) return false;
            hp = HealthOf(t, own, oldDefault);
            return true;
        }
    }
}
