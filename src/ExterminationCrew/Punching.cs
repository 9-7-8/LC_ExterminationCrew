using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using BepInEx.Bootstrap;
using BepInEx.Configuration;
using GameNetcodeStuff;
using HarmonyLib;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;

namespace ExterminationCrew
{
    /// <summary>Unarmed as a real way to fight (queue 19), with Lethal Hands (SlapitNow.LethalHands) installed; nothing happens
    /// without it. Her words 2026-12-12: "if you have an empty hand and click LMB, you always punch. We should also have some
    /// upgrades (either through CRD or LGU, whichever is installed) that upgrade the speed and damage done by punches", and her
    /// answer: "Punches start at 25% the damage of a shovel, with half the cool down. Research projects follow whatever the meta
    /// is for upgrade curves. Damage and cool down can be improved. Can also research to add a stun and/or knock back effect to
    /// fists. No caps, as normal for crd. In packs without crd/lgu (...) the fists just do their starting damage and can't be
    /// changed."
    ///
    /// - Empty hand + left click punches, left and right in turn, without Lethal Hands' squared-up stance (J still works as
    ///   before). It runs Lethal Hands' own punch, so its animation, sound, stamina and reach stay the same.
    /// - A punch hit is turned into whole damage here, on the puncher's game, before Lethal Hands sees it, and then goes through
    ///   the game's normal hit (so Extermination Crew's monster health, hit markers and kill credit count punches like any
    ///   weapon). Fractions carry over between punches on the same monster, as in Lethal Hands.
    /// - Base: 25% of a shovel's damage (0.25 a hit; 5 to a player) every 0.39 s (half the shovel's 0.78 s swing).
    /// - Company R&amp;D research, crew-wide, no cap (Claude's reading of "the meta": Company R&amp;D's own shovel curves):
    ///   Knuckle Dusters (damage: each level adds the base again, as the shovel's "hits Nx as hard"), Quick Hands (time between
    ///   punches x0.8 a level, as the shovel's swing), Stunning Blows (a hit stuns for 0.5 s a level) and Heavy Hitter (a hit
    ///   knocks the monster back 1 m a level).
    /// - Lategame Upgrades alone (no Company R&amp;D): no punch upgrade. Dropped by the owner 2026-12-12 ("let's skip the idea to
    ///   add it to lgu"): LGU has no way for another mod to add an upgrade to its store. Fists stay at their base there.</summary>
    internal static class Punching
    {
        internal const string HandsGuid = "SlapitNow.LethalHands", CrdGuid = "nine78.companyrnd";
        internal const string DamageId = "ec_punch_damage", SpeedId = "ec_punch_speed", StunId = "ec_punch_stun", KnockId = "ec_punch_knockback";
        const string EffectMsg = "ExterminationCrew.Punch";
        internal const float ShovelDamage = 1f, ShovelSeconds = 0.78f, ShovelPlayerDamage = 20f, SpeedStep = 0.8f, MinSeconds = 0.12f;

        static ConfigEntry<bool> EmptyHand;
        static ConfigEntry<float> DamageShare, SpeedShare, StunPerLevel, KnockPerLevel;

        internal static bool Hands { get; private set; }
        static Type handsType;
        static PropertyInfo pInstance;
        static FieldInfo fSquared, fCoroutine, fConnect, fFinish, fStaminaReq, fEnemyDmg, fPlayerDmg;
        static MethodInfo mLeft, mRight, crdLevel, playAnim;
        static readonly Dictionary<EnemyAI, float> carry = new Dictionary<EnemyAI, float>();
        static InputAction click;
        static bool nextRight;
        static float nextTick;

