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
    /// - Base: half a shovel's damage (0.5 a hit; 10 to a player) every 0.39 s (half the shovel's 0.78 s swing), so the same damage
    ///   a second as an un-upgraded shovel (the owner, 2026-12-23: "punches should be equal to a shovel at the beginning of the
    ///   game"; replaces 2026-12-12's "25% the damage of a shovel"). A punch that adds only a fraction still shows a hit marker.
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
        static ConfigEntry<PunchLook> Look;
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
                "An empty hand and a left click punches. Extermination Crew's own fists since 0.4.40 (Lethal Hands isn't needed); with Lethal Hands installed its punch is used instead, without squaring up first (J still squares up as before), and never both. Your own setting.");
            DamageShare = c.Bind(S, "PunchDamage", 0.5f, new ConfigDescription(
                "A punch's damage as a share of a shovel hit. 0.5 (since 0.4.46) with the 0.5 PunchTime = the same damage a second as an un-upgraded shovel: 1 damage every 2 punches to a monster (every punch still lands and shows a hit marker), 10 to a player. Research adds the same again each level.",
                new AcceptableValueRange<float>(0.05f, 2f)));
            // (the owner, 2026-12-23: "punches should be equal to a shovel at the beginning of the game"): a settings file
            // still holding the old 0.25 default moves to 0.5 once; a value someone chose stays
            var ver = c.Bind(S, "SettingsVersion", 0, "Internal, don't change: which default changes this file has had.");
            if (ver.Value < 1)
            {
                if (Mathf.Abs(DamageShare.Value - 0.25f) < 0.0001f) DamageShare.Value = 0.5f;
                ver.Value = 1;
            }
            Look = c.Bind(S, "Animation", PunchLook.Own,
                "How our own fists look (without Lethal Hands): Own = Extermination Crew's guard, left jab and right cross, made in code, on your first-person arms and on your body for everyone; VanillaThrow = the game's throwing motion (0.4.40); None = no arm movement. Each player's own setting decides how punches look on their screen.");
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
            // the stun/knockback messages and the swing message, with or without Lethal Hands
            harmony.Patch(AccessTools.Method(typeof(StartOfRound), "Start"), postfix: new HarmonyMethod(typeof(Punching), nameof(Hook)));
            harmony.Patch(AccessTools.Method(typeof(StartOfRound), "OnDestroy"), prefix: new HarmonyMethod(typeof(Punching), nameof(Unhook)));
            if (Chainloader.PluginInfos.TryGetValue(CrdGuid, out var crd) && crd.Instance != null) Research(crd);
            if (!Chainloader.PluginInfos.TryGetValue(HandsGuid, out var info) || info.Instance == null)
            {
                Own = true;   // The owner, 2026-12-23: our own fists, so Lethal Hands can leave the pack
                try { PunchAnimation.Start(harmony); }   // our own punch animation
                catch (Exception e) { Plugin.Log.LogWarning("Punch animation off: " + e.Message); }
                Plugin.Log.LogInfo($"Punching: Extermination Crew's own fists (Lethal Hands isn't installed){(crdLevel != null ? ", with Company R&D research" : "")}");
                return;
            }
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
                playAnim = TypeFinder.Find("EmotesAPI.CustomEmotesAPI")?.GetMethod("PlayAnimation", new[] { typeof(string), typeof(int) });

                // Patched first, before Lethal Hands, because its punch reaches a monster through here: the punch's damage is ours.
                harmony.Patch(AccessTools.Method(typeof(EnemyAI), nameof(EnemyAI.HitEnemyOnLocalClient)),
                    prefix: new HarmonyMethod(typeof(Punching), nameof(PunchHit)) { priority = Priority.First, before = new[] { HandsGuid } });
                Hands = true;
            }
            catch (Exception e) { Plugin.Log.LogWarning("Couldn't hook Lethal Hands: " + e.Message); return; }
            // Lethal Hands is installed: its punch is the one that runs (driven by us on an empty-hand click); our own fists stay off,
            // so there's never a double punch
            Plugin.Log.LogInfo($"Punching: Lethal Hands is installed, so its punch is used (Extermination Crew's own fists are off){(crdLevel != null ? ", with Company R&D research" : "")}");
        }

        /// <summary>Extermination Crew's own fists (no Lethal Hands).</summary>
        internal static bool Own { get; private set; }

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
            if (!Hands && !Own || Time.unscaledTime < nextTick) return;
            nextTick = Time.unscaledTime + 0.25f;
            if (Own) { Listen(); return; }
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

        static void Listen()
        {
            var a = IngamePlayerSettings.Instance?.playerInput?.actions?.FindAction("ActivateItem");
            if (a == click) return;
            if (click != null) click.performed -= Click;
            click = a;
            if (click != null) click.performed += Click;
        }

        static void Click(InputAction.CallbackContext ctx)
        {
            if (Own) { OwnClick(ctx); return; }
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
            catch { /* Lethal Hands' fields or the emote library changed: the stance is left as it is */ }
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
                if (dmg <= 0) HitMarkers.Glance(__instance, playerWhoHit);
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
            NetworkManager.Singleton?.CustomMessagingManager?.RegisterNamedMessageHandler(SwingMsg, GotSwing);
            carry.Clear(); nextPunch = 0f; PunchAnimation.Clear();
        }

        static void Unhook()
        {
            NetworkManager.Singleton?.CustomMessagingManager?.UnregisterNamedMessageHandler(EffectMsg);
            NetworkManager.Singleton?.CustomMessagingManager?.UnregisterNamedMessageHandler(SwingMsg);
        }

        // ---------- our own fists (only without Lethal Hands) ----------
        // A left click with an empty hand: a left jab or a right cross, in turn (PunchAnimation; `Punching/Animation`),
        // played on every screen, and a moment later a sphere is cast from the eyes the way a shovel's swing is (0.8 m wide, 1.5 m
        // long, the shovel's layers). The first monster or player in it that no wall hides is hit: a monster takes the punch's
        // damage through the game's normal hit (fractions carry over, as before), a player takes PlayerDamage. A hit or a wall plays
        // a vanilla shovel hit sound and makes a little noise. Costs a little stamina. Nothing here touches picking up, dropping or
        // throwing items: it runs only with nothing in the hand and calls none of the game's item code.
        const string SwingMsg = "ExterminationCrew.Swing";
        const int ShovelMask = 1084754248;
        const float StaminaCost = 0.06f;
        static float nextPunch;
        static AudioClip[] hitSounds;

        static void OwnClick(InputAction.CallbackContext ctx)
        {
            try
            {
                if (!ctx.performed || !Plugin.On || !EmptyHand.Value) return;
                var p = GameNetworkManager.Instance?.localPlayerController;
                if (p == null || !CanPunch(p) || Time.time < nextPunch || p.sprintMeter < StaminaCost + 0.02f) return;
                nextPunch = Time.time + Seconds;
                p.sprintMeter = Mathf.Max(0f, p.sprintMeter - StaminaCost);
                bool right = nextRight;   // left jab, right cross, in turn
                nextRight = !nextRight;
                Swing(p, right);
                SendSwing((int)p.playerClientId, right ? SwingRight : SwingLeft);
                // the hit lands when the fist is at full reach (PunchAnimation.Reach of the punch time), whatever the punch
                // time (capped at a fixed 0.12 s, a slower punch would hit before its fist was out). Other players get the swing and
                // then the hit through the host, each with the same delay, so on their screens too the thud comes at full reach.
                Ticker.Run(Land(p, Seconds * PunchAnimation.Reach));
            }
            catch (Exception e) { Plugin.Log.LogWarning("Punch failed: " + (e.InnerException ?? e).Message); }
        }

        /// <summary>The arm swing, on any player's body, as this player's `Punching/Animation` says: our own jab (left) or cross
        /// (right), or the game's "Throw" trigger, taken back shortly after so it can't fire later, or nothing.</summary>
        static void Swing(PlayerControllerB p, bool right)
        {
            if (p == null) return;
            if (Look.Value == PunchLook.Own) { PunchAnimation.Play(p, right); return; }
            if (Look.Value != PunchLook.VanillaThrow || p.playerBodyAnimator == null) return;
            p.playerBodyAnimator.SetTrigger("Throw");
            Ticker.Run(Unset(p));
        }

        static IEnumerator Unset(PlayerControllerB p)
        {
            yield return new WaitForSeconds(0.35f);
            if (p != null && p.playerBodyAnimator != null && !p.isHoldingObject) p.playerBodyAnimator.ResetTrigger("Throw");
        }

        static IEnumerator Land(PlayerControllerB me, float after)
        {
            yield return new WaitForSeconds(after);
            if (me == null || me.isPlayerDead || !me.isPlayerControlled || me.isHoldingObject) yield break;
            bool hit = false;
            try { hit = Cast(me); } catch (Exception e) { Plugin.Log.LogWarning("Punch: " + e.Message); }
            if (!hit) yield break;
            int clip = Sounds().Length > 0 ? UnityEngine.Random.Range(0, Sounds().Length) : -1;
            Thud(me, clip);
            SendSwing((int)me.playerClientId, clip);
            RoundManager.Instance?.PlayAudibleNoise(me.transform.position, 10f, 0.5f, 0, me.isInElevator && StartOfRound.Instance.hangarDoorsClosed, 0);
        }

        /// <summary>The hit, on the puncher's game. True if something (a monster, a player, a web or a wall) was struck.
        /// (the owner, 2026-12-23: "it needs to be able to break spiderwebs"; "our punching replacement for lethal hands ...
        /// also needs to be able to damage the snare flea", "including when the snare flea is on your face"):
        /// - a Snare Flea on your own face is hit by any punch (you punch it off, as a friend's shovel would). The cast starts at your
        ///   eyes, inside the flea, and a cast doesn't find what it starts inside, so this is checked first, by hand;
        /// - a bunker spider's web in reach breaks the way a shovel breaks it (its own Hit), and the punch goes on to what's behind;
        /// - a monster in reach comes before a player: a punch at a flea on a friend's head hits the flea, not the friend;
        /// - when the cast found no monster, a Snare Flea overlapping the punch's reach (on the ceiling right above, or its body
        ///   around the camera) is still hit. Modpack Harmonizer's flea hitbox (six capsules along its body) is an
        ///   EnemyAICollisionDetect, so all of these find it as well as the game's own box.</summary>
        static bool Cast(PlayerControllerB me)
        {
            var cam = me.gameplayCamera.transform;
            var own = FleaOnFace(me);
            if (own != null) { HitMonster(me, own, cam.forward); return true; }

            var hits = Physics.SphereCastAll(cam.position, 0.8f, cam.forward, 1.5f, ShovelMask, QueryTriggerInteraction.Collide);
            Array.Sort(hits, (a, b) => a.distance.CompareTo(b.distance));
            bool wall = false, web = false;
            PlayerControllerB friend = null;
            foreach (var h in hits)
            {
                var t = h.transform;
                if (t == null || t == me.transform) continue;
                int layer = t.gameObject.layer;
                if ((layer == 8 || layer == 11) && !h.collider.isTrigger) { wall = true; continue; }
                if (!t.TryGetComponent<IHittable>(out var target)) continue;
                if (h.point != Vector3.zero && Physics.Linecast(cam.position, h.point, out _, StartOfRound.Instance.collidersAndRoomMaskAndDefault, QueryTriggerInteraction.Ignore)) continue;
                if (target is SandSpiderWebTrap w)
                {
                    try { w.Hit(1, cam.forward, me, true, -1); web = true; } catch (Exception e) { Plugin.Log.LogWarning("Punch, web: " + e.Message); }
                    continue;
                }
                if (target is EnemyAICollisionDetect d)
                {
                    if (!CanHit(me, d.mainScript)) continue;
                    HitMonster(me, d.mainScript, cam.forward);
                    return true;
                }
                if (target is PlayerControllerB pl && friend == null)
                {
                    if (pl == me || pl.isPlayerDead || !pl.isPlayerControlled || !pl.AllowPlayerDeath()) continue;
                    friend = pl;   // hit only if no monster is in reach
                }
            }
            var flea = FleaInReach(me, cam);
            if (flea != null) { HitMonster(me, flea, cam.forward); return true; }
            if (friend != null)
            {
                friend.DamagePlayerFromOtherClientServerRpc(PlayerDamage, cam.forward, (int)me.playerClientId);
                return true;
            }
            return wall || web;
        }

        static bool CanHit(PlayerControllerB me, EnemyAI ai)
        {
            if (ai == null || ai.isEnemyDead) return false;
            if (ai is FlowerSnakeEnemy f && f.clingingToPlayer == me) return false;   // the tulip snake carrying you stays (it's harmless)
            // as the shovel: not through the closed ship doors
            if (StartOfRound.Instance != null && StartOfRound.Instance.hangarDoorsClosed && ai.isInsidePlayerShip != me.isInHangarShipRoom) return false;
            return true;
        }

        static void HitMonster(PlayerControllerB me, EnemyAI ai, Vector3 dir)
        {
            int dmg = WholeDamage(ai);
            float stun = StunSeconds, knock = KnockMetres;
            if (stun > 0f || knock > 0f) SendEffect(ai, (int)me.playerClientId, stun, knock, dir);
            ai.HitEnemyOnLocalClient(dmg, dir, me, true, -1);
            if (dmg <= 0) HitMarkers.Glance(ai, me);   // a punch that only adds a fraction still shows it landed
        }

        /// <summary>The Snare Flea clinging to this player's head, if any.</summary>
        static CentipedeAI FleaOnFace(PlayerControllerB me)
        {
            var all = RoundManager.Instance?.SpawnedEnemies;
            if (all == null) return null;
            foreach (var e in all)
                if (e is CentipedeAI c && !c.isEnemyDead && c.clingingToPlayer == me) return c;
            return null;
        }

        static readonly Collider[] overlap = new Collider[32];

        /// <summary>A Snare Flea whose hitbox overlaps the punch's reach (a cast misses what it starts inside), in sight, nearest first.</summary>
        static CentipedeAI FleaInReach(PlayerControllerB me, Transform cam)
        {
            int n = Physics.OverlapCapsuleNonAlloc(cam.position, cam.position + cam.forward * 1.5f, 0.8f, overlap, ShovelMask, QueryTriggerInteraction.Collide);
            CentipedeAI best = null;
            float bestD = float.MaxValue;
            for (int i = 0; i < n; i++)
            {
                var col = overlap[i];
                if (col == null) continue;
                // a cast reports a collider's Rigidbody (Modpack Harmonizer's capsules sit under theirs), an overlap the collider itself
                var owner = col.attachedRigidbody != null ? col.attachedRigidbody.transform : col.transform;
                if (!owner.TryGetComponent<EnemyAICollisionDetect>(out var d) && !col.TryGetComponent(out d)) continue;
                if (!(d.mainScript is CentipedeAI c) || !CanHit(me, c)) continue;
                var p = col.ClosestPoint(cam.position);
                float dist = (p - cam.position).sqrMagnitude;
                if (dist > 0.0025f && Physics.Linecast(cam.position, p, out _, StartOfRound.Instance.collidersAndRoomMaskAndDefault, QueryTriggerInteraction.Ignore)) continue;
                if (dist < bestD) { bestD = dist; best = c; }
            }
            return best;
        }

        /// <summary>The game's own shovel hit sounds (taken from the Shovel item at run time; nothing shipped).</summary>
        static AudioClip[] Sounds()
        {
            if (hitSounds != null && hitSounds.Length > 0) return hitSounds;
            var shovel = StartOfRound.Instance?.allItemsList?.itemsList?.Find(i => i != null && i.itemName == "Shovel")?.spawnPrefab?.GetComponent<Shovel>();
            hitSounds = shovel?.hitSFX ?? new AudioClip[0];
            return hitSounds;
        }

        static void Thud(PlayerControllerB p, int clip)
        {
            var s = Sounds();
            if (p?.movementAudio != null && clip >= 0 && clip < s.Length && s[clip] != null) p.movementAudio.PlayOneShot(s[clip], 0.8f);
        }

        // puncher -> host -> every other player: (player, clip) with clip -1 = a left swing, -2 = a right swing (0.4.40 sent
        // -1 for every swing and takes any negative as one), else the hit sound
        const int SwingLeft = -1, SwingRight = -2;
        static void SendSwing(int player, int clip)
        {
            var nm = NetworkManager.Singleton;
            if (nm?.CustomMessagingManager == null || !nm.IsListening) return;
            using (var w = new FastBufferWriter(8, Allocator.Temp))
            {
                w.WriteValueSafe(player); w.WriteValueSafe(clip);
                if (nm.IsServer) Hunt.ToClients(SwingMsg, w);
                else nm.CustomMessagingManager.SendNamedMessage(SwingMsg, NetworkManager.ServerClientId, w);
            }
        }

        static void GotSwing(ulong sender, FastBufferReader r)
        {
            r.ReadValueSafe(out int player); r.ReadValueSafe(out int clip);
            var all = StartOfRound.Instance?.allPlayerScripts;
            if (all == null || player < 0 || player >= all.Length) return;
            var nm = NetworkManager.Singleton;
            if (nm.IsServer)
                using (var w = new FastBufferWriter(8, Allocator.Temp))
                {
                    w.WriteValueSafe(player); w.WriteValueSafe(clip);
                    foreach (var id in nm.ConnectedClientsIds) if (id != NetworkManager.ServerClientId && id != sender) nm.CustomMessagingManager.SendNamedMessage(SwingMsg, id, w);
                }
            var p = all[player];
            if (p == null || p == GameNetworkManager.Instance?.localPlayerController) return;
            if (clip < 0) { if (!p.isHoldingObject) Swing(p, clip == SwingRight); } else Thud(p, clip);
        }
    }
}
