using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using BepInEx.Configuration;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;

namespace ExterminationCrew
{
    /// <summary>0.4.44: the Masked defend themselves. The owner's words (2026-12-23): "Masked also defend themselves against monsters, using
    /// their vomit attack. Their vomit just makes other monsters flee them (permanently, for the rest of the round) but does no damage."
    /// No mod in the pack gives the Masked a ranged attack (checked: Mirage, MirageCore, Mask Fixes, Masked Invis Fix, Soft Mask Killer,
    /// SCP-035 Mask (a cosmetic), Natural Selection, Fair AI, EnemyLoot), so this is EC's own:
    /// - Host, every 0.25 s, for each live Masked (any MaskedPlayerEnemy, so other mods' Masked too) that isn't in an animation or stunned:
    ///   a monster that's after it (hunting it through Masked prey, or within 4 m and walking to within 2.5 m of it) and within
    ///   VomitRangeMetres in its line of sight gets vomited on, once every VomitCooldownSeconds for that Masked.
    /// - Everyone sees it: a short burst of dark blobs from the Masked's mouth toward the monster and a wet retch, both made in code here
    ///   (no assets from anyone).
    /// - The monster flees that Masked for the rest of the day: it's walked to a spot away from it (FleeSeconds), again whenever it comes
    ///   within FleeMetres of it, and Masked prey never lets it hunt that Masked again. A player still comes first (a monster after a player
    ///   isn't held). It does no damage and is never a kill.
    /// Nothing of the Masked's own AI is patched (Mirage and Mask Fixes patch it), so it keeps working with them.</summary>
    internal static class MaskedVomit
    {
        const string S = "Masked like players", Msg = "ExterminationCrew.Vomit";
        internal static ConfigEntry<bool> On;
        internal static ConfigEntry<float> Cooldown, Range, FleeMetres, FleeSeconds;

        internal static void Bind(ConfigFile c)
        {
            On = c.Bind(S, "MaskedVomit", true,
                "A Masked that a monster chases or attacks vomits on it (a short burst you can see and hear). It does no damage and kills nothing, but that monster flees that Masked for the rest of the day and never hunts it again. Host's setting counts.");
            Cooldown = c.Bind(S, "VomitCooldownSeconds", 20f, new ConfigDescription("Seconds before the same Masked can vomit again.", new AcceptableValueRange<float>(2f, 300f)));
            Range = c.Bind(S, "VomitRangeMetres", 5f, new ConfigDescription("How close a monster after a Masked must be for it to vomit.", new AcceptableValueRange<float>(1f, 15f)));
            FleeMetres = c.Bind(S, "FleeMetres", 10f, new ConfigDescription("A monster that was vomited on runs again whenever it comes this close to that Masked.", new AcceptableValueRange<float>(2f, 40f)));
            FleeSeconds = c.Bind(S, "FleeSeconds", 8f, new ConfigDescription("How long each run away lasts.", new AcceptableValueRange<float>(2f, 30f)));
            HostRules.Add(On, Cooldown, Range, FleeMetres, FleeSeconds);
        }

        static bool Active => On != null && HostRules.Value(On) && Plugin.On && Hunt.IsServer;

        static readonly Dictionary<EnemyAI, HashSet<EnemyAI>> fled = new Dictionary<EnemyAI, HashSet<EnemyAI>>();   // monster -> the Masked it flees
        static readonly Dictionary<EnemyAI, float> ready = new Dictionary<EnemyAI, float>();
        static float next;

        /// <summary>Has this monster fled from this Masked today? (host)</summary>
        internal static bool Fled(EnemyAI monster, EnemyAI m) => monster != null && m != null && fled.TryGetValue(monster, out var s) && s.Contains(m);

        internal static void Tick()
        {
            var sor = StartOfRound.Instance;
            if (sor == null || sor.inShipPhase || RoundManager.Instance == null) { if (fled.Count > 0 || ready.Count > 0) { fled.Clear(); ready.Clear(); } return; }
            if (!Active || Time.time < next) return;
            next = Time.time + 0.25f;
            try { Check(); } catch (Exception x) { Plugin.Log.LogDebug("Masked vomit: " + x.Message); }
        }

