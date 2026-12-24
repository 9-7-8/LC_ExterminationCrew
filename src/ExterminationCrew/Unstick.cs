using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;
using UnityEngine.AI;

namespace ExterminationCrew
{
    /// <summary>0.4.42: stuck monsters walk toward the main entrance. The owner's words (2026-12-23): "EC should also occasionally prompt
    /// enemies which seem stuck (enemies which have a move speed but haven't moved in a while) to wander towards main, so it's less common
    /// that enemies end up stuck in back areas of the map".
    ///
    /// Host only, inside only. Every CheckSeconds the host looks at its own inside monsters. One that is free to walk (alive, on the nav
    /// mesh, a move speed above 0, not stopped, no special animation, not stunned, no target, not moving at a player, and not still by
    /// design: see <see cref="StillByDesign"/> and SkipMonsters) keeps an anchor: the spot it was at. Moving more than MinMetres from it
    /// moves the anchor; a check where it isn't free to walk drops the anchor. A monster that stays within MinMetres of its anchor for
    /// WindowSeconds gets a nudge: for NudgeSeconds its own AI step (its most-derived DoAIInterval, patched once per kind, as the
    /// Pheromones do) walks it toward the main entrance, unless it finds a player, which always comes first.
    ///
    /// Where to: the main entrance's standing point inside, if the monster has a full path there; else the end of a partial path if that
    /// is real progress; else the nearest inside AI node that is closer to main and has a full path; else, if the monster stands off its
    /// path's mesh, the nearest nav mesh point (SamplePosition, 2 m) is tried first. A nudge that ends with the monster still within
    /// MinMetres of where it started, or that finds no way at all, is a failure; after 3 failures the monster is left alone for 5
    /// minutes. A monster another mod already keeps unstuck (a component named *Unstick, e.g. Modpack Harmonizer's SCP-682 fix) is skipped.
    /// Logged: one debug line per nudge, one info line per day with the count.</summary>
    internal static class Unstick
    {
        const string S = "Stuck monsters";
        internal static ConfigEntry<bool> On;
        internal static ConfigEntry<float> CheckSeconds, WindowSeconds, MinMetres, NudgeSeconds;
        internal static ConfigEntry<string> Skip;
        internal static readonly string[] LiveKeys = { S + "/NudgeStuckMonsters", S + "/CheckSeconds", S + "/WindowSeconds", S + "/MinMetres", S + "/NudgeSeconds", S + "/SkipMonsters" };

        internal const string DefaultSkip = "BigMouth, BigEyes, Don't Touch Me, scp173, SCP-2006, scp3199, BellCrab, Mantis Shrimp, Enforcer, Gallenarma, Arachnohead, Stingray, Shy Guy, SCP-096";

        internal static void Bind(ConfigFile c)
        {
            On = c.Bind(S, "NudgeStuckMonsters", true,
                "Inside monsters that can walk but haven't moved for a while walk toward the main entrance for a short time, so fewer end up stuck in the far back of the facility. Monsters that are still on purpose (a snare flea on the ceiling, a watched coil-head, a winding jester, a guarding nutcracker, a spider by its web, ambushers, the masked when idle...) are left alone, and a player always comes first. Only the host's setting counts.");
            CheckSeconds = c.Bind(S, "CheckSeconds", 15f, new ConfigDescription("How often the host looks for stuck monsters.", new AcceptableValueRange<float>(5f, 60f)));
            WindowSeconds = c.Bind(S, "WindowSeconds", 45f, new ConfigDescription("How long a monster that could walk has to stay in one spot to count as stuck.", new AcceptableValueRange<float>(15f, 300f)));
            MinMetres = c.Bind(S, "MinMetres", 2f, new ConfigDescription("Staying within this many metres of one spot counts as not moving.", new AcceptableValueRange<float>(0.5f, 10f)));
            NudgeSeconds = c.Bind(S, "NudgeSeconds", 20f, new ConfigDescription("How long a stuck monster walks toward the main entrance before its own AI takes over again.", new AcceptableValueRange<float>(5f, 60f)));
            Skip = c.Bind(S, "SkipMonsters", DefaultSkip,
                "Monsters never nudged (names, comma separated; spaces and case don't matter): ambushers and others that stand still on purpose. The game's own still-on-purpose states (snare flea, jester, nutcracker, spider, coil-head, masked, bracken, hoarding bug, spore lizard, ghost girl, maneater baby) are read from their code and need no entry.");
        }

        class Track
        {
            public Vector3 anchor; public float since = -1f;
            public float nudgeUntil = -1f; public Vector3 goal; public Vector3 nudgeFrom;
            public int fails; public float leftAloneUntil = -1f;
        }

        static readonly Dictionary<EnemyAI, Track> tracks = new Dictionary<EnemyAI, Track>();
        static readonly Dictionary<Type, bool> otherFixes = new Dictionary<Type, bool>();
        static readonly Dictionary<Type, MethodBase> step = new Dictionary<Type, MethodBase>();
        static readonly HashSet<MethodBase> patched = new HashSet<MethodBase>();
        static readonly List<EnemyAI> gone = new List<EnemyAI>();
        static NavMeshPath path;
        static float next;
        static int nudgedToday, gaveUpToday;
        static bool landed;

