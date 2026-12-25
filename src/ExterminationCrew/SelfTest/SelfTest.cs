using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using BepInEx;
using GameNetcodeStuff;
using HarmonyLib;
using UnityEngine;
using Object = UnityEngine.Object;

namespace ExterminationCrew
{
    /// <summary>Debug builds only (never in a release). With --ec-test, during Modpack Builder's smoke test once the ship has
    /// landed: which vanilla monsters can hurt players, the moved spawn curves, the last spawn hour, less floor scrap, kills
    /// (normal, body removed, removed without a hit), drops and their values, the lists (never count, no drop), clearing the
    /// moon and its reward, the terminal command and the OTHER page, the end-of-day line, and the reward kept in the save.
    /// With --ec-company (land at the Company): a waiting reward comes down on the dropship.
    /// The player can't be hurt during the test. Lines start "EC FACT" / "EC PASS" / "EC FAIL"; pictures BepInEx/ec-N-*.png.</summary>
    internal static class SelfTest
    {
        static string[] Args => Environment.GetCommandLineArgs();
        static bool Has(string a) => Args.Contains(a);
        static bool DmgTest => Has("--ec-damagetest") || Args.Any(a => a.StartsWith("--ec-damagetest-only="));
        static int passes, fails, pictures;
        static bool guard;
        static Runner runner;

        internal static void Start(GameObject host)
        {
            if (!Has("--ec-test") && !Has("--ec-company") && !Has("--ec-killtest") && !Has("--ec-nokilltest") && !Has("--ec-killpaytest") && !DmgTest && !Has("--ec-mhtest") && !Has("--ec-punchtest") && !Has("--ec-hoardbody") && !Has("--ec-bodyburst")) return;
            runner = host.AddComponent<Runner>();
            var h = new Harmony(Plugin.Guid + ".test");
            h.Patch(AccessTools.Method(typeof(PlayerControllerB), nameof(PlayerControllerB.DamagePlayer)), prefix: new HarmonyMethod(typeof(SelfTest), nameof(NoHurt)) { priority = Priority.First });
            h.Patch(AccessTools.Method(typeof(PlayerControllerB), nameof(PlayerControllerB.KillPlayer)), prefix: new HarmonyMethod(typeof(SelfTest), nameof(NoHurt)) { priority = Priority.First });
            h.Patch(AccessTools.Method(typeof(PlayerControllerB), nameof(PlayerControllerB.DamagePlayer)), prefix: new HarmonyMethod(typeof(SelfTest), nameof(Armor)) { priority = Priority.Last });
            if (DmgTest)
            {
                // the recorder runs before every other prefix (the no-hurt guard included), so each hit is seen even though the player takes none
                h.Patch(AccessTools.Method(typeof(PlayerControllerB), nameof(PlayerControllerB.DamagePlayer)), prefix: new HarmonyMethod(typeof(SelfTest), nameof(RecordDamage)) { priority = Priority.First + 100 });
                h.Patch(AccessTools.Method(typeof(PlayerControllerB), nameof(PlayerControllerB.KillPlayer)), prefix: new HarmonyMethod(typeof(SelfTest), nameof(RecordKill)) { priority = Priority.First + 100 });
            }
            h.Patch(AccessTools.Method(typeof(HUDManager), nameof(HUDManager.FillEndGameStats)), postfix: new HarmonyMethod(typeof(SelfTest), nameof(EndScreen)) { priority = Priority.Last });
            Fact("test = on");
        }

        static bool NoHurt() => !guard;

        /// <summary>--ec-damagetest: every hit the local player gets (damage and time), while the player takes none.</summary>
        internal static readonly List<(float At, int Damage, bool Kill)> hits = new List<(float, int, bool)>();
        static void RecordDamage(PlayerControllerB __instance, int damageNumber) { if (__instance != null && __instance.IsOwner) hits.Add((Time.time, damageNumber, false)); }
        static void RecordKill(PlayerControllerB __instance) { if (__instance != null && __instance.IsOwner) hits.Add((Time.time, 100, true)); }

        /// <summary>--ec-nokilltest: a stand-in for armor, halving every hit while it's on.</summary>
        static bool armor;
        static void Armor(ref int damageNumber) { if (armor) damageNumber /= 2; }

        static bool endChecked;
        static void EndScreen()
        {
            if (endChecked || !Has("--ec-test") || runner == null) return;
            endChecked = true;
            runner.StartCoroutine(runner.EndOfDayChecks());
        }

        static void Fact(string s) => Plugin.Log.LogInfo("EC FACT " + s);
        static void Check(bool ok, string name, string detail = "")
        {
            if (ok) passes++; else fails++;
            Plugin.Log.LogInfo($"EC {(ok ? "PASS" : "FAIL")} {name}{(detail != "" ? " (" + detail + ")" : "")}");
            Write();
        }
        static void Write() => File.WriteAllText(Path.Combine(Paths.BepInExRootPath, "ec-selftest.txt"), $"passed {passes}\nfailed {fails}\n");

        class Runner : MonoBehaviour
        {
            bool started;

            void Update()
            {
                var sor = StartOfRound.Instance;
                if (started || sor == null || sor.localPlayerController == null || !sor.shipHasLanded || RoundManager.Instance == null) return;
                if (!Reward.AtCompany && !RoundManager.Instance.dungeonCompletedGenerating) return;
                started = true;
                guard = true;
                StartCoroutine(Has("--ec-bodyburst") ? BodyBurst() : Has("--ec-hoardbody") ? HoardBody() : Has("--ec-punchtest") ? PunchTest() : Has("--ec-mhtest") ? MhTest() : DmgTest ? DamageTest() : Has("--ec-killpaytest") ? KillPayTest() : Has("--ec-nokilltest") ? NoKillTest() : Has("--ec-killtest") ? KillTest() : Has("--mb-lan-join") ? Joiner() : Has("--mb-lan-host") ? LanHost() : Reward.AtCompany ? Company() : Moon());
            }

            static PlayerControllerB Me => StartOfRound.Instance.localPlayerController;

            /// <summary>--ec-bodyburst (0.4.29, queue section 2): 12 Hoarding bugs killed in the same frame; their bodies must come out
            /// one a frame (never two in a frame), all 12, after BodyDelay.</summary>
            IEnumerator BodyBurst()
            {
                yield return new WaitForSeconds(3f);
                var bugs = new List<EnemyAI>();
                for (int i = 0; i < 12; i++) { var b = Spawn("HoarderBugAI", 5f + i % 4); if (b != null) bugs.Add(b); }
                yield return new WaitForSeconds(2f);
                var before = new HashSet<MonsterBody>(MonsterBody.All);
                foreach (var b in bugs) if (b != null) { HitIt(b); }
                foreach (var b in bugs) if (b != null && !b.isEnemyDead) b.KillEnemyOnOwnerClient(false);
                Fact($"body burst: {bugs.Count} Hoarding bugs killed in frame {Time.frameCount}");
                yield return new WaitForSeconds(Mathf.Max(0f, Plugin.BodyDelay.Value - 0.5f));
                int most = 0, seen = 0, frames = 0;
                float end = Time.realtimeSinceStartup + 10f;
                while (Time.realtimeSinceStartup < end && seen < bugs.Count)
                {
                    var now = MonsterBody.All.Where(x => x != null && !before.Contains(x)).ToList();
                    int fresh = now.Count - seen;
                    if (fresh > 0) { most = Mathf.Max(most, fresh); seen = now.Count; }
                    frames++;
                    yield return null;
                }
                Check(seen == bugs.Count, "body burst: every kill left a body", $"{seen} of {bugs.Count}");
                Check(most <= 1, "body burst: never two bodies in one frame", $"most in a frame {most}, over {frames} frames");
                Write();
            }

            /// <summary>--ec-killtest (her ask 2026-12-12: every monster must be killable in the ECM, fixed in Extermination Crew): spawns each
            /// listed monster (--ec-kill=Name,Name; default the eight whose own code ignores hits or brings them back) and hits it as a shovel
            /// would (HitEnemy force 1) until it dies or 60 hits; then watches 10 s for it coming back.</summary>
            IEnumerator KillTest()
            {
                string arg = Args.FirstOrDefault(a => a.StartsWith("--ec-kill="));
                var names = arg != null ? arg.Substring(10).Split(',') : new[] { "Blob", "Spring", "Roller", "SCP-3166", "SCP682", "Blood Witch", "Docile Locust Bees", "CountryRoadCreature" };
                yield return new WaitForSeconds(3f);
                foreach (var n in names.Select(x => x.Replace('_', ' ').Trim()).Where(x => x.Length > 0))   // _ for a space (the launcher splits on spaces)
                {
                    var et = Resources.FindObjectsOfTypeAll<EnemyType>().FirstOrDefault(t => t != null && t.enemyPrefab != null && string.Equals(t.enemyName, n, StringComparison.OrdinalIgnoreCase));
                    if (et == null) { Check(false, "kill " + n, "no such monster loaded"); continue; }
                    var at = Me.transform.position + Me.transform.forward * 8f;
                    if (UnityEngine.AI.NavMesh.SamplePosition(at, out var nh, 8f, UnityEngine.AI.NavMesh.AllAreas)) at = nh.position;
                    EnemyAI e = null;
                    try { var r = RoundManager.Instance.SpawnEnemyGameObject(at, 0f, -1, et); if (r.TryGet(out var no)) e = no.GetComponent<EnemyAI>(); }
                    catch (Exception x) { Fact($"spawn {n}: {x.Message}"); }
                    if (e == null) { Check(false, "kill " + n, "couldn't spawn it"); continue; }
                    yield return new WaitForSeconds(1.5f);
                    int hits = 0; int hpStart = e.enemyHP;
                    // the way a shovel lands (EnemyAICollisionDetect -> HitEnemyOnLocalClient), which is where Everything Can Die takes health
                    while (e != null && !e.isEnemyDead && hits < 60)
                    {
                        try { e.HitEnemyOnLocalClient(1, Me.transform.forward, Me, true, -1); } catch (Exception x) { Fact($"hit {n}: {x.Message}"); }
                        hits++; yield return new WaitForSeconds(0.35f);
                    }
                    bool died = e == null || e.isEnemyDead;
                    yield return new WaitForSeconds(10f);
                    bool stayed = e == null || e.isEnemyDead;
                    Check(died && stayed, "kill " + n, died ? $"died after {hits} hits (health {hpStart}){(stayed ? "" : ", but came back")}" : $"still alive after {hits} hits, health {(e != null ? e.enemyHP : -1)}, canDie {(e != null && e.enemyType.canDie)}");
                    if (e != null) { try { var no = e.GetComponent<Unity.Netcode.NetworkObject>(); if (no != null && no.IsSpawned) no.Despawn(true); } catch { } }
                    yield return new WaitForSeconds(1f);
                }
                Fact("killtest done");
            }

            /// <summary>--ec-nokilltest (queue 24): with a stand-in for armor (half damage), a Jester's and a Bracken's kill must take 50
            /// health and leave the player alive and free; Forest Giant and Masked grabs must take 50 and let go, with a cooldown; then, without armor, a giant's grab must kill with its full animation.</summary>
            /// <summary>Half of 100 damage, less what other mods take off (Company R&D's Plating: 42 instead of 50).</summary>
            static bool Halved(int health) => 100 - health <= 50 && 100 - health >= 25;

            /// <summary>Dead from the step before (a failure): alive again, so it doesn't hide the next steps.</summary>
            static IEnumerator AliveAgain()
            {
                if (!Me.isPlayerDead) yield break;
                StartOfRound.Instance.ReviveDeadPlayers();
                yield return new WaitForSeconds(2f);
                Fact("revived for the next step: " + !Me.isPlayerDead);
            }

