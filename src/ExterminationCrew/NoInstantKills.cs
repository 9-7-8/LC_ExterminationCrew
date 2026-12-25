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
    /// giant is stunned before it eats you, you take no damage other than the fall damage of being dropped").
    /// Also (queue item 44, her words 2026-12-18: "no monster should truly one-shot. All monsters, modded or vanilla, which "one-shot"
    /// should instead deal 100 damage"): the host's settings count and reach everyone (message ExterminationCrew.KillRules); a survivor
    /// gets a short grace (Monster damage/KillGraceSeconds, 3 s) in which no monster's code can hurt or kill them; and the monster lets go
    /// at once on every machine: a Kidnapper Fox stops reeling in and drops its kill animation, a Bracken ends its kill animation, the
    /// Ghost Girl stops chasing, any other monster that holds the player cancels its special animation with them. Not changed: falls,
    /// quicksand, drowning, the Company's monster, traps and items (none of them is a monster's code).</summary>
    [HarmonyPatch]
    internal static class NoInstantKills
    {
        const string SurvivedMsg = "ExterminationCrew.Survived", LetGoMsg = "ExterminationCrew.LetGo", LetGoAllMsg = "ExterminationCrew.LetGoAll", RulesMsg = "ExterminationCrew.KillRules";
        internal static ConfigEntry<float> GrabCooldown, Grace;
        // the host's settings, as it sent them; null until they arrive, then the host's count on a guest's machine
        static bool? hostOn; static int? hostDamage; static float? hostCooldown, hostGrace;
        static float graceUntil = -1f; static bool graceSaid;
        static bool holdDeath, wouldDie;
        static readonly HashSet<ulong> doomed = new HashSet<ulong>();                   // players (client id) a grab will finish
        static readonly Dictionary<ulong, float> grabFreeUntil = new Dictionary<ulong, float>();   // monster NetworkObjectId -> time (local player)
        static EnemyAI touching;
        internal static ConfigEntry<bool> On;
        internal static ConfigEntry<int> KillDamage;

        static bool Guest => NetworkManager.Singleton != null && NetworkManager.Singleton.IsConnectedClient && !NetworkManager.Singleton.IsServer;
        internal static bool Active => Plugin.On && On != null && (Guest && hostOn.HasValue ? hostOn.Value : On.Value);
        internal static int Damage => Guest && hostDamage.HasValue ? hostDamage.Value : KillDamage?.Value ?? 100;
        /// <summary>A would-be kill's damage for this monster: InstantKillDamage, or its auto-balanced cap when lower (AutoBalance.cs).</summary>
        internal static int DamageFor(Type who) { int cap = AutoBalance.CapFor(who); return cap > 0 ? Math.Min(cap, Damage) : Damage; }
        /// <summary>DamagePlayer is running for a converted kill or a grab: its damage is already the monster's own.</summary>
        internal static bool Converting => inner || holdDeath;
        static float Cooldown => Guest && hostCooldown.HasValue ? hostCooldown.Value : GrabCooldown?.Value ?? 5f;
        static float GraceTime => Guest && hostGrace.HasValue ? hostGrace.Value : Grace?.Value ?? 3f;

        static bool inner;                       // DamagePlayer is running for us: its own KillPlayer goes through
        static bool spawnBodyWas; static Vector3 offsetWas; static bool dropWas;
        static readonly Dictionary<string, float> lastHit = new Dictionary<string, float>();
        static readonly HashSet<Assembly> monsterMods = new HashSet<Assembly>();
        static readonly Dictionary<ulong, float> spawnedAt = new Dictionary<ulong, float>();   // host: monster NetworkObjectId -> time

        internal static void Bind(ConfigFile cfg)
        {
            On = cfg.Bind("Monster damage", "NoInstantKills", true, new ConfigDescription(
                "A monster that would kill a player outright (Jester, Forest Giant, Bracken, Kidnapper Fox, Ghost Girl, modded monsters...) does damage instead (InstantKillDamage), so armor, extra health and other damage reduction count, and lets go of a player who survives. A player with no protection at full health (100) still dies to 100 damage. Falls, quicksand, drowning, traps and the Company's monster are unchanged. The host's setting counts for everyone."));
            KillDamage = cfg.Bind("Monster damage", "InstantKillDamage", 100, new ConfigDescription(
                "The damage a would-be instant kill does (100 = a full-health player with no protection). The host's setting counts.", new AcceptableValueRange<int>(1, 1000)));
            GrabCooldown = cfg.Bind("Monster damage", "GrabCooldown", 5f, new ConfigDescription(
                "Seconds before a Forest Giant or Masked that grabbed a player without killing them can grab that player again. The host's setting counts.", new AcceptableValueRange<float>(0f, 60f)));
            Grace = cfg.Bind("Monster damage", "KillGraceSeconds", 3f, new ConfigDescription(
                "After surviving a would-be instant kill or a grab, seconds in which no monster can hurt that player, so they can get away (the Kidnapper Fox would otherwise bite again at once). 0 = none. The host's setting counts.", new AcceptableValueRange<float>(0f, 10f)));
            foreach (var e in new ConfigEntryBase[] { On, KillDamage, GrabCooldown, Grace })
                switch (e)
                {
                    case ConfigEntry<bool> b: b.SettingChanged += (_, __) => SendRules(null); break;
                    case ConfigEntry<int> i: i.SettingChanged += (_, __) => SendRules(null); break;
                    case ConfigEntry<float> f: f.SettingChanged += (_, __) => SendRules(null); break;
                }
        }

        // ---------- where monsters live ----------
        [HarmonyPostfix, HarmonyPatch(typeof(StartOfRound), "Start")]
        static void AtLobby()
        {
            lastHit.Clear(); spawnedAt.Clear(); monsterMods.Clear(); copyTypes.Clear(); doomed.Clear(); grabFreeUntil.Clear();
            hostOn = null; hostDamage = null; hostCooldown = null; hostGrace = null; graceUntil = -1f;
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
                nm.CustomMessagingManager.RegisterNamedMessageHandler(LetGoMsg, (from, r) => { r.ReadValueSafe(out ulong id); r.ReadValueSafe(out int p); LetGoEveryone(id, p); });
            }
            else nm.CustomMessagingManager.RegisterNamedMessageHandler(RulesMsg, (from, r) =>
            {
                r.ReadValueSafe(out bool on); r.ReadValueSafe(out int dmg); r.ReadValueSafe(out float cd); r.ReadValueSafe(out float grace);
                hostOn = on; hostDamage = dmg; hostCooldown = cd; hostGrace = grace;
                Plugin.Log.LogInfo($"No instant kills, the host's rules: {(on ? "on" : "off")}, {dmg} damage, grace {grace:0.#} s, grab cooldown {cd:0.#} s.");
            });
            nm.CustomMessagingManager.RegisterNamedMessageHandler(LetGoAllMsg, (from, r) => { r.ReadValueSafe(out ulong id); r.ReadValueSafe(out int p); LetGoHere(id, p); });
        }

        // Patched because a lobby ends here: the handlers and the host's rules belong to that lobby.
        [HarmonyPrefix, HarmonyPatch(typeof(StartOfRound), "OnDestroy")]
        static void Unhook()
        {
            var m = NetworkManager.Singleton?.CustomMessagingManager;
            m?.UnregisterNamedMessageHandler(SurvivedMsg); m?.UnregisterNamedMessageHandler(LetGoMsg); m?.UnregisterNamedMessageHandler(LetGoAllMsg); m?.UnregisterNamedMessageHandler(RulesMsg);
            hostOn = null; hostDamage = null; hostCooldown = null; hostGrace = null;
        }

        // Patched to know when each Masked came into the level.
        [HarmonyPostfix, HarmonyPatch(typeof(EnemyAI), nameof(EnemyAI.Start))]
        static void Spawned(EnemyAI __instance)
        {
            if (__instance is MaskedPlayerEnemy && __instance.IsServer && __instance.IsSpawned) spawnedAt[__instance.NetworkObjectId] = Time.realtimeSinceStartup;
        }

        /// <summary>Host: the rules to every guest (or one, when it asks for the counts after joining).</summary>
        internal static void SendRules(ulong? to)
        {
            var nm = NetworkManager.Singleton;
            if (nm?.CustomMessagingManager == null || !nm.IsServer || On == null) return;
            using (var w = new FastBufferWriter(16, Allocator.Temp))
            {
                w.WriteValueSafe(On.Value); w.WriteValueSafe(KillDamage.Value); w.WriteValueSafe(GrabCooldown.Value); w.WriteValueSafe(Grace.Value);
                if (to.HasValue) { if (to.Value != NetworkManager.ServerClientId) nm.CustomMessagingManager.SendNamedMessage(RulesMsg, to.Value, w); }
                else Hunt.ToClients(RulesMsg, w);
            }
        }

        static bool InGrace => Time.realtimeSinceStartup < graceUntil;

        static void StartGrace(PlayerControllerB p, string why)
        {
            float g = GraceTime;
            if (g <= 0f) return;
            graceUntil = Time.realtimeSinceStartup + g; graceSaid = false;
            Plugin.Log.LogInfo($"{p.playerUsername} has {g:0.#} s of grace from monsters ({why}).");
        }

        /// <summary>The survivor's machine, during the grace: a monster's damage does nothing (falls and the like still hurt).</summary>
        [HarmonyPrefix, HarmonyPatch(typeof(PlayerControllerB), nameof(PlayerControllerB.DamagePlayer)), HarmonyPriority(Priority.First)]
        static bool GraceDamage(PlayerControllerB __instance)
        {
            if (inner || holdDeath || !InGrace || __instance == null || !__instance.IsOwner || !Active) return true;
            Type who;
            try { who = Monster(true); } catch { return true; }
            if (who == null) return true;
            if (!graceSaid) { graceSaid = true; Plugin.Log.LogInfo($"{who.Name}'s hit on {__instance.playerUsername} did nothing (grace)."); }
            return false;
        }

        static readonly System.Text.RegularExpressions.Regex Copy = new System.Text.RegularExpressions.Regex(@"([\w.+/`$<>]+?)::([\w.<>|]+)", System.Text.RegularExpressions.RegexOptions.Compiled);
        static readonly Dictionary<string, Type> copyTypes = new Dictionary<string, Type>();

        /// <summary>The type whose code this frame is, and the method's name. A method another mod patches runs as a copy with no type of its
        /// own ("DMD&lt;DressGirlAI::OnCollideWithPlayer&gt;"); when Harmony can't say what it's a copy of, the type is read from that name.
        /// (With Coroner installed the Ghost Girl's touch is such a copy, so without this she would still kill outright.)</summary>
        static Type Owner(StackFrame f, out string name)
        {
            MethodBase m = null;
            try { m = Harmony.GetMethodFromStackframe(f); } catch { /* Harmony can't say what this frame is a copy of: the frame's own method is asked next */ }
            if (m?.DeclaringType == null) try { m = f.GetMethod(); } catch { /* a frame with no method to give: read from its name below */ }
            name = m?.Name;
            if (m?.DeclaringType != null) return m.DeclaringType;
            string full = name;
            if (full == null || full.IndexOf("::", StringComparison.Ordinal) < 0)
                try { full = internalName?.Invoke(f, null) as string; } catch { /* the runtime has no internal name for this frame: its owner stays unknown */ }
            if (string.IsNullOrEmpty(full)) return null;
            int lt = full.IndexOf("DMD<", StringComparison.Ordinal);
            var hit = Copy.Match(lt >= 0 ? full.Substring(lt + 4) : full);
            if (!hit.Success) return null;
            name = hit.Groups[2].Value.TrimEnd('>');
            string type = hit.Groups[1].Value.Replace('/', '+');
            if (copyTypes.TryGetValue(type, out var known)) return known;
            var t = TypeFinder.Find(type);
            if (t == null && type.IndexOf('.') < 0)   // Harmony can leave the namespace out
            {
                if (type == nameof(PlayerControllerB)) t = typeof(PlayerControllerB);
                else foreach (var a in monsterMods)
                    {
                        try { t = a.GetTypes().FirstOrDefault(x => x.Name == type); } catch (ReflectionTypeLoadException e) { t = e.Types.FirstOrDefault(x => x != null && x.Name == type); }
                        if (t != null) break;
                    }
            }
            return copyTypes[type] = t;
        }
        static readonly MethodInfo internalName = typeof(StackFrame).GetMethod("GetInternalMethodName", BindingFlags.Instance | BindingFlags.NonPublic);
        // the monsters' own "let go" code, looked up once
        static readonly MethodInfo girlStopChasing = AccessTools.Method(typeof(DressGirlAI), "StopChasing");
        static readonly MethodInfo foxCancelReeling = AccessTools.Method(typeof(BushWolfEnemy), "CancelReelingPlayerIn");
        static readonly MethodInfo foxCancelKill = AccessTools.Method(typeof(BushWolfEnemy), "CancelKillAnimation");
        static readonly MethodInfo giantStopKill = AccessTools.Method(typeof(ForestGiantAI), "StopKillAnimation");

