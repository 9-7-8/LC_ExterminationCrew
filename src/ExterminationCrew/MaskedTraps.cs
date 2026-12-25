using System;
using System.Collections.Generic;
using System.Linq;
using BepInEx.Bootstrap;
using BepInEx.Configuration;
using HarmonyLib;
using Unity.Netcode;
using UnityEngine;

namespace ExterminationCrew
{
    /// <summary>For traps, the Masked are players. The owner's words (2026-12-23): "masked should, for EC, be treated exactly like
    /// players. They get targeted by monsters, set off traps." Her pick on Company R&amp;D's safe traps: they spare the Masked too, exactly like
    /// players. So a trap nobody made safe treats a Masked as it treats a player, and a safe one leaves it alone.
    /// The game's traps only look for players (a turret's CheckForPlayersInLineOfSight, a mine's OnTriggerEnter on the "Player" tag, a spike
    /// trap's laser on the player layer); their damage already reaches monsters (a mine's blast, the spikes coming down). So the host adds
    /// the Masked as a trigger, for every MaskedPlayerEnemy and anything made from it (Mirage's and other mods' Masked are that type):
    /// - Landmines: a Masked stepping on one presses it (the beep) and stepping off sets it off, as a player does. Left to Fair AI when it's
    ///   installed: its mines already go off under monsters, the Masked among them, by its own per-monster settings.
    /// - Turrets: one that has no player and sees a Masked in its swing (30 m, line of sight) fires at it, as Company R&amp;D's Safe Turrets fire
    ///   at monsters: the gun turns to it on every computer, the host hits it once every 0.5 s (a Masked has 4 health). A player in its sight
    ///   is the game's again at once. Left to Fair AI when it's installed (its turrets already target monsters).
    /// - Spike roof traps: a Masked breaking the laser slams it, and one that slams on a timer no longer waits while a Masked is near (the
    ///   game waits while monsters are near, unless a player is). The spikes then kill the Masked under them as the game's do.
    /// - Banana peels (Bozoros): a Masked on one slips (stunned 2 s) and the peel is used up, as for a player.
    /// A trap Company R&amp;D made safe is skipped here; Company R&amp;D 0.20.5 makes its safe traps spare the Masked while SafeTrapsSpareMasked is
    /// on (read through Api.SafeTrapsSpareMasked). Switched-off traps (No Unfair Traps) stay off. Host-authoritative; settings in
    /// "Masked like players".
    /// Also here: who a trap's hit counts as (Hunt.TrapRunning), for the kill pay: a hit or kill inside a turret's Update, a mine's Detonate
    /// or a spike trap's slam is a trap's, and a safe trap's if Company R&amp;D made that kind safe.</summary>
    [HarmonyPatch]
    internal static class MaskedTraps
    {
        const string S = "Masked like players";
        internal static ConfigEntry<bool> SetOff, Spare;
        internal static readonly string[] LiveKeys = { S + "/MaskedSetOffTraps", S + "/SafeTrapsSpareMasked", S + "/MaskedVomit", S + "/VomitCooldownSeconds", S + "/VomitRangeMetres", S + "/FleeMetres", S + "/FleeSeconds" };
        const string FairAiGuid = "GoldenKitten.FairAI";
        const string MineId = "safemine", TurretId = "safeturret", SpikeId = "safespike", PeelId = "safebanana";

        internal static void Bind(ConfigFile c)
        {
            SetOff = c.Bind(S, "MaskedSetOffTraps", true,
                "The Masked set off traps as players do: landmines (pressed and left), turrets fire at them, spike roof traps slam for them, banana peels trip them. Traps Company R&D made safe are left alone. With Fair AI installed its own turrets and mines handle monsters, the Masked included. Host's setting counts.");
            Spare = c.Bind(S, "SafeTrapsSpareMasked", true,
                "Company R&D's safe traps (Safe Turrets, Safe Landmines, Safe Spike Traps, the safe modded traps) leave the Masked alone exactly as they leave players alone: they never aim at, go off under, crush, trip or hurt a Masked. Needs Company R&D 0.20.5 or later. Host's setting counts.");
            MaskedVomit.Bind(c);
            HostRules.Add(SetOff, Spare);
        }

        /// <summary>Every computer: the host's SafeTrapsSpareMasked.</summary>
        internal static bool SpareOn => Spare != null && HostRules.Value(Spare) && Plugin.On;

        static bool On => SetOff != null && HostRules.Value(SetOff) && Plugin.On;

