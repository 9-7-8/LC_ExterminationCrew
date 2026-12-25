using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using BepInEx.Configuration;
using GameNetcodeStuff;
using HarmonyLib;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;

namespace ExterminationCrew
{
    /// <summary>Body-share weight: a piece of scrap a monster drops weighs a share of that monster's
    /// body weight. The owner's pick (2026-12-19): the drop's weight follows the monster's own weight, so an Urchin's drop is about 1 lb
    /// and a Thumper's is heavier.
    ///   pounds = the monster's body pounds (Bodies.Carry: the pack's Bodies/BodyWeights line, the monster table, EC's default, else by
    ///   power level) × Drops/DropWeightShare (0.25), at least 1 lb,
    /// whatever the item normally weighs (it can be lighter or heavier). Urchin 1 → 1 lb, Hoarding bug 50 → 12.5 lb, Thumper 85 → 21 lb,
    /// Eyeless dog 130 → 32.5 lb.
    /// Only the dropped piece changes, never the item type (every other gold bar keeps its weight): the game's carried-weight sums in
    /// PlayerControllerB (grab, drop, place, despawn, destroy) read the piece's weight through <see cref="Of"/> instead of its Item's
    /// (a transpiler swaps "itemProperties.weight" for it), so pick-up and put-down always add and take the same amount. The host decides
    /// and tells everyone (and late joiners when they ask); the pieces in the ship are saved with the game and found again on load by
    /// item, worth and spot.</summary>
    internal static class DropWeight
    {
        const string Msg = "ExterminationCrew.DropWeight", SaveKey = "ExterminationCrew_DropWeights";
        internal static ConfigEntry<bool> On;
        static readonly Dictionary<GrabbableObject, float> weights = new Dictionary<GrabbableObject, float>();
        static readonly Dictionary<ulong, (float w, float until)> waiting = new Dictionary<ulong, (float, float)>();

        internal static ConfigEntry<float> Share;

        // Drops/DropWeightFollowsWorth (an older, worth-scaled rule) is no longer read: an old line in a settings file does nothing
        internal static void Bind(ConfigFile cfg)
        {
            On = cfg.Bind("Drops", "DropWeightFollowsMonster", true,
                "A piece of scrap a monster drops weighs a share of that monster's body weight (Bodies/BodyWeights) instead of the item's usual weight: an Urchin's drop about 1 lb, a Thumper's about 21 lb. Only that piece changes; scrap on the floor keeps its weight. The host's setting counts.");
            Share = cfg.Bind("Drops", "DropWeightShare", 0.25f, new ConfigDescription(
                "With DropWeightFollowsMonster: the drop weighs the monster's body weight times this (at least 1 lb). 0.25: a 50 lb Hoarding bug drops 12.5 lb of scrap. The host's setting counts.", new AcceptableValueRange<float>(0.01f, 2f)));
        }

        /// <summary>The weight (the game's Item.weight units: 1 + pounds/105) of this piece: its own if it's a lighter drop, else its Item's.</summary>
        public static float Of(GrabbableObject g)
        {
            // never throws. The game's sums call this with whatever slot they read, and a guest's DestroyItemInSlotClientRpc
            // can reach it with an empty slot or an item whose Item is gone: that adds and takes away nothing (1 = no weight)
            if (g == null) return 1f;
            if (weights.Count > 0 && weights.TryGetValue(g, out float w)) return w;
            return g.itemProperties != null ? g.itemProperties.weight : 1f;
        }

        /// <summary>Body-share pounds for a drop from this kind of monster.</summary>
        internal static float PoundsFor(EnemyType type)
        {
            Bodies.Carry(type, out float body, out _);
            return Mathf.Max(1f, body * (Share?.Value ?? 0.25f));
        }

        /// <summary>Host: a monster's drop was just made.</summary>
        internal static void Dropped(GrabbableObject g, EnemyType type)
        {
            if (g == null || On == null || !On.Value || g.itemProperties == null) return;
            float pounds = PoundsFor(type);
            float w = 1f + pounds / 105f;
            if (Mathf.Abs(w - g.itemProperties.weight) < 0.0005f) return;
            Set(g, w);
            Send(new List<GrabbableObject> { g }, null);
            Bodies.Carry(type, out float body, out _);
            Plugin.Log.LogInfo($"  {g.itemProperties.itemName} weighs {pounds:0.#} lb ({type?.enemyName}'s body {body:0.#} lb × {Share.Value:0.##}; the item normally {Pounds(g.itemProperties.weight)} lb)");
        }

