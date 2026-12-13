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
    /// daylight (inside-only ones too: the open ground is the lit spot), its AI frozen, framed by a separate camera about 4 m away
    /// at its height (sized to its renderers' bounds), rendered at 512x512 to BepInEx/ec-shots/&lt;enemyName&gt;.png, and despawned
    /// with anything it left behind. --ec-shots-only=a,b,c limits it to those enemyNames (case-insensitive; _ for a space).
    /// The local player can't take damage meanwhile (StartOfRound.allowLocalPlayerDeath, restored after).
    /// Lines "ECS SHOT name file" / "ECS SKIP name: reason"; the last is "ECS RESULT n shot, k skipped".</summary>
    internal static class ShotsTest
    {
        const string Flag = "--ec-monster-shots", OnlyFlag = "--ec-shots-only=";
        const int Size = 512;
        const float PerMonster = 20f;   // seconds of real time one monster may take, everything included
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

            static IEnumerator Shoot(Take take, Vector3 spot, string dir)
            {
                var rm = RoundManager.Instance;
                var t = take.Type;
                take.EnemiesBefore = new HashSet<EnemyAI>(Object.FindObjectsOfType<EnemyAI>());
                take.ItemsBefore = new HashSet<GrabbableObject>(Object.FindObjectsOfType<GrabbableObject>());
                take.NumberSpawned = t.numberSpawned; take.HadSpawned = t.hasSpawnedAtLeastOne; take.InScene = rm.numberOfEnemiesInScene;
                take.Power = rm.currentEnemyPower; take.OutsidePower = rm.currentOutsideEnemyPower; take.DaytimePower = rm.currentDaytimeEnemyPower; take.WeedPower = rm.currentWeedEnemyPower;
                take.CannotSpawnInside = rm.cannotSpawnMoreInsideEnemies;

                // 1. spawn, facing the ship's side (so the camera looks at it from open ground)
                var r = rm.SpawnEnemyGameObject(spot, UnityEngine.Random.Range(0f, 360f), -1, t);
                if (r.TryGet(out var no)) take.Enemy = no.GetComponentInChildren<EnemyAI>() ?? no.GetComponentInParent<EnemyAI>();
                if (take.Enemy == null) { take.Skip = "it didn't spawn (no EnemyAI on its NetworkObject)"; yield break; }

                // 2. one frame for its Start (models, held items), then its AI is frozen
                yield return null;
                var e = take.Enemy;
                if (e == null || e.isEnemyDead) { take.Skip = "it removed itself on spawn (it needs a nest or the inside)"; yield break; }
                Freeze(e);

                // 3. a moment for the model to settle
                yield return new WaitForSeconds(1.2f);
                if (e == null) { take.Skip = "it was removed while settling"; yield break; }
                try { e.EnableEnemyMesh(true, true); } catch { }
                yield return null;

                // 4. frame it by its renderers' combined bounds
                var cam = StartOfRound.Instance.localPlayerController.gameplayCamera;
                if (!Bounds(e.gameObject, cam, out var b)) { take.Skip = "no visible renderers"; yield break; }
                float radius = Mathf.Max(0.2f, b.extents.magnitude) * 1.1f;
                float dist = Mathf.Max(4f, radius / Mathf.Tan(40f * Mathf.Deg2Rad));   // past 80 degrees of view, step back
                float fov = Mathf.Clamp(2f * Mathf.Atan(radius / dist) * Mathf.Rad2Deg, 8f, 80f);
                var from = View(e, b.center, dist);

                take.Cam = new GameObject("ECS camera");
                var c = take.Cam.AddComponent<Camera>();
                c.CopyFrom(cam);
                var hd = cam.GetComponent<HDAdditionalCameraData>();
                if (hd != null) { try { hd.CopyTo(take.Cam.AddComponent<HDAdditionalCameraData>()); } catch { } }
                int radar = LayerMask.NameToLayer("MapRadar");
                if (radar >= 0) c.cullingMask &= ~(1 << radar);
                c.transform.SetPositionAndRotation(from, Quaternion.LookRotation(b.center - from));
                c.fieldOfView = fov; c.aspect = 1f; c.nearClipPlane = 0.05f; c.farClipPlane = Mathf.Max(200f, dist * 4f);
                take.Rt = new RenderTexture(Size, Size, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
                take.Rt.Create();
                c.targetTexture = take.Rt;
                c.enabled = true;

                // 5. render (the camera draws with the frame), read back, check it isn't black, save
                take.Tex = new Texture2D(Size, Size, TextureFormat.RGB24, false);
                float bright = 0f;
                for (int attempt = 0; attempt < 2; attempt++)
                {
                    for (int f = 0; f < 3 + attempt * 5; f++) yield return null;
                    yield return new WaitForEndOfFrame();
                    var was = RenderTexture.active;
                    RenderTexture.active = take.Rt;
                    take.Tex.ReadPixels(new Rect(0, 0, Size, Size), 0, 0);
                    take.Tex.Apply();
                    RenderTexture.active = was;
                    bright = Brightness(take.Tex);
                    if (bright >= 0.02f) break;
                }
                c.enabled = false;
                if (bright < 0.02f) { take.Skip = $"black frame (average brightness {bright:0.000})"; yield break; }
                string name = FileName(t.enemyName);
                File.WriteAllBytes(Path.Combine(dir, name), take.Tex.EncodeToPNG());
                take.File = "ec-shots/" + name;
            }

            /// <summary>Its AI, movement and other scripts stop; the animator keeps playing so it stands in its idle pose.</summary>
            static void Freeze(EnemyAI e)
            {
                try { if (e.agent != null && e.agent.enabled && e.agent.isOnNavMesh) e.agent.isStopped = true; } catch { }
                try { if (e.agent != null) e.agent.enabled = false; } catch { }
                foreach (var m in e.GetComponentsInChildren<EnemyAI>(true)) m.enabled = false;
                foreach (var m in e.GetComponentsInChildren<EnemyAICollisionDetect>(true)) m.enabled = false;
                foreach (var rb in e.GetComponentsInChildren<Rigidbody>(true)) { try { rb.isKinematic = true; } catch { } }
            }

            /// <summary>The visible parts' combined bounds, as a player's eyes see them (not the ship map's dot, scan nodes or particles).</summary>
            static bool Bounds(GameObject root, Camera eyes, out Bounds b)
            {
                b = default;
                bool any = false;
                int radar = LayerMask.NameToLayer("MapRadar");
                foreach (var r in root.GetComponentsInChildren<Renderer>(false))
                {
                    if (r == null || !r.enabled || !(r is MeshRenderer || r is SkinnedMeshRenderer)) continue;
                    if (r.gameObject.layer == radar || (eyes.cullingMask & (1 << r.gameObject.layer)) == 0) continue;
                    if (r.GetComponent<ScanNodeProperties>() != null || r.sharedMaterials == null || r.sharedMaterials.All(m => m == null)) continue;
                    if (r.bounds.size.sqrMagnitude < 1e-6f || r.bounds.size.magnitude > 200f) continue;
                    if (!any) { b = r.bounds; any = true; } else b.Encapsulate(r.bounds);
                }
                return any;
            }

            /// <summary>Where the camera stands: dist from the centre at its height, in front of it if clear, else the clearest side.</summary>
            static Vector3 View(EnemyAI e, Vector3 centre, float dist)
            {
                int mask = StartOfRound.Instance.collidersAndRoomMaskAndDefault;
                var fwd = e.transform.forward; fwd.y = 0f;
                if (fwd.sqrMagnitude < 0.01f) fwd = Vector3.forward;
                fwd.Normalize();
                Vector3 best = centre + fwd * dist; float bestClear = -1f;
                for (int a = 0; a < 8; a++)
                {
                    var d = Quaternion.Euler(0f, a * 45f, 0f) * fwd;
                    var at = centre + d * dist;
                    float clear = dist;
                    foreach (var h in Physics.RaycastAll(at, -d, dist, mask, QueryTriggerInteraction.Ignore))
                        if (!h.transform.IsChildOf(e.transform)) clear = Mathf.Min(clear, h.distance);
                    if (Physics.CheckSphere(at, 0.3f, mask, QueryTriggerInteraction.Ignore)) clear = 0f;
                    if (clear >= dist - 0.01f) return at;
                    if (clear > bestClear) { bestClear = clear; best = at; }
                }
                return best;
            }

            static float Brightness(Texture2D tex)
            {
                var px = tex.GetPixels32();
                long sum = 0;
                for (int i = 0; i < px.Length; i += 7) sum += (px[i].r * 299 + px[i].g * 587 + px[i].b * 114) / 1000;
                return sum / (255f * ((px.Length + 6) / 7));
            }

            /// <summary>Everything one monster made goes: the camera and its textures, the monster (without taking from the moon's
            /// spawn power), any other monster or item that appeared meanwhile; the spawn counters are put back.</summary>
            static void CleanUp(Take take)
            {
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