        // ---------------- Company R&D's safe traps (soft, by reflection) ----------------
        static Func<string, bool> crdOn, crdDone;
        static bool crdLooked;
        static readonly Dictionary<string, (int frame, bool safe)> safeCache = new Dictionary<string, (int, bool)>();

        /// <summary>Has Company R&amp;D made this kind of trap safe (researched and switched on)?</summary>
        internal static bool Safe(string id)
        {
            if (!crdLooked)
            {
                crdLooked = true;
                try
                {
                    var api = TypeFinder.Find("CompanyRnD.Api");
                    var on = api?.GetMethod("IsOn", new[] { typeof(string) });
                    var done = api?.GetMethod("IsResearched", new[] { typeof(string) });
                    if (on != null && done != null)
                    {
                        crdOn = (Func<string, bool>)Delegate.CreateDelegate(typeof(Func<string, bool>), on);
                        crdDone = (Func<string, bool>)Delegate.CreateDelegate(typeof(Func<string, bool>), done);
                    }
                }
                catch (Exception x) { Plugin.Log.LogDebug("Company R&D's API not read: " + x.Message); }
            }
            if (crdOn == null) return false;
            if (safeCache.TryGetValue(id, out var c) && c.frame == Time.frameCount) return c.safe;
            bool s;
            try { s = crdOn(id) && crdDone(id); } catch { s = false; }
            safeCache[id] = (Time.frameCount, s);
            return s;
        }

        static bool? fairAi;
        static bool FairAi => fairAi ?? (fairAi = Chainloader.PluginInfos.ContainsKey(FairAiGuid)).Value;

        // ---------------- who a trap's hit counts as ----------------
        static void Enter(string id, out int state) { state = Hunt.TrapRunning; Hunt.TrapRunning = Safe(id) ? Hunt.BySafeTrap : Hunt.ByTrap; }
        static void Leave(int state) => Hunt.TrapRunning = state;

        // The three traps' own code is patched (first in, and a finalizer out, so an error can't leave it set) to know that a hit
        // landing meanwhile is that trap's.
        [HarmonyPrefix, HarmonyPatch(typeof(Turret), "Update"), HarmonyPriority(Priority.First)]
        static void TurretIn(out int __state) => Enter(TurretId, out __state);
        [HarmonyFinalizer, HarmonyPatch(typeof(Turret), "Update")]
        static Exception TurretOut(Exception __exception, int __state) { Leave(__state); return __exception; }

        [HarmonyPrefix, HarmonyPatch(typeof(Landmine), nameof(Landmine.Detonate)), HarmonyPriority(Priority.First)]
        static void MineIn(out int __state) => Enter(MineId, out __state);
        [HarmonyFinalizer, HarmonyPatch(typeof(Landmine), nameof(Landmine.Detonate))]
        static Exception MineOut(Exception __exception, int __state) { Leave(__state); return __exception; }

        [HarmonyPrefix, HarmonyPatch(typeof(SpikeRoofTrap), nameof(SpikeRoofTrap.OnTriggerStay)), HarmonyPriority(Priority.First)]
        static void SpikeIn(out int __state) => Enter(SpikeId, out __state);
        [HarmonyFinalizer, HarmonyPatch(typeof(SpikeRoofTrap), nameof(SpikeRoofTrap.OnTriggerStay))]
        static Exception SpikeOut(Exception __exception, int __state) { Leave(__state); return __exception; }

        // ---------------- the Masked as a trigger ----------------
        static Turret[] turrets = new Turret[0];
        static Landmine[] mines = new Landmine[0];
        static SpikeRoofTrap[] spikes = new SpikeRoofTrap[0];
        static GameObject[] peels = new GameObject[0];
        static readonly List<MaskedPlayerEnemy> masked = new List<MaskedPlayerEnemy>();
        static readonly Dictionary<Landmine, MaskedPlayerEnemy> onMine = new Dictionary<Landmine, MaskedPlayerEnemy>();
        static readonly Dictionary<Turret, MaskedPlayerEnemy> aimAt = new Dictionary<Turret, MaskedPlayerEnemy>();
        static readonly Dictionary<Turret, float> lastSeen = new Dictionary<Turret, float>(), nextShot = new Dictionary<Turret, float>();
        static readonly HashSet<Turret> ours = new HashSet<Turret>();
        static readonly Dictionary<int, float> peelUsed = new Dictionary<int, float>();
        static float nextFind, nextLook, nextCheck;

