using System.Collections.Generic;
using System.Linq;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;

namespace ExterminationCrew
{
    /// <summary>Host: a killed monster drops one piece of vanilla scrap where it died, worth its tier's value (her words: "every
    /// single monster drops scrap", "entirely consists of vanilla scrap").</summary>
    internal static class Drops
    {
        internal static void For(Hunt.Tracked t)
        {
            if (!Plugin.Drops.Value || Names.In(t.Ai, Plugin.NoDrop) || Traps.Is(t.Ai)) return;   // traps drop nothing
            int tier = Tier(t.Ai);
            // 0.4.28: a harmless monster's drop (worth HarmlessDropValues) is one of tier 0's items, whatever list it's on (Surfaced's
            // Scary, harmless but once alone in tier 4, dropped a $6 gold bar; the owner, 2026-12-18)
            bool harmless = Bodies.Harmless(t.Ai) && !TierGiven(t.Ai);
            int itemTier = harmless ? 0 : tier;
            var item = Pick(Plugin.TierItems[itemTier].Value);
            if (item == null) { Plugin.Log.LogWarning($"No item from tier {itemTier}'s list ({Plugin.TierItems[itemTier].Value}) exists in this game: {t.Name} dropped nothing"); return; }
            int lo = Plugin.TierMin[tier].Value, hi = Mathf.Max(lo, Plugin.TierMax[tier].Value);
            int value = harmless ? Bodies.HarmlessValue(Plugin.HarmlessDropValues.Value) : Random.Range(lo, hi + 1);
            var ai = t.Ai;
            var type = ai != null ? ai.enemyType : null;
            var at = Names.Jitter(t.At + Vector3.up * 0.6f, 0.5f);
            bool inside = Inside(t.At);
            string line = $"{t.Name} (tier {tier}{(harmless && tier != 0 ? ", harmless: tier 0's items" : "")}) dropped {item.itemName} worth {value}";
            // 0.4.45 (queue section 2, the Virox stress test 2026-12-17: 30 drones dying in one frame gave one 183 ms frame): drops come
            // out at most one a frame, in kill order; a lone kill drops at once, as before
            if (queued == 0 && lastDropFrame != Time.frameCount) Make(ai, type, item, at, inside, value, line);
            else Ticker.Run(Later(ai, type, item, at, inside, value, line));
        }

        static int lastDropFrame = -1, queued, burst, burstStart;

        static System.Collections.IEnumerator Later(EnemyAI ai, EnemyType type, Item item, Vector3 at, bool inside, int value, string line)
        {
            queued++;
            if (queued == 1) { burst = 1; burstStart = Time.frameCount; }
            yield return null;
            while (lastDropFrame == Time.frameCount) yield return null;
            queued--; burst++;
            if (queued == 0) Plugin.Log.LogInfo($"Drops: {burst} came out one a frame over {Time.frameCount - burstStart + 1} frames");
            if (StartOfRound.Instance == null || RoundManager.Instance == null || NetworkManager.Singleton == null || !NetworkManager.Singleton.IsServer) yield break;
            Make(ai, type, item, at, inside, value, line);
        }

        static void Make(EnemyAI ai, EnemyType type, Item item, Vector3 at, bool inside, int value, string line)
        {
            lastDropFrame = Time.frameCount;
            var g = Spawn(item, at, RoundManager.Instance.spawnedScrapContainer, inside, value, true);
            if (g != null) Plugin.Log.LogInfo(line);
            if (g != null) DropWeight.Dropped(g, type);   // 0.4.31: body-share weight
            Api.RaiseDropped(ai, g);
        }

        /// <summary>Is a spot inside the facility? Whichever kind of the moon's AI nodes is nearest (a monster's own
        /// "outside" flag says where it belongs, not where it is).</summary>
        internal static bool Inside(Vector3 at)
        {
            var rm = RoundManager.Instance;
            float Near(GameObject[] nodes) => nodes == null || nodes.Length == 0 ? float.MaxValue : nodes.Where(n => n != null).Select(n => (n.transform.position - at).sqrMagnitude).DefaultIfEmpty(float.MaxValue).Min();
            return rm != null && Near(rm.insideAINodes) < Near(rm.outsideAINodes);
        }

