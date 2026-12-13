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
            public GameObject Lamp;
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
                yield return null;

                // 3. its bounds: its renderers, else (after a wait) with particles too, else what appeared next to it
                var eyes = StartOfRound.Instance.localPlayerController.gameplayCamera;
                Bounds b;
                bool found = Bounds(e.gameObject, eyes, false, out b);
                if (!found) { yield return new WaitForSeconds(2f); if (e == null) { take.Skip = "it was removed while waiting to be seen"; yield break; } HideDots(e.gameObject); found = Bounds(e.gameObject, eyes, true, out b); }
                if (!found)
                    foreach (var g in Roots().Where(g => g != null && !take.RootsBefore.Contains(g) && Vector3.Distance(g.transform.position, take.Spot) < 15f))
                        if (Bounds(g, eyes, true, out var gb)) { if (!found) { b = gb; found = true; } else b.Encapsulate(gb); }
                if (!found) { take.Skip = "no visible renderers (meshes, particles, or anything it made nearby), also after 3 s"; yield break; }

                // 4. one under the ground (a burrowing leviathan) is lifted to stand on it
                float ground = take.Spot.y;
                if (b.max.y < ground + 0.4f || b.center.y < ground - 0.3f)
                {
                    float lift = ground - b.min.y;
                    e.transform.position += Vector3.up * lift;
                    yield return null;
                    HideDots(e.gameObject);
                    if (Bounds(e.gameObject, eyes, true, out var lb)) b = lb;
                    Fact($"{t.enemyName}: lifted {lift:0.0} m out of the ground");
                }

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
                float bright = 0f; string why = null;
                for (int v = 0; v < Mathf.Min(4, views.Count); v++)
                {
                    var from = views[v];
                    c.transform.SetPositionAndRotation(from, Quaternion.LookRotation(b.center - from));
                    Unhide(take);
                    HideBetween(take, e, from, b);
                    if (take.Lamp == null) take.Lamp = Lamp(from);
                    if (take.Lamp != null) take.Lamp.transform.position = from + Vector3.up * 1.5f;
                    if (!OnScreen(c, b)) { why = "its bounds weren't on screen"; continue; }
                    c.enabled = true;
                    for (int f = 0; f < 4; f++) yield return null;
                    yield return new WaitForEndOfFrame();
                    var was = RenderTexture.active;
                    RenderTexture.active = take.Rt;
                    take.Tex.ReadPixels(new Rect(0, 0, Size, Size), 0, 0);
                    take.Tex.Apply();
                    RenderTexture.active = was;
                    c.enabled = false;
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
                Fact($"{t.enemyName}: at {take.Where}, {b.size.x:0.0}x{b.size.y:0.0}x{b.size.z:0.0} m, camera {dist:0.0} m away, {take.Hidden.Count} thing(s) in the way hidden");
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

            /// <summary>The visible parts' combined bounds, as a player's eyes see them: meshes (and particles when asked), not the
            /// radar dot, scan nodes or switched-off parts.</summary>
            static bool Bounds(GameObject root, Camera eyes, bool particles, out Bounds b)
            {
                b = default;
                bool any = false;
                int radar = LayerMask.NameToLayer("MapRadar");
                foreach (var r in root.GetComponentsInChildren<Renderer>(false))
                {
                    if (r == null || !r.enabled) continue;
                    bool mesh = r is MeshRenderer || r is SkinnedMeshRenderer;
                    if (!mesh && !(particles && (r.GetType().Name == "ParticleSystemRenderer" || r is SpriteRenderer || r is BillboardRenderer))) continue;
                    if (r.gameObject.layer == radar || (eyes.cullingMask & (1 << r.gameObject.layer)) == 0) continue;
                    if (r.GetComponent<ScanNodeProperties>() != null || r.sharedMaterials == null || r.sharedMaterials.All(m => m == null)) continue;
                    if (r.bounds.size.sqrMagnitude < 1e-6f || r.bounds.size.magnitude > 200f) continue;
                    if (!any) { b = r.bounds; any = true; } else b.Encapsulate(r.bounds);
                }
                return any;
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