        static void Reset()
        {
            turrets = new Turret[0]; mines = new Landmine[0]; spikes = new SpikeRoofTrap[0]; peels = new GameObject[0];
            onMine.Clear(); aimAt.Clear(); lastSeen.Clear(); nextShot.Clear(); ours.Clear(); peelUsed.Clear(); masked.Clear();
        }

        /// <summary>Every frame on every computer (Ticker).</summary>
        internal static void Tick()
        {
            var sor = StartOfRound.Instance;
            if (sor == null || sor.inShipPhase || RoundManager.Instance == null || !On) { if (turrets.Length > 0 || mines.Length > 0 || ours.Count > 0) Reset(); return; }
            try
            {
                if (Time.time >= nextFind) Find();
                if (Time.time >= nextLook) { nextLook = Time.time + 0.25f; Living(); LookAll(); }
                Aim();
                if (Hunt.IsServer && Time.time >= nextCheck) { nextCheck = Time.time + 0.1f; Mines(); Spikes(); Peels(); }
            }
            catch (Exception x) { Plugin.Log.LogDebug("Masked traps: " + x.Message); }
        }

        static void Find()
        {
            nextFind = Time.time + 2f;
            turrets = UnityEngine.Object.FindObjectsOfType<Turret>();
            mines = UnityEngine.Object.FindObjectsOfType<Landmine>();
            spikes = UnityEngine.Object.FindObjectsOfType<SpikeRoofTrap>();
            var all = NetworkManager.Singleton?.SpawnManager?.SpawnedObjectsList;
            peels = all == null ? new GameObject[0] : all.Where(n => n != null && n.name.StartsWith("BozorosBananaPeel")).Select(n => n.gameObject).ToArray();
        }

        static void Living()
        {
            masked.Clear();
            foreach (var e in RoundManager.Instance.SpawnedEnemies) if (e is MaskedPlayerEnemy m && m != null && !m.isEnemyDead) masked.Add(m);
        }

        static Vector3 Centre(EnemyAI e) => e.eye != null ? e.eye.position : e.transform.position + Vector3.up * 1.5f;

        // turrets: every computer turns the gun, the host decides and hits
        static void LookAll()
        {
            if (FairAi || Safe(TurretId)) { if (ours.Count > 0) { foreach (var t in ours.ToList()) Release(t); } aimAt.Clear(); return; }
            var mask = StartOfRound.Instance.collidersAndRoomMask;
            foreach (var t in turrets)
            {
                if (t == null) continue;
                MaskedPlayerEnemy best = null; float bd = 30f;
                if (t.turretActive && t.targetPlayerWithRotation == null)
                    foreach (var m in masked)
                    {
                        var c = Centre(m);
                        float d = Vector3.Distance(c, t.aimPoint.position);
                        if (d >= bd || Vector3.Angle(c - t.centerPoint.position, t.forwardFacingPos.forward) > t.rotationRange) continue;
                        if (Physics.Linecast(t.aimPoint.position, c, mask, QueryTriggerInteraction.Ignore)) continue;
                        best = m; bd = d;
                    }
                if (best != null) { aimAt[t] = best; lastSeen[t] = Time.time; } else aimAt.Remove(t);
                if (!Hunt.IsServer) continue;
                if (t.targetPlayerWithRotation != null || !t.turretActive) { ours.Remove(t); continue; }   // a player: the game's own
                if (best != null && t.turretMode == TurretMode.Detection)
                {
                    t.SwitchTurretMode(2); t.SetToModeClientRpc(2); ours.Add(t);
                    Plugin.Log.LogDebug("Masked traps: a turret fires at a Masked");
                }
                else if (ours.Contains(t) && best == null && Time.time - (lastSeen.TryGetValue(t, out var s) ? s : 0f) > 1f) Release(t);
            }
        }

        static void Release(Turret t)
        {
            ours.Remove(t);
            if (t != null && Hunt.IsServer && t.turretMode == TurretMode.Firing && t.targetPlayerWithRotation == null) { t.SwitchTurretMode(0); t.SetToModeClientRpc(0); }
        }

