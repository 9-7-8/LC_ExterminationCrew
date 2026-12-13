using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using BepInEx;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.Rendering.HighDefinition;
using Object = UnityEngine.Object;

namespace ExterminationCrew
{
    /// <summary>Debug builds only (never in a release). With --ec-monster-shots, as host once the ship has landed on a moon: a
    /// picture of every loaded monster kind, for the monster table. Each is spawned outside near the ship on the NavMesh, in
    /// daylight (inside-only ones too: the open ground is the lit spot; one that removes itself there gets another outside spot,
    /// then an inside node), its AI frozen, its radar dot kept hidden, lifted out of the ground if it's under it, framed by a
    /// separate camera at a distance that fits its renderers' bounds (fog and volumetrics off for that camera, a bright lamp,
    /// scenery in the way hidden, another view if it isn't on screen), rendered at 512x512 to BepInEx/ec-shots/&lt;enemyName&gt;.png,
    /// and despawned with anything it left behind near it (monsters, items, network objects, loose objects: nests, eggs, hives).
    /// The picture comes from its own camera, so no HUD is in it. --ec-shots-only=a,b,c limits it to those enemyNames (case-insensitive; _ for a space).
    /// The local player can't take damage meanwhile (StartOfRound.allowLocalPlayerDeath, restored after).
    /// Lines "ECS SHOT name file" / "ECS SKIP name: reason"; the last is "ECS RESULT n shot, k skipped".</summary>
    internal static class ShotsTest
    {
        const string Flag = "--ec-monster-shots", OnlyFlag = "--ec-shots-only=";
        const int Size = 512;
        const float PerMonster = 35f;   // seconds of real time one monster may take, everything included
        static int shot, skipped;
        static bool done;
        static bool? deathWas;

        internal static void Start(GameObject host)
        {
            if (!Environment.GetCommandLineArgs().Contains(Flag)) return;
            host.AddComponent<Runner>();
            Fact("monster shots = on; they start once the ship has landed");
        }

        static void Fact(string s) => Plugin.Log.LogInfo("ECS FACT " + s);
        static void Shot(string name, string file) { shot++; Plugin.Log.LogInfo($"ECS SHOT {name} {file}"); }
        static void Skip(string name, string why) { skipped++; Plugin.Log.LogInfo($"ECS SKIP {name}: {why}"); }
        static void Result()
        {
            if (done) return;
            done = true;
            Restore();
            string line = $"ECS RESULT {shot} shot, {skipped} skipped";
            Plugin.Log.LogInfo(line);
            try { File.WriteAllText(Path.Combine(Paths.BepInExRootPath, "ecs-selftest.txt"), $"shot {shot}\nskipped {skipped}\n{line}\n"); } catch { }
        }

        static void Restore()
        {
            if (deathWas == null || StartOfRound.Instance == null) return;
            StartOfRound.Instance.allowLocalPlayerDeath = deathWas.Value;
            deathWas = null;
        }

        /// <summary>Every loaded kind with a prefab: all moons' lists, then the kinds Kinds.Get looks up (every loaded EnemyType);
        /// one per enemyName, so each name is one file.</summary>
        static List<EnemyType> AllKinds()
        {
            var fromLevels = StartOfRound.Instance.levels.Where(l => l != null)
                .SelectMany(l => new[] { l.Enemies, l.OutsideEnemies, l.DaytimeEnemies }.Where(x => x != null).SelectMany(x => x))
                .Select(s => s?.enemyType);
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var all = new List<EnemyType>();
            foreach (var t in fromLevels.Concat(Resources.FindObjectsOfTypeAll<EnemyType>()))
                if (t != null && t.enemyPrefab != null && !string.IsNullOrWhiteSpace(t.enemyName) && seen.Add(t.enemyName.Trim())) all.Add(t);
            return all.OrderBy(t => t.enemyName, StringComparer.OrdinalIgnoreCase).ToList();
        }

        static string FileName(string enemyName)
        {
            var bad = Path.GetInvalidFileNameChars();
            return new string(enemyName.Trim().Select(c => bad.Contains(c) ? '_' : c).ToArray()) + ".png";
        }

        /// <summary>One monster's run: what it made, so the clean-up can always undo it.</summary>
        class Take
        {
            public EnemyType Type;
            public Vector3 Spot;
            public EnemyAI Enemy;
            public GameObject Cam;
            public RenderTexture Rt;
            public Texture2D Tex;
            public string Skip, File;
            public HashSet<EnemyAI> EnemiesBefore;
            public HashSet<GrabbableObject> ItemsBefore;
            public int NumberSpawned, InScene;
            public float Power, OutsidePower, DaytimePower, WeedPower;
            public bool CannotSpawnInside, HadSpawned;
            public HashSet<ulong> NetBefore;
            public HashSet<GameObject> RootsBefore;
            public readonly List<Renderer> Hidden = new List<Renderer>();
            public GameObject Lamp, Fill;
            public string Where;
        }

        class Runner : MonoBehaviour
        {
            bool started;
            float landedAt = -1f;

            void OnDestroy() => Restore();

            void Update()
            {
                var sor = StartOfRound.Instance;
                if (started || done || sor == null || sor.localPlayerController == null || RoundManager.Instance == null || NetworkManager.Singleton == null) return;
                if (!sor.shipHasLanded || sor.shipIsLeaving || sor.inShipPhase || !RoundManager.Instance.dungeonCompletedGenerating) { landedAt = -1f; return; }
                if (landedAt < 0f) landedAt = Time.time;
                if (Time.time - landedAt < 3f) return;
                started = true;
                if (!NetworkManager.Singleton.IsServer) { Skip("all", "not the host: only the host can spawn monsters"); Result(); return; }
                StartCoroutine(Run());
            }

            static bool Landed()
            {
                var sor = StartOfRound.Instance;
                return sor != null && sor.shipHasLanded && !sor.shipIsLeaving && !sor.inShipPhase && RoundManager.Instance != null;
            }