        /// <summary>The tier, first found of: a name the pack added to a tier list; the API (Api.SetTier, then MonsterTable.Register);
        /// an ecstats.json file; Extermination Crew's own default lists; UnknownMonsterTier; the game's danger rating (power level).</summary>
        internal static int Tier(EnemyAI e)
        {
            for (int t = 4; t >= 0; t--) if (Names.InAdded(e, Plugin.TierMonsters[t])) return t;
            int forced = Api.TierOf(e);
            if (forced >= 0) return Mathf.Clamp(forced, 0, 4);
            var hand = MonsterTable.For(e)?.DropTier;
            if (hand.HasValue) return hand.Value;
            for (int t = 4; t >= 0; t--) if (Names.In(e, Plugin.TierMonsters[t])) return t;
            if (Plugin.UnknownTier.Value >= 0) return Plugin.UnknownTier.Value;
            float p = e.enemyType != null ? e.enemyType.PowerLevel : 1f;
            return p <= 0.5f ? 0 : p <= 1f ? 1 : p <= 2f ? 2 : 3;
        }

        /// <summary>A drop tier set on purpose (by the pack's lists, the API or ecstats.json), which beats the harmless drop value.</summary>
        static bool TierGiven(EnemyAI e)
        {
            for (int t = 4; t >= 0; t--) if (Names.InAdded(e, Plugin.TierMonsters[t])) return true;
            return Api.TierOf(e) >= 0 || MonsterTable.For(e)?.DropTier != null;
        }

        internal static Item Pick(string list)
        {
            var items = Names.Split(list).Select(Names.Item).Where(i => i != null).ToList();
            return items.Count == 0 ? null : items[Random.Range(0, items.Count)];
        }

        /// <summary>Spawns a piece of scrap for everyone with this value, the way the game spawns its own.</summary>
        internal static GrabbableObject Spawn(Item item, Vector3 at, Transform parent, bool inside, int value, bool countInMoonTotal)
        {
            var go = Object.Instantiate(item.spawnPrefab, at, Quaternion.identity, parent);
            var g = go.GetComponent<GrabbableObject>();
            if (g == null) { Object.Destroy(go); return null; }
            g.transform.rotation = Quaternion.Euler(item.restingRotation);
            g.fallTime = 0f;
            g.isInFactory = inside;
            var no = go.GetComponent<NetworkObject>();
            no.Spawn();
            Values.Set(g, value, countInMoonTotal);
            return g;
        }
    }

    /// <summary>Scrap values for everyone: the game's own message for this resets the moon's totals, so the host sends ours,
    /// with whether the item is inside the facility (clients would otherwise think every new item is).</summary>
    internal static class Values
    {
        const string Msg = "ExterminationCrew.Value";
        struct Pending { public int Value; public bool Total, Inside; public float Until; }
        static readonly Dictionary<ulong, Pending> waiting = new Dictionary<ulong, Pending>();

        internal static void Set(GrabbableObject g, int value, bool countInMoonTotal)
        {
            Apply(g, new Pending { Value = value, Total = countInMoonTotal, Inside = g.isInFactory });
            var nm = NetworkManager.Singleton;
            if (nm?.CustomMessagingManager == null) return;
            using (var w = new FastBufferWriter(16, Allocator.Temp))
            {
                w.WriteValueSafe(g.NetworkObjectId); w.WriteValueSafe(value); w.WriteValueSafe(countInMoonTotal); w.WriteValueSafe(g.isInFactory);
                Hunt.ToClients(Msg, w);
            }
        }

        static void Apply(GrabbableObject g, Pending p)
        {
            // 0.4.23: whatever other mods do with the value afterwards is theirs (EC never changes another mod's item values)
            g.SetScrapValue(p.Value);
            g.isInFactory = p.Inside;
            if (p.Total && RoundManager.Instance != null) RoundManager.Instance.totalScrapValueInLevel += p.Value;
        }

        /// <summary>A client: the value may come before the item itself; it waits up to 10 seconds.</summary>
        internal static void Got(FastBufferReader r)
        {
            r.ReadValueSafe(out ulong id); r.ReadValueSafe(out int value); r.ReadValueSafe(out bool total); r.ReadValueSafe(out bool inside);
            var p = new Pending { Value = value, Total = total, Inside = inside, Until = Time.time + 10f };
            if (!TryApply(id, p)) waiting[id] = p;
        }

        static bool TryApply(ulong id, Pending p)
        {
            var sm = NetworkManager.Singleton?.SpawnManager;
            if (sm == null || !sm.SpawnedObjects.TryGetValue(id, out var no) || no == null) return false;
            var g = no.GetComponent<GrabbableObject>();
            if (g != null) Apply(g, p);
            return true;
        }

        internal static void Tick()
        {
            if (waiting.Count == 0) return;
            foreach (var kv in waiting.ToList())
                if (TryApply(kv.Key, kv.Value) || Time.time > kv.Value.Until) waiting.Remove(kv.Key);
        }
    }
}
