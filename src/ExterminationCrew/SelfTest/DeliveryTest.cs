using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using BepInEx;
using GameNetcodeStuff;
using UnityEngine;

namespace ExterminationCrew
{
    /// <summary>Debug builds only (never in a release). With --ec-delivery-test, as host: in orbit before the first landing it owes a
    /// 3000-credit full-clear reward on Experimentation's scrap table through the path a real clear uses (Reward.Add); the harness then
    /// lands at the Company (--mb-moon=CompanyBuilding). Checks:
    /// 1. the dropship comes (and the test opens its doors through ItemDropship.TryOpeningShip, as the door trigger does);
    /// 2. the pieces counted in the "Full-clear delivery" log lines are the pieces that came, and their values add up to what was owed;
    /// 3. every piece is grabbable, not held, resting on the ground (finished falling, ground under it, not below the dropship) and
    ///    within 3 m of a drop spot;
    /// 4. frame times while it comes out (FACT; FAIL only if the worst is over 250 ms);
    /// 5. the thank-you tip: "Thank you for clearing Experimentation!" (with any older moons owed too);
    /// 6. the local player grabs one piece through the game's own path (PlayerControllerB.BeginGrabObject, looking at it) and holds it;
    /// 7. back in orbit, after the game's save: nothing is owed in memory or in the save file.
    /// 0.4.22: the reward comes in drops of at most Reward/PiecesPerDrop pieces; the test opens each drop's doors, the frame check covers
    /// the first, the sum and the resting check cover every piece of every drop, and the "Delivered: N pieces worth $P" message
    /// must show after the last; on a failure, each piece whose value isn't what EC gave it is listed.
    /// Lines start "ECD FACT" / "ECD PASS" / "ECD FAIL"; the last line is "ECD RESULT PASSED" or "ECD RESULT FAILED: ...".</summary>
    internal static class DeliveryTest
    {
        const string Flag = "--ec-delivery-test";
        const int Owe = 3000;
        static int passes, fails;
        static string firstFail;
        static bool done;

        internal static void Start(GameObject host)
        {
            if (!Environment.GetCommandLineArgs().Contains(Flag)) return;
            host.AddComponent<Runner>();
            Fact("delivery test = on; it owes the reward in orbit, then waits for the Company");
        }

        static void Fact(string s) => Plugin.Log.LogInfo("ECD FACT " + s);
        static void Check(bool ok, string name, string detail = "")
        {
            if (ok) passes++; else { fails++; firstFail ??= name; }
            Plugin.Log.LogInfo($"ECD {(ok ? "PASS" : "FAIL")} {name}{(detail != "" ? ": " + detail : "")}");
        }
        static void Result(string abort = null)
        {
            if (done) return;
            done = true;
            if (abort != null) { fails++; firstFail ??= abort; }
            string line = fails == 0 && passes > 0 ? $"ECD RESULT PASSED ({passes} checks)"
                : $"ECD RESULT FAILED: {(abort ?? (fails == 0 ? "no checks ran" : $"{fails} of {passes + fails} failed, first: {firstFail}"))}";
            Plugin.Log.LogInfo(line);
            try { File.WriteAllText(Path.Combine(Paths.BepInExRootPath, "ecd-selftest.txt"), $"passed {passes}\nfailed {fails}\n{line}\n"); } catch { }
        }

        static bool Host => GameNetworkManager.Instance != null && GameNetworkManager.Instance.isHostingGame;

        class Runner : MonoBehaviour
        {
            bool owed, started;
            float waited;