        internal static void Bind(ConfigFile c)
        {
            const string S = "Punching";
            EmptyHand = c.Bind(S, "EmptyHandPunch", true,
                "With Lethal Hands: an empty hand and a left click always punches, without squaring up first (J still squares up as before). Your own setting.");
            DamageShare = c.Bind(S, "PunchDamage", 0.25f, new ConfigDescription(
                "A punch's damage as a share of a shovel's (0.25 = a quarter: 1 damage every 4 punches to a monster, 5 to a player). Research adds the same again each level.",
                new AcceptableValueRange<float>(0.05f, 2f)));
            SpeedShare = c.Bind(S, "PunchTime", 0.5f, new ConfigDescription(
                "Time between punches as a share of a shovel's swing (0.78 s): 0.5 = 0.39 s. Research takes it down to 0.8 of that each level.",
                new AcceptableValueRange<float>(0.2f, 2f)));
            StunPerLevel = c.Bind(S, "StunSecondsPerLevel", 0.5f, new ConfigDescription(
                "With Company R&D's Stunning Blows researched: how long a punch stuns a monster, per level.", new AcceptableValueRange<float>(0f, 5f)));
            KnockPerLevel = c.Bind(S, "KnockbackMetresPerLevel", 1f, new ConfigDescription(
                "With Company R&D's Heavy Hitter researched: how far a punch pushes a monster back, per level.", new AcceptableValueRange<float>(0f, 5f)));
        }

        internal static void Start(Harmony harmony)
        {
            if (!Chainloader.PluginInfos.TryGetValue(HandsGuid, out var info) || info.Instance == null) return;
            try
            {
                handsType = info.Instance.GetType().Assembly.GetType("LethalHands.LethalHands");
                pInstance = handsType?.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static);
                fSquared = AccessTools.Field(handsType, "isSquaredUp");
                fCoroutine = AccessTools.Field(handsType, "punchingCoroutine");
                fConnect = AccessTools.Field(handsType, "punchConnectTime");
                fFinish = AccessTools.Field(handsType, "punchFinishingTime");
                fStaminaReq = AccessTools.Field(handsType, "punchStaminaRequirement");
                fEnemyDmg = AccessTools.Field(handsType, "enemyPunchDamage");
                fPlayerDmg = AccessTools.Field(handsType, "playerPunchDamage");
                mLeft = AccessTools.Method(handsType, "LeftPunch");
                mRight = AccessTools.Method(handsType, "RightPunch");
                if (pInstance == null || fSquared == null || fCoroutine == null || fConnect == null || fFinish == null || fStaminaReq == null
                    || fEnemyDmg == null || fPlayerDmg == null || mLeft == null || mRight == null)
                {
                    Plugin.Log.LogWarning($"Lethal Hands {info.Metadata.Version} isn't the version punching was written for (23.0.2): punches stay as Lethal Hands has them");
                    return;
                }
                playAnim = AccessTools.TypeByName("EmotesAPI.CustomEmotesAPI")?.GetMethod("PlayAnimation", new[] { typeof(string), typeof(int) });

                harmony.Patch(AccessTools.Method(typeof(EnemyAI), nameof(EnemyAI.HitEnemyOnLocalClient)),
                    prefix: new HarmonyMethod(typeof(Punching), nameof(PunchHit)) { priority = Priority.First, before = new[] { HandsGuid } });
                harmony.Patch(AccessTools.Method(typeof(StartOfRound), "Start"), postfix: new HarmonyMethod(typeof(Punching), nameof(Hook)));
                harmony.Patch(AccessTools.Method(typeof(StartOfRound), "OnDestroy"), prefix: new HarmonyMethod(typeof(Punching), nameof(Unhook)));
                Hands = true;
            }
            catch (Exception e) { Plugin.Log.LogWarning("Couldn't hook Lethal Hands: " + e.Message); return; }

            if (Chainloader.PluginInfos.TryGetValue(CrdGuid, out var crd) && crd.Instance != null) Research(crd);
            Plugin.Log.LogInfo($"Punching: empty-hand punches{(crdLevel != null ? ", with Company R&D research" : "")}");
        }

