using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace ExterminationCrew
{
    /// <summary>(the owner, 2026-12-23: "I'm moving weirdly fast"): what a player carries is a running sum (carryWeight), added
    /// to on pick-up and taken from on drop. If an item's weight changes while it's held, or another mod adds or takes away a
    /// different amount than the game's own sums, the sum drifts and stops matching what's carried: too low, and a loaded player runs
    /// like an empty-handed one. Two rules keep it true here:
    ///  1. A weight that changes while the item is held (a body's kind or a drop's weight arriving late, a body weight setting changed
    ///     mid-round) also changes the holder's sum by the same amount (<see cref="Changed"/>).
    ///  2. Other mods' own copies of the game's sums (Lategame Upgrades' Back Muscles and teleporter weight, SnowyLib's grab, Brutal
    ///     Company Minus' Reality Shift, Company R&amp;D's research take-in) read a piece's real weight, the same way the game's own sums
    ///     do (<see cref="DropWeight.Of"/>). Each is patched only if that mod is installed.</summary>
    internal static class Weights
    {
        /// <summary>An item's weight just went from <paramref name="before"/> to <paramref name="after"/> (Item.weight units): every player
        /// holding it (or in the middle of picking it up) carries the difference.</summary>
        internal static void Changed(GrabbableObject g, float before, float after)
        {
            if (g == null || Mathf.Abs(after - before) < 0.0001f) return;
            var all = StartOfRound.Instance?.allPlayerScripts;
            if (all == null) return;
            foreach (var pl in all)
            {
                if (pl == null) continue;
                bool holds = pl.ItemSlots != null && System.Array.IndexOf(pl.ItemSlots, g) >= 0 || (object)pl.ItemOnlySlot == g;
                bool grabbing = !holds && (object)pl.currentlyGrabbingObject == g && pl.isGrabbingObjectAnimation;
                if (!holds && !grabbing) continue;
                float was = pl.carryWeight;
                pl.carryWeight = Mathf.Clamp(pl.carryWeight + (after - before), 1f, 10f);
                Plugin.Log.LogInfo($"Weight: {g.itemProperties?.itemName} changed while {pl.playerUsername} {(holds ? "held" : "was picking up")} it; their carried weight follows ({Lb(was)} → {Lb(pl.carryWeight)} lb)");
            }
        }

        static int Lb(float w) => Mathf.RoundToInt(Mathf.Max(0f, w - 1f) * 105f);

        // type, method, coroutine?
        static readonly (string type, string method, bool coroutine)[] Others =
        {
            ("MoreShipUpgrades.Extensions.PlayerControllerBExtensions", "GetCurrentWeightFromInventory", false),
            ("MoreShipUpgrades.UpgradeComponents.TierUpgrades.AttributeUpgrades.BackMuscles", "UpdatePlayerWeight", false),
            ("SnowyLib.PlayerControllerBExtensions", "GrabGrabbableObject", false),
            ("BrutalCompanyMinus.Minus.Handlers.RealityShift", "GrabShiftedObject", true),
            ("CompanyRnD.Runner", "ClearSlot", false),
        };
        static bool patched;

        /// <summary>Once every mod has loaded (the main menu): the other mods' weight sums read a piece's real weight.</summary>
        internal static void PatchOthers(Harmony harmony)
        {
            if (patched || harmony == null) return;
            patched = true;
            var t = new HarmonyMethod(typeof(DropWeight), "Swap");
            var done = new List<string>();
            foreach (var (type, method, co) in Others)
            {
                var ty = TypeFinder.Find(type);
                if (ty == null) continue;
                try
                {
                    var m = AccessTools.Method(ty, method);
                    MethodBase target = m != null && co ? AccessTools.EnumeratorMoveNext(m) : m;
                    if (target == null) { Plugin.Log.LogInfo($"Weight: {type}.{method} isn't in this version of its mod (nothing to patch)"); continue; }
                    int before = DropWeight.swapped;
                    // Patched because these mods add up carried weight themselves, from the item's weight: a drop's own weight is read instead.
                    harmony.Patch(target, transpiler: t);
                    done.Add($"{ty.Name}.{method} ({DropWeight.swapped - before})");
                }
                catch (System.Exception e) { Plugin.Log.LogWarning($"Weight: couldn't patch {type}.{method}: {e.Message}"); }
            }
            if (done.Count > 0) Plugin.Log.LogInfo("Weight: other mods' carried-weight sums read a piece's own weight: " + string.Join(", ", done));
        }
    }
}
