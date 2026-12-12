using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using BepInEx.Configuration;
using GameNetcodeStuff;
using HarmonyLib;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;

namespace ExterminationCrew
{
    /// <summary>No instant kills (queue 24, her words 2026-12-12: "instead of any monster getting to \"kill outright\", they do 100 damage
    /// (the amount of health a vanilla player has) instead? So that they actually interact with our damage reduction mods. This needs to
    /// apply dynamically to modded monsters as well").
    /// When a monster's code calls PlayerControllerB.KillPlayer on the dying player's own machine, the call becomes DamagePlayer(100) with
    /// the same cause of death, so armor and other damage reduction count; a monster is found by its code on the call stack (any EnemyAI,
    /// vanilla or modded, or another part of a monster mod's code that isn't an item). If the damage kills, the player dies just as the
    /// monster meant (same body or no body, same death animation). Other deaths (falls, traps, quicksand, the ship leaving) are untouched.
    /// A survivor is let go: a monster still holding them 3 s later lets go; a Masked's copy of them is taken away (the host spawns it
    /// before it can know). The same kind of monster can't land another one within 1 s (their kill code often runs every frame).</summary>
    [HarmonyPatch]
    internal static class NoInstantKills
    {
        const string SurvivedMsg = "ExterminationCrew.Survived";
        internal static ConfigEntry<bool> On;
        internal static ConfigEntry<int> KillDamage;

        internal static bool Active => Plugin.On && On != null && On.Value;
        internal static int Damage => KillDamage?.Value ?? 100;

        static bool inner;                       // DamagePlayer is running for us: its own KillPlayer goes through
        static bool spawnBodyWas; static Vector3 offsetWas; static bool dropWas;
        static readonly Dictionary<string, float> lastHit = new Dictionary<string, float>();
        static readonly HashSet<Assembly> monsterMods = new HashSet<Assembly>();
        static readonly Dictionary<ulong, float> spawnedAt = new Dictionary<ulong, float>();   // host: monster NetworkObjectId -> time

        internal static void Bind(ConfigFile cfg)
        {
            On = cfg.Bind("Monster damage", "NoInstantKills", true, new ConfigDescription(
                "A monster that would kill a player outright (Jester, Forest Giant, Bracken, modded monsters...) does damage instead, so armor and other damage reduction count. A player with no protection still dies. Each player's own setting counts for them."));
            KillDamage = cfg.Bind("Monster damage", "InstantKillDamage", 100, new ConfigDescription(
                "The damage a would-be instant kill does (100 = a full-health player with no protection).", new AcceptableValueRange<int>(1, 1000)));
        }

        // ---------- where monsters live ----------
        [HarmonyPostfix, HarmonyPatch(typeof(StartOfRound), "Start")]
        static void AtLobby()
        {
            lastHit.Clear(); spawnedAt.Clear(); monsterMods.Clear();
            var game = typeof(EnemyAI).Assembly;
            foreach (var r in Danger.Ratings)
            {
                var ai = r.Type?.enemyPrefab?.GetComponentInChildren<EnemyAI>(true);
                if (ai != null && ai.GetType().Assembly != game) monsterMods.Add(ai.GetType().Assembly);
            }
            var nm = NetworkManager.Singleton;
            if (nm?.CustomMessagingManager != null && nm.IsServer)
                nm.CustomMessagingManager.RegisterNamedMessageHandler(SurvivedMsg, (from, r) => { r.ReadValueSafe(out int player); Survived(player); });
        }

        [HarmonyPrefix, HarmonyPatch(typeof(StartOfRound), "OnDestroy")]
        static void Unhook() => NetworkManager.Singleton?.CustomMessagingManager?.UnregisterNamedMessageHandler(SurvivedMsg);

        [HarmonyPostfix, HarmonyPatch(typeof(EnemyAI), nameof(EnemyAI.Start))]
        static void Spawned(EnemyAI __instance)
        {
            if (__instance is MaskedPlayerEnemy && __instance.IsServer && __instance.IsSpawned) spawnedAt[__instance.NetworkObjectId] = Time.realtimeSinceStartup;
        }

        /// <summary>The monster type whose code made this call, or null (not a monster, or already damage).</summary>
        static Type Monster()
        {
            var game = typeof(EnemyAI).Assembly;
            foreach (var f in new StackTrace(2, false).GetFrames() ?? new StackFrame[0])
            {
                MethodBase m;
                try { m = Harmony.GetMethodFromStackframe(f); } catch { m = f.GetMethod(); }
                var t = m?.DeclaringType;
                if (t == null) continue;
                if (t == typeof(PlayerControllerB) && m.Name == nameof(PlayerControllerB.DamagePlayer)) return null;
                for (var o = t; o != null; o = o.DeclaringType)                       // coroutines and lambdas are nested types
                {
                    if (typeof(EnemyAI).IsAssignableFrom(o)) return o;
                    if (typeof(GrabbableObject).IsAssignableFrom(o)) return null;     // items (masks, jetpacks...) stay as they are
                }
                if (t.Assembly != game && monsterMods.Contains(t.Assembly) && typeof(Component).IsAssignableFrom(t)) return t;
            }
            return null;
        }

