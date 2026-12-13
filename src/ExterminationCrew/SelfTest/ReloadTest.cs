using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using BepInEx;
using HarmonyLib;
using Unity.Netcode;
using UnityEngine;
using Object = UnityEngine.Object;

namespace ExterminationCrew
{
    /// <summary>Debug builds only (never in a release). With --ec-reload-test: loose monster bodies in the ship survive a save
    /// and a reload, each with the same kind and value; and, if Ship Inventory is loaded, so does a body stored in it.
    /// It runs by itself in orbit, after the ship has landed and come back (or after 60 s in orbit if it never leaves).
    /// The reload is the game's own load path, run again in place (no trip to the main menu): every loose item in the ship is
    /// removed, the per-kind body Items and Ship Inventory's item lookup are forgotten (as on a new start), DawnLib's save is
    /// read fresh from its file on disk, and StartOfRound.LoadShipGrabbableItems runs as it does when a save is hosted.
    /// Lines start "ECR FACT" / "ECR PASS" / "ECR FAIL"; the last line is "ECR RESULT PASSED" or "ECR RESULT FAILED: ...".</summary>
    internal static class ReloadTest
    {
        const string Flag = "--ec-reload-test";
        static int passes, fails;
        static string firstFail;
        static bool done;

        internal static void Start(GameObject host)
        {
            if (!Environment.GetCommandLineArgs().Contains(Flag)) return;
            host.AddComponent<Runner>();
            Fact("reload test = on; it starts in orbit");
        }

        static void Fact(string s) => Plugin.Log.LogInfo("ECR FACT " + s);
        static void Check(bool ok, string name, string detail = "")
        {
            if (ok) passes++; else { fails++; firstFail ??= name; }
            Plugin.Log.LogInfo($"ECR {(ok ? "PASS" : "FAIL")} {name}{(detail != "" ? ": " + detail : "")}");
        }
        static void Result(string abort = null)
        {
            if (done) return;
            done = true;
            if (abort != null) { fails++; firstFail ??= abort; }
            string line = fails == 0 && passes > 0 ? $"ECR RESULT PASSED ({passes} checks)"
                : $"ECR RESULT FAILED: {(abort ?? (fails == 0 ? "no checks ran" : $"{fails} of {passes + fails} failed, first: {firstFail}"))}";
            Plugin.Log.LogInfo(line);
            try { File.WriteAllText(Path.Combine(Paths.BepInExRootPath, "ecr-selftest.txt"), $"passed {passes}\nfailed {fails}\n{line}\n"); } catch { }
        }

        struct Rec
        {
            public int Kind, Value; public string Name;
            public override string ToString() => $"{Name} ${Value} (kind {Kind})";
        }

        static Rec Of(MonsterBody b) => new Rec { Kind = b.Kind, Value = b.scrapValue, Name = b.itemProperties != null ? b.itemProperties.itemName : "?" };
        static string Show(IEnumerable<Rec> rs) => rs.Any() ? string.Join(", ", rs.Select(r => r.ToString())) : "none";

        /// <summary>Bodies lying loose in the ship (not held, not pocketed).</summary>
        static List<MonsterBody> Loose() => MonsterBody.All.Where(b => b != null && b.IsSpawned && !b.isHeld && !b.isPocketed && (b.isInShipRoom || b.isInElevator)).ToList();

        class Runner : MonoBehaviour
        {
            bool started, sawLanding;
            float orbitSince = -1f;

            void Update()
            {
                var sor = StartOfRound.Instance;
                if (started || done || sor == null || sor.localPlayerController == null || NetworkManager.Singleton == null) { orbitSince = -1f; return; }
                if (sor.shipHasLanded) sawLanding = true;
                bool calm = sor.inShipPhase && !sor.shipIsLeaving && !sor.travellingToNewLevel && !sor.firingPlayersCutsceneRunning && !sor.localPlayerController.isPlayerDead;
                if (!calm) { orbitSince = -1f; return; }
                if (orbitSince < 0f) orbitSince = Time.time;
                // after landing and coming back: 12 s for the end-of-day screens; never landed: 60 s in orbit
                if (Time.time - orbitSince < (sawLanding ? 12f : 60f)) return;
                started = true;
                if (!NetworkManager.Singleton.IsServer) { Result("not the host: only the host saves and loads the ship"); return; }
                StartCoroutine(Run());
            }