            void Update()
            {
                if (done) return;
                waited += Time.unscaledDeltaTime;
                var sor = StartOfRound.Instance;
                if (sor == null || sor.localPlayerController == null || !Hunt.IsServer) { if (waited > 1800f) Result("no lobby as host within 30 minutes"); return; }
                if (!Host) { Result("not the host"); return; }
                if (!owed && sor.inShipPhase && !sor.travellingToNewLevel)
                {
                    owed = true;
                    var exp = sor.levels.FirstOrDefault(l => l != null && Danger.Bare(l.PlanetName) == "Experimentation");
                    if (exp == null) { Result("no Experimentation in this game"); return; }
                    int before = Reward.Pending;
                    Reward.Add(Owe, exp);   // what Hunt.Clear does with a full clear's payout
                    var o = Reward.Owing.LastOrDefault();
                    Fact($"owed = {Owe} on {exp.PlanetName}'s table ({o?.Table?.Count ?? 0} kinds of scrap); waiting {before} -> {Reward.Pending}, {Reward.Owing.Count} clear(s) owed");
                    Check(o != null && o.Credits == Owe && o.Table != null && o.Table.Count > 0, "owed_with_table", o == null ? "nothing owed" : $"{o.Credits} on {o.Moon}, {o.Table.Count} kinds");
                    return;
                }
                if (!owed || started) return;
                if (!Reward.AtCompany || !sor.shipHasLanded) { if (waited > 1800f) Result("never landed at the Company"); return; }
                started = true;
                StartCoroutine(Run(sor));
            }