        static int Pounds(float w) => Mathf.RoundToInt(Mathf.Max(0f, w - 1f) * 105f);

        static void Set(GrabbableObject g, float w)
        {
            float before = Of(g);
            weights[g] = w;
            Weights.Changed(g, before, w);   // a weight that comes while someone holds the piece (a guest who picked it up first)
            if (weights.Count > 200) foreach (var dead in weights.Keys.Where(k => k == null).ToList()) weights.Remove(dead);
        }

        // ---------------- everyone ----------------
        static void Send(List<GrabbableObject> pieces, ulong? to)
        {
            var nm = NetworkManager.Singleton;
            if (nm?.CustomMessagingManager == null || !nm.IsServer) return;
            pieces = pieces.Where(g => g != null && g.IsSpawned && weights.ContainsKey(g)).ToList();
            if (pieces.Count == 0) return;
            using (var w = new FastBufferWriter(8 + pieces.Count * 12, Allocator.Temp))
            {
                w.WriteValueSafe(pieces.Count);
                foreach (var g in pieces) { w.WriteValueSafe(g.NetworkObjectId); w.WriteValueSafe(weights[g]); }
                if (to.HasValue) { if (to.Value != NetworkManager.ServerClientId) nm.CustomMessagingManager.SendNamedMessage(Msg, to.Value, w); }
                else Hunt.ToClients(Msg, w);
            }
        }

        /// <summary>Host: a player joined (asked for the counts): every lighter piece there is.</summary>
        internal static void SendAll(ulong to) => Send(weights.Keys.ToList(), to);

        internal static void Hook(bool server)
        {
            waiting.Clear();   // weights stay: the host's were just read from the save (LoadShipGrabbableItems runs in StartOfRound.Start)
            if (server) return;
            NetworkManager.Singleton?.CustomMessagingManager?.RegisterNamedMessageHandler(Msg, (_, r) =>
            {
                r.ReadValueSafe(out int n);
                for (int i = 0; i < n; i++)
                {
                    r.ReadValueSafe(out ulong id); r.ReadValueSafe(out float w);
                    if (!TryApply(id, w)) waiting[id] = (w, Time.time + 10f);
                }
            });
        }

        internal static void Unhook()
        {
            NetworkManager.Singleton?.CustomMessagingManager?.UnregisterNamedMessageHandler(Msg);
            weights.Clear(); waiting.Clear();
        }

        static bool TryApply(ulong id, float w)
        {
            var sm = NetworkManager.Singleton?.SpawnManager;
            if (sm == null || !sm.SpawnedObjects.TryGetValue(id, out var no) || no == null) return false;
            var g = no.GetComponent<GrabbableObject>();
            if (g != null) Set(g, w);
            return true;
        }

        internal static void Tick()
        {
            if (waiting.Count == 0) return;
            foreach (var kv in waiting.ToList())
                if (TryApply(kv.Key, kv.Value.w) || Time.time > kv.Value.until) waiting.Remove(kv.Key);
        }

        // ---------------- the carried-weight sums ----------------
        static readonly string[] Methods = { "BeginGrabObject", "GrabObjectClientRpc", "DespawnHeldObjectOnClient", "SetObjectAsNoLongerHeld", "PlaceGrabbableObject", "DestroyItemInSlot" };
        internal static int swapped, swappedAtStart;   // swapped goes up again when another mod patches one of these methods later (our change is applied anew)

        internal static void Patch(Harmony harmony)
        {
            var targets = new List<MethodBase>();
            foreach (var n in Methods)
            {
                var m = AccessTools.Method(typeof(PlayerControllerB), n);
                if (m != null) targets.Add(m); else Plugin.Log.LogWarning($"Worth-scaled weight: PlayerControllerB.{n} isn't in this game version; that sum uses the item's own weight");
            }
            var grab = AccessTools.Method(typeof(PlayerControllerB), "GrabObject");
            var next = grab != null ? AccessTools.EnumeratorMoveNext(grab) : null;
            if (next != null) targets.Add(next); else Plugin.Log.LogWarning("Worth-scaled weight: PlayerControllerB.GrabObject's coroutine wasn't found");
            var t = new HarmonyMethod(typeof(DropWeight), nameof(Swap));
            foreach (var m in targets)
            {
                // Patched because these are the game's carried-weight sums: each reads the item's weight, and a drop's own weight is read instead.
                try { harmony.Patch(m, transpiler: t); }
                catch (System.Exception e) { Plugin.Log.LogError($"Worth-scaled weight: couldn't patch {m.Name}: {e.Message}"); }
            }
            swappedAtStart = swapped;
            Plugin.Log.LogInfo($"Worth-scaled weight: {swapped} carried-weight sums in {targets.Count} methods read a piece's own weight (the game has 7)");
        }