        // ---------- Company R&D: four projects with levels, no cap ----------
        static void Research(BepInEx.PluginInfo crd)
        {
            try
            {
                var api = crd.Instance.GetType().Assembly.GetType("CompanyRnD.Api");
                var add = api?.GetMethod("AddLevels", new[] { typeof(string), typeof(string), typeof(string), typeof(string[]), typeof(string[]), typeof(int), typeof(string) });
                var section = api?.GetMethod("SetSection", new[] { typeof(string), typeof(string) });
                crdLevel = api?.GetMethod("GetLevel", new[] { typeof(string) });
                if (add == null || crdLevel == null)
                {
                    crdLevel = null;
                    Plugin.Log.LogInfo($"Company R&D {crd.Metadata.Version} has no research API for other mods: punches stay at their base");
                    return;
                }
                void Add(string id, string name, string effect, string tag, params string[] items)
                {
                    add.Invoke(null, new object[] { id, name, effect, new[] { tag }, items, 0, null });
                    section?.Invoke(null, new object[] { id, "offense" });
                }
                Add(DamageId, "Knuckle Dusters", "Punches (Lethal Hands) hit harder: each level adds a punch's base damage again.", "metal",
                    "Big bolt", "Metal sheet", "Large axle", "Teeth");
                Add(SpeedId, "Quick Hands", "Punches (Lethal Hands) come faster: each level takes the time between punches down to 0.8 of what it was.", "soft",
                    "Rubber Ducky", "Toy cube", "Whoopie cushion", "Hair brush");
                Add(StunId, "Stunning Blows", "A punch (Lethal Hands) stuns the monster it hits: longer each level.", "signal",
                    "Clown horn", "Air horn", "Homemade flashbang", "Old phone");
                Add(KnockId, "Heavy Hitter", "A punch (Lethal Hands) knocks the monster it hits back: further each level.", "metal",
                    "V-type engine", "Cash register", "Steering wheel", "Gold bar");
            }
            catch (Exception e) { crdLevel = null; Plugin.Log.LogWarning("Couldn't add the punch research to Company R&D: " + (e.InnerException ?? e).Message); }
        }

        internal static int Level(string id)
        {
            if (crdLevel == null) return 0;
            try { return Mathf.Max(0, (int)crdLevel.Invoke(null, new object[] { id })); } catch { return 0; }
        }

        internal static float EnemyDamage => ShovelDamage * DamageShare.Value * (1 + Level(DamageId));
        internal static int PlayerDamage => Mathf.Max(1, Mathf.RoundToInt(ShovelPlayerDamage * DamageShare.Value * (1 + Level(DamageId))));
        internal static float Seconds => Mathf.Max(MinSeconds, ShovelSeconds * SpeedShare.Value * Mathf.Pow(SpeedStep, Level(SpeedId)));
        internal static float StunSeconds => StunPerLevel.Value * Level(StunId);
        internal static float KnockMetres => KnockPerLevel.Value * Level(KnockId);

        static object Instance => pInstance?.GetValue(null);

        // ---------- every frame (from Ticker): keep Lethal Hands' numbers ours, and listen to the left click ----------
        internal static void Tick()
        {
            if (!Hands || Time.unscaledTime < nextTick) return;
            nextTick = Time.unscaledTime + 0.25f;
            try
            {
                var inst = Instance;
                if (inst == null) return;
                float s = Seconds, connect = Mathf.Min(0.1f, s * 0.3f);
                fConnect.SetValue(inst, connect);
                fFinish.SetValue(inst, s - connect);
                fEnemyDmg.SetValue(inst, EnemyDamage);
                fPlayerDmg.SetValue(inst, PlayerDamage);
                var a = IngamePlayerSettings.Instance?.playerInput?.actions?.FindAction("ActivateItem");
                if (a != click)
                {
                    if (click != null) click.performed -= Click;
                    click = a;
                    if (click != null) click.performed += Click;
                }
            }
            catch (Exception e) { Hands = false; Plugin.Log.LogWarning("Punching stopped: " + e.Message); }
        }