            static readonly string[] Preferred = { "Hoarding bug", "Crawler", "Flowerman", "Centipede", "Puffer", "Bunker Spider" };

            static List<EnemyType> PickKinds(int n)
            {
                var all = Resources.FindObjectsOfTypeAll<EnemyType>().Where(t => t != null && t.enemyPrefab != null && !string.IsNullOrEmpty(t.enemyName)).ToList();
                var picked = new List<EnemyType>();
                foreach (var t in Preferred.Select(p => all.FirstOrDefault(t => t.enemyName == p)).Concat(all.OrderBy(t => t.enemyName)))
                    if (t != null && picked.Count < n && picked.All(p => Kinds.Of(p) != Kinds.Of(t))) picked.Add(t);
                return picked;
            }

            static Vector3 Floor(Vector3 at)
            {
                var sor = StartOfRound.Instance;
                return Physics.Raycast(at, Vector3.down, out var hit, 6f, sor.collidersAndRoomMaskAndDefault, QueryTriggerInteraction.Ignore) ? hit.point + Vector3.up * 0.3f : at;
            }

            /// <summary>A body made as Bodies.Spawn makes one, but lying in the ship, marked as the game marks ship items.</summary>
            static MonsterBody Make(EnemyType type, int value, Vector3 at)
            {
                var sor = StartOfRound.Instance;
                var go = Object.Instantiate(MonsterBody.Prefab, at, Quaternion.Euler(0f, UnityEngine.Random.Range(0f, 360f), 0f), sor.elevatorTransform);
                var b = go.GetComponent<MonsterBody>();
                b.Kind = Kinds.Of(type); b.Source = 0;
                b.fallTime = 0f;
                b.isInFactory = false; b.isInElevator = true; b.isInShipRoom = true; b.scrapPersistedThroughRounds = true;
                go.GetComponent<NetworkObject>().Spawn();
                Values.Set(b, value, false);
                b.Dress();
                Bodies.Tell(b, null);
                return b;
            }