            IEnumerator NoKillTest()
            {
                yield return new WaitForSeconds(3f);
                guard = false;   // this test needs damage to land
                int me = (int)Me.playerClientId;
                foreach (var cls in new[] { "JesterAI", "FlowermanAI" })   // the Bracken holds the player, so letting go is tested too
                {
                    yield return AliveAgain();
                    var e = Spawn(cls, 25f);
                    if (e == null) { Check(false, "no instant kill " + cls, "couldn't spawn it"); continue; }
                    yield return new WaitForSeconds(1.5f);
                    Me.health = 100; Me.criticallyInjured = false; armor = true;
                    bool wasInside = Me.isInsideFactory;
                    if (cls == "FlowermanAI") Me.isInsideFactory = true;   // its kill only starts on a player inside
                    try { AccessTools.Method(e.GetType(), cls == "FlowermanAI" ? "KillPlayerAnimationClientRpc" : "KillPlayerClientRpc").Invoke(e, new object[] { me }); } catch (Exception x) { Fact($"{cls} ({e.GetType().FullName}) kill call: {x.InnerException ?? x}"); }
                    yield return new WaitForSeconds(4f);
                    armor = false; Me.isInsideFactory = wasInside;
                    Check(!Me.isPlayerDead && Halved(Me.health) && Me.inAnimationWithEnemy == null && !Me.inSpecialInteractAnimation, "no instant kill " + cls,
                        $"dead {Me.isPlayerDead}, health {Me.health}, held {(Me.inAnimationWithEnemy != null)}, in animation {Me.inSpecialInteractAnimation}");
                    try { if (e != null && e.IsSpawned) e.NetworkObject.Despawn(true); } catch { }
                    yield return new WaitForSeconds(1f);
                }
                // 0.4.30 (queue item 44): the Kidnapper Fox and the Ghost Girl, through their own touch code; the survivor is let go and has a grace
                {
                    yield return AliveAgain();
                    // the fox leaves at once on a moon with no vain shrouds, so some grow first
                    var mold = FindObjectOfType<MoldSpreadManager>();
                    if (mold != null && !mold.GetWeeds())
                    {
                        try
                        {
                            // away from the ship (the game ignores weeds within 28 m of it); the moon's own growth has already finished, so it's told it hasn't
                            var ship = StartOfRound.Instance.shipLandingPosition.position;
                            var at = RoundManager.Instance.outsideAINodes.Where(n => n != null).OrderBy(n => Mathf.Abs(Vector3.Distance(n.transform.position, ship) - 60f)).First().transform.position;
                            Traverse.Create(mold).Field("finishedGeneratingMold").SetValue(false);
                            mold.GenerateMold(at + Vector3.up, 10);
                        }
                        catch (Exception x) { Fact("weeds: " + x.Message); }
                        yield return new WaitForSeconds(1f);
                    }
                    var fox = Spawn("BushWolfEnemy", 6f) as BushWolfEnemy;
                    if (fox != null) yield return new WaitForSeconds(2f);
                    if (fox == null || !fox.IsSpawned || fox.isEnemyDead) Fact("SKIPPED no instant kill BushWolfEnemy: it left (no weeds on this moon)");
                    else
                    {
                        Me.health = 100; Me.criticallyInjured = false; armor = true;
                        try
                        {
                            // beside the player, reeling them in (it starts at its nest, far off, with no target)
                            fox.agent.enabled = false; fox.transform.position = Me.transform.position + Me.transform.forward * 1.5f; fox.serverPosition = fox.transform.position;
                            fox.targetPlayer = Me; fox.SwitchToBehaviourStateOnLocalClient(2);
                            AccessTools.Field(typeof(BushWolfEnemy), "foundSpawningPoint").SetValue(fox, true);
                            AccessTools.Field(typeof(BushWolfEnemy), "currentHidingSpot").SetValue(fox, fox.transform.position);
                            AccessTools.Field(typeof(BushWolfEnemy), "lastHitByPlayer").SetValue(fox, Me);
                            AccessTools.Field(typeof(BushWolfEnemy), "timeSinceTakingDamage").SetValue(fox, 0f);
                            fox.draggingPlayer = Me; Me.inSpecialInteractAnimation = true; Me.inShockingMinigame = true;   // as if its tongue had her
                            fox.OnCollideWithPlayer(Me.GetComponent<Collider>());
                        }
                        catch (Exception x) { Fact("fox touch: " + (x.InnerException ?? x)); }
                        int after = Me.health;
                        try { AccessTools.Field(typeof(BushWolfEnemy), "timeSinceTakingDamage").SetValue(fox, 0f); fox.OnCollideWithPlayer(Me.GetComponent<Collider>()); } catch { }
                        bool graced = Me.health == after;
                        yield return new WaitForSeconds(2f);
                        armor = false;
                        Check(!Me.isPlayerDead && Halved(after) && graced && !Me.inSpecialInteractAnimation && !Me.inShockingMinigame && fox.draggingPlayer == null, "no instant kill BushWolfEnemy (let go, grace)",
                            $"dead {Me.isPlayerDead}, health after the bite {after}, a second bite at once did nothing {graced}, in animation {Me.inSpecialInteractAnimation}, reeled {Me.inShockingMinigame}, fox holds {(fox.draggingPlayer != null)}");
                        try { if (fox.IsSpawned) fox.NetworkObject.Despawn(true); } catch { }
                        yield return new WaitForSeconds(4f);   // past the grace
                    }
                    yield return AliveAgain();
                    var girl = Spawn("DressGirlAI", 4f) as DressGirlAI;
                    if (girl == null) Check(false, "no instant kill DressGirlAI", "couldn't spawn it");
                    else
                    {
                        yield return new WaitForSeconds(2f);
                        Me.health = 100; Me.criticallyInjured = false; armor = true;
                        try
                        {
                            girl.hauntingPlayer = Me; girl.hauntingLocalPlayer = true;
                            if (!girl.IsOwner) girl.ChangeOwnershipOfEnemy(Me.actualClientId);
                            girl.SwitchToBehaviourStateOnLocalClient(1);
                            girl.OnCollideWithPlayer(Me.GetComponent<Collider>());
                        }
                        catch (Exception x) { Fact("girl touch: " + (x.InnerException ?? x)); }
                        int after = Me.health;
                        yield return new WaitForSeconds(1f);
                        armor = false;
                        Check(!Me.isPlayerDead && Halved(after) && girl.currentBehaviourStateIndex == 0, "no instant kill DressGirlAI (stops chasing)",
                            $"dead {Me.isPlayerDead}, health {after}, her state {girl.currentBehaviourStateIndex} (0 = not chasing)");
                        try { if (girl.IsSpawned) girl.NetworkObject.Despawn(true); } catch { }
                        yield return new WaitForSeconds(4f);
                    }
                }
                // grabs (24b): with armor the hand's damage only, then it lets go and can't grab again for the cooldown
                foreach (var cls in new[] { "ForestGiantAI", "MaskedPlayerEnemy" })
                {
                    yield return AliveAgain();
                    var e = Spawn(cls, 25f);
                    if (e == null) { Check(false, "grab " + cls, "couldn't spawn it"); continue; }
                    yield return new WaitForSeconds(2f);
                    Me.health = 100; Me.criticallyInjured = false; armor = true;
                    bool wasInside = Me.isInsideFactory;
                    if (cls == "MaskedPlayerEnemy") Me.isInsideFactory = !e.isOutside;   // its grab only starts on a player on its side
                    bool touched = NoInstantKills.Touch(e);
                    try { AccessTools.Method(e.GetType(), cls == "ForestGiantAI" ? "GrabPlayerServerRpc" : "KillPlayerAnimationServerRpc").Invoke(e, new object[] { me }); }
                    catch (Exception x) { Fact($"{cls} grab call: {x.InnerException ?? x}"); }
                    yield return new WaitForSeconds(3f);
                    armor = false;
                    bool again = NoInstantKills.Touch(e);
                    Check(touched && !Me.isPlayerDead && Halved(Me.health) && Me.inAnimationWithEnemy == null && !Me.inSpecialInteractAnimation && !again, "grab " + cls,
                        $"dead {Me.isPlayerDead}, health {Me.health}, held {(Me.inAnimationWithEnemy != null)}, in animation {Me.inSpecialInteractAnimation}, can grab again at once {again}");
                    Me.isInsideFactory = wasInside;
                    try { if (e != null && e.IsSpawned) e.NetworkObject.Despawn(true); } catch { }
                    yield return new WaitForSeconds(1f);
                }
                // no armor: the giant's grab kills, with its full animation
                yield return AliveAgain();
                Me.health = 50; Me.criticallyInjured = false;   // not full health: other mods' protection (Company R&D's Plating) could leave them standing
                var g = Spawn("ForestGiantAI", 25f);
                yield return new WaitForSeconds(2f);
                if (g == null) Check(false, "unprotected giant grab kills", "couldn't spawn it");
                else
                {
                    NoInstantKills.Touch(g);
                    try { AccessTools.Method(g.GetType(), "GrabPlayerServerRpc").Invoke(g, new object[] { me }); } catch (Exception x) { Fact("giant grab call: " + (x.InnerException ?? x)); }
                    yield return new WaitForSeconds(2f);
                    bool heldMid = Me.inAnimationWithEnemy == g && !Me.isPlayerDead;
                    yield return new WaitForSeconds(6f);
                    Check(heldMid && Me.isPlayerDead, "unprotected giant grab kills", $"held mid-animation {heldMid}, dead {Me.isPlayerDead}, cause {Me.causeOfDeath}");
                }
                Fact("nokilltest done");
            }

