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
    /// before it can know). The same kind of monster can't land another one within 1 s (their kill code often runs every frame).
    /// Forest Giant and Masked grabs (queue 24b, her words 2026-12-12: "they only play the full forest giant animation when they actually are
    /// able to kill the player ... Same with masked, they'll grab you and they'll deal that damage and then like let go of you, and then there's
    /// a cooldown and then they can try and grab you again"): when the grab starts, the grabbed player's machine deals the damage at once. If
    /// it would kill, the player is held at 0 health and the full animation plays and kills them as the game does; if not, the monster lets go
    /// on every machine 0.8 s later, and it can't grab that player again for GrabCooldown seconds. A doomed player who is rescued (the giant is
    /// stunned mid-grab) keeps the health they had before the grab, and takes only the fall when dropped (her answer 2026-12-12, Q98: "If the
    /// giant is stunned before it eats you, you take no damage other than the fall damage of being dropped").</summary>
    [HarmonyPatch]
    internal static class NoInstantKills
    {
        const string SurvivedMsg = "ExterminationCrew.Survived", LetGoMsg = "ExterminationCrew.LetGo", LetGoAllMsg = "ExterminationCrew.LetGoAll";
        internal static ConfigEntry<float> GrabCooldown;
        static bool holdDeath, wouldDie;
        static readonly HashSet<ulong> doomed = new HashSet<ulong>();                   // players (client id) a grab will finish
        static readonly Dictionary<ulong, float> grabFreeUntil = new Dictionary<ulong, float>();   // monster NetworkObjectId -> time (local player)
        static EnemyAI touching;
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
            GrabCooldown = cfg.Bind("Monster damage", "GrabCooldown", 5f, new ConfigDescription(
                "Seconds before a Forest Giant or Masked that grabbed a player without killing them can grab that player again.", new AcceptableValueRange<float>(0f, 60f)));
        }

        // ---------- where monsters live ----------
        [HarmonyPostfix, HarmonyPatch(typeof(StartOfRound), "Start")]
        static void AtLobby()
        {
            lastHit.Clear(); spawnedAt.Clear(); monsterMods.Clear(); doomed.Clear(); grabFreeUntil.Clear();
            var game = typeof(EnemyAI).Assembly;
            foreach (var r in Danger.Ratings)
            {
                var ai = r.Type?.enemyPrefab?.GetComponentInChildren<EnemyAI>(true);
                if (ai != null && ai.GetType().Assembly != game) monsterMods.Add(ai.GetType().Assembly);
            }
            var nm = NetworkManager.Singleton;
            if (nm?.CustomMessagingManager == null) return;
            if (nm.IsServer)
            {
                nm.CustomMessagingManager.RegisterNamedMessageHandler(SurvivedMsg, (from, r) => { r.ReadValueSafe(out int player); Survived(player); });
                nm.CustomMessagingManager.RegisterNamedMessageHandler(LetGoMsg, (from, r) => { r.ReadValueSafe(out ulong id); LetGoEveryone(id); });
            }
            nm.CustomMessagingManager.RegisterNamedMessageHandler(LetGoAllMsg, (from, r) => { r.ReadValueSafe(out ulong id); LetGoHere(id); });
        }

        [HarmonyPrefix, HarmonyPatch(typeof(StartOfRound), "OnDestroy")]
        static void Unhook()
        {
            var m = NetworkManager.Singleton?.CustomMessagingManager;
            m?.UnregisterNamedMessageHandler(SurvivedMsg); m?.UnregisterNamedMessageHandler(LetGoMsg); m?.UnregisterNamedMessageHandler(LetGoAllMsg);
        }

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
            if (holdDeath) { wouldDie = true; return false; }   // a grab's damage would kill: held for the full animation
            if (inner) { spawnBody = spawnBodyWas; positionOffset = offsetWas; setOverrideDropItems = dropWas; return true; }   // the damage killed: die as the monster meant
            if (__instance != null && doomed.Remove(__instance.playerClientId)) return true;   // the grab that would kill finishes it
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

        // ---------- Forest Giant and Masked grabs ----------
        [HarmonyPrefix, HarmonyPatch(typeof(ForestGiantAI), nameof(ForestGiantAI.OnCollideWithPlayer))]
        static bool GiantTouch(ForestGiantAI __instance) => Touch(__instance);
        [HarmonyPostfix, HarmonyPatch(typeof(ForestGiantAI), nameof(ForestGiantAI.OnCollideWithPlayer))]
        static void GiantTouched() => touching = null;
        [HarmonyPrefix, HarmonyPatch(typeof(MaskedPlayerEnemy), nameof(MaskedPlayerEnemy.OnCollideWithPlayer))]
        static bool MaskedTouch(MaskedPlayerEnemy __instance) => Touch(__instance);
        [HarmonyPostfix, HarmonyPatch(typeof(MaskedPlayerEnemy), nameof(MaskedPlayerEnemy.OnCollideWithPlayer))]
        static void MaskedTouched() => touching = null;

        /// <summary>On the touched player's machine: no grab during the cooldown; otherwise remember who is touching, for the grab call below.</summary>
        internal static bool Touch(EnemyAI e)
        {
            if (!Active || e == null || !e.IsSpawned) return true;
            if (grabFreeUntil.TryGetValue(e.NetworkObjectId, out float t) && Time.realtimeSinceStartup < t) return false;
            touching = e; return true;
        }

        [HarmonyPrefix, HarmonyPatch(typeof(ForestGiantAI), nameof(ForestGiantAI.GrabPlayerServerRpc))]
        static void GiantGrab(ForestGiantAI __instance, int playerId) => Grab(__instance, playerId);
        [HarmonyPrefix, HarmonyPatch(typeof(MaskedPlayerEnemy), nameof(MaskedPlayerEnemy.KillPlayerAnimationServerRpc))]
        static void MaskedGrab(MaskedPlayerEnemy __instance, int playerObjectId) => Grab(__instance, playerObjectId);

        /// <summary>The grabbed player's machine, as the grab starts: the hand's damage now; the full animation only if it kills.</summary>
        static void Grab(EnemyAI e, int playerId)
        {
            if (touching != e) return;                 // only the call the touch made (not the host running the call it was sent)
            touching = null;
            try
            {
                var p = GameNetworkManager.Instance?.localPlayerController;
                if (p == null || (int)p.playerClientId != playerId || p.isPlayerDead || doomed.Contains(p.playerClientId)) return;
                int before = p.health;
                wouldDie = false; holdDeath = true;
                try { p.DamagePlayer(Damage, true, true, e is ForestGiantAI ? CauseOfDeath.Crushing : CauseOfDeath.Strangulation, 0, false, Vector3.zero); }
                finally { holdDeath = false; }
                string who = e.enemyType?.enemyName ?? e.GetType().Name;
                lastHit[e.GetType().FullName + "|" + p.playerClientId] = Time.realtimeSinceStartup + 8f;   // its own kill call later does nothing more
                if (wouldDie)
                {
                    doomed.Add(p.playerClientId);
                    Plugin.Log.LogInfo($"{who} grabbed {p.playerUsername}: {before} health, the grab kills (full animation).");
                    Plugin.Instance.StartCoroutine(Rescued(p, e, before));
                    return;
                }
                Plugin.Log.LogInfo($"{who} grabbed {p.playerUsername}: took {before - p.health} health ({p.health} left), so it lets go.");
                grabFreeUntil[e.NetworkObjectId] = Time.realtimeSinceStartup + 0.8f + (GrabCooldown?.Value ?? 5f);
                Plugin.Instance.StartCoroutine(LetGoSoon(e.NetworkObjectId));
            }
            catch (Exception x) { holdDeath = false; Plugin.Log.LogError("A grab's damage failed, so the game's own grab goes on: " + x); }
        }

        static IEnumerator LetGoSoon(ulong id)
        {
            yield return new WaitForSeconds(0.8f);
            var nm = NetworkManager.Singleton;
            if (nm == null) yield break;
            if (nm.IsServer) LetGoEveryone(id);
            else using (var w = new FastBufferWriter(16, Allocator.Temp)) { w.WriteValueSafe(id); nm.CustomMessagingManager.SendNamedMessage(LetGoMsg, NetworkManager.ServerClientId, w); }
        }

        /// <summary>Host: the monster lets go on every machine.</summary>
        static void LetGoEveryone(ulong id)
        {
            var nm = NetworkManager.Singleton;
            var others = nm.ConnectedClientsIds.Where(c => c != NetworkManager.ServerClientId).ToList();
            if (others.Count > 0)
                using (var w = new FastBufferWriter(16, Allocator.Temp)) { w.WriteValueSafe(id); nm.CustomMessagingManager.SendNamedMessage(LetGoAllMsg, others, w); }
            LetGoHere(id);
        }

        static void LetGoHere(ulong id)
        {
            try
            {
                if (!NetworkManager.Singleton.SpawnManager.SpawnedObjects.TryGetValue(id, out var no) || no == null) return;
                var e = no.GetComponent<EnemyAI>();
                if (e == null) return;
                var held = e.inSpecialAnimationWithPlayer;
                if (e is ForestGiantAI) AccessTools.Method(typeof(ForestGiantAI), "StopKillAnimation").Invoke(e, null);
                e.CancelSpecialAnimationWithPlayer();
                if (held != null && held.IsOwner)
                {
                    held.inSpecialInteractAnimation = false; held.inAnimationWithEnemy = null; held.disableLookInput = false;
                    // set down on the ground below, so the drop from the hand isn't a fall (a 15-damage fall in the 2026-12-12 test)
                    if (Physics.Raycast(held.transform.position + Vector3.up * 0.5f, Vector3.down, out var ground, 30f, StartOfRound.Instance.collidersAndRoomMaskAndDefault, QueryTriggerInteraction.Ignore))
                        held.TeleportPlayer(ground.point);
                    held.ResetFallGravity();
                }
            }
            catch (Exception x) { Plugin.Log.LogWarning("A monster couldn't let go: " + x.Message); }
        }

        /// <summary>A doomed player whose grab ends without the kill (a stun) keeps the health they had before the grab; the drop's fall
        /// damage, if any, is the game's own.</summary>
        static IEnumerator Rescued(PlayerControllerB p, EnemyAI e, int before)
        {
            float end = Time.realtimeSinceStartup + 15f;
            yield return new WaitForSeconds(0.5f);
            while (Time.realtimeSinceStartup < end && p != null && !p.isPlayerDead && p.inAnimationWithEnemy == e && e != null && !e.isEnemyDead) yield return null;
            if (p == null || p.isPlayerDead || !doomed.Remove(p.playerClientId)) yield break;
            if (Time.realtimeSinceStartup >= end) { Plugin.Log.LogWarning($"{p.playerUsername}'s grab never finished; they die as it meant."); p.KillPlayer(Vector3.zero, true, CauseOfDeath.Crushing); yield break; }
            int hp = Mathf.Clamp(before, 1, 100);
            if (p.health < hp) { p.health = hp; p.criticallyInjured = hp < 10; HUDManager.Instance.UpdateHealthUI(hp, false); }
            Plugin.Log.LogInfo($"{p.playerUsername} got away from a grab that would have killed them; no damage from it ({p.health} health).");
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