            IEnumerator Run()
            {
                var sor = StartOfRound.Instance;
                deathWas = sor.allowLocalPlayerDeath;
                sor.allowLocalPlayerDeath = false;

                var kinds = AllKinds();
                string only = Environment.GetCommandLineArgs().FirstOrDefault(a => a.StartsWith(OnlyFlag, StringComparison.OrdinalIgnoreCase));
                if (only != null)
                {
                    var wanted = only.Substring(OnlyFlag.Length).Split(',').Select(x => x.Replace('_', ' ').Trim()).Where(x => x.Length > 0).ToList();
                    foreach (var w in wanted.Where(w => !kinds.Any(k => string.Equals(k.enemyName.Trim(), w, StringComparison.OrdinalIgnoreCase))))
                        Skip(w, "no monster of that name is loaded");
                    kinds = kinds.Where(k => wanted.Any(w => string.Equals(k.enemyName.Trim(), w, StringComparison.OrdinalIgnoreCase))).ToList();
                }
                string dir = Path.Combine(Paths.BepInExRootPath, "ec-shots");
                try { Directory.CreateDirectory(dir); } catch (Exception x) { Skip("all", "can't make the ec-shots folder: " + x.Message); Result(); yield break; }

                var spot = Spot();
                if (spot == null) { foreach (var k in kinds) Skip(k.enemyName, "no open NavMesh ground near the ship"); Result(); yield break; }
                Fact($"moon {sor.currentLevel.PlanetName}; {kinds.Count} monsters; spot {spot.Value} ({Vector3.Distance(spot.Value, Ship()):0} m from the ship); time {TimeOfDay.Instance?.normalizedTimeOfDay:0.00} of the day");

                for (int i = 0; i < kinds.Count; i++)
                {
                    var t = kinds[i];
                    if (!Landed()) { for (; i < kinds.Count; i++) Skip(kinds[i].enemyName, "the ship left before its turn"); break; }
                    var take = new Take { Type = t, Spot = spot.Value };
                    var it = Shoot(take, spot.Value, dir);
                    float end = Time.realtimeSinceStartup + PerMonster;
                    while (true)
                    {
                        bool more;
                        try { more = it.MoveNext(); }
                        catch (Exception x) { take.Skip ??= $"{x.GetType().Name}: {x.Message}"; break; }
                        if (!more) break;
                        if (Time.realtimeSinceStartup > end) { take.Skip ??= $"took over {PerMonster:0} s"; break; }
                        yield return it.Current;
                    }
                    try { CleanUp(take); } catch (Exception x) { Fact($"clean-up after {t.enemyName}: {x.Message}"); }
                    if (take.File != null && take.Skip == null) Shot(t.enemyName, take.File);
                    else Skip(t.enemyName, take.Skip ?? "no picture");
                    yield return new WaitForSeconds(0.5f);   // the despawn settles before the next one
                }
                Result();
            }

            static Vector3 Ship() => StartOfRound.Instance.shipLandingPosition != null ? StartOfRound.Instance.shipLandingPosition.position : StartOfRound.Instance.elevatorTransform.position;

            /// <summary>Open ground on the NavMesh 14-40 m from the ship: an outside AI node with nothing around it above the ground.</summary>
            static Vector3? Spot()
            {
                var sor = StartOfRound.Instance;
                var ship = Ship();
                var nodes = (RoundManager.Instance.outsideAINodes ?? new GameObject[0]).Where(n => n != null).Select(n => n.transform.position).ToList();
                for (int a = 0; a < 8; a++) nodes.Add(ship + Quaternion.Euler(0f, a * 45f, 0f) * Vector3.forward * 18f);
                foreach (var p in nodes.Where(p => { float d = Vector3.Distance(p, ship); return d >= 14f && d <= 40f; }).OrderBy(p => Vector3.Distance(p, ship)))
                {
                    if (!UnityEngine.AI.NavMesh.SamplePosition(p, out var hit, 5f, UnityEngine.AI.NavMesh.AllAreas)) continue;
                    if (Physics.CheckSphere(hit.position + Vector3.up * 2.5f, 2f, sor.collidersAndRoomMaskAndDefault, QueryTriggerInteraction.Ignore)) continue;
                    if (Vector3.Distance(hit.position, ship) < 12f) continue;
                    return hit.position;
                }
                return null;
            }

            /// <summary>Spawn spots to try, in order: the open spot, other open outside spots, then an inside AI node (for kinds that
            /// remove themselves outside). Each is on the NavMesh.</summary>
            static List<(Vector3 at, string where)> SpawnSpots(Vector3 spot)
            {
                var list = new List<(Vector3, string)> { (spot, "the open spot") };
                var rm = RoundManager.Instance;
                var ship = Ship();
                foreach (var n in (rm.outsideAINodes ?? new GameObject[0]).Where(n => n != null).Select(n => n.transform.position)
                    .Where(p => Vector3.Distance(p, ship) > 25f && Vector3.Distance(p, spot) > 15f).OrderBy(p => Vector3.Distance(p, spot)).Take(2))
                    if (UnityEngine.AI.NavMesh.SamplePosition(n, out var hit, 5f, UnityEngine.AI.NavMesh.AllAreas)) list.Add((hit.position, "another outside AI node"));
                var inside = (rm.insideAINodes ?? new GameObject[0]).FirstOrDefault(n => n != null);
                if (inside != null && UnityEngine.AI.NavMesh.SamplePosition(inside.transform.position, out var ih, 5f, UnityEngine.AI.NavMesh.AllAreas)) list.Add((ih.position, "an inside AI node"));
                return list;
            }