            /// <summary>--ec-killpaytest (Q77): three Hoarding bugs killed by a player, by a trap (a hit with no player) and by another monster
            /// (FakeAttacker below); all three must drop (MonsterKilledByMonsterDrops on by default). Also: a monster's own health
            /// starts at Extermination Crew's setting, not 10000 (so Hitmarker's kill messages work).</summary>
            IEnumerator KillPayTest()
            {
                yield return new WaitForSeconds(3f);
                bool firstHit = false;
                if (BepInEx.Bootstrap.Chainloader.PluginInfos.ContainsKey(HitMarkers.HitmarkerGuid))
                {
                    int left = Harmony.GetAllPatchedMethods().Count(m => { var pi = Harmony.GetPatchInfo(m); return pi != null && pi.Owners.Contains(HitMarkers.HitmarkerGuid); });
                    Check(left == 0, "Hitmarker turned off", $"{left} methods still patched by it");
                }
                foreach (var how in new[] { "player", "trap", "monster" })
                {
                    var e = Spawn("HoarderBugAI", 8f);
                    if (e == null) { Check(false, "kill pay " + how, "couldn't spawn it"); continue; }
                    yield return new WaitForSeconds(1.5f);
                    int want = Killable.HealthOf(e.enemyType, Math.Max(1, e.enemyType.enemyPrefab.GetComponentInChildren<EnemyAI>(true).enemyHP));
                    if (how == "player") Check(e.enemyHP == want, "own health is the setting", $"enemyHP {e.enemyHP}, setting {want}");
                    Hunt.LastDeath = default;
                    for (int i = 0; i < 20 && e != null && !e.isEnemyDead; i++)
                    {
                        try
                        {
                            if (how == "player") e.HitEnemyOnLocalClient(1, Me.transform.forward, Me, true, -1);
                            else if (how == "trap") e.HitEnemyOnLocalClient(1, Vector3.forward, null, false, -1);
                            else FakeAttacker.Strike(e);
                        }
                        catch (Exception x) { Fact($"hit ({how}): {x.Message}"); }
                        if (how == "player" && i == 0) firstHit = true;
                        if (firstHit)
                        {
                            firstHit = false;
                            yield return new WaitForSeconds(0.1f);
                            Check(HitMarkers.View.Marked, "hit marker shows", $"marked {HitMarkers.View.Marked}");
                            Check(HitMarkers.View.Texts.Any(t => t.Contains("LEFT")), "damage line shows", string.Join(" / ", HitMarkers.View.Texts));
                            yield return Picture("hit-marker");
                        }
                        yield return new WaitForSeconds(0.4f);
                    }
                    yield return new WaitForSeconds(1f);
                    var d = Hunt.LastDeath;
                    var lines = HitMarkers.View.Texts.ToList();
                    string want2 = how == "player" ? "YOU KILLED" : how == "trap" ? "BY A TRAP" : "BY ANOTHER MONSTER";
                    Check(lines.Any(t => t.Contains(want2)), "kill line " + how, string.Join(" / ", lines));
                    if (how == "player") yield return Picture("kill-line");
                    bool byOk = how == "player" ? d.By == (int)Me.playerClientId : how == "trap" ? d.By == Hunt.ByTrap : d.By == Hunt.ByMonster;
                    bool payOk = d.Drops;
                    Check(d.Name != null && d.Recent && byOk && payOk, "kill pay " + how, $"died {(d.Name != null)}, by {d.By}, drops {d.Drops}");
                    try { if (e != null && e.IsSpawned) e.NetworkObject.Despawn(true); } catch { }
                }
                // the Urchin (her report 2026-12-12: "urchins weren't dropping their dead body"): it shrinks as it dies, then removes itself
                var ut = Resources.FindObjectsOfTypeAll<EnemyType>().FirstOrDefault(t => t != null && t.enemyPrefab != null && t.enemyName == "Urchin");
                if (ut == null) Fact("no Urchin in this pack");
                else
                {
                    EnemyAI u = null;
                    var at = Me.transform.position + Me.transform.forward * 4f;
                    if (UnityEngine.AI.NavMesh.SamplePosition(at, out var nh, 6f, UnityEngine.AI.NavMesh.AllAreas)) at = nh.position;
                    try { var r = RoundManager.Instance.SpawnEnemyGameObject(at, 0f, -1, ut); if (r.TryGet(out var no)) u = no.GetComponent<EnemyAI>(); } catch (Exception x) { Fact("urchin spawn: " + x.Message); }
                    if (u == null) Check(false, "urchin body", "couldn't spawn it");
                    else
                    {
                        yield return new WaitForSeconds(1.5f);
                        int kind = Kinds.Of(ut);
                        var before = new HashSet<MonsterBody>(MonsterBody.All);
                        Hunt.LastDeath = default;
                        for (int i = 0; i < 20 && u != null && !u.isEnemyDead && Hunt.LastDeath.Name == null; i++)
                        {
                            try { u.HitEnemyOnLocalClient(1, Me.transform.forward, Me, true, -1); } catch (Exception x) { Fact("urchin hit: " + x.Message); }
                            yield return new WaitForSeconds(0.4f);
                        }
                        Check(Hunt.LastDeath.Name != null && Hunt.LastDeath.Drops, "urchin kill counts", $"died {Hunt.LastDeath.Name != null}, drops {Hunt.LastDeath.Drops}");
                        yield return new WaitForSeconds(Plugin.BodyDelay.Value + 3f);
                        var body = MonsterBody.All.FirstOrDefault(x => x != null && !before.Contains(x) && x.Kind == kind);
                        float size = 0f;
                        if (body != null)
                        {
                            var rs = body.GetComponentsInChildren<MeshRenderer>();
                            if (rs.Length > 0) { var bb = rs[0].bounds; foreach (var rr in rs) bb.Encapsulate(rr.bounds); size = Mathf.Max(bb.size.x, bb.size.y, bb.size.z); }
                        }
                        Check(body != null && size >= 0.3f, "urchin body", $"body {(body != null)}, size {size:0.00} m");
                        if (body != null) { var ms = body.GetComponentsInChildren<MeshRenderer>().SelectMany(x => x.sharedMaterials).Where(m => m != null).ToList(); Check(ms.Count > 0 && ms.All(m => m.name == "EC dead grey"), "urchin body grey", string.Join(", ", ms.Select(m => m.name).Distinct())); }
                        if (body != null) { Fact($"urchin body at {body.transform.position}, player at {Me.transform.position}, held {body.isHeld}, in ship {body.isInShipRoom}"); var bp = body.transform.position; Me.TeleportPlayer(bp + new Vector3(2f, 0.5f, 0f)); yield return new WaitForSeconds(0.5f); yield return LookAt(bp, bp + new Vector3(2f, 0f, 0f)); yield return Picture("urchin-body"); }
                    }
                }
                Fact("killpaytest done");
            }