            IEnumerator Run(StartOfRound sor)
            {
                var ds = FindObjectOfType<ItemDropship>();
                if (ds == null) { Result("no dropship at the Company"); yield break; }
                // 1. the dropship comes by itself (EC's own timer when only the reward waits)
                float until = Time.time + 150f;
                while (Time.time < until && !ds.shipLanded) yield return null;
                Check(ds.shipLanded, "dropship_came", ds.shipLanded ? $"landed with ${Reward.Aboard} aboard" : "not landed within 150 s");
                if (!ds.shipLanded) { Result(); yield break; }
                int owedNow = Reward.Aboard;
                var expectThanks = Reward.ThanksText(Reward.OnBoard.Where(o => o.Table != null && o.Table.Count > 0).Select(o => o.Moon));
                Reward.LastThanks = null;

                // 4. frame times while it comes out
                var frames = new List<float>();
                ds.TryOpeningShip();   // what the dropship's door trigger calls
                float watch = Time.realtimeSinceStartup + 5f;
                // 0.4.22: the pieces come out a few a frame; watch until they're all out (at least 5 s, at most 60 s)
                while (Time.realtimeSinceStartup < watch || (Reward.Delivering && Time.realtimeSinceStartup < watch + 55f)) { frames.Add(Time.unscaledDeltaTime); yield return null; }
                Fact($"delivery_done = {!Reward.Delivering}; waiting 2.5 s for the values to be checked again");
                yield return new WaitForSeconds(2.5f);
                float worst = frames.Count > 0 ? frames.Max() * 1000f : 0f, avg = frames.Count > 0 ? frames.Average() * 1000f : 0f;
                Fact($"frames = {frames.Count} in 5 s after opening: worst {worst:0.0} ms, average {avg:0.0} ms");
                Check(worst <= 250f, "worst_frame_under_250ms", $"{worst:0.0} ms");

                // the thank-you comes with the first drop
                var thanksSeen = Reward.LastThanks;
                // the other drops (0.4.22): the dropship comes again for the rest; open each one
                int drops = 1, logged = Reward.LastDeliveryCount;
                float allBy = Time.time + 900f;
                while (Reward.MoreDrops && Time.time < allBy)
                {
                    while (Time.time < allBy && ds.shipLanded) yield return new WaitForSeconds(0.5f);   // it leaves first
                    while (Time.time < allBy && !ds.shipLanded) yield return new WaitForSeconds(0.5f);
                    if (!ds.shipLanded) break;
                    yield return new WaitForSeconds(1f);
                    ds.TryOpeningShip(); drops++;
                    while (Reward.Delivering) yield return null;
                    logged += Reward.LastDeliveryCount;
                    Fact($"drop {drops}: {Reward.LastDelivery.Count} pieces; more to come: {Reward.MoreDrops}");
                }
                Check(!Reward.MoreDrops, "all_drops_came", $"{drops} drop(s) of at most {Plugin.PiecesPerDrop.Value} pieces{(Reward.MoreDrops ? "; more still owed after 15 minutes" : "")}");
                yield return new WaitForSeconds(7.5f);   // the values checked again, and the done message (5 s after a one-drop thank-you)

                // 2. count and sum, over every drop
                var got = Reward.AllDelivered.Where(g => g != null).ToList();
                int sum = got.Sum(g => g.scrapValue);
                Check(got.Count > 0 && got.Count == logged, "pieces_match_log", $"{got.Count} pieces came, the log lines counted {logged}");
                Check(sum == owedNow, "sum_is_owed", $"values add up to {sum}, owed {owedNow} ({Owe} from this test)");
                if (sum != owedNow)
                    foreach (var g in got.Where(g => Reward.Given.TryGetValue(g, out int v) && v != g.scrapValue))
                        Fact($"drifted = {g.itemProperties.itemName}: EC gave {Reward.Given[g]}, worth {g.scrapValue} now");
                string doneWant = Reward.DoneText(got.Count, owedNow, drops);
                Check(Reward.LastThanks == doneWant, "done_message", $"shown \"{Reward.LastThanks}\", expected \"{doneWant}\"");
                Fact("kinds = " + string.Join(", ", got.GroupBy(g => g.itemProperties.itemName).OrderByDescending(x => x.Count()).Select(x => $"{x.Key} x{x.Count()}")));

                // 3. resting where they can be picked up
                yield return new WaitForSeconds(3f);
                var spots = ds.itemSpawnPositions.Where(x => x != null).Select(x => x.position).ToList();
                var bad = new List<string>();
                foreach (var g in got)
                {
                    var p = g.transform.position;
                    float near = spots.Count > 0 ? spots.Min(s => Vector3.Distance(new Vector3(s.x, 0, s.z), new Vector3(p.x, 0, p.z))) : 99f;
                    bool ground = Physics.Raycast(p + Vector3.up * 0.5f, Vector3.down, out var hit, 2.5f, StartOfRound.Instance.collidersAndRoomMaskAndDefault, QueryTriggerInteraction.Ignore);
                    bool below = spots.Count > 0 && p.y < spots.Min(s => s.y) - 3f;
                    if (!g.grabbable || g.isHeld || g.fallTime < 1f || !ground || below || near > 3f)
                        bad.Add($"{g.itemProperties.itemName} at {p} (grabbable {g.grabbable}, fall {g.fallTime:0.##}, ground {ground}, {near:0.0} m from a spot)");
                }
                Check(bad.Count == 0, "pieces_resting_in_reach", bad.Count == 0 ? $"all {got.Count} grabbable, on the ground, within 3 m of a drop spot" : $"{bad.Count} not: " + string.Join("; ", bad.Take(5)));

                // 5. the thank-you
                Check(expectThanks != null && thanksSeen == expectThanks, "thank_you_tip", $"shown \"{thanksSeen}\" after the first drop, expected \"{expectThanks}\"");

                // 6. grab one through the game's own path
                var me = sor.localPlayerController;
                var piece = got.FirstOrDefault(g => g != null && !g.isHeld && !g.itemProperties.twoHanded) ?? got.FirstOrDefault(g => g != null && !g.isHeld);
                if (piece == null) Check(false, "grab_one", "no piece to grab");
                else
                {
                    // 0.4.22: walk the player there (the controller off while it moves, as TeleportPlayer alone didn't), face the piece with the
                    // game's own look angle (cameraUp; the camera's rotation is set from it every frame), then grab as the E key does
                    var at = piece.transform.position;
                    var dir = me.transform.position - at; dir.y = 0f; if (dir.sqrMagnitude < 0.01f) dir = Vector3.back;
                    var stand = at + dir.normalized * 1.2f;
                    if (Physics.Raycast(stand + Vector3.up * 1.5f, Vector3.down, out var floor, 4f, StartOfRound.Instance.collidersAndRoomMaskAndDefault, QueryTriggerInteraction.Ignore)) stand = floor.point;
                    bool cc = me.thisController != null && me.thisController.enabled;
                    if (me.thisController != null) me.thisController.enabled = false;
                    me.TeleportPlayer(stand);
                    me.transform.position = stand;
                    if (me.thisController != null) me.thisController.enabled = cc;
                    if (me.FirstEmptyItemSlot() == -1) Fact("grab_slots = no empty slot");
                    float aimUntil = Time.time + 0.8f;
                    while (Time.time < aimUntil)
                    {
                        var to = piece.transform.position - me.gameplayCamera.transform.position;
                        me.thisPlayerBody.rotation = Quaternion.LookRotation(new Vector3(to.x, 0f, to.z));
                        me.cameraUp = Mathf.Clamp(Mathf.Atan2(-to.y, new Vector2(to.x, to.z).magnitude) * Mathf.Rad2Deg, -80f, 80f);
                        me.gameplayCamera.transform.localEulerAngles = new Vector3(me.cameraUp, 0f, 0f);
                        yield return null;
                    }
                    var ray = new Ray(me.gameplayCamera.transform.position, me.gameplayCamera.transform.forward);
                    bool sees = Physics.Raycast(ray, out var look, me.grabDistance, me.interactableObjectsMask);
                    var seen = sees ? look.collider.GetComponent<GrabbableObject>() : null;
                    Fact($"grab_aim = at {Vector3.Distance(me.transform.position, piece.transform.position):0.0} m, looking at {(sees ? look.collider.name + (seen != null ? " (" + seen.itemProperties.itemName + ")" : "") : "nothing")} within {me.grabDistance:0.#} m");
                    me.BeginGrabObject();
                    yield return new WaitForSeconds(1.5f);
                    var held = me.currentlyHeldObjectServer;
                    Check(held != null && got.Contains(held) && held.isHeld && held.playerHeldBy == me, "grab_one",   // any delivery piece in hand counts
                        held == null ? $"nothing in hand (aimed at {piece.itemProperties.itemName})" : $"holding {held.itemProperties.itemName} ${held.scrapValue}{(got.Contains(held) ? "" : " (not a delivery piece)")}");
                }

                // 7. nothing owed afterwards, in memory and (after the game's save in orbit) in the save file
                Check(Reward.Pending == 0 && Reward.Aboard == 0 && Reward.Owing.Count == 0 && !Reward.OnBoard.Any(), "owed_cleared_in_memory",
                    $"waiting {Reward.Pending}, aboard {Reward.Aboard}, owed clears {Reward.Owing.Count}");
                Fact("waiting for orbit to read the save");
                until = Time.time + 900f;
                while (Time.time < until && !(sor.inShipPhase && !sor.travellingToNewLevel && !sor.shipIsLeaving)) yield return new WaitForSeconds(1f);
                if (!sor.inShipPhase) { Check(false, "owed_cleared_in_save", "never back in orbit within 15 minutes"); Result(); yield break; }
                yield return new WaitForSeconds(5f);
                try { GameNetworkManager.Instance.SaveGame(); } catch (Exception e) { Fact("save_call = " + e.Message); }   // the game saves on arrival too; once more to be sure
                yield return new WaitForSeconds(1f);
                string file = GameNetworkManager.Instance.currentSaveFileName;
                int savedTotal = -1; string savedMoons = "?";
                try
                {
                    savedTotal = ES3.KeyExists("ExterminationCrew_Reward", file) ? ES3.Load("ExterminationCrew_Reward", file, 0) : 0;
                    savedMoons = ES3.KeyExists("ExterminationCrew_RewardMoons", file) ? ES3.Load("ExterminationCrew_RewardMoons", file, "") : "";
                }
                catch (Exception e) { Fact("save_read = " + e.Message); }
                Check(savedTotal == 0 && string.IsNullOrEmpty(savedMoons), "owed_cleared_in_save", $"saved reward {savedTotal}, saved clears \"{savedMoons}\"");
                Result();
            }
        }
    }
}