        static void Aim()
        {
            foreach (var kv in aimAt)
            {
                var t = kv.Key; var m = kv.Value;
                if (t == null || m == null || m.isEnemyDead || !t.turretActive || t.turretMode != TurretMode.Firing || t.targetPlayerWithRotation != null) continue;
                t.rotationSpeed = 95f;
                t.turnTowardsObjectCompass.LookAt(Centre(m) - Vector3.up * 0.15f);
                if (!Hunt.IsServer || !ours.Contains(t) || Time.time < (nextShot.TryGetValue(t, out var n) ? n : 0f)) continue;
                nextShot[t] = Time.time + 0.5f;
                int was = Hunt.TrapRunning; Hunt.TrapRunning = Hunt.ByTrap;
                try { m.HitEnemyOnLocalClient(1, (Centre(m) - t.aimPoint.position).normalized, null, true, -1); }
                finally { Hunt.TrapRunning = was; }
            }
        }

        // mines (host): pressed, then left
        static void Mines()
        {
            if (FairAi || Safe(MineId)) { onMine.Clear(); return; }
            foreach (var mine in mines)
            {
                if (mine == null || mine.hasExploded || !mine.mineActivated) { if (mine != null) onMine.Remove(mine); continue; }
                var at = mine.transform.position;
                if (onMine.TryGetValue(mine, out var on))
                {
                    if (on != null && !on.isEnemyDead && Near(on.transform.position, at, 1.4f)) continue;
                    onMine.Remove(mine);
                    mine.SetOffMineAnimation();
                    mine.sendingExplosionRPC = true;
                    mine.ExplodeMineServerRpc();
                    Plugin.Log.LogInfo("Masked traps: a Masked set off a landmine");
                    continue;
                }
                foreach (var m in masked)
                    if (Near(m.transform.position, at, 0.9f)) { onMine[mine] = m; mine.PressMineServerRpc(); break; }
            }
        }

        static bool Near(Vector3 a, Vector3 b, float r) { var d = a - b; return Mathf.Abs(d.y) < 1.6f && new Vector2(d.x, d.z).sqrMagnitude < r * r; }

        // spike roof traps (host)
        static void Spikes()
        {
            if (Safe(SpikeId) || masked.Count == 0) return;
            foreach (var t in spikes)
            {
                if (t == null || !t.trapActive || t.slammingDown || t.laserEye == null) continue;
                float since = Time.realtimeSinceStartup - t.timeSinceMovingUp;
                bool slam = false;
                if (t.slamOnIntervals)
                {
                    // the game holds an interval trap while monsters are near unless a player is; a Masked near counts as a player
                    if (since > t.slamInterval && Physics.CheckSphere(t.laserEye.position, 8f, 524288, QueryTriggerInteraction.Collide) && !Physics.CheckSphere(t.laserEye.position, 14f, 8, QueryTriggerInteraction.Collide))
                        slam = masked.Any(m => (m.transform.position - t.laserEye.position).sqrMagnitude < 14f * 14f);
                }
                else if (since >= 1.2f && Physics.Raycast(t.laserEye.position, t.laserEye.forward, out var hit, 4.4f, 524288, QueryTriggerInteraction.Collide))
                {
                    var e = hit.collider.GetComponentInParent<EnemyAICollisionDetect>()?.mainScript ?? hit.collider.GetComponentInParent<EnemyAI>();
                    slam = e is MaskedPlayerEnemy && !e.isEnemyDead;
                }
                if (!slam) continue;
                t.slammingDown = true;
                t.SpikeTrapSlam();
                t.SpikeTrapSlamServerRpc((int)GameNetworkManager.Instance.localPlayerController.playerClientId);
                Plugin.Log.LogDebug("Masked traps: a spike trap slams for a Masked");
            }
        }

        // banana peels (host)
        static void Peels()
        {
            if (peels.Length == 0 || Safe(PeelId)) return;
            foreach (var p in peels)
            {
                if (p == null) continue;
                int id = p.GetInstanceID();
                if (peelUsed.TryGetValue(id, out var at))
                {
                    if (Time.time - at > 1f) { var no = p.GetComponent<NetworkObject>(); if (no != null && no.IsSpawned) no.Despawn(true); peelUsed.Remove(id); }
                    continue;
                }
                var m = masked.FirstOrDefault(x => Near(x.transform.position, p.transform.position, 0.8f));
                if (m == null) continue;
                if (m.IsOwner && m.enemyType.canBeStunned) { m.SetEnemyStunned(true, 2f); if (m.stunNormalizedTimer <= 0f) continue; }
                peelUsed[id] = Time.time;
                var audio = p.GetComponentsInChildren<AudioSource>().FirstOrDefault(a => a.clip != null);
                if (audio != null) audio.PlayOneShot(audio.clip);
            }
        }
    }
}
