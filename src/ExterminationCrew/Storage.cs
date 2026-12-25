using System;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace ExterminationCrew
{
    /// <summary>Bodies that other mods store and save. Each kind of body has its own Item (name, weight, hands) made at run time, so
    /// mods that find an item again by its Item could not: Ship Inventory lost stored bodies ("Tried to spawn …, but no item could
    /// have been found for it") and DawnLib's save skipped them ("doesn't have a DawnItemInfo; cannot save"). Both are soft: each
    /// part does nothing when its mod isn't installed.</summary>
    internal static class Storage
    {
        internal const string DawnGuid = "com.github.teamxiaolan.dawnlib";
        const string SiuType = "ShipInventoryUpdated.Helpers.API.ItemIdentifier";

        static object dawnInfo;              // the body's DawnItemInfo, given to every kind of body
        static PropertyInfo dawnProp;        // Dawn.Interfaces.IDawnObject.DawnInfo
        static MethodInfo siuGetId;          // ItemIdentifier.GetID(Item)
        static bool siuReady;

        // ---------------- DawnLib ----------------
        /// <summary>Plugin Awake, after the body's Item exists: tells DawnLib about it under a fixed key, so its save keeps bodies
        /// (the kind goes with each body's saved number).</summary>
        internal static void RegisterWithDawn()
        {
            try
            {
                var lib = TypeFinder.Find("Dawn.DawnLib");
                var infoT = TypeFinder.Find("Dawn.DawnItemInfo");
                var builderT = TypeFinder.Find("Dawn.ItemInfoBuilder");
                var keyOpen = TypeFinder.Find("Dawn.NamespacedKey`1");
                var objT = TypeFinder.Find("Dawn.Interfaces.IDawnObject");
                if (lib == null || infoT == null || builderT == null || keyOpen == null || objT == null) return;
                var keyT = keyOpen.MakeGenericType(infoT);
                var from = keyT.GetMethod("From", BindingFlags.Public | BindingFlags.Static, null, new[] { typeof(string), typeof(string) }, null);
                var define = lib.GetMethod("DefineItem", BindingFlags.Public | BindingFlags.Static);
                if (from == null || define == null) { Plugin.Log.LogWarning("DawnLib is here but its DefineItem isn't as expected: bodies won't be in DawnLib's save"); return; }
                var key = from.Invoke(null, new object[] { "exterminationcrew", "monster_body" });
                var actT = typeof(Action<>).MakeGenericType(builderT);
                var nothing = Expression.Lambda(actT, Expression.Empty(), Expression.Parameter(builderT, "b")).Compile();
                dawnInfo = define.Invoke(null, new[] { key, MonsterBody.BaseItem, nothing });
                dawnProp = objT.GetProperty("DawnInfo");
                Plugin.Log.LogInfo("Bodies are known to DawnLib (exterminationcrew:monster_body): its save keeps them");
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning($"Couldn't register bodies with DawnLib; its save will skip them: {(e is TargetInvocationException t ? t.InnerException : e)}");
            }
        }

        /// <summary>A new kind of body gets the same DawnLib info as the listed body.</summary>
        internal static void Tag(Item kindItem)
        {
            if (dawnInfo == null || dawnProp == null || kindItem == null) return;
            try { dawnProp.SetValue(kindItem, dawnInfo); }
            catch (Exception e) { Plugin.Log.LogWarning($"Couldn't give {kindItem.itemName} DawnLib's info: {e.Message}"); }
        }

        // ---------------- Ship Inventory ----------------
        internal static void PatchShipInventory(Harmony harmony)
        {
            var t = TypeFinder.Find(SiuType);
            if (t == null) return;
            siuGetId = AccessTools.Method(t, "GetID", new[] { typeof(Item) });
            var getItem = AccessTools.Method(t, "GetItem", new[] { typeof(string) });
            if (siuGetId == null || getItem == null) { Plugin.Log.LogWarning("Ship Inventory is here but not as expected: stored bodies may not come back"); return; }
            // Patched because Ship Inventory finds a stored item's Item by name here, and only knows the bodies it is told about.
            harmony.Patch(getItem, prefix: new HarmonyMethod(typeof(Storage), nameof(BeforeFind)));
            Plugin.Log.LogInfo("Ship Inventory: stored bodies can be taken out again");
        }

        /// <summary>Before Ship Inventory looks an item up by its stored name: it is told every kind of body once (each by its
        /// own name, as it stored them), so a body stored earlier, even in an earlier game, comes back as itself.</summary>
        static void BeforeFind()
        {
            if (siuReady || MonsterBody.BaseItem == null || StartOfRound.Instance == null) return;
            siuReady = true;
            int n = 0;
            try
            {
                foreach (var type in Resources.FindObjectsOfTypeAll<EnemyType>().Where(e => e != null && e.enemyPrefab != null))
                {
                    var it = MonsterBody.ItemFor(type);
                    if (it == null) continue;
                    siuGetId.Invoke(null, new object[] { it });
                    n++;
                }
                Plugin.Log.LogInfo($"Ship Inventory: {n} kinds of body it can take out");
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning($"Ship Inventory: couldn't list the kinds of body: {(e is TargetInvocationException t ? t.InnerException : e)}");
            }
        }

        /// <summary>A new game: the kinds are listed again (Items made in the last game are gone).</summary>
        internal static void Reset() => siuReady = false;
    }
}
