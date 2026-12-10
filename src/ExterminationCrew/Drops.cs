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
            if (!Plugin.Drops.Value || Names.In(t.Ai, Plugin.NoDrop)) return;
            int tier = Tier(t.Ai);
            var item = Pick(Plugin.TierItems[tier].Value);
            if (item == null) { Plugin.Log.LogWarning($"No item from tier {tier}'s list ({Plugin.TierItems[tier].Value}) exists in this game: {t.Name} dropped nothing"); return; }
            int lo = Plugin.TierMin[tier].Value, hi = Mathf.Max(lo, Plugin.TierMax[tier].Value);
            int value = Random.Range(lo, hi + 1);
            var g = Spawn(item, Names.Jitter(t.At + Vector3.up * 0.6f, 0.5f), RoundManager.Instance.spawnedScrapContainer, !t.Outside, value, true);
            if (g != null) Plugin.Log.LogInfo($"{t.Name} (tier {tier}) dropped {item.itemName} worth {value}");
            Api.RaiseDropped(t.Ai, g);
        }

        /// <summary>The tier from her lists; otherwise from the game's own danger rating (power level).</summary>
        internal static int Tier(EnemyAI e)
        {
            int forced = Api.TierOf(e);
            if (forced >= 0) return Mathf.Clamp(forced, 0, 4);
            for (int t = 4; t >= 0; t--) if (Names.In(e, Plugin.TierMonsters[t])) return t;
            if (Plugin.UnknownTier.Value >= 0) return Plugin.UnknownTier.Value;
            float p = e.enemyType != null ? e.enemyType.PowerLevel : 1f;
            return p <= 0.5f ? 0 : p <= 1f ? 1 : p <= 2f ? 2 : 3;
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

    /// <summary>Scrap values for everyone: the game's own message for this resets the moon's totals, so the host sends ours.</summary>
    internal static class Values
    {
        const string Msg = "ExterminationCrew.Value";
        static readonly Dictionary<ulong, (int value, bool total, float until)> waiting = new Dictionary<ulong, (int, bool, float)>();

        internal static void Set(GrabbableObject g, int value, bool countInMoonTotal)
        {
            Apply(g, value, countInMoonTotal);
            var nm = NetworkManager.Singleton;
            if (nm?.CustomMessagingManager == null) return;
            using (var w = new FastBufferWriter(16, Allocator.Temp))
            {
                w.WriteValueSafe(g.NetworkObjectId); w.WriteValueSafe(value); w.WriteValueSafe(countInMoonTotal);
                Hunt.ToClients(Msg, w);
            }
        }

        static void Apply(GrabbableObject g, int value, bool total)
        {
            g.SetScrapValue(value);
            if (total && RoundManager.Instance != null) RoundManager.Instance.totalScrapValueInLevel += value;
        }

        /// <summary>A client: the value may come before the item itself; it waits up to 10 seconds.</summary>
        internal static void Got(FastBufferReader r)
        {
            r.ReadValueSafe(out ulong id); r.ReadValueSafe(out int value); r.ReadValueSafe(out bool total);
            if (!TryApply(id, value, total)) waiting[id] = (value, total, Time.time + 10f);
        }

        static bool TryApply(ulong id, int value, bool total)
        {
            var sm = NetworkManager.Singleton?.SpawnManager;
            if (sm == null || !sm.SpawnedObjects.TryGetValue(id, out var no) || no == null) return false;
            var g = no.GetComponent<GrabbableObject>();
            if (g != null) Apply(g, value, total);
            return true;
        }

        internal static void Tick()
        {
            if (waiting.Count == 0) return;
            foreach (var kv in waiting.ToList())
                if (TryApply(kv.Key, kv.Value.value, kv.Value.total) || Time.time > kv.Value.until) waiting.Remove(kv.Key);
        }
    }
}