            IEnumerator Run()
            {
                var sor = StartOfRound.Instance;
                var gnm = GameNetworkManager.Instance;
                Fact($"start: save {gnm.currentSaveFileName}, landed before {sawLanding}");
                bool dawn = AccessTools.TypeByName("Dawn.DawnLib") != null;
                var siu = Siu.Find();
                Fact($"DawnLib {(dawn ? "loaded: it saves the ship's items" : "not loaded: the game's own ship save")}; Ship Inventory {(siu != null ? "loaded" : "not loaded")}");

                // 1. bodies of different kinds in the ship
                var kinds = PickKinds(3);
                var centre = sor.shipInnerRoomBounds.bounds.center;
                var made = new List<MonsterBody>();
                int[] values = { 41, 67, 93 };
                for (int i = 0; i < kinds.Count; i++)
                {
                    try { made.Add(Make(kinds[i], values[i], Floor(centre + new Vector3(-1.2f + 1.2f * i, 0f, 0.8f)))); }
                    catch (Exception x) { Fact($"make {kinds[i].enemyName} body: {x.Message}"); }
                }
                MonsterBody toStore = null;
                if (siu != null && kinds.Count > 0)
                {
                    try { toStore = Make(kinds[0], 58, Floor(centre + new Vector3(0f, 0f, -0.8f))); } catch (Exception x) { Fact("make the body to store: " + x.Message); }
                }
                yield return new WaitForSeconds(2f);
                Check(made.Count >= 2 && made.Select(b => b.Kind).Distinct().Count() == made.Count, "bodies of different kinds lie in the ship", Show(made.Select(Of)));
                Check(made.All(b => b.itemProperties != null && b.itemProperties.itemName == MonsterBody.BodyName(Kinds.Get(b.Kind))), "each wears its kind's name", Show(made.Select(Of)));
                if (made.Count < 2) { Result("couldn't make the bodies"); yield break; }

                // Ship Inventory: one body stored, as its chute stores it (the item's data into the list, the item removed)
                Rec stored = default;
                bool storing = toStore != null;   // 0.4.23: the stored body is destroyed below, so "toStore != null" is false after it (Unity's null)
                if (storing)
                {
                    stored = Of(toStore);
                    bool ok = siu.Store(toStore);
                    yield return new WaitForSeconds(0.5f);
                    try { toStore.NetworkObject.Despawn(true); } catch (Exception x) { Fact("despawn the stored body: " + x.Message); }
                    yield return new WaitForSeconds(0.5f);
                    Check(ok && siu.Has(stored, out _), "Ship Inventory: a body is stored", stored.ToString());
                }

                var before = Loose().Select(Of).ToList();
                Fact("loose bodies in the ship before the save: " + Show(before));

                // 2. save, by the game's own path (DawnLib, if loaded, writes the ship's items from its patch on it)
                if (!sor.inShipPhase) { Result("the ship left orbit before the save"); yield break; }
                gnm.SaveGame();
                Fact("saved (GameNetworkManager.SaveGame)");
                yield return new WaitForSeconds(3f);   // DawnLib writes its file in the background
                string dawnFile = null;
                if (dawn)
                {
                    dawnFile = Dawn.FilePath();
                    string text = null;
                    try { if (dawnFile != null && File.Exists(dawnFile)) text = File.ReadAllText(dawnFile); } catch (Exception x) { Fact("read DawnLib's file: " + x.Message); }
                    Check(text != null && text.Contains("exterminationcrew:monster_body"), "DawnLib's save file on disk lists bodies", text == null ? "no file" : $"{text.Length} characters");
                }

                // 3. reload: everything loose in the ship goes, then the game's ship load runs again from the save
                int gone = 0;
                foreach (var g in Object.FindObjectsOfType<GrabbableObject>())
                {
                    if (g == null || g.isHeld || g.isPocketed || !(g.isInShipRoom || g.isInElevator)) continue;
                    var no = g.NetworkObject;
                    if (no == null || !no.IsSpawned || no.IsSceneObject == true) continue;
                    try { no.Despawn(true); gone++; } catch (Exception x) { Fact($"remove {g.itemProperties?.itemName}: {x.Message}"); }
                }
                yield return new WaitForSeconds(1f);
                Check(Loose().Count == 0, "every loose body is gone before the reload", $"{gone} ship items removed, {Loose().Count} bodies left");
                // forget what a new start wouldn't have: the per-kind body Items, Ship Inventory's lookup, DawnLib's save in memory
                MonsterBody.AddItem();
                if (siu != null) siu.Forget();
                if (dawn) Fact(Dawn.ReadFresh() ? "DawnLib's save read fresh from its file" : "couldn't make DawnLib read its file again; its save in memory is used");
                try { sor.LoadShipGrabbableItems(); Fact("reloaded (StartOfRound.LoadShipGrabbableItems)"); }
                catch (Exception x) { Result("the ship load threw: " + x.Message); yield break; }
                yield return new WaitForSeconds(3f);

                // 4. the bodies again, by kind and value
                var after = Loose().Select(Of).ToList();
                Fact("loose bodies in the ship after the reload: " + Show(after));
                Check(after.Count == before.Count, "as many bodies after the reload", $"{before.Count} before, {after.Count} after");
                var left = new List<Rec>(after);
                foreach (var r in before)
                {
                    int i = left.FindIndex(a => a.Kind == r.Kind && a.Value == r.Value);
                    Check(i >= 0, $"{r.Name} came back with its kind and value", i >= 0 ? left[i].ToString() : "missing; after: " + Show(left));
                    if (i >= 0) left.RemoveAt(i);
                }
                Check(after.All(a => a.Kind != 0 && Kinds.Get(a.Kind) != null && a.Name == MonsterBody.BodyName(Kinds.Get(a.Kind))), "each reloaded body wears its kind's name", Show(after));
                var bodies = Loose();
                // 0.4.23: the game's own load (and DawnLib's, which replaces it) sets isInElevator and isInShipRoom and parents to the
                // elevator, but leaves isInFactory at its default (true) for every item, vanilla ones too; so isInFactory is only a FACT
                string Flags(MonsterBody b) => $"{b.itemProperties?.itemName}: isInShipRoom {b.isInShipRoom}, isInElevator {b.isInElevator}, isInFactory {b.isInFactory}, parent {(b.transform.parent != null ? b.transform.parent.name : "none")}, at {b.transform.position}";
                foreach (var b in bodies) Fact("reloaded body = " + Flags(b));
                var unflagged = bodies.Where(b => !b.isInShipRoom || !b.isInElevator || b.transform.parent != sor.elevatorTransform).ToList();
                Check(bodies.Count > 0 && unflagged.Count == 0, "reloaded bodies are marked as in the ship",
                    unflagged.Count == 0 ? $"{bodies.Count} bodies: in the ship room and the elevator, parented to it" : string.Join("; ", unflagged.Select(Flags)));
                var anyItem = Object.FindObjectsOfType<GrabbableObject>().FirstOrDefault(g => g != null && !(g is MonsterBody) && g.isInShipRoom && !g.isHeld);
                if (anyItem != null) Fact($"a non-body ship item for comparison = {anyItem.itemProperties?.itemName}: isInFactory {anyItem.isInFactory}");

                // Ship Inventory (soft): the stored body is in the list it read back from the save, and comes out as itself
                if (siu != null && storing)
                {
                    bool has = siu.Has(stored, out object entry);
                    Item item = has ? siu.ItemOf(entry) : null;
                    Check(has, "Ship Inventory: the stored body is in the reloaded list with its kind and value", has ? $"{stored}" : "list: " + siu.Describe());
                    Check(item != null && item.itemName == stored.Name, "Ship Inventory: it is known as its own kind of body", item != null ? item.itemName : "no item found for it");
                    if (has && siu.ChuteHere())
                    {
                        var seen = new HashSet<MonsterBody>(MonsterBody.All);
                        siu.TakeOut(entry);
                        MonsterBody back = null;
                        for (float t = 0; t < 15f && back == null; t += 0.5f)
                        {
                            yield return new WaitForSeconds(0.5f);
                            back = MonsterBody.All.FirstOrDefault(b => b != null && !seen.Contains(b) && b.Kind != 0);
                        }
                        if (back != null) yield return new WaitForSeconds(1f);
                        Check(back != null && back.Kind == stored.Kind && back.scrapValue == stored.Value && back.itemProperties.itemName == stored.Name, "Ship Inventory: taken out, it is the same body", back != null ? Of(back).ToString() : "nothing came out in 15 s");
                    }
                    else Fact("Ship Inventory: no chute in the ship; taking the body out was not tried");
                }
                else if (siu == null) Fact("Ship Inventory isn't loaded: its check is skipped");
                else Fact("Ship Inventory: no body was stored before the save, so taking one out was not tried");

                Result();
            }
        }