        static bool Active => On != null && HostRules.Value(On) && Hunt.IsServer && Plugin.On;

        /// <summary>Every frame (Ticker).</summary>
        internal static void Tick()
        {
            var sor = StartOfRound.Instance;
            bool onMoon = sor != null && !sor.inShipPhase && sor.shipHasLanded && RoundManager.Instance != null;
            if (!onMoon) { if (landed) DayOver(); return; }
            landed = true;
            if (!Active || Time.time < next) return;
            next = Time.time + Mathf.Max(5f, HostRules.Value(CheckSeconds));
            try { Check(); } catch (Exception x) { Plugin.Log.LogDebug("Stuck monsters: " + x.Message); }
        }

        static void DayOver()
        {
            landed = false;
            if (nudgedToday > 0) Plugin.Log.LogInfo($"Stuck monsters: {nudgedToday} nudges toward the main entrance today{(gaveUpToday > 0 ? $", {gaveUpToday} monsters left alone after 3 tries" : "")}");
            nudgedToday = gaveUpToday = 0;
            tracks.Clear();
        }

        static void Check()
        {
            float now = Time.time, window = HostRules.Value(WindowSeconds), min = HostRules.Value(MinMetres);
            gone.Clear();
            foreach (var kv in tracks) if (kv.Key == null || kv.Key.isEnemyDead) gone.Add(kv.Key);
            foreach (var e in gone) tracks.Remove(e);
            if (Lure.Any) return;   // pheromones are out: they already move every free monster
            foreach (var e in RoundManager.Instance.SpawnedEnemies)
            {
                if (e == null || e.isEnemyDead || e.isOutside || !e.IsOwner) continue;
                if (!tracks.TryGetValue(e, out var t)) tracks[e] = t = new Track();
                var at = e.transform.position;
                if (t.nudgeUntil > 0f)
                {
                    if (now < t.nudgeUntil && Free(e) && (at - t.goal).sqrMagnitude > 3f * 3f) continue;   // still on its way
                    EndNudge(e, t, (at - t.nudgeFrom).sqrMagnitude < min * min);
                    continue;
                }
                if (now < t.leftAloneUntil || !Free(e)) { t.since = -1f; continue; }
                if (t.since < 0f || (at - t.anchor).sqrMagnitude > min * min) { t.anchor = at; t.since = now; continue; }
                if (now - t.since < window) continue;
                Nudge(e, t);
            }
        }

        static void EndNudge(EnemyAI e, Track t, bool failed)
        {
            t.nudgeUntil = -1f; t.since = -1f;
            if (e.moveTowardsDestination && (e.destination - t.goal).sqrMagnitude < 0.01f) e.moveTowardsDestination = false;   // its own AI picks its next spot
            if (!failed) { t.fails = 0; return; }
            Fail(e, t, "it didn't get anywhere");
        }

        static void Fail(EnemyAI e, Track t, string why)
        {
            t.since = -1f;
            if (++t.fails < 3) return;
            t.fails = 0; t.leftAloneUntil = Time.time + 300f; gaveUpToday++;
            Plugin.Log.LogDebug($"Stuck monsters: {Names.Describe(e)} left alone for 5 minutes ({why}, 3 tries)");
        }

        static void Nudge(EnemyAI e, Track t)
        {
            var rm = RoundManager.Instance;
            var door = RoundManager.FindMainEntrancePosition(true, false);
            if (door == Vector3.zero) return;
            var main = rm.GetNavMeshPosition(door, default, 5f);
            if (path == null) path = new NavMeshPath();
            var from = e.transform.position;
            if (!Goal(e, from, main, out var goal))
            {
                // standing off the mesh its paths start from: one small step to the nearest nav mesh point, then try again
                if (NavMesh.SamplePosition(from, out var hit, 2f, e.agent.areaMask) && (hit.position - from).sqrMagnitude > 0.3f * 0.3f && Goal(e, hit.position, main, out goal))
                    e.agent.Warp(hit.position);
                else { Fail(e, t, "no way toward the main entrance"); return; }
            }
            Patch(e);
            t.goal = goal; t.nudgeFrom = e.transform.position; t.nudgeUntil = Time.time + HostRules.Value(NudgeSeconds);
            nudgedToday++;
            Order(e, t);
            Plugin.Log.LogDebug($"Stuck monsters: {Names.Describe(e)} hadn't moved for {Time.time - t.since:0} s; walking it {Vector3.Distance(from, goal):0} m toward the main entrance");
        }