            /// <summary>--ec-damagetest (her ask 2026-12-12: "write some kind of test that creates a fake monster and tests its damage"): each
            /// listed monster (--ec-dmg=Name,Name; _ for a space; default a mix with the Urchin) is spawned 2 m in front of the player, who
            /// can't be hurt, and every hit it lands in 25 s is recorded (damage, time between hits), then compared with the monster database.
            /// A monster in DamageTriggers' table (the ones that didn't attack on their own, queue item 26.4) gets its trigger and 60 s.
            /// --ec-damagetest-only=all|seen|player|timed|contact|Name,Name runs just those (needs no --ec-damagetest).
            /// Writes BepInEx/ec-damage-test.txt.</summary>
            IEnumerator DamageTest()
            {
                string arg = Args.FirstOrDefault(a => a.StartsWith("--ec-dmg="));
                string only = Args.FirstOrDefault(a => a.StartsWith("--ec-damagetest-only="));
                var names = only != null ? DamageTriggers.Pick(only.Substring("--ec-damagetest-only=".Length)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray()
                    : arg != null ? arg.Substring(9).Split(',') : new[] { "Urchin", "Hoarding bug", "Centipede", "Bunker Spider", "Crawler", "Baboon hawk", "Blob" };
                var report = new System.Text.StringBuilder("Monster | Hits | Damage per hit (seen) | Seconds between hits (seen) | Database damage | Database every (s) | Verdict | Group | Trigger | Seconds | Can't be triggered because\n");
                bool wasInside = Me.isInsideFactory;
                yield return new WaitForSeconds(3f);
                foreach (var raw in names)
                {
                    string n = raw.Replace('_', ' ').Trim();
                    if (n.Length == 0) continue;
                    var et = Resources.FindObjectsOfTypeAll<EnemyType>().FirstOrDefault(t => t != null && t.enemyPrefab != null && string.Equals(t.enemyName, n, StringComparison.OrdinalIgnoreCase));
                    if (et == null) { Check(false, "damage " + n, "no such monster loaded"); continue; }
                    DamageTriggers.Table.TryGetValue(n, out var tr);
                    var problems = new List<string>();
                    var at = Me.transform.position + Me.transform.forward * (tr?.Distance ?? 2f);
                    if (UnityEngine.AI.NavMesh.SamplePosition(at, out var nh, 4f, UnityEngine.AI.NavMesh.AllAreas)) at = nh.position;
                    EnemyAI e = null;
                    try { var r = RoundManager.Instance.SpawnEnemyGameObject(at, 0f, -1, et); if (r.TryGet(out var no)) e = no.GetComponent<EnemyAI>(); } catch (Exception x) { Fact($"spawn {n}: {x.Message}"); }
                    if (e == null) { Check(false, "damage " + n, "couldn't spawn it"); continue; }
                    // nothing else may hit the player meanwhile: every other monster goes first (2026-12-12, batch 1 was spoiled by a leftover)
                    foreach (var other in RoundManager.Instance.SpawnedEnemies.ToList()) { try { if (other != null && other != e && other.IsSpawned) other.NetworkObject.Despawn(true); } catch { } }
                    yield return new WaitForSeconds(0.5f);
                    Me.health = tr != null && tr.Health > 0 ? tr.Health : 100; Me.criticallyInjured = false;
                    if (tr != null) Me.isInsideFactory = !e.isOutside;   // the standard touch check wants the player on the monster's side
                    hits.Clear();
                    float secs = tr != null ? 60f : 25f, start = Time.time, end = start + secs, nextCall = start + 1f, nextNoise = start, nextState = start + 0.5f, nextTouch = start;
                    bool hit2 = false, killed = false;
                    if (tr != null && tr.Hit) { try { e.HitEnemy(1, Me, true, -1); } catch (Exception x) { problems.Add("hit: " + x.Message); } }
                    while (Time.time < end && e != null && (!e.isEnemyDead || killed))
                    {
                        if (tr == null || !tr.Contact)
                        {
                            // keep it on the player: a monster that wanders off can't be measured
                            if (tr == null && Vector3.Distance(e.transform.position, Me.transform.position) > 6f) { try { e.SetDestinationToPosition(Me.transform.position); } catch { } }
                        }
                        if (tr != null && !e.isEnemyDead)
                        {
                            if (tr.Health > 0) Me.health = tr.Health;
                            if (tr.Target) { e.targetPlayer = Me; e.movingTowardsTargetPlayer = true; }
                            foreach (var s in tr.Sets) { var err = DamageTriggers.Set(e, s, Me); if (err != null && !problems.Contains(err)) problems.Add(err); }
                            if (tr.State >= 0 && Time.time >= nextState && e.currentBehaviourStateIndex != tr.State)
                            {
                                // forced again (every 5 s) if its own code drops back out of the attack state before a hit
                                try { e.SwitchToBehaviourState(tr.State); } catch (Exception x) { var err = "state: " + x.Message; if (!problems.Contains(err)) problems.Add(err); }
                                nextState = Time.time + 5f;
                            }
                            if (Time.time >= nextCall) { foreach (var c in tr.Calls) { var err = DamageTriggers.Call(e, c, Me); if (err != null && !problems.Contains(err)) problems.Add(err); } nextCall = Time.time + 15f; }
                            if (tr.Noise && Time.time >= nextNoise) { RoundManager.Instance.PlayAudibleNoise(Me.transform.position, 40f, 1f, 0, false, 0); nextNoise = Time.time + 2f; }
                            if (tr.Contact && Time.time >= nextTouch) { DamageTriggers.Touch(Me, e); nextTouch = Time.time + 0.5f; }
                            if (tr.LookAt) DamageTriggers.Face(Me, e, true);
                            else if (tr.LookAway) DamageTriggers.Face(Me, e, false);
                            if (tr.Hit && !hit2 && hits.Count == 0 && Time.time - start > 30f) { hit2 = true; try { e.HitEnemy(1, Me, true, -1); } catch { } }
                            if (tr.Kill && !killed && Time.time - start > 5f) { killed = true; try { e.KillEnemyOnOwnerClient(false); } catch (Exception x) { problems.Add("kill: " + x.Message); } }
                        }
                        yield return new WaitForSeconds(0.25f);
                    }
                    if (tr != null) { Me.isInsideFactory = wasInside; Me.health = 100; }
                    foreach (var pr in problems) Fact($"damage trigger {n}: {pr}");
                    var seen = hits.ToList();
                    var dmgs = seen.Select(x => x.Damage).Distinct().OrderBy(x => x).ToList();
                    var gaps = seen.Zip(seen.Skip(1), (a, b) => b.At - a.At).Where(g => g > 0.01f).ToList();
                    var rating = Danger.Ratings.FirstOrDefault(x => x.Type == et);
                    int dbDmg = rating?.Damage ?? 0; float dbCd = rating?.Cooldown ?? 0f;
                    if (dbDmg == 0) { var db = MonsterDatabase.Find(et.enemyName, et.enemyPrefab.GetComponent<EnemyAI>()?.GetType().Assembly == typeof(EnemyAI).Assembly ? "the game" : et.enemyPrefab.GetComponent<EnemyAI>()?.GetType().Assembly.GetName().Name); if (db != null && db.canHurt) { dbDmg = db.damage; dbCd = db.cooldown; } }
                    string verdict;
                    if (seen.Count == 0) verdict = dbDmg > 0 ? $"no hit seen (didn't attack in {secs:0} s)" : "harmless, as the database says";
                    else if (dbDmg == 0) verdict = "HURTS but the database says harmless";
                    else if (!dmgs.Contains(Math.Min(100, dbDmg)) && dmgs.Max() != Math.Min(100, dbDmg)) verdict = "damage differs";
                    else verdict = "matches";
                    string inv(float f) => f.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
                    report.AppendLine($"{et.enemyName} | {seen.Count} | {(dmgs.Count > 0 ? string.Join("/", dmgs) : "-")}{(seen.Any(x => x.Kill) ? " (kill)" : "")} | {(gaps.Count > 0 ? inv(gaps.Min()) + (gaps.Count > 1 ? "-" + inv(gaps.Max()) : "") : "-")} | {(dbDmg > 0 ? dbDmg.ToString() : "-")} | {inv(dbCd)} | {verdict} | {tr?.Group ?? "-"} | {tr?.Note ?? "-"}{(problems.Count > 0 ? " [" + string.Join("; ", problems) + "]" : "")} | {secs:0} | {(seen.Count == 0 && tr != null ? tr.NoWay ?? "not known: the trigger ran (see Facts) but it didn't attack" : "-")}");
                    Check(seen.Count == 0 || dbDmg > 0, "damage " + et.enemyName, $"{seen.Count} hits, damage {string.Join("/", dmgs)}, database {dbDmg}; {verdict}");
                    try { if (e != null && e.IsSpawned) e.NetworkObject.Despawn(true); } catch { }
                    yield return new WaitForSeconds(1.5f);
                }
                File.WriteAllText(Path.Combine(Paths.BepInExRootPath, "ec-damage-test.txt"), report.ToString());
                Fact("damage table:\n" + report);
                Fact("damagetest done");
            }

            /// <summary>--ec-mhtest: Modpack Harmonizer 0.1.30's two parts, seen from Extermination Crew. (1) "Weapons name who fired them":
            /// an Easter egg thrown by the player goes off by a Hoarding bug; the kill must name the player, not a trap. (2) "SCP-999: items
            /// DawnLib doesn't know": the player holds an Extermination Crew body (made at run time) next to SCP-999 for 10 s; SCP-999 must
            /// throw no error.</summary>
            /// <summary>--ec-punchtest (0.4.7, needs Lethal Hands; Company R&amp;D for the research part): (1) a real empty-hand left click
            /// (a mouse press queued in the Input System) next to a stunned Hoarding bug makes Lethal Hands punch it; four punches at the base
            /// quarter damage take 1 health. (2) The punch hit itself (force -22): four hits take 1. (3) With Company R&amp;D: the four projects
            /// exist, Knuckle Dusters 1 makes two hits take 1, Stunning Blows 1 stuns, and the levels go back to 0 after.</summary>
            internal static readonly List<string> punchHits = new List<string>();
            static void LogHit(EnemyAI __instance, int force, PlayerControllerB playerWhoHit) =>
                punchHits.Add($"f{Time.frameCount} {__instance?.enemyType?.enemyName}#{__instance?.GetInstanceID()} force {force} by {(playerWhoHit != null ? (int)playerWhoHit.playerClientId : -1)} hp {__instance?.enemyHP}");

            /// <summary>--ec-hoardbody: a Hoarding bug next to an Extermination Crew body (an item made at run time) for 30 s, with a
            /// marker every 2 s, to see whether a Hoarding bug taking a body brings the game down (punch test crashes, 2026-12-12).
            /// --ec-hoardbody-scrap: the same next to its dropped scrap only (the body is removed first).</summary>
            IEnumerator HoardBody()
            {
                yield return new WaitForSeconds(3f);
                var a = Spawn("HoarderBugAI", 4f);
                yield return new WaitForSeconds(1.5f);
                if (a == null) { Check(false, "hoard body: bug", "none"); yield break; }
                for (int i = 0; i < 10 && !a.isEnemyDead; i++) { a.HitEnemyOnLocalClient(1, Me.transform.forward, Me, false, -1); yield return new WaitForSeconds(0.3f); }
                yield return new WaitForSeconds(Plugin.BodyDelay.Value + 2f);
                var body = MonsterBody.All.FirstOrDefault(x => x != null);
                Fact($"hoard body: body {(body != null ? body.itemProperties?.itemName : "none")} at {(body != null ? body.transform.position : Vector3.zero)}");
                if (Has("--ec-hoardbody-scrap") && body != null) { body.NetworkObject.Despawn(true); body = null; Fact("hoard body: body removed, scrap only"); }
                var b = Spawn("HoarderBugAI", 4f);
                Fact($"hoard body: second bug {(b != null)}");
                for (int t = 0; t < 15; t++)
                {
                    yield return new WaitForSeconds(2f);
                    var hb = b as HoarderBugAI;
                    Fact($"hoard body: {2 * (t + 1)} s, target {(hb != null && hb.targetItem != null ? hb.targetItem.itemProperties?.itemName : "-")}, holding {(hb != null && hb.heldItem != null ? hb.heldItem.itemGrabbableObject?.itemProperties?.itemName : "-")}");
                }
                Check(true, "hoard body: the game is still running after 30 s", "");
                Fact("hoardbody done");
            }

            IEnumerator PunchTest()
            {
                yield return new WaitForSeconds(3f);
                new Harmony("ec.selftest.punchlog").Patch(AccessTools.Method(typeof(EnemyAI), nameof(EnemyAI.HitEnemyOnLocalClient)),
                    prefix: new HarmonyMethod(typeof(SelfTest).GetNestedTypes(AccessTools.all).First(t => t.GetMethod("LogHit", AccessTools.all) != null), "LogHit") { priority = Priority.First + 1 });
                Check(Punching.Hands || Punching.Own, "fists ready (our own, or Lethal Hands)", $"own {Punching.Own}");
                if (Has("--ec-punch-stunonly"))
                {
                    // the Stunning Blows step alone (the full run crashed the game right after setting this level, 2026-12-12)
                    var sapi = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(x => x.GetName().Name == "CompanyRnD")?.GetType("CompanyRnD.Api");
                    var sset = sapi?.GetMethod("SetLevel", new[] { typeof(string), typeof(int) });
                    var sb = Spawn("HoarderBugAI", 3f);
                    Fact($"stun only: bug {(sb != null)}");
                    yield return new WaitForSeconds(1.5f);
                    var sid = Has("--ec-punch-control") ? Punching.DamageId : Punching.StunId; Fact("stun only: setting " + sid); sset.Invoke(null, new object[] { sid, 1 });
                    Fact($"stun only: level {Punching.Level(Punching.StunId)}");
                    for (int t = 0; t < 5; t++) { yield return new WaitForSeconds(1f); Fact($"stun only: {t + 1} s after the level"); }
                    if (sb != null) { sb.HitEnemyOnLocalClient(-22, Me.transform.forward, Me, false, -1); Fact("stun only: punched"); yield return new WaitForSeconds(0.3f); }
                    Check(sb != null && sb.stunNormalizedTimer > 0f, "Stunning Blows 1: a punch stuns", $"stun timer {sb?.stunNormalizedTimer}");
                    sset.Invoke(null, new object[] { sid, 0 });
                    for (int t = 0; t < 5; t++) { yield return new WaitForSeconds(1f); Fact($"stun only: {t + 1} s after the reset"); }
                    Fact("punchtest done");
                    yield break;
                }
                Fact($"base: {Punching.EnemyDamage:0.00} a hit, {Punching.Seconds:0.00} s between punches, {Punching.PlayerDamage} to a player");
                Check(Mathf.Abs(Punching.EnemyDamage - 0.5f) < 0.001f && Mathf.Abs(Punching.Seconds - 0.39f) < 0.01f, "base punch: half a shovel, half its swing (a shovel's damage a second)", $"{Punching.EnemyDamage}, {Punching.Seconds}");
                // (0) a plain force-1 hit (a shovel's), not a punch: how many times does the game's own HitEnemy run, and what's left?
                {
                    var b0 = Spawn("HoarderBugAI", 3f);
                    yield return new WaitForSeconds(1.5f);
                    if (b0 != null)
                    {
                        int runs = 0;
                        Application.LogCallback count = (msg, st, ty) => { if (msg == "HC") runs++; };
                        Application.logMessageReceived += count;
                        int h0 = b0.enemyHP;
                        b0.HitEnemyOnLocalClient(1, Me.transform.forward, Me, false, -1);
                        yield return new WaitForSeconds(0.5f);
                        int afterMe = b0.enemyHP, runsMe = runs;
                        b0.HitEnemyOnLocalClient(1, Me.transform.forward, null, false, -1);
                        yield return new WaitForSeconds(0.5f);
                        Application.logMessageReceived -= count;
                        Fact($"plain hit by the player: game's HitEnemy ran {runsMe}x, enemyHP {h0} -> {afterMe}; then a hit by nobody: ran {runs - runsMe}x, enemyHP -> {(b0 != null ? b0.enemyHP : -99)}, dead {b0 == null || b0.isEnemyDead}");
                        Check(runsMe == 1, "a plain player hit runs the monster's own hit code once", $"{runsMe}x");
                        foreach (var h in punchHits) Fact("hit: " + h);
                        punchHits.Clear();
                        Gone(b0);
                    }
                }
                var bug = Spawn("HoarderBugAI", 3f);
                if (bug == null) { Check(false, "punch test bug", "no bug"); yield break; }
                yield return new WaitForSeconds(1.5f);
                bug.SetEnemyStunned(true, 30f, null);
                // (1) real clicks
                int hp0 = bug.enemyHP, clicks = 0;
                var mouse = UnityEngine.InputSystem.Mouse.current;
                Fact($"cursor {Cursor.lockState}, mouse {(mouse != null)}, bug hp {hp0}");
                for (int i = 0; i < 6 && mouse != null && bug != null && !bug.isEnemyDead && bug.enemyHP == hp0; i++)
                {
                    yield return LookAt(bug.transform.position + Vector3.up * 0.4f, Me.transform.position);
                    Me.transform.position = bug.transform.position + (Me.transform.position - bug.transform.position).normalized * 1.1f;
                    var to = bug.transform.position + Vector3.up * 0.4f - Me.gameplayCamera.transform.position;
                    Me.transform.rotation = Quaternion.LookRotation(new Vector3(to.x, 0f, to.z));
                    UnityEngine.InputSystem.InputSystem.QueueStateEvent(mouse, new UnityEngine.InputSystem.LowLevel.MouseState().WithButton(UnityEngine.InputSystem.LowLevel.MouseButton.Left, true));
                    yield return null; yield return null;
                    UnityEngine.InputSystem.InputSystem.QueueStateEvent(mouse, new UnityEngine.InputSystem.LowLevel.MouseState().WithButton(UnityEngine.InputSystem.LowLevel.MouseButton.Left, false));
                    clicks++;
                    yield return new WaitForSeconds(0.9f);
                    bug.SetEnemyStunned(true, 30f, null);
                }
                Check(bug != null && bug.enemyHP < hp0, "empty-hand left clicks punch (Lethal Hands)", $"{clicks} clicks, health {hp0} -> {bug?.enemyHP}");
                foreach (var h in punchHits) Fact("hit: " + h);
                punchHits.Clear();
                Gone(bug);
                bug = Spawn("HoarderBugAI", 3f);
                yield return new WaitForSeconds(1.5f);
                bug.SetEnemyStunned(true, 30f, null);
                yield return Picture("punch");
                // (2) the punch hit itself
                int hp1 = bug.enemyHP;
                for (int i = 0; i < 4; i++) { bug.HitEnemyOnLocalClient(-22, Me.transform.forward, Me, false, -1); yield return new WaitForSeconds(0.2f); }
                Check(bug.enemyHP == hp1 - 1, "four punch hits at base take 1 health", $"{hp1} -> {bug.enemyHP}");
                foreach (var h in punchHits) Fact("hit: " + h);
                punchHits.Clear();
                Gone(bug);
                bug = Spawn("HoarderBugAI", 3f);
                yield return new WaitForSeconds(1.5f);
                // (3) Company R&D research
                var api = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == "CompanyRnD")?.GetType("CompanyRnD.Api");
                if (api == null) { Fact("no Company R&D: research part skipped"); Fact("punchtest done"); yield break; }
                var has = api.GetMethod("HasProject"); var set = api.GetMethod("SetLevel", new[] { typeof(string), typeof(int) });
                var ids = new[] { Punching.DamageId, Punching.SpeedId, Punching.StunId, Punching.KnockId };
                Check(ids.All(id => (bool)has.Invoke(null, new object[] { id })), "four punch research projects in Company R&D", string.Join(", ", ids.Where(id => !(bool)has.Invoke(null, new object[] { id }))));
                set.Invoke(null, new object[] { Punching.DamageId, 1 }); set.Invoke(null, new object[] { Punching.SpeedId, 1 });
                yield return new WaitForSeconds(1f);
                Fact($"Knuckle Dusters 1, Quick Hands 1: {Punching.EnemyDamage:0.00} a hit, {Punching.Seconds:0.000} s");
                Check(Mathf.Abs(Punching.EnemyDamage - 1f) < 0.001f && Mathf.Abs(Punching.Seconds - 0.39f * 0.8f) < 0.01f, "Knuckle Dusters 1 doubles damage, Quick Hands 1 x0.8 time", "");
                int hp2 = bug.enemyHP;
                for (int i = 0; i < 2 && !bug.isEnemyDead; i++) { bug.HitEnemyOnLocalClient(-22, Me.transform.forward, Me, false, -1); yield return new WaitForSeconds(0.2f); }
                Check(!bug.isEnemyDead && bug.enemyHP == hp2 - 1, "two punch hits at Knuckle Dusters 1 take 1 health", $"{hp2} -> {bug.enemyHP}");
                foreach (var h in punchHits) Fact("hit: " + h);
                punchHits.Clear();
                Gone(bug);
                Fact("stun step: spawning");
                var bug2 = Spawn("HoarderBugAI", 3f);
                Fact($"stun step: spawned {bug2 != null}");
                yield return new WaitForSeconds(1.5f);
                Fact("stun step: setting the level");
                set.Invoke(null, new object[] { Punching.StunId, 1 });
                Fact($"stun step: level {Punching.Level(Punching.StunId)}, {Punching.StunSeconds} s");
                yield return new WaitForSeconds(1f);
                Fact("stun step: punching");
                float stunAt = -1f;
                if (bug2 != null) { bug2.HitEnemyOnLocalClient(-22, Me.transform.forward, Me, false, -1); yield return null; stunAt = bug2.stunNormalizedTimer; }
                Check(bug2 != null && stunAt > 0f, "Stunning Blows 1: a punch stuns", $"stun timer {stunAt:0.00} the next frame (stun time x{bug2?.enemyType?.stunTimeMultiplier})");
                // Heavy Hitter 1: the punch pushes it about 1 m along the punch
                set.Invoke(null, new object[] { Punching.StunId, 0 });
                set.Invoke(null, new object[] { Punching.KnockId, 1 });
                yield return new WaitForSeconds(1f);
                if (bug2 != null && !bug2.isEnemyDead)
                {
                    var before = bug2.transform.position;
                    var dir = bug2.transform.position - Me.transform.position; dir.y = 0f;
                    bug2.SetEnemyStunned(true, 3f, null);   // holds its own walking still, so only the push moves it
                    yield return null;
                    before = bug2.transform.position;
                    bug2.HitEnemyOnLocalClient(-22, dir.normalized, Me, false, -1);
                    yield return new WaitForSeconds(0.6f);
                    var moved = bug2.transform.position - before; moved.y = 0f;
                    Check(Vector3.Dot(moved, dir.normalized) > 0.5f, "Heavy Hitter 1: a punch knocks it back", $"moved {moved.magnitude:0.00} m, {Vector3.Dot(moved, dir.normalized):0.00} m along the punch");
                }
                foreach (var id in ids) set.Invoke(null, new object[] { id, 0 });
                yield return new WaitForSeconds(1f);
                Check(Mathf.Abs(Punching.EnemyDamage - 0.5f) < 0.001f, "levels back to 0: base damage again", $"{Punching.EnemyDamage}");
                Fact("punchtest done");
            }

            static void Gone(EnemyAI e) { try { if (e != null && e.IsSpawned) e.thisNetworkObject.Despawn(true); } catch (Exception x) { Fact("despawn: " + x.Message); } }

            IEnumerator MhTest()
            {
                yield return new WaitForSeconds(3f);
                // (1) the Easter egg
                var bug = Spawn("HoarderBugAI", 5f);
                var egg = StartOfRound.Instance.allItemsList.itemsList.FirstOrDefault(i => i != null && i.itemName == "Easter egg");
                if (bug == null || egg == null) Check(false, "egg names the thrower", $"bug {bug != null}, egg {egg != null}");
                else
                {
                    yield return new WaitForSeconds(1.5f);
                    var go = UnityEngine.Object.Instantiate(egg.spawnPrefab, bug.transform.position + Vector3.up * 0.3f, Quaternion.identity, RoundManager.Instance.spawnedScrapContainer);
                    var g = go.GetComponent<StunGrenadeItem>();
                    g.NetworkObject.Spawn();
                    yield return new WaitForSeconds(0.5f);
                    g.transform.position = bug.transform.position + Vector3.up * 0.3f;
                    g.playerThrownBy = Me; g.chanceToExplode = 100f; g.pinPulled = true;
                    Hunt.LastDeath = default;
                    try { g.ExplodeStunGrenade(false); } catch (Exception x) { Fact("egg: " + x.Message); }
                    yield return new WaitForSeconds(2f);
                    var d = Hunt.LastDeath;
                    Check(d.Name != null && d.By == (int)Me.playerClientId, "egg names the thrower", $"died {d.Name != null}, by {d.By}");
                }
                // (2) SCP-999 and a body in hand
                yield return new WaitForSeconds(Plugin.BodyDelay.Value + 1f);
                var body = MonsterBody.All.FirstOrDefault(x => x != null && !x.isHeld);
                var st = Resources.FindObjectsOfTypeAll<EnemyType>().FirstOrDefault(t => t != null && t.enemyPrefab != null && t.enemyName == "SCP-999");
                if (body == null || st == null) { Check(false, "SCP-999 no error", $"body {body != null}, SCP-999 {st != null}"); }
                else
                {
                    EnemyAI scp = null;
                    var at = Me.transform.position + Me.transform.forward * 2f;
                    if (UnityEngine.AI.NavMesh.SamplePosition(at, out var nh, 6f, UnityEngine.AI.NavMesh.AllAreas)) at = nh.position;
                    try { var r = RoundManager.Instance.SpawnEnemyGameObject(at, 0f, -1, st); if (r.TryGet(out var no)) scp = no.GetComponent<EnemyAI>(); } catch (Exception x) { Fact("SCP-999 spawn: " + x.Message); }
                    yield return new WaitForSeconds(2f);
                    Me.currentlyHeldObjectServer = body; body.playerHeldBy = Me; body.isHeld = true;
                    int errors = 0;
                    Application.LogCallback count = (msg, stack, type) => { if ((type == LogType.Exception || type == LogType.Error) && ((msg ?? "") + (stack ?? "")).Contains("SetFeedTrigger")) errors++; };
                    Application.logMessageReceived += count;
                    float end = Time.time + 10f;
                    while (Time.time < end) { if (scp != null && Vector3.Distance(scp.transform.position, Me.transform.position) > 3f) Me.TeleportPlayer(scp.transform.position + Vector3.forward * 1.5f); yield return new WaitForSeconds(0.5f); }
                    Application.logMessageReceived -= count;
                    Me.currentlyHeldObjectServer = null; body.playerHeldBy = null; body.isHeld = false;
                    Check(scp != null && errors == 0, "SCP-999 no error", $"SCP-999 {scp != null}, SetFeedTrigger errors {errors} in 10 s");
                }
                Fact("mhtest done");
            }

            internal IEnumerator Picture(string name)
            {
                yield return new WaitForEndOfFrame();
                var path = Path.Combine(Paths.BepInExRootPath, $"ec-{++pictures}-{name}.png");
                ScreenCapture.CaptureScreenshot(path);
                Fact($"picture = {Path.GetFileName(path)}");
                yield return new WaitForSeconds(0.3f);
            }

            static IEnumerator Until(Func<bool> f, float secs)
            {
                for (float end = Time.time + secs; Time.time < end && !f();) yield return null;
            }

            static EnemyType TypeOf(string cls)
            {
                var t = typeof(EnemyAI).Assembly.GetType(cls);
                return StartOfRound.Instance.levels.SelectMany(l => l.Enemies.Concat(l.OutsideEnemies).Concat(l.DaytimeEnemies))
                    .Select(e => e?.enemyType).FirstOrDefault(e => e?.enemyPrefab != null && e.enemyPrefab.GetComponent(t) != null)
                    ?? Resources.FindObjectsOfTypeAll<EnemyType>().FirstOrDefault(e => e?.enemyPrefab != null && e.enemyPrefab.GetComponent(t) != null);
            }

            static EnemyAI Spawn(string cls, float ahead = 7f)
            {
                var et = TypeOf(cls);
                if (et == null) { Fact("no enemy type for " + cls); return null; }
                var at = Me.transform.position + Me.transform.forward * ahead;
                if (UnityEngine.AI.NavMesh.SamplePosition(at, out var hit, 6f, UnityEngine.AI.NavMesh.AllAreas)) at = hit.position;
                var r = RoundManager.Instance.SpawnEnemyGameObject(at, 0f, -1, et);
                return r.TryGet(out var no) ? no.GetComponent<EnemyAI>() : null;
            }

            /// <summary>Stands 2.5 m from a spot (on the side towards <paramref name="from"/>) and looks down at it.</summary>
            static IEnumerator LookAt(Vector3 spot, Vector3 from)
            {
                var dir = from - spot; dir.y = 0f;
                if (dir.sqrMagnitude < 0.01f) dir = Vector3.back;
                var stand = spot + dir.normalized * 2.5f;
                Me.TeleportPlayer(stand);
                yield return new WaitForSeconds(0.6f);
                var to = spot - Me.gameplayCamera.transform.position;
                Me.transform.rotation = Quaternion.LookRotation(new Vector3(to.x, 0f, to.z));
                float pitch = Mathf.Atan2(-to.y, new Vector2(to.x, to.z).magnitude) * Mathf.Rad2Deg;
                Me.gameplayCamera.transform.localRotation = Quaternion.Euler(pitch, 0f, 0f);
                yield return new WaitForSeconds(0.3f);
            }

            static List<GrabbableObject> ScrapNear(Vector3 at, float r) =>
                Object.FindObjectsOfType<GrabbableObject>().Where(g => g.itemProperties.isScrap && Vector3.Distance(g.transform.position, at) < r).ToList();

            static bool IsMask(GrabbableObject g) => g.itemProperties != null && (g.itemProperties.itemName == "Comedy" || g.itemProperties.itemName == "Tragedy");

            static void HitIt(EnemyAI e) { try { e.HitEnemy(1, Me, true, -1); } catch (Exception x) { Fact("hit: " + x.Message); } }

            /// <summary>Kills one monster as a weapon would and returns the scrap it dropped (if any).</summary>
            IEnumerator KillAndLook(EnemyAI e, bool destroy, bool hit, List<GrabbableObject> dropped)
            {
                var before = new HashSet<GrabbableObject>(Object.FindObjectsOfType<GrabbableObject>());
                var at = e.transform.position;
                if (hit) HitIt(e);
                yield return new WaitForSeconds(0.2f);
                e.KillEnemyOnOwnerClient(destroy);
                yield return new WaitForSeconds(1.5f);
                dropped.AddRange(Object.FindObjectsOfType<GrabbableObject>().Where(g => !before.Contains(g) && !(g is MonsterBody) && !IsMask(g) && Vector3.Distance(g.transform.position, at) < 6f));
            }

            // =====================================================================================================
            IEnumerator Moon()
            {
                var rm = RoundManager.Instance;
                Fact($"moon = {StartOfRound.Instance.currentLevel.PlanetName}; last spawn hour {Spawning.LastHour(rm.currentLevel)}; floor value {Hunt.FloorValue}; total {rm.totalScrapValueInLevel}");
                yield return new WaitForSeconds(3f);

                // ---- which monsters can hurt players (read from their code) ----
                var all = StartOfRound.Instance.levels.SelectMany(l => l.Enemies.Concat(l.OutsideEnemies).Concat(l.DaytimeEnemies))
                    .Select(x => x?.enemyType).Where(x => x?.enemyPrefab != null).Distinct().ToList();
                var verdict = new Dictionary<string, bool>();
                foreach (var et in all)
                {
                    var ai = et.enemyPrefab.GetComponent<EnemyAI>();
                    if (ai == null) continue;
                    verdict[ai.GetType().Name] = Harm.CanHurt(ai);
                }
                Fact("can hurt: " + string.Join(", ", verdict.Where(v => v.Value).Select(v => v.Key).OrderBy(x => x)));
                Fact("can't hurt: " + string.Join(", ", verdict.Where(v => !v.Value).Select(v => v.Key).OrderBy(x => x)));
                foreach (var harmless in new[] { "DoublewingAI", "DocileLocustBeesAI" })
                    if (verdict.ContainsKey(harmless)) Check(!verdict[harmless], $"{harmless} can't hurt players");
                foreach (var harmful in new[] { "FlowermanAI", "CrawlerAI", "HoarderBugAI", "JesterAI", "BlobAI", "PufferAI", "CentipedeAI", "NutcrackerEnemyAI", "ForestGiantAI", "MouthDogAI", "SpringManAI", "SandSpiderAI", "BaboonBirdAI", "RadMechAI", "DressGirlAI", "SandWormAI", "MaskedPlayerEnemy", "ButlerEnemyAI", "ClaySurgeonAI", "CaveDwellerAI", "RedLocustBees" })
                    if (verdict.ContainsKey(harmful)) Check(verdict[harmful], $"{harmful} can hurt players");

                // ---- spawn curves ----
                var curve = rm.currentLevel.enemySpawnChanceThroughoutDay;
                float shift = 2f / 18f;
                var moved = Spawning.Moved(curve, shift, 1f);
                Check(Mathf.Abs(moved.Evaluate(0f) - curve.Evaluate(shift)) < 0.05f, "the moved curve starts where the moon's is at 8 AM", $"{moved.Evaluate(0f):0.00} vs {curve.Evaluate(shift):0.00}");
                Check(Mathf.Abs(moved.Evaluate(16f / 18f) - curve.Evaluate(1f)) < 0.02f, "it reaches the moon's midnight value at 10 PM", $"{moved.Evaluate(16f / 18f):0.00} vs {curve.Evaluate(1f):0.00}");
                Check(Mathf.Abs(Spawning.Moved(curve, 0f, 2f).Evaluate(0.5f) - 2f * curve.Evaluate(0.5f)) < 0.1f, "SpawnAmount 2 doubles the curve");
                Check(rm.currentLevel.enemySpawnChanceThroughoutDay == curve, "the moon's own curve is back after planning");
                Check(Mathf.Approximately(rm.scrapAmountMultiplier, 1f), "the game's scrap amount setting is back after the floor scrap", rm.scrapAmountMultiplier.ToString());
                Check(Hunt.FloorValue > 0, "the floor scrap's worth is known", Hunt.FloorValue.ToString());
                Check(Spawning.LastHour(rm.currentLevel) == 22, "the last spawn hour is 10 PM by default");
                var was = Plugin.MoonSpawnHours.Value;
                Plugin.MoonSpawnHours.Value = $"Titan = 23, {StartOfRound.Instance.currentLevel.PlanetName} = 19";
                Check(Spawning.LastHour(rm.currentLevel) == 19, "a moon's own last spawn hour beats the default", Plugin.MoonSpawnHours.Value);
                Plugin.MoonSpawnHours.Value = was;
                // 0.4.39: the gear
                {
                    var items = StartOfRound.Instance.allItemsList.itemsList;
                    Check(items.Contains(GearItems.WitchItem) && items.Contains(GearItems.PheroItem), "the Witchstone and Pheromones are in the game's item list (saved with the ship)");
                    // 0.4.40: gear, never scrap
                    Check(!rm.currentLevel.spawnableScrap.Any(x => x.spawnableItem == GearItems.WitchItem || x.spawnableItem == GearItems.PheroItem) && !GearItems.WitchItem.isScrap && !GearItems.PheroItem.isScrap, "the Witchstone and Pheromones are gear, not in the moon's scrap list");
                    Check(Punching.Own != Punching.Hands, "exactly one kind of fist: our own or Lethal Hands'", $"own {Punching.Own}, Lethal Hands {Punching.Hands}");
                    var page = Gear.HuntPage();
                    Fact("hunt page:\n" + page);
                    Check(Gear.Unlock() != "Free" || page.Contains("INSIDE") && page.Contains("OUTSIDE"), "the HUNT page lists inside and outside");
                    Check(Gear.MonstersToClear().All(Hunt.Counts), "the HUNT page lists only monsters that count");
                    var me = GameNetworkManager.Instance.localPlayerController;
                    var any = me.ItemSlots.FirstOrDefault(i => i != null);
                    if (any != null)
                    {
                        float cw = me.carryWeight;
                        Weights.Changed(any, 1.1f, 1.2f);
                        Check(Mathf.Abs(me.carryWeight - Mathf.Clamp(cw + 0.1f, 1f, 10f)) < 0.0001f, "a held item's weight change moves the holder's carried weight by the same amount (0.4.38)", $"{cw:0.000} -> {me.carryWeight:0.000}");
                        me.carryWeight = cw;
                    }
                    else Fact("SKIPPED carried-weight follow check: nothing held");
                    Check(DropWeight.Of(null) == 1f, "DropWeight.Of(null) weighs nothing instead of throwing (0.4.38)");
                }
                // 0.4.28: worth-scaled weight of monster drops
                Check(DropWeight.swappedAtStart == 7, "all 7 carried-weight sums read a piece's own weight", DropWeight.swappedAtStart.ToString());
                // 0.4.31: body-share weight
                {
                    var urchin = Resources.FindObjectsOfTypeAll<EnemyType>().FirstOrDefault(t => t != null && t.enemyName == "Urchin");
                    var dwBug = TypeOf("HoarderBugAI"); var dwThumper = TypeOf("CrawlerAI");
                    if (dwBug != null) Check(Mathf.Abs(DropWeight.PoundsFor(dwBug) - 12.5f) < 0.01f, "a Hoarding bug's drop weighs a quarter of its 50 lb body", $"{DropWeight.PoundsFor(dwBug):0.#} lb");
                    if (urchin != null) Check(DropWeight.PoundsFor(urchin) <= 1.001f, "an Urchin's drop weighs about 1 lb", $"{DropWeight.PoundsFor(urchin):0.#} lb");
                    if (dwBug != null && dwThumper != null) Check(DropWeight.PoundsFor(dwThumper) > DropWeight.PoundsFor(dwBug), "a Thumper's drop is heavier than a Hoarding bug's", $"{DropWeight.PoundsFor(dwThumper):0.#} lb");
                }
                // 0.4.25: inside monsters all out by 4 PM, with the game's count for the day
                Check(Spawning.InsideLastHour(rm.currentLevel) == 16, "inside monsters are all out by 4 PM by default", Spawning.InsideLastHour(rm.currentLevel).ToString());
                Check(Spawning.LastHour(rm.currentLevel) == 22, "the moon's last spawn hour is still the outside one (10 PM)");
                foreach (int insideIndex in new[] { 10, 9, 16 })
                {
                    Spawning.Squeezed(curve, 1f, insideIndex, 18, 2, 0f, rm.currentLevel.spawnProbabilityRange, 0, false, out float game, out float ours, out int waves, out int gameWaves);
                    Check(Mathf.Abs(ours - game) <= Mathf.Max(0.2f, game * 0.03f), $"inside by {Names.Clock(6 + insideIndex)}: {waves} waves keep the game's expected count", $"{ours:0.00} vs {game:0.00} in {gameWaves} waves");
                }

                // ---- kills ----
                yield return new WaitForSeconds(1f);
                int k0 = Hunt.Now.Killed;
                var standFrom = Me.transform.position;
                float total0 = rm.totalScrapValueInLevel;
                var bug = Spawn("HoarderBugAI");
                yield return new WaitForSeconds(2f);
                Check(bug != null && Hunt.All.Any(t => t.Ai == bug), "a new monster is on the host's list");
                Check(bug != null && Hunt.Counts(bug), "a Hoarding bug counts");
                Check(Hunt.Now.Left >= 1, "monsters left counts it", Hunt.Now.Left.ToString());
                var drops = new List<GrabbableObject>();
                if (bug != null) yield return KillAndLook(bug, false, true, drops);
                Check(Hunt.Now.Killed == k0 + 1, "killing it counts", $"{k0} → {Hunt.Now.Killed}");
                Check(drops.Count == 1, "it dropped one piece of scrap", drops.Count.ToString());
                if (drops.Count > 0)
                {
                    var g = drops[0];
                    Check(g.scrapValue >= Plugin.TierMin[1].Value && g.scrapValue <= Plugin.TierMax[1].Value, "worth a tier 1 drop", $"{g.itemProperties.itemName} {g.scrapValue}");
                    Check(Names.Split(Plugin.TierItems[1].Value).Select(Names.Norm).Contains(Names.Norm(g.itemProperties.itemName)), "from tier 1's vanilla list", g.itemProperties.itemName);
                    Check(Mathf.Abs((DropWeight.Of(g) - 1f) * 105f - 12.5f) < 0.05f, "it weighs a quarter of the bug's body (0.4.31)", $"{(DropWeight.Of(g) - 1f) * 105f:0.#} lb, the item normally {(g.itemProperties.weight - 1f) * 105f:0} lb");
                    Check(Mathf.Abs(rm.totalScrapValueInLevel - total0 - g.scrapValue) < 0.5f, "added to the moon's total", $"{total0} → {rm.totalScrapValueInLevel}");
                    yield return LookAt(g.transform.position, standFrom);
                    yield return Picture("drop");
                    Me.gameplayCamera.transform.localRotation = Quaternion.identity;
                }

                // the body removed at once (Everything Can Die does this)
                var thumper = Spawn("CrawlerAI");
                yield return new WaitForSeconds(2f);
                drops.Clear();
                int k1 = Hunt.Now.Killed;
                if (thumper != null) yield return KillAndLook(thumper, true, true, drops);
                Check(Hunt.Now.Killed == k1 + 1, "a kill that removes the body counts", $"{k1} → {Hunt.Now.Killed}");
                Check(drops.Count == 1 && drops[0].scrapValue >= Plugin.TierMin[2].Value && drops[0].scrapValue <= Plugin.TierMax[2].Value, "a Thumper drops tier 2 scrap", drops.Count > 0 ? $"{drops[0].itemProperties.itemName} {drops[0].scrapValue}" : "nothing");

                // removed without a hit: it left, no kill, no drop
                var spider = Spawn("SandSpiderAI");
                yield return new WaitForSeconds(2f);
                drops.Clear();
                int k2 = Hunt.Now.Killed, left2 = Hunt.Now.Left;
                if (spider != null) yield return KillAndLook(spider, true, false, drops);
                yield return new WaitForSeconds(0.6f);
                Check(Hunt.Now.Killed == k2 && drops.Count == 0, "a monster removed without being hit is no kill and drops nothing", $"killed {k2} → {Hunt.Now.Killed}, drops {drops.Count}");
                Check(Hunt.Now.Left == left2 - 1, "and it's no longer left to kill", $"{left2} → {Hunt.Now.Left}");

                // harmless: doesn't count, still drops tier 0
                var bird = Spawn("DoublewingAI");
                yield return new WaitForSeconds(2f);
                Check(bird != null && !Hunt.Counts(bird), "a Manticoil doesn't count (it can't hurt anyone)");
                drops.Clear();
                int k3 = Hunt.Now.Killed;
                if (bird != null) yield return KillAndLook(bird, false, true, drops);
                Check(Hunt.Now.Killed == k3, "killing it doesn't add to the count");
                Check(drops.Count == 1 && drops[0].scrapValue <= Plugin.TierMax[0].Value, "it still drops tier 0 scrap", drops.Count > 0 ? $"{drops[0].itemProperties.itemName} {drops[0].scrapValue}" : "nothing");

                // ---- bodies (5hx): the monster's own model, carried back and sold ----
                yield return new WaitForSeconds(Plugin.BodyDelay.Value + 1.5f);
                MonsterBody BodyOf(EnemyType et) => MonsterBody.All.FirstOrDefault(b => b != null && et != null && b.Kind == Kinds.Of(et));
                var bugBody = BodyOf(TypeOf("HoarderBugAI"));
                Check(bugBody != null, "a killed Hoarding bug left its body");
                if (bugBody != null)
                {
                    var parts = bugBody.GetComponentsInChildren<MeshRenderer>().Count(r => r.transform.parent != null && r.transform.parent.name == "Parts");
                    Fact($"bug body: {bugBody.itemProperties.itemName}, ${bugBody.scrapValue}, {parts} parts, size {bugBody.Size}, weight {(bugBody.itemProperties.weight - 1f) * 105f:0} lb, two hands {bugBody.itemProperties.twoHanded}");
                    Check(parts > 0, "the body is made of the monster's own model", parts.ToString());
                    Check(bugBody.itemProperties.itemName == "Hoarding bug body" || bugBody.itemProperties.itemName.EndsWith(" body"), "it's named after the monster", bugBody.itemProperties.itemName);
                    Check(bugBody.itemProperties.twoHanded && Mathf.Abs((bugBody.itemProperties.weight - 1f) * 105f - 50f * Plugin.BodyWeightMultiplier.Value) < 1f, "Sell Bodies' weight times BodyWeightMultiplier and hands (25 lb at 0.5, two hands)");
                    float m = Plugin.BodyMultiplier.Value * (1f + (rm.currentLevel.maxEnemyPowerCount + rm.currentLevel.maxOutsideEnemyPowerCount - 10) / 100f) * rm.scrapValueMultiplier * 2.5f;
                    Check(bugBody.scrapValue >= (int)(55 * m) && bugBody.scrapValue <= (int)(90 * m), "worth Sell Bodies' price for it, with the multipliers", $"{bugBody.scrapValue} (x{m:0.00})");
                    Check(Mathf.Max(bugBody.Size.x, bugBody.Size.y, bugBody.Size.z) <= Plugin.BodyMaxSize.Value + 0.01f, "no bigger than BodyMaxSize", bugBody.Size.ToString());
                    Check(bugBody.itemProperties.isScrap && bugBody.IsSpawned, "it's scrap everyone has");
                    Bodies.BeforeSave();
                    bool asListed = bugBody.itemProperties == MonsterBody.BaseItem && StartOfRound.Instance.allItemsList.itemsList.Contains(bugBody.itemProperties);
                    int saved = bugBody.GetItemDataToSave();
                    Bodies.AfterSave();
                    Check(asListed && saved == bugBody.Kind && bugBody.itemProperties != MonsterBody.BaseItem, "the ship saves it (as the listed item, with its kind)", $"{asListed} {saved}");
                    yield return LookAt(bugBody.transform.position, standFrom);
                    yield return Picture("bug-body");
                    Me.gameplayCamera.transform.localRotation = Quaternion.identity;
                }
                var thumperBody = BodyOf(TypeOf("CrawlerAI"));
                Check(thumperBody != null && thumperBody.GetComponentsInChildren<MeshRenderer>().Length > 1, "a monster removed as it died still leaves its body (its look kept at the kill)");
                var birdBody = BodyOf(TypeOf("DoublewingAI"));
                Check(birdBody != null && !birdBody.itemProperties.twoHanded, "a Manticoil's body takes one hand");
                // a body loaded with the ship: only its kind is known, it takes the monster's resting look
                var loaded = Object.Instantiate(MonsterBody.Prefab, Me.transform.position + Me.transform.forward * 2f + Vector3.up, Quaternion.identity, rm.spawnedScrapContainer).GetComponent<MonsterBody>();
                loaded.LoadItemSaveData(Kinds.Of(TypeOf("FlowermanAI") ?? TypeOf("HoarderBugAI")));
                loaded.GetComponent<Unity.Netcode.NetworkObject>().Spawn();
                yield return new WaitForSeconds(1f);
                Check(loaded.GetComponentsInChildren<MeshRenderer>().Length > 1 && loaded.itemProperties != MonsterBody.BaseItem, "a body loaded with the ship takes its monster's look", loaded.itemProperties.itemName);
                yield return LookAt(loaded.transform.position, standFrom);
                yield return Picture("loaded-body");
                Me.gameplayCamera.transform.localRotation = Quaternion.identity;
                // big monsters are shrunk to carry
                var dog = Spawn("MouthDogAI", 6f);
                yield return new WaitForSeconds(2f);
                if (dog == null || dog.isEnemyDead) { Fact("the test's Eyeless Dog vanished; a second one"); dog = Spawn("MouthDogAI", 5f); yield return new WaitForSeconds(2f); }
                if (dog != null) { HitIt(dog); yield return new WaitForSeconds(0.2f); dog.KillEnemyOnOwnerClient(); }
                yield return new WaitForSeconds(Plugin.BodyDelay.Value + 1.5f);
                var dogBody = BodyOf(TypeOf("MouthDogAI"));
                Check(dogBody != null && Mathf.Max(dogBody.Size.x, dogBody.Size.y, dogBody.Size.z) <= Plugin.BodyMaxSize.Value + 0.01f, "an Eyeless Dog's body is shrunk to a size you can carry", dogBody != null ? dogBody.Size.ToString() : "none");
                if (dogBody != null) { yield return LookAt(dogBody.transform.position, standFrom); yield return Picture("dog-body"); Me.gameplayCamera.transform.localRotation = Quaternion.identity; }
                // Masked: the mask
                var masked = Spawn("MaskedPlayerEnemy");
                yield return new WaitForSeconds(2f);
                var masksBefore = new HashSet<GrabbableObject>(Object.FindObjectsOfType<GrabbableObject>().Where(IsMask));
                if (masked != null) { HitIt(masked); yield return new WaitForSeconds(0.2f); masked.KillEnemyOnOwnerClient(); }
                yield return new WaitForSeconds(2f);
                var newMasks = Object.FindObjectsOfType<GrabbableObject>().Where(g => IsMask(g) && !masksBefore.Contains(g)).ToList();
                if (masked != null) Check(newMasks.Count == 1 && newMasks[0].scrapValue > 0, "a killed Masked leaves its mask", newMasks.Count > 0 ? $"{newMasks[0].itemProperties.itemName} {newMasks[0].scrapValue}" : "none");
                if (masked != null) Check(((MaskedPlayerEnemy)masked).maskTypes.All(x => x == null || !x.activeSelf), "and the mask is off its face");
                // off: no body
                Plugin.BodiesOn.Value = false;
                var bug4 = Spawn("HoarderBugAI");
                yield return new WaitForSeconds(2f);
                int bodies0 = MonsterBody.All.Count;
                if (bug4 != null) { HitIt(bug4); yield return new WaitForSeconds(0.2f); bug4.KillEnemyOnOwnerClient(); }
                yield return new WaitForSeconds(Plugin.BodyDelay.Value + 1f);
                Check(MonsterBody.All.Count == bodies0, "KillsLeaveBodies off: no body");
                Plugin.BodiesOn.Value = true;
                Fact("bodies now: " + string.Join(", ", MonsterBody.All.Where(b => b != null).Select(b => b.itemProperties.itemName + " $" + b.scrapValue)));

                // the lists
                var noDrop = Plugin.NoDrop.Value;
                Plugin.NoDrop.Value = noDrop + ", Hoarding bug";
                var bug2 = Spawn("HoarderBugAI");
                yield return new WaitForSeconds(2f);
                drops.Clear();
                if (bug2 != null) yield return KillAndLook(bug2, false, true, drops);
                Check(drops.Count == 0, "a monster on the no-drop list drops nothing", drops.Count.ToString());
                Plugin.NoDrop.Value = noDrop;
                var never = Plugin.Blacklist.Value;
                Plugin.Blacklist.Value = never + ", hoardingbug";
                var bug3 = Spawn("HoarderBugAI");
                yield return new WaitForSeconds(1f);
                Check(bug3 != null && !Hunt.Counts(bug3), "a monster on the never-count list doesn't count (names as the game writes them, any spacing)");
                Plugin.Blacklist.Value = never;
                Check(bug3 != null && Hunt.Counts(bug3), "it counts again when taken off the list");
                Plugin.AlwaysCount.Value = "Manticoil";
                var bird2 = Spawn("DoublewingAI");
                yield return new WaitForSeconds(1f);
                Check(bird2 != null && Hunt.Counts(bird2), "the always-count list makes a harmless monster count");
                Plugin.AlwaysCount.Value = "";
                yield return new WaitForSeconds(1f);
                foreach (var e in new[] { bug3, bird2 }) if (e != null) { HitIt(e); e.KillEnemyOnOwnerClient(); }
                yield return new WaitForSeconds(1f);

                // ---- the last spawn hour: nothing new is planned from 10 PM ----
                int hourWas = rm.currentHour;
                var bookedBefore = rm.allEnemyVents.Where(v => v.occupied).ToList();
                int occupiedBefore = rm.allEnemyVents.Count(v => v.occupied);
                rm.currentHour = 22 - 6;
                rm.PlotOutEnemiesForNextHour();
                // tier F (harmless) keeps the moon's own timing, and its slots that pass empty still leave a time
                Check(!rm.allEnemyVents.Any(v => v.occupied && v.enemyType != null && !bookedBefore.Contains(v) && !Danger.Harmless.Contains(v.enemyType)), "no inside monsters are planned from 10 PM", $"{rm.enemySpawnTimes.Count} times, vents {occupiedBefore} → {rm.allEnemyVents.Count(v => v.occupied)}");
                int outsideBefore = rm.SpawnedEnemies.Count;
                rm.currentHour = 22 - 6 + 1;
                rm.SpawnEnemiesOutside(); rm.SpawnDaytimeEnemiesOutside();
                Check(rm.SpawnedEnemies.Count == outsideBefore, "no outside monsters spawn after 10 PM", $"{outsideBefore} → {rm.SpawnedEnemies.Count}");

                // ---- clearing the moon: past the last hour, every counted monster dead ----
                int pending0 = Reward.Pending;
                foreach (var v in rm.allEnemyVents) v.occupied = false;
                rm.currentHour = 22 - 6;   // the game's spawn loop waits for the clock to catch up: nothing more spawns
                yield return new WaitForSeconds(1f);
                Check(Spawning.Over(), "spawning is over");
                for (int round = 0; round < 6 && Hunt.Now.Left > 0; round++)
                {
                    foreach (var t in Hunt.All.Where(t => !t.Dead && t.Ai != null && Hunt.Counts(t.Ai)).ToList()) { HitIt(t.Ai); t.Ai.KillEnemyOnOwnerClient(); }
                    yield return new WaitForSeconds(2f);
                }
                yield return new WaitForSeconds(1f);
                Check(Hunt.Now.Cleared, "the moon is cleared when every counted monster is dead", $"left {Hunt.Now.Left}, killed {Hunt.Now.Killed}");
                int want = Reward.Payout(Hunt.DangerSum, Plugin.ClearRewardPerPoint.Value);   // 0.4.17: danger points x the per-point value
                Check(Hunt.Now.Reward == want && Reward.Pending == pending0 + want, "the reward is the danger sum times the per-point value", $"reward {Hunt.Now.Reward}, danger sum {Hunt.DangerSum} x {Plugin.ClearRewardPerPoint.Value} = {want}, waiting {Reward.Pending}");
                var tip = HUDManager.Instance.tipsPanelHeader != null ? HUDManager.Instance.tipsPanelHeader.text : "";
                Check(tip.Contains("cleared"), "everyone sees a tip", tip);
                yield return Picture("cleared-tip");

                // ---- the terminal ----
                var term = Object.FindObjectOfType<Terminal>();
                var text = TerminalCommand.Text();
                Fact("monsters page:" + text.Replace("\n", " | "));
                Check(text.Contains("Monsters killed today: " + Hunt.Now.Killed) && text.Contains("MOON CLEARED"), "MONSTERS shows the kills and the clear");
                Me.TeleportPlayer(term.terminalTrigger.transform.position + Vector3.up * 0.1f);
                yield return new WaitForSeconds(0.5f);
                try { term.terminalTrigger.Interact(Me.transform); } catch (Exception x) { Fact("terminal not opened: " + x.Message); }
                yield return new WaitForSeconds(2.5f);
                term.screenText.text += "monsters"; term.textAdded = "monsters".Length;
                var node = term.ParsePlayerSentence();
                Check(node != null && node.displayText.Contains("EXTERMINATION CREW"), "typing MONSTERS on the terminal opens the page");
                if (node != null) term.LoadNewNode(node);
                yield return new WaitForSeconds(1.5f);
                yield return Picture("terminal-monsters");
                var other = term.terminalNodes.allKeywords.FirstOrDefault(k => k.word == "other")?.specialKeywordResult;
                if (other != null)
                {
                    term.LoadNewNode(other);
                    yield return new WaitForSeconds(1.5f);
                    Check(term.currentText.Contains(">MONSTERS"), "the OTHER page lists MONSTERS");
                    yield return Picture("terminal-other");
                }
                try { term.QuitTerminal(); } catch { }
                yield return new WaitForSeconds(1f);
                Fact("moon part done; the smoke test takes off next (end-of-day checks follow)");
                guard = false;
                Write();
            }

            /// <summary>After take-off: the end-of-day line, then (in orbit) the reward kept in the save.</summary>
            internal IEnumerator EndOfDayChecks()
            {
                yield return new WaitForSeconds(5f);
                var line = Object.FindObjectsOfType<TMPro.TextMeshProUGUI>(true).FirstOrDefault(t => t.name == "ExterminationCrewLine");
                Check(line != null && line.gameObject.activeInHierarchy && line.text.Contains("Monsters killed: " + Hunt.Now.Killed), "the end-of-day screen shows the kills", line != null ? line.text : "no line");
                Check(line != null && line.font == HUDManager.Instance.statsUIElements.quotaNumerator.font, "in the game's own font");
                yield return Picture("end-of-day");
                if (Has("--mb-lan-host") || Has("--mb-lan-join")) { Write(); yield break; }   // no clear in the two-player run: nothing saved
                for (float t = 0; t < 40 && !StartOfRound.Instance.inShipPhase; t += 1f) yield return new WaitForSeconds(1f);
                yield return new WaitForSeconds(4f);
                GameNetworkManager.Instance.SaveGame();
                yield return new WaitForSeconds(1f);
                // 0.4.23: owed in Silver Bars' queue, saved under its key
                string saved = ES3.KeyExists("SilverBars_Owed", GameNetworkManager.Instance.currentSaveFileName) ? ES3.Load("SilverBars_Owed", GameNetworkManager.Instance.currentSaveFileName, "") : "";
                Check(Reward.Pending > 0 && saved.Contains(Reward.Reason), "the waiting reward is in Silver Bars' save", $"owed {Reward.Pending}, saved \"{saved.Replace('\u001f', '|').Replace('\u001e', ';')}\"");
                Check(!ES3.KeyExists("ExterminationCrew_Reward", GameNetworkManager.Instance.currentSaveFileName), "nothing under the old key");
                Fact($"done: passed {passes}, failed {fails}");
                Write();
            }

            static PlayerControllerB Other => StartOfRound.Instance.allPlayerScripts.FirstOrDefault(p => p != null && p != Me && p.isPlayerControlled);

            // ============ two players on one PC (Modpack Builder's lan.py): the joiner sees the host's kill ============
            IEnumerator LanHost()
            {
                yield return new WaitForSeconds(3f);
                yield return Until(() => Other != null, 90f);
                Check(Other != null, "lan host: the joiner is in the game");
                if (Other == null) yield break;
                yield return new WaitForSeconds(8f);   // the joiner asks for the counts once it's in
                var bug = Spawn("HoarderBugAI");
                yield return new WaitForSeconds(2f);
                var drops = new List<GrabbableObject>();
                if (bug != null) yield return KillAndLook(bug, false, true, drops);
                Check(Hunt.Now.Killed >= 1 && drops.Count == 1, "lan host: killed a Hoarding bug, it dropped scrap", drops.Count > 0 ? $"{drops[0].itemProperties.itemName} {drops[0].scrapValue} id {drops[0].NetworkObjectId}" : "nothing");
                if (drops.Count > 0) Fact($"lan host: drop {drops[0].NetworkObjectId} worth {drops[0].scrapValue}");
                yield return new WaitForSeconds(Plugin.BodyDelay.Value + 1.5f);
                var hostBody = MonsterBody.All.FirstOrDefault(b => b != null && b.Kind != 0);
                Check(hostBody != null, "lan host: the bug left its body");
                if (hostBody != null) Fact($"lan host: body {hostBody.NetworkObjectId} worth {hostBody.scrapValue}");
                yield return new WaitForSeconds(40f);   // the joiner checks
                Fact($"lan host done: passed {passes}, failed {fails}");
                guard = false;
                Write();
            }

            IEnumerator Joiner()
            {
                yield return new WaitForSeconds(3f);
                yield return Until(() => Hunt.Now.Killed >= 1, 150f);
                Check(Hunt.Now.Killed >= 1 && Hunt.Now.OnMoon, "lan joiner: the host's count arrived", $"killed {Hunt.Now.Killed}, on a moon {Hunt.Now.OnMoon}");
                yield return new WaitForSeconds(2f);
                var tier1 = new HashSet<string>(Names.Split(Plugin.TierItems[1].Value).Select(Names.Norm));
                foreach (var g in Object.FindObjectsOfType<GrabbableObject>().Where(g => tier1.Contains(Names.Norm(g.itemProperties.itemName))))
                    Fact($"lan joiner sees {g.itemProperties.itemName} id {g.NetworkObjectId} value {g.scrapValue} inside {g.isInFactory} shiproom {g.isInShipRoom} held {g.isHeld} at {g.transform.position}");
                var host = Other;
                var drop = Object.FindObjectsOfType<GrabbableObject>().Where(g => tier1.Contains(Names.Norm(g.itemProperties.itemName)) && host != null)
                    .OrderBy(g => Vector3.Distance(g.transform.position, host.transform.position)).FirstOrDefault();
                Check(drop != null, "lan joiner: the drop is there", drop != null ? $"{drop.itemProperties.itemName} id {drop.NetworkObjectId}" : "none outside");
                Check(drop != null && drop.scrapValue >= Plugin.TierMin[1].Value && drop.scrapValue <= Plugin.TierMax[1].Value, "lan joiner: with the host's value", drop != null ? drop.scrapValue.ToString() : "");
                Check(drop != null && !drop.isInFactory, "lan joiner: it's marked outside, as on the host", drop != null ? drop.isInFactory.ToString() : "");
                var scan = drop != null ? drop.GetComponentInChildren<ScanNodeProperties>() : null;
                Check(scan != null && scan.subText.Contains(drop.scrapValue.ToString()), "lan joiner: its scan shows the value", scan != null ? scan.subText : "no scan node");
                // the body (5hx): the joiner builds it from the same dead monster
                yield return Until(() => MonsterBody.All.Any(b => b != null && b.Kind != 0 && b.GetComponentsInChildren<MeshRenderer>().Length > 1), 25f);
                var body = MonsterBody.All.FirstOrDefault(b => b != null && b.Kind != 0);
                Check(body != null && body.GetComponentsInChildren<MeshRenderer>().Length > 1, "lan joiner: the bug's body is there, in the monster's own model", body != null ? $"{body.itemProperties.itemName} ${body.scrapValue}, {body.GetComponentsInChildren<MeshRenderer>().Length} renderers" : "none");
                Check(body != null && body.itemProperties.itemName.EndsWith(" body") && body.itemProperties.twoHanded && body.scrapValue > 0, "lan joiner: with its name, hands and the host's value", body != null ? $"{body.itemProperties.itemName} {body.itemProperties.twoHanded} {body.scrapValue}" : "");
                if (body != null)
                {
                    Fact($"lan joiner: body {body.NetworkObjectId} worth {body.scrapValue}, size {body.Size}");
                    yield return LookAt(body.transform.position, Me.transform.position);
                    yield return Picture("joiner-body");
                    Me.gameplayCamera.transform.localRotation = Quaternion.identity;
                }
                var text = TerminalCommand.Text();
                Check(text.Contains("Monsters killed today: " + Hunt.Now.Killed), "lan joiner: MONSTERS shows the host's count", text.Replace("\n", " | "));
                Fact($"lan joiner done: passed {passes}, failed {fails}");
                guard = false;
                Write();
            }

            // =====================================================================================================
            IEnumerator Company()
            {
                yield return new WaitForSeconds(3f);
                SilverBars.Api.DeliverAtCompany(400, Reward.Reason, Reward.Header, null);
                Fact("a $400 reward is waiting; the dropship should come within about 20 seconds");
                var ship = Object.FindObjectOfType<ItemDropship>();
                Check(ship != null, "the Company has a dropship");
                if (ship == null) { Write(); yield break; }
                yield return Until(() => ship.shipLanded, 90f);
                Check(ship.shipLanded, "the dropship lands at the Company for the reward alone");
                yield return new WaitForSeconds(1f);
                var before = new HashSet<GrabbableObject>(Object.FindObjectsOfType<GrabbableObject>());
                ship.TryOpeningShip();
                yield return new WaitForSeconds(3f);
                var came = Object.FindObjectsOfType<GrabbableObject>().Where(g => !before.Contains(g)).ToList();
                Fact("delivered: " + string.Join(", ", came.Select(g => $"{g.itemProperties.itemName} {g.scrapValue}")));
                Check(came.Count == 4 && came.Sum(g => g.scrapValue) == 400, "it brings bars worth the reward", $"{came.Count} pieces worth {came.Sum(g => g.scrapValue)} (4 x $100 expected)");
                Check(came.All(SilverBars.Api.IsSilverBar), "all silver bars");
                Check(Reward.Pending == 0, "nothing waits any more", Reward.Pending.ToString());
                if (came.Count > 0)
                {
                    yield return LookAt(came[0].transform.position, Me.transform.position);
                    yield return Picture("reward-delivered");
                    Me.gameplayCamera.transform.localRotation = Quaternion.identity;
                }
                // not on the moon: the terminal says so, with nothing waiting
                Check(TerminalCommand.Text().Contains("aren't on a moon"), "MONSTERS at the Company says you aren't on a moon");
                Fact($"done: passed {passes}, failed {fails}");
                guard = false;
                Write();
            }
        }
    }

    /// <summary>A stand-in for another monster's attack code (never spawned): its hit comes from an EnemyAI type, as a monster fight's would.</summary>
    internal abstract class FakeAttacker : EnemyAI
    {
        internal static void Strike(EnemyAI victim) => victim.HitEnemyOnLocalClient(1, Vector3.forward, null, false, -1);
    }
}