        static void Check()
        {
            var all = RoundManager.Instance.SpawnedEnemies;
            var masked = all.OfType<MaskedPlayerEnemy>().Where(m => m != null && !m.isEnemyDead).ToList();
            foreach (var k in fled.Keys.Where(k => k == null || k.isEnemyDead).ToList()) fled.Remove(k);
            if (masked.Count == 0) return;
            float range = HostRules.Value(Range), fleeM = HostRules.Value(FleeMetres);
            // keep away
            foreach (var kv in fled)
            {
                var e = kv.Key;
                if (!e.IsOwner || e.targetPlayer != null || e.movingTowardsTargetPlayer || Hold.Has(e)) continue;
                var m = kv.Value.Where(x => x != null && !x.isEnemyDead && x.isOutside == e.isOutside).OrderBy(x => (x.transform.position - e.transform.position).sqrMagnitude).FirstOrDefault();
                if (m != null && (m.transform.position - e.transform.position).sqrMagnitude < fleeM * fleeM) Flee(e, m);
            }
            // defend
            foreach (var m in masked)
            {
                if (ready.TryGetValue(m, out var at) && Time.time < at) continue;
                if (m.inSpecialAnimation || m.inSpecialAnimationWithPlayer != null || m.stunNormalizedTimer > 0f) continue;
                var eye = m.eye != null ? m.eye.position : m.transform.position + Vector3.up * 1.6f;
                EnemyAI target = null; float bd = range * range;
                foreach (var e in all)
                {
                    if (e == null || e == m || e.isEnemyDead || e is MaskedPlayerEnemy || Fled(e, m) || Traps.Is(e) || e.isOutside != m.isOutside) continue;
                    float d = (e.transform.position - m.transform.position).sqrMagnitude;
                    if (d >= bd || !After(e, m, d)) continue;
                    var c = e.eye != null ? e.eye.position : e.transform.position + Vector3.up;
                    if (Physics.Linecast(eye, c, StartOfRound.Instance.collidersAndRoomMaskAndDefault, QueryTriggerInteraction.Ignore)) continue;
                    target = e; bd = d;
                }
                if (target == null) continue;
                ready[m] = Time.time + HostRules.Value(Cooldown);
                if (!fled.TryGetValue(target, out var set)) fled[target] = set = new HashSet<EnemyAI>();
                set.Add(m);
                MaskedPrey.Forget(target);
                Flee(target, m);
                Plugin.Log.LogInfo($"Masked vomit: a Masked vomited on {Names.Describe(target)}; it keeps away from that Masked today");
                Send(m, target);
            }
        }

        /// <summary>Is this monster after the Masked: hunting it, or close and walking at it?</summary>
        static bool After(EnemyAI e, MaskedPlayerEnemy m, float sqr)
        {
            if (MaskedPrey.PreyOf(e) == m) return true;
            if (sqr > 4f * 4f || !e.moveTowardsDestination) return false;
            return (e.destination - m.transform.position).sqrMagnitude < 2.5f * 2.5f;
        }

        /// <summary>Walk the monster to a spot away from the Masked (its own speed; held so its AI doesn't turn it round).</summary>
        static void Flee(EnemyAI e, EnemyAI m)
        {
            if (e.agent == null || !e.agent.enabled || !e.agent.isOnNavMesh) return;
            var rm = RoundManager.Instance;
            var from = m.transform.position; var at = e.transform.position;
            var away = at - from; away.y = 0f;
            if (away.sqrMagnitude < 0.01f) away = UnityEngine.Random.insideUnitSphere; away.y = 0f; away.Normalize();
            var nodes = e.isOutside ? rm.outsideAINodes : rm.insideAINodes;
            Vector3 best = at + away * 14f; float score = float.MinValue;
            if (nodes != null)
                foreach (var n in nodes)
                {
                    if (n == null) continue;
                    var p = n.transform.position;
                    float de = Vector3.Distance(p, at);
                    if (de < 4f || de > 30f || Vector3.Dot((p - at).normalized, away) < 0.2f) continue;
                    float s = Vector3.Distance(p, from) - 0.3f * de;
                    if (s > score) { score = s; best = p; }
                }
            Hold.Set(e, rm.GetNavMeshPosition(best, default, 5f), HostRules.Value(FleeSeconds));
        }

        // ---------------- the effect, on every computer ----------------
        internal static void Hook()
        {
            var msg = NetworkManager.Singleton?.CustomMessagingManager;
            if (msg == null) return;
            if (!NetworkManager.Singleton.IsServer) msg.RegisterNamedMessageHandler(Msg, (_, r) => Got(r));
            fled.Clear(); ready.Clear();
        }

        internal static void Unhook()
        {
            NetworkManager.Singleton?.CustomMessagingManager?.UnregisterNamedMessageHandler(Msg);
            fled.Clear(); ready.Clear();
        }

        static void Send(MaskedPlayerEnemy m, EnemyAI target)
        {
            var to = target.eye != null ? target.eye.position : target.transform.position + Vector3.up;
            ulong id = m.NetworkObject != null ? m.NetworkObject.NetworkObjectId : 0;
            Play(m, to);
            using (var w = new FastBufferWriter(32, Allocator.Temp)) { w.WriteValueSafe(id); w.WriteValueSafe(to); Hunt.ToClients(Msg, w); }
        }

        static void Got(FastBufferReader r)
        {
            r.ReadValueSafe(out ulong id); r.ReadValueSafe(out Vector3 to);
            var sm = NetworkManager.Singleton?.SpawnManager;
            if (sm != null && sm.SpawnedObjects.TryGetValue(id, out var no) && no != null && no.TryGetComponent<MaskedPlayerEnemy>(out var m)) Play(m, to);
        }