        /// <summary>DawnLib, by reflection (it is soft).</summary>
        static class Dawn
        {
            static Type Networker => AccessTools.TypeByName("Dawn.Internal.DawnNetworker");

            static object Fresh()
            {
                var make = AccessTools.Method(Networker, "CreateContractContainer", new[] { typeof(string) });
                return make?.Invoke(null, new object[] { GameNetworkManager.Instance.currentSaveFileName });
            }

            internal static string FilePath()
            {
                try { var c = Fresh(); return c != null ? AccessTools.Field(c.GetType(), "_filePath")?.GetValue(c) as string : null; }
                catch { return null; }
            }

            /// <summary>The live save container is swapped for one read from the file, as DawnLib does when a save is hosted.</summary>
            internal static bool ReadFresh()
            {
                try
                {
                    var n = Networker; if (n == null) return false;
                    var inst = Object.FindObjectOfType(n); if (inst == null) return false;
                    var prop = AccessTools.Property(n, "ContractContainer"); var c = Fresh();
                    if (prop == null || c == null) return false;
                    prop.SetValue(inst, c);
                    return true;
                }
                catch (Exception x) { Fact("DawnLib fresh read: " + (x is TargetInvocationException t ? t.InnerException : x).Message); return false; }
            }
        }

        /// <summary>Ship Inventory (Updated), by reflection (it is soft).</summary>
        class Siu
        {
            Type inv, data, ident, chute;