        static void Click(InputAction.CallbackContext ctx)
        {
            try
            {
                if (!ctx.performed || !Plugin.On || !EmptyHand.Value) return;
                var inst = Instance as MonoBehaviour;
                var p = GameNetworkManager.Instance?.localPlayerController;
                if (inst == null || p == null || !CanPunch(p)) return;
                if ((bool)fSquared.GetValue(inst) || fCoroutine.GetValue(inst) != null) return; // squared up: Lethal Hands punches itself
                if (p.sprintMeter < (float)fStaminaReq.GetValue(inst)) return;
                var run = (IEnumerator)(nextRight ? mRight : mLeft).Invoke(inst, null);
                nextRight = !nextRight;
                fCoroutine.SetValue(inst, inst.StartCoroutine(run));
                Ticker.Run(StandDown(inst, Seconds + 0.1f));
            }
            catch (Exception e) { Plugin.Log.LogWarning("Empty-hand punch failed: " + (e.InnerException ?? e).Message); }
        }

        static bool CanPunch(PlayerControllerB p)
        {
            if (!p.IsOwner || !p.isPlayerControlled || p.isPlayerDead || (p.IsServer && !p.isHostPlayerObject)) return false;
            if (p.isHoldingObject || p.currentlyHeldObjectServer != null || p.isGrabbingObjectAnimation) return false;
            if (p.inSpecialInteractAnimation || p.isTypingChat || p.inTerminalMenu || p.isClimbingLadder || p.inAnimationWithEnemy != null) return false;
            if (p.quickMenuManager != null && p.quickMenuManager.isMenuOpen) return false;
            if (ShipBuildModeManager.Instance != null && ShipBuildModeManager.Instance.InBuildMode) return false;
            if (Cursor.lockState != CursorLockMode.Locked) return false;
            return true;
        }

        // the punch emote's follow-on is the squared-up stance: end it when the player never squared up
        static IEnumerator StandDown(MonoBehaviour inst, float after)
        {
            yield return new WaitForSeconds(after);
            try
            {
                if (inst != null && !(bool)fSquared.GetValue(inst) && fCoroutine.GetValue(inst) == null)
                    playAnim?.Invoke(null, new object[] { "none", -2 });
            }
            catch { }
        }

        // ---------- a punch lands, on the puncher's game: whole damage, then the game's normal hit ----------
        static bool PunchHit(EnemyAI __instance, ref int force, Vector3 hitDirection, PlayerControllerB playerWhoHit, bool playHitSFX, int hitID)
        {
            if (force != -22 || !Hands || __instance == null) return true;
            try
            {
                int dmg = WholeDamage(__instance);
                float stun = StunSeconds, knock = KnockMetres;
                if ((stun > 0f || knock > 0f) && !__instance.isEnemyDead && playerWhoHit != null)
                    SendEffect(__instance, (int)playerWhoHit.playerClientId, stun, knock, hitDirection);
                // Lethal Hands' own prefix on this method runs after ours even though we skip the original, and would deal its
                // own quarter damage as well (double damage, found in the game test 2026-12-12): clear its marker so it lets the hit be
                force = 0;
                __instance.HitEnemyOnLocalClient(dmg, hitDirection, playerWhoHit, playHitSFX, hitID);
                return false;
            }
            catch (Exception e) { Plugin.Log.LogWarning("Punch: " + e.Message); return true; }
        }

        static int WholeDamage(EnemyAI ai)
        {
            if (carry.Count > 64)
            {
                var gone = new List<EnemyAI>();
                foreach (var k in carry.Keys) if (k == null) gone.Add(k);
                foreach (var k in gone) carry.Remove(k);
            }
            // as Lethal Hands: a Nutcracker only takes punches while it inspects or attacks
            if (ai is NutcrackerEnemyAI n && !n.isInspecting && n.currentBehaviourStateIndex != 2) return 0;
            carry.TryGetValue(ai, out float c);
            c += EnemyDamage;
            int whole = Mathf.FloorToInt(c);
            carry[ai] = c - whole;
            return whole;
        }