        /// <summary>A spot toward main the monster has a path to, from <paramref name="from"/>.</summary>
        static bool Goal(EnemyAI e, Vector3 from, Vector3 main, out Vector3 goal)
        {
            goal = main;
            float min = HostRules.Value(MinMetres), toMain = (from - main).sqrMagnitude;
            if (toMain < 4f * 4f) return false;   // it's at main already
            if (NavMesh.CalculatePath(from, main, e.agent.areaMask, path))
            {
                if (path.status == NavMeshPathStatus.PathComplete) return true;
                if (path.status == NavMeshPathStatus.PathPartial && path.corners.Length > 0)
                {
                    var end = path.corners[path.corners.Length - 1];
                    if ((end - from).sqrMagnitude > 4f * min * min && (end - main).sqrMagnitude < toMain) { goal = end; return true; }
                }
            }
            var nodes = RoundManager.Instance.insideAINodes;
            if (nodes == null) return false;
            int tries = 0;
            foreach (var n in nodes.Where(n => n != null).Select(n => n.transform.position)
                         .Where(p => (p - main).sqrMagnitude < toMain && (p - from).sqrMagnitude > 4f * min * min)
                         .OrderBy(p => (p - from).sqrMagnitude))
            {
                if (++tries > 8) break;
                if (NavMesh.CalculatePath(from, n, e.agent.areaMask, path) && path.status == NavMeshPathStatus.PathComplete) { goal = n; return true; }
            }
            return false;
        }

        static void Order(EnemyAI e, Track t)
        {
            if (e.currentSearch != null && e.currentSearch.inProgress) e.StopSearch(e.currentSearch, false);
            e.SetDestinationToPosition(t.goal, false);
        }

        // ---------------- the monster's own step, while nudged ----------------
        static MethodBase Step(Type ty)
        {
            if (!step.TryGetValue(ty, out var m)) step[ty] = m = AccessTools.Method(ty, nameof(EnemyAI.DoAIInterval));
            return m;
        }

        static void Patch(EnemyAI e)
        {
            var m = Step(e.GetType());
            if (m == null || patched.Contains(m)) return;
            patched.Add(m);
            try { Plugin.Harmony.Patch(m, postfix: new HarmonyMethod(typeof(Unstick), nameof(After)) { priority = Priority.Last }); }
            catch (Exception x) { Plugin.Log.LogWarning($"Stuck monsters: couldn't follow {e.GetType().Name}'s AI: {x.Message}"); }
        }

        static void After(EnemyAI __instance, MethodBase __originalMethod)
        {
            if (__instance == null || !tracks.TryGetValue(__instance, out var t) || t.nudgeUntil < 0f) return;
            if (Step(__instance.GetType()) != __originalMethod) return;   // the base step inside an override: wait for the monster's last word
            if (Time.time >= t.nudgeUntil || !Free(__instance)) return;   // Check ends it
            try { Order(__instance, t); } catch (Exception x) { Plugin.Log.LogDebug($"Stuck monsters: {Names.Describe(__instance)}: {x.Message}"); }
        }

        // ---------------- who may be nudged ----------------
        /// <summary>Free to walk and walking nowhere: alive, ours, on the mesh, a speed, nobody to chase, not still by design.</summary>
        static bool Free(EnemyAI e)
        {
            var a = e.agent;
            if (a == null || !a.enabled || !a.isOnNavMesh || a.isStopped || a.speed <= 0.1f) return false;
            if (e.inSpecialAnimation || e.inSpecialAnimationWithPlayer != null || e.stunNormalizedTimer > 0f) return false;
            if (e.targetPlayer != null || e.movingTowardsTargetPlayer) return false;
            if (Traps.Is(e) || Names.In(e, Skip) || OtherFix(e)) return false;
            return !StillByDesign(e);
        }

        /// <summary>The game's monsters that stand still on purpose, by state (read in each one's code, v81). Checked by class, so
        /// reskins built on these classes count too.</summary>
        static bool StillByDesign(EnemyAI e)
        {
            int s = e.currentBehaviourStateIndex;
            switch (e)
            {
                case CentipedeAI c: return s != 0 || c.clingingToCeiling;   // 1 on the ceiling, 2 dropping, 3 on a head
                case SandSpiderAI _: return true;                            // keeps to its webs (home base) unless chasing
                case JesterAI _: return s != 0;                              // 1 winding, 2 loose
                case NutcrackerEnemyAI _: return s != 0;                     // 1 guarding (turning its head), 2 attacking
                case SpringManAI _: return s != 0;                           // 1 chasing; a watched one has speed 0 anyway
                case HoarderBugAI _: return s != 0;                          // 1 at or going back to its nest, 2 angry
                case MaskedPlayerEnemy m: return s != 0 || m.crouching;     // idle, staring, hiding
                case FlowermanAI f: return s != 0 || f.carryingPlayerBody;  // 1 evading to its spot, 2 angry
                case PufferAI _: return s != 0;                              // 1 staring a player down, 2 attacking
                case DressGirlAI _: return true;                             // haunts one player, never wanders the map
                case CaveDwellerAI d: return d.babyContainer != null && d.babyContainer.activeSelf;   // the baby
            }
            return false;
        }

        /// <summary>Another mod keeps this monster unstuck (it put a component named *Unstick on it): leave it to that mod.</summary>
        static bool OtherFix(EnemyAI e)
        {
            var ty = e.GetType();
            if (!otherFixes.TryGetValue(ty, out bool has))
                otherFixes[ty] = has = e.GetComponents<MonoBehaviour>().Any(c => c != null && c.GetType().Name.EndsWith("Unstick", StringComparison.Ordinal));
            return has;
        }
    }
}