        static Material mat;
        static AudioClip clip;

        static void Play(MaskedPlayerEnemy m, Vector3 to)
        {
            try
            {
                var from = (m.eye != null ? m.eye.position : m.transform.position + Vector3.up * 1.6f) - Vector3.up * 0.15f;
                Ticker.Run(Burst(from, to));
                if (clip == null) clip = Retch();
                var go = new GameObject("EC vomit sound");
                go.transform.position = from;
                var a = go.AddComponent<AudioSource>();
                a.spatialBlend = 1f; a.rolloffMode = AudioRolloffMode.Linear; a.minDistance = 2f; a.maxDistance = 25f; a.volume = 0.9f;
                a.pitch = UnityEngine.Random.Range(0.9f, 1.1f);
                a.PlayOneShot(clip);
                UnityEngine.Object.Destroy(go, clip.length + 0.2f);
            }
            catch (Exception x) { Plugin.Log.LogDebug("Masked vomit effect: " + x.Message); }
        }

        /// <summary>About 26 small dark blobs thrown in a cone toward the monster, falling and shrinking over 0.9 s.</summary>
        static IEnumerator Burst(Vector3 from, Vector3 to)
        {
            var m = Mat();
            var dir = (to - from).normalized;
            var blobs = new List<(Transform t, Vector3 v, float size)>();
            for (int i = 0; i < 26; i++)
            {
                var go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                UnityEngine.Object.Destroy(go.GetComponent<Collider>());
                go.name = "EC vomit";
                var r = go.GetComponent<MeshRenderer>();
                if (m != null) r.sharedMaterial = m;
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                float size = UnityEngine.Random.Range(0.05f, 0.14f);
                go.transform.position = from; go.transform.localScale = Vector3.one * size;
                var v = (dir + UnityEngine.Random.insideUnitSphere * 0.28f).normalized * UnityEngine.Random.Range(5f, 9f);
                blobs.Add((go.transform, v, size));
            }
            float t0 = Time.time, life = 0.9f;
            while (Time.time - t0 < life)
            {
                float dt = Time.deltaTime, k = 1f - (Time.time - t0) / life;
                for (int i = 0; i < blobs.Count; i++)
                {
                    var b = blobs[i];
                    if (b.t == null) continue;
                    b.v += Vector3.down * 9.8f * dt;
                    b.t.position += b.v * dt;
                    b.t.localScale = Vector3.one * b.size * (0.4f + 0.6f * k);
                    blobs[i] = b;
                }
                yield return null;
            }
            foreach (var b in blobs) if (b.t != null) UnityEngine.Object.Destroy(b.t.gameObject);
        }

        static Material Mat()
        {
            if (mat != null) return mat;
            var shader = Shader.Find("HDRP/Unlit") ?? Resources.FindObjectsOfTypeAll<Material>().FirstOrDefault(x => x != null && x.shader != null && x.shader.name == "HDRP/Unlit")?.shader;
            if (shader == null) return null;
            mat = new Material(shader) { name = "EC vomit" };
            var c = new Color(0.22f, 0.26f, 0.08f, 1f);   // a dark, sickly green
            foreach (var p in new[] { "_UnlitColor", "_BaseColor", "_Color" }) if (mat.HasProperty(p)) mat.SetColor(p, c);
            return mat;
        }

        /// <summary>A wet retch, made from noise: two heaves of low, rough sound with a gurgle, 0.7 s.</summary>
        static AudioClip Retch()
        {
            const int rate = 44100;
            int n = (int)(rate * 0.7f);
            var data = new float[n];
            var rng = new System.Random(978);
            float lp = 0f, lp2 = 0f;
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)rate;
                float heave = t < 0.22f ? Mathf.Sin(Mathf.PI * t / 0.22f) * 0.7f : t < 0.3f ? 0f : Mathf.Sin(Mathf.PI * (t - 0.3f) / 0.4f);
                float noise = (float)(rng.NextDouble() * 2.0 - 1.0);
                lp += (noise - lp) * 0.08f;            // rough, low noise
                lp2 += (lp - lp2) * 0.3f;
                float gurgle = 0.5f + 0.5f * Mathf.Sin(2f * Mathf.PI * (18f + 10f * t) * t);
                float tone = Mathf.Sin(2f * Mathf.PI * (140f - 60f * t) * t) * 0.25f;
                data[i] = Mathf.Clamp((lp2 * 3.2f * gurgle + tone * gurgle) * heave * Mathf.Clamp01(i / 200f), -1f, 1f);
            }
            var c = AudioClip.Create("EC vomit", n, 1, rate, false);
            c.SetData(data, 0);
            return c;
        }
    }
}