        [HarmonyPrefix, HarmonyPatch(typeof(PlayerControllerB), nameof(PlayerControllerB.KillPlayer)), HarmonyPriority(Priority.First)]
        static bool Kill(PlayerControllerB __instance, Vector3 bodyVelocity, ref bool spawnBody, CauseOfDeath causeOfDeath, int deathAnimation,
            ref Vector3 positionOffset, ref bool setOverrideDropItems)
        {
            if (inner) { spawnBody = spawnBodyWas; positionOffset = offsetWas; setOverrideDropItems = dropWas; return true; }   // the damage killed: die as the monster meant
            try
            {
                if (!Active || __instance == null || !__instance.IsOwner || __instance.isPlayerDead || !__instance.AllowPlayerDeath()) return true;
                var who = Monster();
                if (who == null) return true;
                string key = who.FullName + "|" + __instance.playerClientId;
                if (lastHit.TryGetValue(key, out float at) && Time.realtimeSinceStartup - at < 1f) return false;
                lastHit[key] = Time.realtimeSinceStartup;
                int before = __instance.health;
                spawnBodyWas = spawnBody; offsetWas = positionOffset; dropWas = setOverrideDropItems;
                inner = true;
                try { __instance.DamagePlayer(Damage, true, true, causeOfDeath, deathAnimation, false, bodyVelocity); }
                finally { inner = false; }
                if (__instance.isPlayerDead) return false;
                Plugin.Log.LogInfo($"{who.Name} would have killed {__instance.playerUsername} outright; took {before - __instance.health} health instead ({__instance.health} left).");
                var holder = __instance.inAnimationWithEnemy;
                Plugin.Instance.StartCoroutine(LetGo(__instance, holder));
                var nm = NetworkManager.Singleton;
                if (who == typeof(MaskedPlayerEnemy) || holder is MaskedPlayerEnemy)
                {
                    if (nm.IsServer) Survived((int)__instance.playerClientId);
                    else using (var w = new FastBufferWriter(8, Allocator.Temp)) { w.WriteValueSafe((int)__instance.playerClientId); nm.CustomMessagingManager.SendNamedMessage(SurvivedMsg, NetworkManager.ServerClientId, w); }
                }
                return false;
            }
            catch (Exception e) { inner = false; Plugin.Log.LogError("No instant kills failed, so the kill goes through: " + e); return true; }
        }

        /// <summary>A monster still holding a survivor 3 s later lets go (most let go themselves once no body appears).</summary>
        static IEnumerator LetGo(PlayerControllerB p, EnemyAI holder)
        {
            yield return new WaitForSeconds(3f);
            if (p == null || p.isPlayerDead || holder == null || p.inAnimationWithEnemy != holder) yield break;
            try { holder.CancelSpecialAnimationWithPlayer(); }
            catch (Exception e) { Plugin.Log.LogWarning($"{holder.enemyType?.enemyName} couldn't let go of {p.playerUsername}: {e.Message}"); }
            if (p.inAnimationWithEnemy == holder) { p.inSpecialInteractAnimation = false; p.snapToServerPosition = false; p.inAnimationWithEnemy = null; }
        }

        /// <summary>Host: a player survived a Masked; the copy of them it made is taken away.</summary>
        static void Survived(int player) => Plugin.Instance.StartCoroutine(TakeCopy(player));

        static IEnumerator TakeCopy(int player)
        {
            yield return new WaitForSeconds(1f);
            var p = StartOfRound.Instance?.allPlayerScripts?.ElementAtOrDefault(player);
            if (p == null || p.isPlayerDead) yield break;
            foreach (var m in UnityEngine.Object.FindObjectsOfType<MaskedPlayerEnemy>())
                if (m != null && m.mimickingPlayer == p && m.IsSpawned && spawnedAt.TryGetValue(m.NetworkObjectId, out float t) && Time.realtimeSinceStartup - t < 6f)
                {
                    Plugin.Log.LogInfo($"{p.playerUsername} survived a Masked, so its copy of them is taken away.");
                    try { m.NetworkObject.Despawn(true); } catch (Exception e) { Plugin.Log.LogWarning("Couldn't take the copy away: " + e.Message); }
                }
            if (p.redirectToEnemy is MaskedPlayerEnemy) p.redirectToEnemy = null;
        }
    }
}
