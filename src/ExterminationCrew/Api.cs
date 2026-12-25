using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace ExterminationCrew
{
    /// <summary>Extermination Crew's public API, for other mods (new monsters, rewards, displays). Best effort stability:
    /// documented, may change before 1.0. Everything that changes the hunt runs on the host; the counts are readable
    /// everywhere. Soft-depend on "nine78.exterminationcrew" and touch these types only when it's installed.</summary>
    public static class Api
    {
        /// <summary>The mod's version.</summary>
        public static string Version => Plugin.Version;

        // ---------------- reading ----------------
        /// <summary>Monsters killed today that count towards clearing the moon (everyone's computer).</summary>
        public static int KilledToday => Hunt.Now.Killed;
        /// <summary>Monsters alive now that count (everyone's computer).</summary>
        public static int MonstersLeft => Hunt.Now.Left;
        /// <summary>No more monsters will spawn today (everyone's computer).</summary>
        public static bool SpawningOver => Hunt.Now.SpawningOver;
        /// <summary>The crew cleared today's moon (everyone's computer).</summary>
        public static bool MoonCleared => Hunt.Now.Cleared;
        /// <summary>Credits' worth of scrap waiting for the next dropship at the Company (everyone's computer).</summary>
        public static int RewardWaiting => Hunt.Now.Pending;
        /// <summary>The last spawn hour on a moon (24-hour clock; 24 = the game's own, no cut-off).</summary>
        public static int LastSpawnHour(SelectableLevel moon) => Spawning.LastHour(moon);
        /// <summary>Must this monster die for the full clear, as things stand now? Since 0.4.44 only monsters that came out of a vent do
        /// (Counting/VentSpawnsOnly). (host)</summary>
        public static bool Counts(EnemyAI monster) => Hunt.Required(monster);
        /// <summary>0.4.44: did this monster come out of a vent today? (host)</summary>
        public static bool CameFromVent(EnemyAI monster) => Hunt.FromVent(monster);
        /// <summary>0.4.44: the host treats the Masked like players for traps: Company R&amp;D's safe traps (researched to leave players alone)
        /// leave the Masked alone too (Masked like players/SafeTrapsSpareMasked; the host's value on every computer). Company R&amp;D reads this.</summary>
        public static bool SafeTrapsSpareMasked => MaskedTraps.SpareOn;
        /// <summary>0.4.44: has this monster fled from this Masked's vomit today? It keeps away from that Masked for the rest of the day (host).</summary>
        public static bool FleesFrom(EnemyAI monster, EnemyAI masked) => MaskedVomit.Fled(monster, masked);
        /// <summary>Is this mob a trap rather than a monster? A trap can't move at all (it only turns, shoots or reaches from where it
        /// was placed, like the Vile Vending Machine). Traps never count towards clearing a moon, have no danger tier and leave no drop
        /// or body. Other mods can use this to treat them as traps too (everyone's computer).</summary>
        public static bool IsTrap(EnemyType type) => Traps.Is(type);
        /// <summary>Is this mob a trap rather than a monster? See <see cref="IsTrap(EnemyType)"/>.</summary>
        public static bool IsTrap(EnemyAI mob) => Traps.Is(mob);
        /// <summary>What this item weighs now, in the game's Item.weight units (1 = nothing, 2 = 105 lb). A monster's dropped scrap can
        /// weigh more or less than its Item says (Drops/DropWeightFollowsMonster): a mod that adds an item's weight to a player's
        /// carryWeight, or takes it away, should use this instead of <c>itemProperties.weight</c>, so pick-up and drop always match
        /// (0.4.38; everyone's computer).</summary>
        public static float WeightOf(GrabbableObject item) => item == null || item.itemProperties == null ? 1f : DropWeight.Of(item);
        /// <summary>The drop tier (0 to 4) this monster has. (host)</summary>
        public static int Tier(EnemyAI monster) => Drops.Tier(monster);

        // ---------------- changing (host) ----------------
        /// <summary>Give monsters of this name (enemyName) a drop tier, 0 to 4, ahead of Extermination Crew's own lists (names a pack
        /// added to the "Drops - Tier N" lists still win). For a monster's full numbers (danger, health, drops, body) see <see cref="MonsterTable"/>.</summary>
        public static void SetTier(string enemyName, int tier) => tiers[Names.Norm(enemyName)] = Mathf.Clamp(tier, 0, 4);
        /// <summary>Make monsters of this name count even if this mod thinks they can't hurt anyone.</summary>
        public static void AlwaysCount(string enemyName) => alwaysCount.Add(Names.Norm(enemyName));
        /// <summary>Count this monster as killable even though its enemyType.canDie is false (it has its own way to die).</summary>
        public static void Killable(string enemyName) => killable.Add(Names.Norm(enemyName));
        /// <summary>Host: add to the full-clear reward waiting at the Company (since 0.4.23 it comes as Silver Bars' bars, under the reason
        /// "full clear"; for your own payouts call SilverBars.Api.DeliverAtCompany directly).</summary>
        public static void AddReward(int credits) => Reward.Add(credits, null);

        // ---------------- gear (0.4.39) ----------------
        /// <summary>The monsters still to kill for the full clear (the ones that count, alive), as the HUNT page lists them. On a guest,
        /// the host's list as last sent (everyone's computer).</summary>
        public static List<EnemyAI> MonstersToClear() => Gear.MonstersToClear();
        /// <summary>Is the Witchstone's glow on, on this computer?</summary>
        public static bool MonstersGlowing => Sight.On;
        /// <summary>Show this player the monsters on their side of the walls (the Witchstone's glow) for a while (this computer only).</summary>
        public static void ShowMonsters(float seconds) => Sight.Show(seconds);
        /// <summary>Are any pheromones (a bottle, or Ship Pheromones) drawing monsters now? (everyone's computer)</summary>
        public static bool PheromonesOut => Lure.Any;
        /// <summary>The bottles of Pheromones released today (everyone's computer).</summary>
        public static List<GrabbableObject> Pheromones() => Lure.Items.ToList();
        /// <summary>Has the ship Ship Witchstone? (researched with Company R&amp;D or bought; everyone's computer)</summary>
        public static bool ShipWitchstoneUnlocked => Gear.ShipWitchUnlocked;
        /// <summary>Has the ship Ship Pheromones? (researched with Company R&amp;D or bought; everyone's computer)</summary>
        public static bool ShipPheromonesUnlocked => Gear.ShipPheroUnlocked;
        /// <summary>Is the HUNT page unlocked? (free, researched with Company R&amp;D or bought; everyone's computer)</summary>
        public static bool HuntListUnlocked => Gear.HuntUnlocked;
        /// <summary>Host: everyone sees the monsters glow for a while, as with Ship Witchstone (no daily limit).</summary>
        public static void ShipWitchstone(float seconds) => Gear.HostFx(true, seconds);
        /// <summary>Host: monsters are drawn to the ship and the main entrance, as with Ship Pheromones (0 = the rest of the day; no daily limit).</summary>
        public static void ShipPheromones(float seconds) => Gear.HostFx(false, seconds);
        /// <summary>Someone used a Witchstone (the item, on their computer), or Ship Witchstone went off (null, everyone's computer).</summary>
        public static event Action<GrabbableObject> WitchstoneUsed;
        /// <summary>Pheromones were released (host): the bottle, or null and true for Ship Pheromones.</summary>
        public static event Action<GrabbableObject, bool> PheromonesReleased;
        internal static void RaiseWitchstone(GrabbableObject g) { if (WitchstoneUsed != null) Safe(() => WitchstoneUsed(g), nameof(WitchstoneUsed)); }
        internal static void RaisePheromones(GrabbableObject g, bool ship) { if (PheromonesReleased != null) Safe(() => PheromonesReleased(g, ship), nameof(PheromonesReleased)); }

        // ---------------- events ----------------
        /// <summary>A monster died (host). Bool: it counted towards clearing the moon.</summary>
        public static event Action<EnemyAI, bool> MonsterKilled;
        /// <summary>A killed monster dropped its scrap (host). The item may be null if nothing dropped.</summary>
        public static event Action<EnemyAI, GrabbableObject> ScrapDropped;
        /// <summary>A killed monster left its body (or a Masked its mask) (host). The item may be null.</summary>
        public static event Action<EnemyAI, GrabbableObject> BodyLeft;
        /// <summary>The crew cleared the moon (host). Int: the reward added.</summary>
        public static event Action<int> MoonClearedEvent;
        /// <summary>A drop of a Silver Bars delivery at the Company came out (host; since 0.4.23 this is SilverBars.Api.Delivered, for any
        /// mod's delivery). Int: what it was worth.</summary>
        public static event Action<int> RewardDelivered;

        static readonly Dictionary<string, int> tiers = new Dictionary<string, int>();
        static readonly HashSet<string> alwaysCount = new HashSet<string>(), killable = new HashSet<string>();

        internal static int TierOf(EnemyAI e) { foreach (var n in Names.Of(e)) if (tiers.TryGetValue(n, out int t)) return t; return -1; }
        internal static bool CountsAnyway(EnemyAI e) { foreach (var n in Names.Of(e)) if (alwaysCount.Contains(n)) return true; return false; }
        internal static bool KillableAnyway(EnemyAI e) { foreach (var n in Names.Of(e)) if (killable.Contains(n)) return true; return false; }

        static void Safe(Action a, string what) { try { a(); } catch (Exception x) { Plugin.Log.LogWarning($"A mod listening to {what} failed: {x.Message}"); } }
        internal static void RaiseKilled(EnemyAI e, bool counted) { if (MonsterKilled != null) Safe(() => MonsterKilled(e, counted), nameof(MonsterKilled)); }
        internal static void RaiseDropped(EnemyAI e, GrabbableObject g) { if (ScrapDropped != null) Safe(() => ScrapDropped(e, g), nameof(ScrapDropped)); }
        internal static void RaiseBody(EnemyAI e, GrabbableObject g) { if (BodyLeft != null) Safe(() => BodyLeft(e, g), nameof(BodyLeft)); }
        internal static void RaiseCleared(int reward) { if (MoonClearedEvent != null) Safe(() => MoonClearedEvent(reward), nameof(MoonClearedEvent)); }
        internal static void RaiseDelivered(int worth) { if (RewardDelivered != null) Safe(() => RewardDelivered(worth), nameof(RewardDelivered)); }
    }
}