            internal static Siu Find()
            {
                var s = new Siu
                {
                    inv = AccessTools.TypeByName("ShipInventoryUpdated.Scripts.Inventory"),
                    data = AccessTools.TypeByName("ShipInventoryUpdated.Objects.ItemData"),
                    ident = AccessTools.TypeByName("ShipInventoryUpdated.Helpers.API.ItemIdentifier"),
                    chute = AccessTools.TypeByName("ShipInventoryUpdated.Scripts.ChuteRetrieve"),
                };
                if (s.inv == null || s.data == null) return null;
                if (Object.FindObjectOfType(s.inv) == null) { Fact("Ship Inventory is loaded but its inventory isn't in the game"); return null; }
                return s;
            }

            Array One(object entry) { var a = Array.CreateInstance(data, 1); a.SetValue(entry, 0); return a; }

            internal bool Store(GrabbableObject g)
            {
                try
                {
                    var entry = Activator.CreateInstance(data, g, true);
                    AccessTools.Method(inv, "Add").Invoke(null, new object[] { One(entry) });
                    return true;
                }
                catch (Exception x) { Fact("Ship Inventory store: " + (x is TargetInvocationException t ? t.InnerException : x).Message); return false; }
            }

            IEnumerable<object> Items() => ((Array)AccessTools.Property(inv, "Items").GetValue(null)).Cast<object>();
            int Field(object e, string f) => (int)AccessTools.Field(data, f).GetValue(e);

            internal bool Has(Rec r, out object entry)
            {
                entry = Items().FirstOrDefault(e => Field(e, "SAVE_DATA") == r.Kind && Field(e, "SCRAP_VALUE") == r.Value);
                return entry != null;
            }

            internal string Describe()
            {
                var s = string.Join(", ", Items().Select(e => $"value {Field(e, "SCRAP_VALUE")} data {Field(e, "SAVE_DATA")}"));
                return s != "" ? s : "empty";
            }

            internal Item ItemOf(object entry)
            {
                try { return AccessTools.Method(data, "GetItem").Invoke(entry, null) as Item; }
                catch (Exception x) { Fact("Ship Inventory GetItem: " + (x is TargetInvocationException t ? t.InnerException : x).Message); return null; }
            }

            /// <summary>Its item lookup (made during this game) is emptied, as on a new start.</summary>
            internal void Forget()
            {
                if (ident == null) return;
                foreach (var f in new[] { "ItemToHash", "HashToItem" })
                    (AccessTools.Field(ident, f)?.GetValue(null) as System.Collections.IDictionary)?.Clear();
            }

            internal bool ChuteHere() => chute != null && Object.FindObjectOfType(chute) != null;

            /// <summary>Taken out as its terminal takes items out: removed from the list, and the chute drops it.</summary>
            internal void TakeOut(object entry)
            {
                try { AccessTools.Method(inv, "Remove").Invoke(null, new object[] { One(entry) }); }
                catch (Exception x) { Fact("Ship Inventory take out: " + (x is TargetInvocationException t ? t.InnerException : x).Message); }
            }
        }
    }
}