#if DEBUG
        /// <summary>Debug builds: what was on the stack when a death was let through with no monster found.</summary>
        static void SayStack()
        {
            var names = new List<string>();
            foreach (var f in (new StackTrace(2, false).GetFrames() ?? new StackFrame[0]).Take(12)) { var t = Owner(f, out string n); names.Add($"{t?.FullName ?? "?"}.{n ?? "?"}"); }
            Plugin.Log.LogInfo("No instant kills: no monster found for this death; frames: " + string.Join(" < ", names));
        }
#endif

        /// <summary>The monster type whose code made this call, or null (not a monster, or already damage). fromDamage: called from inside
        /// DamagePlayer itself, whose own frame is skipped.</summary>
        internal static Type Monster(bool fromDamage = false)
        {
            var game = typeof(EnemyAI).Assembly;
            bool skipped = !fromDamage;
            foreach (var f in new StackTrace(2, false).GetFrames() ?? new StackFrame[0])
            {
                var t = Owner(f, out string name);
                if (t == null) continue;
                if (t == typeof(PlayerControllerB) && name == nameof(PlayerControllerB.DamagePlayer)) { if (!skipped) { skipped = true; continue; } return null; }
                for (var o = t; o != null; o = o.DeclaringType)                       // coroutines and lambdas are nested types
                {
                    if (typeof(EnemyAI).IsAssignableFrom(o)) return o;
                    if (typeof(GrabbableObject).IsAssignableFrom(o)) return null;     // items (masks, jetpacks...) stay as they are
                }
                if (t.Assembly != game && monsterMods.Contains(t.Assembly) && typeof(Component).IsAssignableFrom(t)) return t;
            }
            return null;
        }

        // Patched first because every kill of a player comes through here: a monster's outright kill becomes damage instead.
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
                if (who == null)
                {
#if DEBUG
                    SayStack();
#endif
                    return true;
                }
                if (InGrace) { if (!graceSaid) { graceSaid = true; Plugin.Log.LogInfo($"{who.Name}'s kill on {__instance.playerUsername} did nothing (grace)."); } return false; }
                string key = who.FullName + "|" + __instance.playerClientId;
                if (lastHit.TryGetValue(key, out float at) && Time.realtimeSinceStartup - at < 1f) return false;
                lastHit[key] = Time.realtimeSinceStartup;
                int before = __instance.health;
                spawnBodyWas = spawnBody; offsetWas = positionOffset; dropWas = setOverrideDropItems;
                inner = true;
                try { __instance.DamagePlayer(DamageFor(who), true, true, causeOfDeath, deathAnimation, false, bodyVelocity); }
                finally { inner = false; }
                if (__instance.isPlayerDead) return false;
                Plugin.Log.LogInfo($"{who.Name} would have killed {__instance.playerUsername} outright; took {before - __instance.health} health instead ({__instance.health} left).");
                var holder = __instance.inAnimationWithEnemy;
                Plugin.Instance.StartCoroutine(LetGo(__instance, holder));
                StartGrace(__instance, who.Name);
                Release(__instance, holder != null ? holder : Nearest(who, __instance));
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
        // Patched because a grab starts with the monster touching the player, on that player's machine.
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

        // Patched because these are the calls the touched player's game makes to start the grab.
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
                try { p.DamagePlayer(DamageFor(e.GetType()), true, true, e is ForestGiantAI ? CauseOfDeath.Crushing : CauseOfDeath.Strangulation, 0, false, Vector3.zero); }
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
                grabFreeUntil[e.NetworkObjectId] = Time.realtimeSinceStartup + 0.8f + Cooldown;
                StartGrace(p, who + "'s grab");
                Plugin.Instance.StartCoroutine(LetGoSoon(e.NetworkObjectId, (int)p.playerClientId, 0.8f));
            }
            catch (Exception x) { holdDeath = false; Plugin.Log.LogError("A grab's damage failed, so the game's own grab goes on: " + x); }
        }

        /// <summary>The nearest live monster of this kind within 15 m of the player (the one whose code just tried to kill them).</summary>
        static EnemyAI Nearest(Type who, PlayerControllerB p)
        {
            var list = RoundManager.Instance?.SpawnedEnemies;
            if (list == null || who == null || p == null) return null;
            return list.Where(e => e != null && !e.isEnemyDead && who.IsInstanceOfType(e) && Vector3.Distance(e.transform.position, p.transform.position) < 15f)
                .OrderBy(e => Vector3.Distance(e.transform.position, p.transform.position)).FirstOrDefault();
        }

        /// <summary>The survivor's machine: the monster that tried to kill them lets go. The Ghost Girl (owned by the player she haunts)
        /// stops chasing here; every other monster lets go on every machine through the host.</summary>
        static void Release(PlayerControllerB p, EnemyAI e)
        {
            if (e == null || !e.IsSpawned) return;
            if (e is DressGirlAI girl) { Plugin.Instance.StartCoroutine(GirlStops(girl, p)); return; }
            Plugin.Instance.StartCoroutine(LetGoSoon(e.NetworkObjectId, (int)p.playerClientId, 0.3f));
        }

        static IEnumerator GirlStops(DressGirlAI girl, PlayerControllerB p)
        {
            yield return null;   // after the rest of her touch code (she hides and goes quiet)
            if (girl == null || !girl.IsOwner || girl.currentBehaviourStateIndex != 1) yield break;
            try { girlStopChasing.Invoke(girl, null); Plugin.Log.LogInfo($"The Ghost Girl stops chasing {p.playerUsername} (survived)."); }
            catch (Exception x) { Plugin.Log.LogWarning("The Ghost Girl couldn't stop chasing: " + (x.InnerException ?? x).Message); }
        }

        static IEnumerator LetGoSoon(ulong id, int player, float after)
        {
            yield return new WaitForSeconds(after);
            var nm = NetworkManager.Singleton;
            if (nm == null) yield break;
            if (nm.IsServer) LetGoEveryone(id, player);
            else using (var w = new FastBufferWriter(16, Allocator.Temp)) { w.WriteValueSafe(id); w.WriteValueSafe(player); nm.CustomMessagingManager.SendNamedMessage(LetGoMsg, NetworkManager.ServerClientId, w); }
        }

        /// <summary>Host: the monster lets go on every machine.</summary>
        static void LetGoEveryone(ulong id, int player)
        {
            var nm = NetworkManager.Singleton;
            var others = nm.ConnectedClientsIds.Where(c => c != NetworkManager.ServerClientId).ToList();
            if (others.Count > 0)
                using (var w = new FastBufferWriter(16, Allocator.Temp)) { w.WriteValueSafe(id); w.WriteValueSafe(player); nm.CustomMessagingManager.SendNamedMessage(LetGoAllMsg, others, w); }
            LetGoHere(id, player);
        }

        /// <summary>Lets go of the player (or of whoever it holds, player -1): only a hold on that player is undone, never one on someone else.</summary>
        static void LetGoHere(ulong id, int player)
        {
            try
            {
                if (!NetworkManager.Singleton.SpawnManager.SpawnedObjects.TryGetValue(id, out var no) || no == null) return;
                var e = no.GetComponent<EnemyAI>();
                if (e == null) return;
                var held = e.inSpecialAnimationWithPlayer;
                var p = player >= 0 ? StartOfRound.Instance?.allPlayerScripts?.ElementAtOrDefault(player) : held;
                if (e is BushWolfEnemy fox)
                {
                    // the Kidnapper Fox: stop reeling the player in and drop its kill animation (its own code, as when it's hit)
                    if (fox.draggingPlayer == null || fox.draggingPlayer == p)
                    {
                        foxCancelReeling.Invoke(fox, null);
                        foxCancelKill.Invoke(fox, null);
                    }
                    if (p != null && p.IsOwner) { p.inShockingMinigame = false; p.inSpecialInteractAnimation = false; p.shockingTarget = null; p.disableInteract = false; }
                    Plugin.Log.LogInfo($"The Kidnapper Fox lets go of {p?.playerUsername ?? "its player"}.");
                    return;
                }
                if (held != null && p != null && held != p) return;   // it holds someone else
                if (e is ForestGiantAI) giantStopKill.Invoke(e, null);
                if (e is FlowermanAI bracken && bracken.inKillAnimation) bracken.FinishKillAnimation(false);
                // a monster that doesn't hold anyone keeps whatever special animation of its own it's in
                if (held != null || e is ForestGiantAI || e is MaskedPlayerEnemy) e.CancelSpecialAnimationWithPlayer();
                if (held != null && held.IsOwner)
                {
                    held.inSpecialInteractAnimation = false; held.inAnimationWithEnemy = null; held.disableLookInput = false;
                    // set down on the ground below, so the drop from the hand isn't a fall (a 15-damage fall in the 2026-12-12 test)
                    if (Physics.Raycast(held.transform.position + Vector3.up * 0.5f, Vector3.down, out var ground, 30f, StartOfRound.Instance.collidersAndRoomMaskAndDefault, QueryTriggerInteraction.Ignore))
                        held.TeleportPlayer(ground.point);
                    held.ResetFallGravity();
                }
                if (held != null) Plugin.Log.LogInfo($"{e.enemyType?.enemyName ?? e.GetType().Name} lets go of {held.playerUsername}.");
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