        // ---------- stun and knockback: puncher -> host -> everyone ----------
        static void SendEffect(EnemyAI ai, int by, float stun, float knock, Vector3 dir)
        {
            var nm = NetworkManager.Singleton;
            if (nm == null || !ai.IsSpawned) return;
            using (var w = new FastBufferWriter(64, Allocator.Temp))
            {
                w.WriteValueSafe(ai.NetworkObjectId); w.WriteValueSafe(by); w.WriteValueSafe(stun); w.WriteValueSafe(knock); w.WriteValueSafe(dir);
                if (nm.IsServer) { Relay(w); Apply(ai.NetworkObjectId, by, stun, knock, dir); }
                else nm.CustomMessagingManager.SendNamedMessage(EffectMsg, NetworkManager.ServerClientId, w);
            }
        }

        // to every other player, never the host itself: the host got its own message back, relayed it again, and so on until the
        // game crashed (a Stunning Blows punch in the game test, 2026-12-12)
        static void Relay(FastBufferWriter w) => Hunt.ToClients(EffectMsg, w);

        static void Got(ulong sender, FastBufferReader r)
        {
            r.ReadValueSafe(out ulong id); r.ReadValueSafe(out int by); r.ReadValueSafe(out float stun); r.ReadValueSafe(out float knock); r.ReadValueSafe(out Vector3 dir);
            var nm = NetworkManager.Singleton;
            if (nm.IsServer)
            {
                stun = Mathf.Clamp(stun, 0f, 60f); knock = Mathf.Clamp(knock, 0f, 30f);
                using (var w = new FastBufferWriter(64, Allocator.Temp))
                {
                    w.WriteValueSafe(id); w.WriteValueSafe(by); w.WriteValueSafe(stun); w.WriteValueSafe(knock); w.WriteValueSafe(dir);
                    Relay(w);
                }
            }
            Apply(id, by, stun, knock, dir);
        }

        static void Apply(ulong id, int by, float stun, float knock, Vector3 dir)
        {
            try
            {
                if (!NetworkManager.Singleton.SpawnManager.SpawnedObjects.TryGetValue(id, out var no) || no == null) return;
                var ai = no.GetComponent<EnemyAI>();
                if (ai == null || ai.isEnemyDead) return;
                var all = StartOfRound.Instance?.allPlayerScripts;
                var who = all != null && by >= 0 && by < all.Length ? all[by] : null;
                if (stun > 0f && ai.enemyType != null && ai.enemyType.canBeStunned) ai.SetEnemyStunned(true, stun, who);
                if (knock > 0f && ai.IsOwner) Ticker.Run(Push(ai, dir, knock));
            }
            catch (Exception e) { Plugin.Log.LogWarning("Punch effect: " + e.Message); }
        }

        static IEnumerator Push(EnemyAI ai, Vector3 dir, float metres)
        {
            dir.y = 0f;
            if (dir.sqrMagnitude < 0.0001f) yield break;
            dir.Normalize();
            const float T = 0.25f;
            for (float t = 0f; t < T && ai != null && !ai.isEnemyDead; t += Time.deltaTime)
            {
                var step = dir * (metres * Time.deltaTime / T);
                if (ai.agent != null && ai.agent.enabled && ai.agent.isOnNavMesh) ai.agent.Move(step);
                else ai.transform.position += step;
                yield return null;
            }
        }

        static void Hook()
        {
            NetworkManager.Singleton?.CustomMessagingManager?.RegisterNamedMessageHandler(EffectMsg, Got);
            carry.Clear();
        }

        static void Unhook() => NetworkManager.Singleton?.CustomMessagingManager?.UnregisterNamedMessageHandler(EffectMsg);
    }
}