            static IEnumerator Shoot(Take take, Vector3 spot, string dir)
            {
                var rm = RoundManager.Instance;
                var t = take.Type;
                take.EnemiesBefore = new HashSet<EnemyAI>(Object.FindObjectsOfType<EnemyAI>());
                take.ItemsBefore = new HashSet<GrabbableObject>(Object.FindObjectsOfType<GrabbableObject>());
                take.NetBefore = new HashSet<ulong>(NetworkManager.Singleton.SpawnManager.SpawnedObjectsList.Where(o => o != null).Select(o => o.NetworkObjectId));
                take.RootsBefore = new HashSet<GameObject>(Roots());
                take.NumberSpawned = t.numberSpawned; take.HadSpawned = t.hasSpawnedAtLeastOne; take.InScene = rm.numberOfEnemiesInScene;
                take.Power = rm.currentEnemyPower; take.OutsidePower = rm.currentOutsideEnemyPower; take.DaytimePower = rm.currentDaytimeEnemyPower; take.WeedPower = rm.currentWeedEnemyPower;
                take.CannotSpawnInside = rm.cannotSpawnMoreInsideEnemies;

                // 1. spawn; a kind that removes itself on the open spot gets another outside spot, then an inside one
                EnemyAI e = null;
                var tried = new List<string>();
                foreach (var (at, where) in SpawnSpots(spot))
                {
                    take.Spot = at;
                    NetworkObjectReference r = default;
                    try { r = rm.SpawnEnemyGameObject(at, UnityEngine.Random.Range(0f, 360f), -1, t); }
                    catch (Exception x) { tried.Add($"{where}: spawn threw {x.GetType().Name}"); continue; }
                    EnemyAI got = null;
                    if (r.TryGet(out var no)) got = no.GetComponentInChildren<EnemyAI>() ?? no.GetComponentInParent<EnemyAI>();
                    if (got == null) { tried.Add($"{where}: no EnemyAI on its NetworkObject"); continue; }
                    yield return null;
                    yield return null;
                    if (got != null && !got.isEnemyDead && got.gameObject.activeInHierarchy) { e = got; take.Where = where; break; }
                    tried.Add($"{where}: {(got == null ? "it removed itself" : got.isEnemyDead ? "it died at once" : "it switched itself off")}");
                    if (got != null) { try { got.removedPowerLevel = true; } catch { } Remove(got.gameObject, got.NetworkObject); }
                    yield return new WaitForSeconds(0.3f);
                }
                take.Enemy = e;
                if (e == null) { take.Skip = "it removed itself on spawn everywhere tried (" + string.Join("; ", tried) + ")" + NeedsHint(t); yield break; }
                Freeze(e);

                // 2. a moment for the model to settle; its meshes visible (never the ones the game keeps off: the radar dot is one)
                yield return new WaitForSeconds(1.2f);
                if (e == null) { take.Skip = "it was removed while settling"; yield break; }
                try { e.EnableEnemyMesh(true, false); } catch { }
                HideDots(e.gameObject);
                HoldStill(e);
                // round 5: meshes a monster keeps off until it acts (Thing) or under the ground (Ice Leviathan) are switched on;
                // every skinned mesh works out its bounds from its real pose (updateWhenOffscreen), so it isn't culled or framed
                // by wrong bounds (Peeper, Earth Leviathan: hundreds of metres)
                int woke = WakeMeshes(e.gameObject);
                if (woke > 0) Fact($"{t.enemyName}: {woke} switched-off mesh(es) switched on for the picture");
                MeshHome(e, t.enemyName);
                yield return null;
                yield return null;
                // a monster drawn by a VFX graph (the locust swarms) gets a few seconds to emit
                if (e.GetComponentsInChildren<Renderer>(true).Any(r => r != null && r.GetType().Name == "VFXRenderer")) yield return new WaitForSeconds(3f);

                // 3. its bounds: its renderers, else (after a wait) with particles too, else what appeared next to it
                var eyes = StartOfRound.Instance.localPlayerController.gameplayCamera;
                Bounds b;
                var used = new List<Renderer>();
                bool found = Bounds(e.gameObject, eyes, false, out b, used);
                if (!found) { yield return new WaitForSeconds(2f); if (e == null) { take.Skip = "it was removed while waiting to be seen"; yield break; } HideDots(e.gameObject); found = Bounds(e.gameObject, eyes, true, out b, used); }
                if (!found)
                    foreach (var g in Roots().Where(g => g != null && !take.RootsBefore.Contains(g) && Vector3.Distance(g.transform.position, take.Spot) < 15f))
                        if (Bounds(g, eyes, true, out var gb, used)) { if (!found) { b = gb; found = true; } else b.Encapsulate(gb); }
                if (!found) { take.Skip = "no visible renderers (meshes, particles, or anything it made nearby), also after 3 s. It has: " + WhatItHas(e.gameObject); yield break; }

                // 3b. last round: very large bounds (the leviathans, Peeper) are framed as they are, and lifted above the ground like
                // the rest (a 6 m box at the root drew nothing in round 5)
                bool broken = false;
                if (b.size.x > 60f || b.size.y > 60f || b.size.z > 60f)
                    Fact($"{t.enemyName}: large bounds {b.size.x:0.0}x{b.size.y:0.0}x{b.size.z:0.0} m, centre {b.center - e.transform.position} from its root; framed as they are");
                FullyVisible(used, t.enemyName);

                // 4. one under the ground (a burrowing leviathan) is lifted to stand on it
                float ground = take.Spot.y;
                if (!broken && (b.max.y < ground + 0.4f || b.center.y < ground - 0.3f) && ground - b.min.y < 400f)
                {
                    float lift = ground - b.min.y;
                    e.transform.position += Vector3.up * lift;
                    yield return null;
                    HideDots(e.gameObject);
                    var again = new List<Renderer>();
                    if (Bounds(e.gameObject, eyes, true, out var lb, again)) { b = lb; used = again; FullyVisible(used, null); }
                    Fact($"{t.enemyName}: lifted {lift:0.0} m out of the ground");
                }
                var pose = Lock(e.gameObject);   // after any lift (putting the pose back mustn't undo it)
                bool onlyParticles = used.All(r => !(r is MeshRenderer || r is SkinnedMeshRenderer));

                // 5. the camera: sized to the bounds, fog and volumetrics off, a bright lamp, anything in the way hidden
                const float Fov = 45f;
                float radius = Mathf.Max(0.25f, b.extents.magnitude);
                float dist = Mathf.Max(2.5f, radius / Mathf.Sin(Fov / 2f * Mathf.Deg2Rad) * 1.05f);
                take.Cam = new GameObject("ECS camera");
                var c = take.Cam.AddComponent<Camera>();
                c.CopyFrom(eyes);
                var hd = eyes.GetComponent<HDAdditionalCameraData>();
                var mine = take.Cam.AddComponent<HDAdditionalCameraData>();
                if (hd != null) { try { hd.CopyTo(mine); } catch { } }
                try
                {
                    mine.customRenderingSettings = true;
                    foreach (var f in new[] { FrameSettingsField.AtmosphericScattering, FrameSettingsField.Volumetrics, FrameSettingsField.ReprojectionForVolumetrics })
                    {
                        mine.renderingPathCustomFrameSettingsOverrideMask.mask[(uint)f] = true;
                        mine.renderingPathCustomFrameSettings.SetEnabled(f, false);
                    }
                }
                catch (Exception x) { Fact("fog off: couldn't: " + x.Message); }
                int radar = LayerMask.NameToLayer("MapRadar");
                if (radar >= 0) c.cullingMask &= ~(1 << radar);
                c.fieldOfView = Fov; c.aspect = 1f; c.nearClipPlane = 0.05f; c.farClipPlane = Mathf.Max(300f, dist * 6f);
                take.Rt = new RenderTexture(Size, Size, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
                take.Rt.Create();
                c.targetTexture = take.Rt;
                take.Tex = new Texture2D(Size, Size, TextureFormat.RGB24, false);

                var views = Views(e, b.center, dist);
                float bright = 0f, frac = 0f, camDist = dist; string why = null; bool edge = false;
                for (int v = 0; v < Mathf.Min(4, views.Count); v++)
                {
                    var from = views[v];
                    var look = (b.center - from).normalized;
                    c.transform.SetPositionAndRotation(from, Quaternion.LookRotation(look));
                    if (!OnScreen(c, b)) { why = "its bounds weren't on screen"; continue; }
                    if (take.Lamp == null) take.Lamp = Lamp(from);
                    if (take.Fill == null) { take.Fill = Lamp(from); if (take.Fill != null) take.Fill.name = "ECS fill light"; }   // round 5: a second light at the camera (Flowerman was dark)

                    // round 5: framed by the size of its pixels' box (its span: the larger side, as a share of the frame), which goes as
                    // 1/distance, aiming for 75%; a fill of 20-45% or a span of 55-92% with nothing at the frame's edge is good. Touching
                    // the edge steps back at least 1.5x and never again closer than that. If no try is good, the best one is used: the
                    // untouched try closest to the aim (a larger one if tied), else the furthest.
                    frac = 0f; edge = false;
                    var tries = new List<(Vector3 from, Quaternion rot, float frac, float span, bool edge)>();
                    float minSafe = 0f;
                    for (int tryN = 0; tryN < 6; tryN++)
                    {
                        PutBack(pose);
                        if (take.Lamp != null) take.Lamp.transform.position = from + Vector3.up * 1.5f;
                        if (take.Fill != null) take.Fill.transform.position = from;
                        var m = new float[7];
                        yield return Mask(take, c, mine, used, m);
                        frac = m[0];
                        edge = frac > 0f && (m[3] <= 0.01f || m[4] >= 0.99f || m[5] <= 0.01f || m[6] >= 0.99f);
                        float span = frac > 0f ? Mathf.Max(m[4] - m[3], m[6] - m[5]) : 0f;
                        float d0 = Vector3.Distance(from, b.center);
                        tries.Add((from, c.transform.rotation, frac, span, edge));
                        Fact($"{t.enemyName}: view {v + 1} try {tryN + 1}: {used.Count} renderer(s), bounds {b.size.x:0.0}x{b.size.y:0.0}x{b.size.z:0.0} m, camera {d0:0.0} m away, monster fills {frac * 100f:0.0}% of the frame, span {span * 100f:0}%{(edge ? ", touching the edge" : "")}");
                        bool good = !edge && frac > 0f && ((frac >= MinFill && frac <= MaxFill) || (span >= 0.55f && span <= 0.92f));
                        if (good || tryN == 5) break;
                        Vector3 aim; float nd;
                        if (frac > 0f)
                        {
                            aim = c.ViewportPointToRay(new Vector3((m[3] + m[4]) / 2f, (m[5] + m[6]) / 2f, 0f)).direction.normalized;
                            nd = d0 * span / 0.75f;
                            if (edge) { nd = Mathf.Max(nd, d0 * 1.5f); minSafe = Mathf.Max(minSafe, d0 * 1.05f); }
                            nd = Mathf.Max(nd, minSafe);
                        }
                        else { aim = (b.center - from).normalized; nd = d0 * 0.5f; }
                        nd = Mathf.Clamp(nd, 0.6f, 400f);
                        var target = from + aim * d0;
                        from = target - aim * nd;
                        c.transform.SetPositionAndRotation(from, Quaternion.LookRotation(aim));
                        c.farClipPlane = Mathf.Max(300f, nd * 6f);
                    }
                    var last = tries[tries.Count - 1];
                    bool lastGood = !last.edge && last.frac > 0f && ((last.frac >= MinFill && last.frac <= MaxFill) || (last.span >= 0.55f && last.span <= 0.92f));
                    if (!lastGood)
                    {
                        var clean = tries.Where(x => !x.edge && x.frac > 0f).ToList();
                        var pick = clean.Count > 0
                            ? clean.OrderBy(x => Mathf.Round(Mathf.Abs(x.span - 0.75f) * 20f)).ThenByDescending(x => x.frac).First()
                            : tries.Where(x => x.frac > 0f).OrderByDescending(x => Vector3.Distance(x.from, b.center)).FirstOrDefault();
                        if (pick.frac > 0f)
                        {
                            from = pick.from; c.transform.SetPositionAndRotation(pick.from, pick.rot);
                            frac = pick.frac; edge = pick.edge;
                            Fact($"{t.enemyName}: no try was in the band; using the best one ({pick.frac * 100f:0.0}%, span {pick.span * 100f:0}%{(pick.edge ? ", touching the edge" : "")})");
                        }
                    }
                    camDist = Vector3.Distance(from, b.center);
                    if (frac <= 0f && onlyParticles)
                    {
                        // a swarm the pixel check can't see: a fixed view 8 m off its root, aimed a little above it
                        var at = e.transform.position + Vector3.up * 1.5f;
                        from = at - Quaternion.Euler(0f, v * 90f, 0f) * Vector3.forward * 8f + Vector3.up * 2f;
                        c.transform.SetPositionAndRotation(from, Quaternion.LookRotation(at - from));
                        Fact($"{t.enemyName}: only particles, not seen by the pixel check; a fixed view 8 m away");
                        frac = 0.0001f;
                    }
                    if (frac <= 0f) { why = "the monster's own renderers drew no pixels from here (off screen, or drawn black)"; continue; }

                    Unhide(take);
                    HideInFront(take, e, c, Vector3.Distance(from, b.center));
                    PutBack(pose);
                    if (take.Lamp != null) take.Lamp.transform.position = from + Vector3.up * 1.5f;
                    if (take.Fill != null) take.Fill.transform.position = from;
                    yield return Grab(take, c);
                    bright = Brightness(take.Tex);
                    if (bright < 0.02f) { why = $"black frame (average brightness {bright:0.000})"; continue; }
                    why = null;
                    if (v > 0) Fact($"{t.enemyName}: view {v + 1} of {views.Count}");
                    break;
                }
                if (why != null) { take.Skip = why; yield break; }
                string name = FileName(t.enemyName);
                File.WriteAllBytes(Path.Combine(dir, name), take.Tex.EncodeToPNG());
                take.File = "ec-shots/" + name;
                Fact($"{t.enemyName}: at {take.Where}, {used.Count} renderer(s), {b.size.x:0.0}x{b.size.y:0.0}x{b.size.z:0.0} m, camera {camDist:0.0} m away, fills {frac * 100f:0.0}%{(frac < MinFill ? " (small)" : frac > MaxFill ? " (large)" : "")}{(edge ? " (touches the edge)" : "")}, {take.Hidden.Count} thing(s) in the way hidden");
            }

            const float MinFill = 0.20f, MaxFill = 0.45f, AimFill = 0.30f;

            /// <summary>Monsters that fade with distance from the player (the Clay Surgeon sets its material's _AlphaCutoff from
            /// it; its AI is stopped for the picture, so it would stay faded): every material that cuts away more than half is
            /// set to show fully.</summary>
            static void FullyVisible(List<Renderer> used, string name)
            {
                int n = 0;
                foreach (var r in used)
                {
                    if (r == null) continue;
                    try
                    {
                        foreach (var mat in r.materials)
                            if (mat != null && mat.HasProperty("_AlphaCutoff") && mat.GetFloat("_AlphaCutoff") > 0.5f) { mat.SetFloat("_AlphaCutoff", 0f); n++; }
                    }
                    catch { }
                }
                if (n > 0 && name != null) Fact($"{name}: {n} faded material(s) set to show fully");
            }

            /// <summary>For a skip: every renderer under it, on or off, with its type, layer and size.</summary>
            static string WhatItHas(GameObject root)
            {
                var all = root.GetComponentsInChildren<Renderer>(true);
                if (all.Length == 0) return "no renderers at all; parts: " + string.Join(", ", root.GetComponentsInChildren<Component>(true).Where(c => c != null).Select(c => c.GetType().Name).Distinct().Take(25));
                return string.Join("; ", all.Take(12).Select(r => $"{r.GetType().Name} \"{r.gameObject.name}\" {(r.enabled && r.gameObject.activeInHierarchy ? "on" : "off")} layer {LayerMask.LayerToName(r.gameObject.layer)} {r.bounds.size.magnitude:0.0} m{(r.sharedMaterials.All(x => x == null) ? " no material" : "")}")) + (all.Length > 12 ? $" (+{all.Length - 12} more)" : "");
            }

            /// <summary>Renders the picture into take.Tex.</summary>
            static IEnumerator Grab(Take take, Camera c)
            {
                c.enabled = true;
                for (int f = 0; f < 4; f++) yield return null;
                yield return new WaitForEndOfFrame();
                var was = RenderTexture.active;
                RenderTexture.active = take.Rt;
                take.Tex.ReadPixels(new Rect(0, 0, Size, Size), 0, 0);
                take.Tex.Apply();
                RenderTexture.active = was;
                c.enabled = false;
            }

            /// <summary>A render of only the monster's renderers (moved for it to an empty layer) on black: out[0] = the share of
            /// the frame they cover, out[1..2] = the viewport centre of those pixels. Layers and the camera are put back.</summary>
            static IEnumerator Mask(Take take, Camera c, HDAdditionalCameraData hd, List<Renderer> used, float[] result)
            {
                int layer = -1;
                for (int i = 31; i >= 8 && layer < 0; i--) if (string.IsNullOrEmpty(LayerMask.LayerToName(i))) layer = i;
                if (layer < 0 || used.Count == 0) { result[0] = 0f; yield break; }
                var layers = used.Where(r => r != null).ToDictionary(r => r, r => r.gameObject.layer);
                int mask = c.cullingMask;
                var clear = hd.clearColorMode; var bg = hd.backgroundColorHDR;
                foreach (var r in layers.Keys) r.gameObject.layer = layer;
                c.cullingMask = 1 << layer;
                hd.clearColorMode = HDAdditionalCameraData.ClearColorMode.Color; hd.backgroundColorHDR = Color.black;
                yield return Grab(take, c);
                foreach (var kv in layers) if (kv.Key != null) kv.Key.gameObject.layer = kv.Value;
                c.cullingMask = mask; hd.clearColorMode = clear; hd.backgroundColorHDR = bg;
                var px = take.Tex.GetPixels32();
                long n = 0; double sx = 0, sy = 0;
                int x0 = Size, x1 = -1, y0 = Size, y1 = -1;
                for (int i = 0; i < px.Length; i++)
                {
                    var p = px[i];
                    if (p.r > 5 || p.g > 5 || p.b > 5)
                    {
                        int x = i % Size, y = i / Size;
                        n++; sx += x; sy += y;
                        if (x < x0) x0 = x; if (x > x1) x1 = x; if (y < y0) y0 = y; if (y > y1) y1 = y;
                    }
                }
                result[0] = px.Length > 0 ? (float)n / px.Length : 0f;
                if (n > 0)
                {
                    result[1] = (float)(sx / n + 0.5) / Size; result[2] = (float)(sy / n + 0.5) / Size;
                    if (result.Length >= 7) { result[3] = (float)x0 / (Size - 1); result[4] = (float)x1 / (Size - 1); result[5] = (float)y0 / (Size - 1); result[6] = (float)y1 / (Size - 1); }
                }
            }

            static string NeedsHint(EnemyType t)
            {
                string n = (t.enemyName ?? "").ToLowerInvariant();
                if (n.Contains("bush wolf") || n.Contains("bushwolf")) return ". It needs the moon's mold (weed patches), which this moon doesn't have";
                if (n.Contains("ogopogo")) return ". It needs open water, which this moon doesn't have";
                if (n.Contains("radmech") || n.Contains("old bird")) return ". It starts from an Old Bird nest";
                if (n.Contains("vermin")) return ". It needs its own spawn points";
                return "";
            }

            /// <summary>The radar dot (and anything else the game keeps on the map layer) is switched off for the picture.</summary>
            static void HideDots(GameObject root)
            {
                int radar = LayerMask.NameToLayer("MapRadar");
                foreach (var r in root.GetComponentsInChildren<Renderer>(true))
                {
                    if (r == null) continue;
                    string n = r.gameObject.name.ToLowerInvariant();
                    if (r.gameObject.layer == radar || n.Contains("mapdot") || n.Contains("radardot") || n.Contains("map dot") || n.Contains("radarcircle")) r.enabled = false;
                }
            }

            /// <summary>Every root object of the loaded scenes, and the map props container's children (where mods put nests and props).</summary>
            static IEnumerable<GameObject> Roots()
            {
                for (int i = 0; i < UnityEngine.SceneManagement.SceneManager.sceneCount; i++)
                {
                    var s = UnityEngine.SceneManagement.SceneManager.GetSceneAt(i);
                    if (!s.isLoaded) continue;
                    foreach (var g in s.GetRootGameObjects()) yield return g;
                }
                var props = RoundManager.Instance?.mapPropsContainer;
                if (props != null) foreach (Transform ch in props.transform) yield return ch.gameObject;
            }

            /// <summary>A bright temporary lamp: a copy of the player's night-vision light, turned up through HDRP's light data.</summary>
            static GameObject Lamp(Vector3 at)
            {
                try
                {
                    var nv = StartOfRound.Instance.localPlayerController.nightVision;
                    if (nv == null) return null;
                    var lamp = Object.Instantiate(nv.gameObject, at, Quaternion.identity);
                    lamp.name = "ECS lamp";
                    lamp.SetActive(true);
                    var l = lamp.GetComponent<Light>();
                    if (l != null) { l.enabled = true; l.range = 40f; }
                    var hl = lamp.GetComponent<HDAdditionalLightData>();
                    if (hl != null) { hl.lightDimmer = 1f; hl.SetIntensity(40000f, LightUnit.Lumen); hl.SetRange(40f); }
                    return lamp;
                }
                catch (Exception x) { Fact("lamp: couldn't: " + x.Message); return null; }
            }

            /// <summary>Its idle pose frozen: AI, movement and physics stop; the animator keeps playing.</summary>
            static void Freeze(EnemyAI e)
            {
                try { if (e.agent != null && e.agent.enabled && e.agent.isOnNavMesh) e.agent.isStopped = true; } catch { }
                try { if (e.agent != null) e.agent.enabled = false; } catch { }
                foreach (var m in e.GetComponentsInChildren<EnemyAI>(true)) m.enabled = false;
                foreach (var m in e.GetComponentsInChildren<EnemyAICollisionDetect>(true)) m.enabled = false;
                foreach (var rb in e.GetComponentsInChildren<Rigidbody>(true)) { try { rb.isKinematic = true; } catch { } }
            }

            /// <summary>Holds the pose for the picture: the animators stop where they are (after the settling second, so idle).</summary>
            static void HoldStill(EnemyAI e)
            {
                foreach (var a in e.GetComponentsInChildren<Animator>(true)) { try { a.speed = 0f; a.applyRootMotion = false; } catch { } }
                try { if (e.agent != null) e.agent.enabled = false; } catch { }
                // round 5: its scripts' coroutines (the Puffer puffs up from one) stopped and its scripts off
                foreach (var mb in e.GetComponentsInChildren<MonoBehaviour>(true))
                {
                    if (mb == null || mb is NetworkObject) continue;
                    try { mb.StopAllCoroutines(); if (!(mb is NetworkBehaviour) || mb is EnemyAI) mb.enabled = false; } catch { }
                }
            }

            /// <summary>Last round: a monster whose model follows its AI from a separate container (the Bunker Spider's meshContainer,
            /// moved in its Update, which is stopped) gets the container put back on it.</summary>
            static void MeshHome(EnemyAI e, string name)
            {
                try
                {
                    var f = HarmonyLib.AccessTools.Field(e.GetType(), "meshContainer");
                    if (!(f?.GetValue(e) is Transform mc) || mc == null) return;
                    float off = Vector3.Distance(mc.position, e.transform.position);
                    if (off < 0.5f) return;
                    mc.position = e.transform.position; mc.rotation = e.transform.rotation;
                    Fact($"{name}: its model was {off:0.0} m from it; put back");
                }
                catch { }
            }

            /// <summary>Every part's local position, rotation and scale, to put back before each render (whatever still moves it).</summary>
            static List<(Transform t, Vector3 p, Quaternion r, Vector3 s)> Lock(GameObject root) =>
                root.GetComponentsInChildren<Transform>(true).Where(x => x != root.transform).Select(x => (x, x.localPosition, x.localRotation, x.localScale)).ToList();

            static void PutBack(List<(Transform t, Vector3 p, Quaternion r, Vector3 s)> pose)
            {
                foreach (var (t, p, r, s) in pose) if (t != null) { t.localPosition = p; t.localRotation = r; t.localScale = s; }
            }

            /// <summary>Its mesh renderers that are off (or on a switched-off object) are switched on, except scan nodes, the radar dot
            /// and the game's hit targets; every skinned mesh updates its bounds from its real pose. How many were switched on.</summary>
            static int WakeMeshes(GameObject root)
            {
                int n = 0, radar = LayerMask.NameToLayer("MapRadar"), scan = LayerMask.NameToLayer("ScanNode");
                foreach (var r in root.GetComponentsInChildren<Renderer>(true))
                {
                    if (r == null || !(r is SkinnedMeshRenderer || r is MeshRenderer)) continue;
                    if (r is SkinnedMeshRenderer sk) { try { sk.updateWhenOffscreen = true; } catch { } }
                    string nm = r.gameObject.name.ToLowerInvariant();
                    if (r.gameObject.layer == radar || r.gameObject.layer == scan || nm.Contains("scannode") || nm == "target" || nm.Contains("mapdot") || nm.Contains("radar")) continue;
                    if (r.sharedMaterials == null || r.sharedMaterials.All(x => x == null)) continue;
                    if (r.enabled && r.gameObject.activeInHierarchy) continue;
                    if (!(r is SkinnedMeshRenderer)) continue;   // last round: a plain mesh kept off is meant off (Flowerman's white slab, the spider's decal)
                    try
                    {
                        for (var t = r.transform; t != null && t != root.transform.parent; t = t.parent) if (!t.gameObject.activeSelf) t.gameObject.SetActive(true);
                        r.enabled = true; n++;
                    }
                    catch { }
                }
                return n;
            }

            /// <summary>Round 5: hides (for this picture) every scene renderer in the camera's view that is nearer than the monster:
            /// rocks, machines, foliage. Big ground meshes (over 40 m) stay.</summary>
            static void HideInFront(Take take, EnemyAI e, Camera c, float monsterAt)
            {
                var planes = GeometryUtility.CalculateFrustumPlanes(c);
                var cam = c.transform.position;
                foreach (var r in Object.FindObjectsOfType<Renderer>())
                {
                    if (r == null || !r.enabled || r.transform.IsChildOf(e.transform) || r.gameObject.name.StartsWith("ECS ")) continue;
                    if (r.bounds.size.magnitude > 40f) continue;
                    if (r.GetComponentInParent<GameNetcodeStuff.PlayerControllerB>() != null) continue;
                    if (!GeometryUtility.TestPlanesAABB(planes, r.bounds)) continue;
                    if (Mathf.Sqrt(r.bounds.SqrDistance(cam)) > monsterAt - 0.5f) continue;
                    r.enabled = false;
                    take.Hidden.Add(r);
                }
            }

            /// <summary>The visible parts' combined bounds, as a player's eyes see them: mesh and skinned renderers (particles too
            /// when asked, for a monster that is only particles), never colliders, triggers, scan nodes, shadow-only parts, the
            /// radar dot or switched-off parts. Renderers on the Enemies layer win if there are any; a renderer more than 3 times
            /// the median distance from the root (a far child) is left out. The ones used are added to used.</summary>
            /// <summary>A renderer's world bounds; for a skinned mesh its mesh's own bounds through its transform (renderer.bounds of
            /// a skinned mesh can be far too big: run 3's 17 m baboon hawk).</summary>
            static Bounds Tight(Renderer r)
            {
                if (r is SkinnedMeshRenderer sk && sk.sharedMesh != null && !sk.updateWhenOffscreen)
                {
                    var mb = sk.sharedMesh.bounds; var m = sk.transform.localToWorldMatrix;
                    var b = new Bounds(m.MultiplyPoint3x4(mb.center), Vector3.zero);
                    for (int k = 0; k < 8; k++)
                        b.Encapsulate(m.MultiplyPoint3x4(mb.center + Vector3.Scale(mb.extents, new Vector3((k & 1) == 0 ? -1 : 1, (k & 2) == 0 ? -1 : 1, (k & 4) == 0 ? -1 : 1))));
                    return b;
                }
                return r.bounds;
            }

            static bool Bounds(GameObject root, Camera eyes, bool particles, out Bounds b, List<Renderer> used)
            {
                b = default;
                int radar = LayerMask.NameToLayer("MapRadar"), enemies = LayerMask.NameToLayer("Enemies");
                var list = new List<Renderer>();
                foreach (var r in root.GetComponentsInChildren<Renderer>(false))
                {
                    if (r == null || !r.enabled || r.shadowCastingMode == UnityEngine.Rendering.ShadowCastingMode.ShadowsOnly) continue;
                    bool mesh = r is MeshRenderer || r is SkinnedMeshRenderer;
                    if (!mesh && !(particles && (r.GetType().Name == "ParticleSystemRenderer" || r.GetType().Name == "VFXRenderer" || r is SpriteRenderer || r is BillboardRenderer))) continue;
                    if (r.gameObject.layer == radar || (eyes.cullingMask & (1 << r.gameObject.layer)) == 0) continue;
                    if (r.GetComponent<ScanNodeProperties>() != null || r.sharedMaterials == null || r.sharedMaterials.All(m => m == null)) continue;
                    var rb = Tight(r);
                    if (rb.size.sqrMagnitude < 1e-6f || rb.size.magnitude > 200f) continue;
                    list.Add(r);
                }
                if (enemies >= 0 && list.Any(r => r.gameObject.layer == enemies)) list = list.Where(r => r.gameObject.layer == enemies).ToList();
                if (list.Count > 2)
                {
                    var at = root.transform.position;
                    var ds = list.Select(r => Vector3.Distance(Tight(r).center, at)).OrderBy(x => x).ToList();
                    float limit = 3f * Mathf.Max(0.5f, ds[ds.Count / 2]);
                    list = list.Where(r => Vector3.Distance(Tight(r).center, at) <= limit).ToList();
                }
                // last round: only the parts that touch the biggest one (or touch those), 1 m apart at most: a detached part far
                // off (ForestGiant's) no longer stretches the frame
                if (list.Count > 1)
                {
                    var main = list.OrderByDescending(r => { var s = Tight(r).size; return s.x * s.y * s.z; }).First();
                    var keep = new List<Renderer> { main };
                    var near = Tight(main); near.Expand(2f);
                    bool grew = true;
                    while (grew)
                    {
                        grew = false;
                        foreach (var r in list)
                            if (!keep.Contains(r) && near.Intersects(Tight(r))) { keep.Add(r); var tb = Tight(r); tb.Expand(2f); near.Encapsulate(tb); grew = true; }
                    }
                    list = keep;
                }
                for (int i = 0; i < list.Count; i++) { if (i == 0) b = Tight(list[i]); else b.Encapsulate(Tight(list[i])); }
                used?.AddRange(list);
                return list.Count > 0;
            }

            /// <summary>Camera spots dist from the centre, best first: level and a little above, in front of it and round it; a spot
            /// inside something solid is left out, and spots with a clear line of solid things come first.</summary>
            static List<Vector3> Views(EnemyAI e, Vector3 centre, float dist)
            {
                int mask = StartOfRound.Instance.collidersAndRoomMaskAndDefault;
                var fwd = e.transform.forward; fwd.y = 0f;
                if (fwd.sqrMagnitude < 0.01f) fwd = Vector3.forward;
                fwd.Normalize();
                var scored = new List<(Vector3 at, float score)>();
                foreach (float up in new[] { 0.25f, 0.5f })
                    for (int a = 0; a < 8; a++)
                    {
                        var d = (Quaternion.Euler(0f, a * 45f, 0f) * fwd + Vector3.up * up).normalized;
                        var at = centre + d * dist;
                        if (Physics.CheckSphere(at, 0.3f, mask, QueryTriggerInteraction.Ignore)) continue;
                        if (Physics.Raycast(at + Vector3.up * 0.5f, Vector3.down, out var gh, 50f, mask, QueryTriggerInteraction.Ignore) && at.y < gh.point.y + 0.4f) at.y = gh.point.y + 0.4f;
                        float clear = dist;
                        foreach (var h in Physics.RaycastAll(at, centre - at, dist, mask, QueryTriggerInteraction.Ignore))
                            if (!h.transform.IsChildOf(e.transform)) clear = Mathf.Min(clear, h.distance);
                        scored.Add((at, clear / dist - a * 0.01f - (up > 0.3f ? 0.05f : 0f)));
                    }
                if (scored.Count == 0) scored.Add((centre + fwd * dist + Vector3.up * dist * 0.25f, 0f));
                return scored.OrderByDescending(s => s.score).Select(s => s.at).ToList();
            }

            /// <summary>Hides (for this picture) every scene renderer between the camera and the monster: foliage, catwalks, rocks.
            /// Big ground meshes (over 40 m) stay.</summary>
            static void HideBetween(Take take, EnemyAI e, Vector3 from, Bounds b)
            {
                var ray = new Ray(from, (b.center - from).normalized);
                float far = Vector3.Distance(from, b.center) - Mathf.Min(b.extents.magnitude, Vector3.Distance(from, b.center) * 0.8f);
                foreach (var r in Object.FindObjectsOfType<Renderer>())
                {
                    if (r == null || !r.enabled || r.transform.IsChildOf(e.transform) || r.gameObject.name.StartsWith("ECS ")) continue;
                    if (r.bounds.size.magnitude > 40f) continue;
                    if (r.GetComponentInParent<GameNetcodeStuff.PlayerControllerB>() != null) continue;
                    var grown = r.bounds; grown.Expand(0.2f);
                    if (grown.Contains(from) || (grown.IntersectRay(ray, out float d) && d < far))
                    {
                        r.enabled = false;
                        take.Hidden.Add(r);
                    }
                }
            }

            static void Unhide(Take take)
            {
                foreach (var r in take.Hidden) if (r != null) r.enabled = true;
                take.Hidden.Clear();
            }

            /// <summary>Is the bounds' centre in front of the camera and in the middle of the picture, and the camera outside it?</summary>
            static bool OnScreen(Camera c, Bounds b)
            {
                if (b.Contains(c.transform.position)) return false;
                var p = c.WorldToViewportPoint(b.center);
                return p.z > 0f && p.x > 0.15f && p.x < 0.85f && p.y > 0.15f && p.y < 0.85f;
            }

            static float Brightness(Texture2D tex)
            {
                var px = tex.GetPixels32();
                long sum = 0;
                for (int i = 0; i < px.Length; i += 7) sum += (px[i].r * 299 + px[i].g * 587 + px[i].b * 114) / 1000;
                return sum / (255f * ((px.Length + 6) / 7));
            }

            /// <summary>Everything one monster made goes: the camera, lamp and textures; hidden scenery comes back; the monster
            /// (without taking from the moon's spawn power), and any monster, item, network object or loose object that appeared
            /// near it meanwhile (nests, eggs, hives, props, projectiles); the spawn counters are put back.</summary>
            static void CleanUp(Take take)
            {
                Unhide(take);
                if (take.Lamp != null) Object.Destroy(take.Lamp);
                if (take.Fill != null) Object.Destroy(take.Fill);
                if (take.Cam != null) Object.Destroy(take.Cam);
                if (take.Rt != null) { take.Rt.Release(); Object.Destroy(take.Rt); }
                if (take.Tex != null) Object.Destroy(take.Tex);
                if (take.EnemiesBefore == null) return;

                var rm = RoundManager.Instance;
                var gone = new List<EnemyAI>();
                if (take.Enemy != null) gone.Add(take.Enemy);
                // only near the spot: a monster the moon spawned meanwhile, far off, is left alone
                gone.AddRange(Object.FindObjectsOfType<EnemyAI>().Where(x => x != null && !take.EnemiesBefore.Contains(x) && x != take.Enemy && Near(x, take)));
                foreach (var e in gone)
                {
                    try { e.removedPowerLevel = true; } catch { }
                    Remove(e.gameObject, e.NetworkObject);
                }
                foreach (var g in Object.FindObjectsOfType<GrabbableObject>().Where(x => x != null && !take.ItemsBefore.Contains(x) && !x.isHeld && !x.isPocketed && !(x is MonsterBody) && Near(x, take)))
                    Remove(g.gameObject, g.NetworkObject);
                int extra = 0;
                if (take.NetBefore != null)
                    foreach (var no in NetworkManager.Singleton.SpawnManager.SpawnedObjectsList.ToList())
                    {
                        if (no == null || take.NetBefore.Contains(no.NetworkObjectId) || !no.IsSpawned) continue;
                        if (no.GetComponentInChildren<GameNetcodeStuff.PlayerControllerB>() != null || no.GetComponent<MonsterBody>() != null) continue;
                        var gi = no.GetComponent<GrabbableObject>();
                        if (gi != null && (gi.isHeld || gi.isPocketed)) continue;
                        if (!Near(no, take)) continue;
                        Remove(no.gameObject, no); extra++;
                    }
                if (take.RootsBefore != null)
                    foreach (var g in Roots().ToList())
                    {
                        if (g == null || take.RootsBefore.Contains(g) || g.GetComponentInChildren<GameNetcodeStuff.PlayerControllerB>() != null) continue;
                        if (g.GetComponent<NetworkObject>() != null && g.GetComponent<NetworkObject>().IsSpawned) continue;
                        if (Vector3.Distance(g.transform.position, take.Spot) > 60f) continue;
                        Object.Destroy(g); extra++;
                    }
                if (extra > 0) Fact($"clean-up after {take.Type.enemyName}: {extra} other object(s) it left removed");
                if (rm == null) return;
                rm.SpawnedEnemies.RemoveAll(x => x == null || gone.Contains(x));
                take.Type.numberSpawned = take.NumberSpawned; take.Type.hasSpawnedAtLeastOne = take.HadSpawned;
                rm.numberOfEnemiesInScene = take.InScene;
                rm.currentEnemyPower = take.Power; rm.currentOutsideEnemyPower = take.OutsidePower; rm.currentDaytimeEnemyPower = take.DaytimePower; rm.currentWeedEnemyPower = take.WeedPower;
                rm.cannotSpawnMoreInsideEnemies = take.CannotSpawnInside;
            }

            static bool Near(Component c, Take take) => Vector3.Distance(c.transform.position, take.Spot) < 60f
                || (take.Enemy != null && c.transform.IsChildOf(take.Enemy.transform));

            static void Remove(GameObject go, NetworkObject no)
            {
                if (go == null) return;
                try
                {
                    if (no != null && no.IsSpawned) no.Despawn(true);
                    else Object.Destroy(go);
                }
                catch { try { Object.Destroy(go); } catch { } }
            }
        }
    }
}