        internal static IEnumerable<CodeInstruction> Swap(IEnumerable<CodeInstruction> code)
        {
            var list = code.ToList();
            var item = AccessTools.Field(typeof(GrabbableObject), nameof(GrabbableObject.itemProperties));
            var weight = AccessTools.Field(typeof(Item), nameof(Item.weight));
            var of = AccessTools.Method(typeof(DropWeight), nameof(Of));
            for (int i = 0; i + 1 < list.Count; i++)
            {
                if (!list[i].LoadsField(item) || !list[i + 1].LoadsField(weight)) continue;
                // changed in place, so any jump label or exception block on them stays
                list[i].opcode = OpCodes.Call; list[i].operand = of;
                list[i + 1].opcode = OpCodes.Nop; list[i + 1].operand = null;
                swapped++;
            }
            return list;
        }

        // ---------------- saving ----------------
        [HarmonyPostfix, HarmonyPatch(typeof(GameNetworkManager), "SaveItemsInShip")]
        static void Save()
        {
            try
            {
                if (NetworkManager.Singleton == null || !NetworkManager.Singleton.IsServer) return;
                string file = GameNetworkManager.Instance.currentSaveFileName;
                var lines = weights.Where(kv => kv.Key != null && kv.Key.itemProperties != null && (kv.Key.isInShipRoom || kv.Key.isInElevator))
                    .Select(kv => string.Join("|", kv.Key.itemProperties.itemName, kv.Key.scrapValue.ToString(CultureInfo.InvariantCulture),
                        kv.Key.transform.position.x.ToString("R", CultureInfo.InvariantCulture), kv.Key.transform.position.y.ToString("R", CultureInfo.InvariantCulture),
                        kv.Key.transform.position.z.ToString("R", CultureInfo.InvariantCulture), kv.Value.ToString("R", CultureInfo.InvariantCulture))).ToList();
                if (lines.Count > 0) ES3.Save(SaveKey, string.Join("\n", lines), file);
                else if (ES3.KeyExists(SaveKey, file)) ES3.DeleteKey(SaveKey, file);
            }
            catch (System.Exception e) { Plugin.Log.LogWarning("Worth-scaled weight: the lighter drops weren't saved: " + e.Message); }
        }

        // Patched because the ship's saved items exist from here on: the host gives the saved drops their weights back.
        [HarmonyPostfix, HarmonyPatch(typeof(StartOfRound), "LoadShipGrabbableItems")]
        static void Load()
        {
            try
            {
                if (NetworkManager.Singleton == null || !NetworkManager.Singleton.IsServer) return;
                string file = GameNetworkManager.Instance.currentSaveFileName;
                if (!ES3.KeyExists(SaveKey, file)) return;
                var all = Object.FindObjectsOfType<GrabbableObject>().Where(g => g != null && g.itemProperties != null).ToList();
                int found = 0, lost = 0;
                foreach (var line in (ES3.Load(SaveKey, file, "") ?? "").Split('\n'))
                {
                    var p = line.Split('|');
                    if (p.Length != 6 || !int.TryParse(p[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int worth)) continue;
                    if (!float.TryParse(p[2], NumberStyles.Float, CultureInfo.InvariantCulture, out float x) || !float.TryParse(p[3], NumberStyles.Float, CultureInfo.InvariantCulture, out float y)
                        || !float.TryParse(p[4], NumberStyles.Float, CultureInfo.InvariantCulture, out float z) || !float.TryParse(p[5], NumberStyles.Float, CultureInfo.InvariantCulture, out float w)) continue;
                    var at = new Vector3(x, y, z);
                    var g = all.Where(o => !weights.ContainsKey(o) && o.itemProperties.itemName == p[0] && o.scrapValue == worth && Vector3.Distance(o.transform.position, at) < 0.1f)
                        .OrderBy(o => Vector3.Distance(o.transform.position, at)).FirstOrDefault();
                    if (g == null) { lost++; continue; }
                    Set(g, w); found++;   // as saved: a drop can be heavier than its item
                }
                Plugin.Log.LogInfo($"Worth-scaled weight: {found} lighter monster drops found in the ship{(lost > 0 ? $", {lost} not (moved or gone; they weigh as usual)" : "")}");
            }
            catch (System.Exception e) { Plugin.Log.LogWarning("Worth-scaled weight: the saved lighter drops couldn't be read: " + e.Message); }
        }
    }
}
