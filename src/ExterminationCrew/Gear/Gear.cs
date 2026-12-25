using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using BepInEx.Bootstrap;
using BepInEx.Configuration;
using HarmonyLib;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;
using Object = UnityEngine.Object;

namespace ExterminationCrew
{
    /// <summary>The hunter's gear. Two scrap items (the Witchstone and Monster Pheromones, <see cref="GearItems"/>), their ship
    /// versions, used from the ship's terminal, and the HUNT page that lists the monsters still to kill for a full clear.
    /// The owner's rule for her pack: money buys gear, scrap buys progression. So the ship versions are Company R&amp;D research
    /// projects (paid in scrap) when Company R&amp;D is installed, and store purchases (paid in credits) without it. The HUNT page is free
    /// by default; it can be put behind research or a purchase. The host decides everything and tells everyone.</summary>
    [HarmonyPatch]
    internal static class Gear
    {
        // ---------------- settings ----------------
        internal static ConfigEntry<int> WitchPrice, PheroPrice, WitchCharges, OrdersPerFrame,
            ShipWitchUses, ShipPheroUses, ShipWitchPrice, ShipPheroPrice, HuntPrice;
        internal static ConfigEntry<float> WitchSeconds, WitchWeight, PheroWeight, ShipWitchSeconds, ShipPheroSeconds;
        internal static ConfigEntry<string> HuntUnlock, WitchGet, PheroGet, ShipWitchGet, ShipPheroGet;
        internal const string WitchId = "ec_witchstone", PheroId = "ec_pheromones";

        internal const string ShipWitchId = "ec_ship_witchstone", ShipPheroId = "ec_ship_pheromones", HuntId = "ec_hunt_list";
        internal const string ShipWitchName = "Ship Witchstone", ShipPheroName = "Ship Pheromones", HuntName = "Hunt list";
        const string StoreGuid = "nine78.storesections", Section = "EXTERMINATION";
        // the values of the Acquire and HuntListUnlock settings, as they are written in settings files
        const string ByResearch = "CompanyRnD", ByStore = "Store", Always = "AutoOn", Never = "Disabled", Free = "Free";

        internal static void Bind(ConfigFile cfg)
        {
            const string W = "Witchstone", P = "Pheromones", S = "Ship upgrades";
            // The owner, 2026-12-23: gear, not scrap; how each of the four is had is its own setting
            const string GetHelp = " Store = bought in the store for credits; CompanyRnD = a Company R&D research project (the Store if Company R&D isn't installed);";
            WitchGet = cfg.Bind(W, "Acquire", "CompanyRnD", new ConfigDescription("How the crew gets Witchstones (gear, not scrap)." + GetHelp + " Disabled = never. The host's setting counts.", new AcceptableValueList<string>("Store", "CompanyRnD", "Disabled")));
            WitchPrice = cfg.Bind(W, "Price", 120, new ConfigDescription("What a Witchstone costs (credits): in the store, or in Company R&D's store once researched (that one is read at start). The host's setting counts.", new AcceptableValueRange<int>(0, 10000)));
            WitchCharges = cfg.Bind(W, "Charges", 3, new ConfigDescription("Uses on a full charge. It charges at the ship's charger like a flashlight. The host's setting counts.", new AcceptableValueRange<int>(1, 20)));
            WitchSeconds = cfg.Bind(W, "Seconds", 20f, new ConfigDescription("How long one use shows the monsters (seconds): every live monster on your side of the walls glows white through walls, wherever it is (inside the facility only inside ones, outside only outside ones). Only the one who used it sees it. The host's setting counts.", new AcceptableValueRange<float>(1f, 300f)));
            WitchWeight = cfg.Bind(W, "WeightPounds", 5f, new ConfigDescription("How heavy a Witchstone is (pounds). Read at start.", new AcceptableValueRange<float>(0f, 100f)));
            PheroGet = cfg.Bind(P, "Acquire", "CompanyRnD", new ConfigDescription("How the crew gets Monster Pheromones (gear, not scrap; a bottle is used once)." + GetHelp + " Disabled = never. The host's setting counts.", new AcceptableValueList<string>("Store", "CompanyRnD", "Disabled")));
            PheroPrice = cfg.Bind(P, "Price", 60, new ConfigDescription("What a bottle of Pheromones costs (credits): in the store, or in Company R&D's store once researched (that one is read at start). The host's setting counts.", new AcceptableValueRange<int>(0, 10000)));
            PheroWeight = cfg.Bind(P, "WeightPounds", 3f, new ConfigDescription("How heavy a bottle of Pheromones is (pounds). Read at start.", new AcceptableValueRange<float>(0f, 100f)));
            OrdersPerFrame = cfg.Bind(P, "OrdersPerFrame", 4, new ConfigDescription("While pheromones are out, how many monsters each game sends towards them per frame at most (each monster's own AI step asks; the orders are spread over the next frames). Lower = lighter on big packs of monsters. The host's setting counts.", new AcceptableValueRange<int>(1, 50)));
            ShipWitchGet = cfg.Bind(S, "ShipWitchstoneAcquire", "CompanyRnD", new ConfigDescription("How the ship gets Ship Witchstone." + GetHelp + " AutoOn = every ship has it from the start; Disabled = never (the WITCHSTONE command is gone). The host's setting counts.", new AcceptableValueList<string>("Store", "CompanyRnD", "AutoOn", "Disabled")));
            ShipPheroGet = cfg.Bind(S, "ShipPheromonesAcquire", "CompanyRnD", new ConfigDescription("How the ship gets Ship Pheromones." + GetHelp + " AutoOn = every ship has it from the start; Disabled = never (the PHEROMONES command is gone). The host's setting counts.", new AcceptableValueList<string>("Store", "CompanyRnD", "AutoOn", "Disabled")));
            ShipWitchSeconds = cfg.Bind(S, "ShipWitchstoneSeconds", 30f, new ConfigDescription("Ship Witchstone, used at the ship's terminal (WITCHSTONE): everyone on the moon sees the monsters on their own side glow for this long. The host's setting counts.", new AcceptableValueRange<float>(1f, 600f)));
            ShipWitchUses = cfg.Bind(S, "ShipWitchstoneUsesPerDay", 1, new ConfigDescription("How many times a day Ship Witchstone can be used. The host's setting counts.", new AcceptableValueRange<int>(1, 20)));
            ShipWitchPrice = cfg.Bind(S, "ShipWitchstonePrice", 400, new ConfigDescription("With ShipWitchstoneAcquire = Store (or CompanyRnD without Company R&D): what Ship Witchstone costs. The host's setting counts.", new AcceptableValueRange<int>(0, 10000)));
            ShipPheroSeconds = cfg.Bind(S, "ShipPheromonesSeconds", 120f, new ConfigDescription("Ship Pheromones, used at the ship's terminal (PHEROMONES): monsters that see nobody are drawn to the ship (outside) and to the main entrance (inside) for this long. 0 = the rest of the day. The host's setting counts.", new AcceptableValueRange<float>(0f, 1200f)));
            ShipPheroUses = cfg.Bind(S, "ShipPheromonesUsesPerDay", 1, new ConfigDescription("How many times a day Ship Pheromones can be used. The host's setting counts.", new AcceptableValueRange<int>(1, 20)));
            ShipPheroPrice = cfg.Bind(S, "ShipPheromonesPrice", 350, new ConfigDescription("With ShipPheromonesAcquire = Store (or CompanyRnD without Company R&D): what Ship Pheromones cost. The host's setting counts.", new AcceptableValueRange<int>(0, 10000)));
            HuntUnlock = cfg.Bind("Terminal", "HuntListUnlock", "Free", new ConfigDescription("The HUNT page (the monsters still to kill for a full clear, inside and outside): Free; CompanyRnD = researched with Company R&D (a store purchase if it isn't installed); Store = bought in the store. The host's setting counts.", new AcceptableValueList<string>("Free", "CompanyRnD", "Store")));
            HuntPrice = cfg.Bind("Terminal", "HuntListPrice", 150, new ConfigDescription("With HuntListUnlock = Store: what the HUNT page costs. The host's setting counts.", new AcceptableValueRange<int>(0, 10000)));
            HostRules.Add(WitchGet, PheroGet, ShipWitchGet, ShipPheroGet, WitchPrice, PheroPrice, WitchCharges, WitchSeconds, OrdersPerFrame, ShipWitchSeconds, ShipWitchUses, ShipWitchPrice, ShipPheroSeconds, ShipPheroUses, ShipPheroPrice, HuntUnlock, HuntPrice);
            foreach (var e in new[] { HuntUnlock, WitchGet, PheroGet, ShipWitchGet, ShipPheroGet }) e.SettingChanged += (_, __) => { HideHuntProject(); Changed(); };
            HostRules.Changed += HideHuntProject;
        }

        internal static readonly string[] LiveKeys =
        {
            "Witchstone/Acquire", "Witchstone/Price", "Witchstone/Charges", "Witchstone/Seconds",
            "Pheromones/Acquire", "Pheromones/Price", "Pheromones/OrdersPerFrame",
            "Ship upgrades/ShipWitchstoneAcquire", "Ship upgrades/ShipPheromonesAcquire",
            "Ship upgrades/ShipWitchstoneSeconds", "Ship upgrades/ShipWitchstoneUsesPerDay", "Ship upgrades/ShipWitchstonePrice",
            "Ship upgrades/ShipPheromonesSeconds", "Ship upgrades/ShipPheromonesUsesPerDay", "Ship upgrades/ShipPheromonesPrice",
            "Terminal/HuntListUnlock", "Terminal/HuntListPrice",
        };

        // ---------------- Company R&D (soft) ----------------
        static Type crdApi;
        static MethodInfo crdResearched, crdHide, crdShow, crdMarkBought;
        static bool crdGear;   // the two gear items are Company R&D item projects
        internal static bool Crd => crdApi != null && crdResearched != null;

        /// <summary>Plugin Awake: the research projects, or the one warning that they're store purchases instead.</summary>
        internal static void Start()
        {
            GearItems.Create();
            if (Chainloader.PluginInfos.TryGetValue(Punching.CrdGuid, out var crd) && crd.Instance != null)
            {
                try
                {
                    crdApi = crd.Instance.GetType().Assembly.GetType("CompanyRnD.Api");
                    var add = crdApi?.GetMethod("AddUnlock", new[] { typeof(string), typeof(string), typeof(string), typeof(string[]), typeof(string[]) });
                    crdResearched = crdApi?.GetMethod("IsResearched", new[] { typeof(string) });
                    var section = crdApi?.GetMethod("SetSection", new[] { typeof(string), typeof(string) });
                    crdHide = crdApi?.GetMethod("HideProject", new[] { typeof(string), typeof(string) });
                    crdShow = crdApi?.GetMethod("ShowProject", new[] { typeof(string), typeof(string) });
                    crdMarkBought = crdApi?.GetMethod("MarkBought", new[] { typeof(Object) });
                    var addGear = crdApi?.GetMethod("AddItemGear", new[] { typeof(string), typeof(string), typeof(string), typeof(string[]), typeof(string[]), typeof(string), typeof(int), typeof(string) });
                    if (add == null || crdResearched == null) { crdApi = null; crdResearched = null; }
                    else
                    {
                        add.Invoke(null, new object[] { ShipWitchId, ShipWitchName, "Use WITCHSTONE at the ship's terminal: everyone on the moon sees the monsters on their side glow through walls for a while. Once a day.", new string[0], new[] { "Magnifying glass", "Laser pointer", "Old phone" } });
                        add.Invoke(null, new object[] { ShipPheroId, ShipPheroName, "Use PHEROMONES at the ship's terminal: monsters that see nobody come to the ship (outside) and the main entrance (inside) for a while. Once a day.", new string[0], new[] { "Perfume bottle", "Chemical jug", "Bottles" } });
                        add.Invoke(null, new object[] { HuntId, HuntName, "The HUNT page on the terminal lists the monsters still to kill for a full clear, inside and outside.", new string[0], new[] { "Clipboard", "Sticky note", "Old phone", "Magnifying glass" } });
                        // the two gear items: researched, then sold in Company R&D's store (its normal way for other mods' gear, as Company Armor's)
                        crdGear = addGear != null
                            && (bool)addGear.Invoke(null, new object[] { WitchId, GearItems.WitchName, "Sold once researched. Hold it and use it: every monster on your side of the walls glows white for you for a while. A few charges; recharges at the ship.", new string[0], new[] { "Magnifying glass", "Laser pointer", "Old phone" }, GearItems.WitchName, WitchPrice.Value, null })
                            & (bool)addGear.Invoke(null, new object[] { PheroId, GearItems.PheroName, "Sold once researched. Open a bottle: monsters that see nobody are drawn to where it was opened for the rest of the day.", new string[0], new[] { "Perfume bottle", "Chemical jug", "Bottles" }, GearItems.PheroName, PheroPrice.Value, null });
                        if (!crdGear) Plugin.Log.LogWarning("Gear: Company R&D wouldn't take the Witchstone and Pheromones as item projects (an older Company R&D?): they're sold in the store instead");
                        foreach (var id in new[] { ShipWitchId, ShipPheroId, HuntId, WitchId, PheroId }) section?.Invoke(null, new object[] { id, "gear" });
                        HideHuntProject();
                        Plugin.Log.LogInfo("Gear: the Witchstone, Pheromones, Ship Witchstone, Ship Pheromones and the Hunt list can be Company R&D research projects (each one's Acquire setting)");
                    }
                }
                catch (Exception e) { crdApi = null; crdResearched = null; Plugin.Log.LogWarning("Gear: couldn't add the research to Company R&D: " + (e.InnerException ?? e).Message); }
            }
            if (!Crd && new[] { WitchGet, PheroGet, ShipWitchGet, ShipPheroGet, HuntUnlock }.Any(e => e.Value == ByResearch))
                Plugin.Log.LogWarning("Gear: Company R&D isn't installed (or has no research API): what is set to CompanyRnD is sold in the store instead");
            StoreSections();
        }

        static void HideHuntProject()
        {
            if (!Crd || crdHide == null || crdShow == null) return;
            try
            {
                bool research = HostRules.Value(HuntUnlock) == ByResearch;
                (research ? crdShow : crdHide).Invoke(null, new object[] { HuntId, "Extermination Crew: Terminal/HuntListUnlock isn't CompanyRnD" });
                foreach (var (id, e) in new[] { (ShipWitchId, ShipWitchGet), (ShipPheroId, ShipPheroGet), (WitchId, WitchGet), (PheroId, PheroGet) })
                {
                    if ((id == WitchId || id == PheroId) && !crdGear) continue;
                    (HostRules.Value(e) == ByResearch ? crdShow : crdHide).Invoke(null, new object[] { id, $"Extermination Crew: {e.Definition.Section}/{e.Definition.Key} isn't CompanyRnD" });
                }
            }
            catch { /* Company R&D's show and hide calls failed: its own list is left as it is */ }
        }

        static bool Researched(string id) { try { return Crd && (bool)crdResearched.Invoke(null, new object[] { id }); } catch { return false; } }

        static void StoreSections()
        {
            if (!Chainloader.PluginInfos.ContainsKey(StoreGuid)) return;
            try
            {
                var api = TypeFinder.Find("StoreSectionsMod.Api");
                var add = AccessTools.Method(api, "AddSection", new[] { typeof(string), typeof(string), typeof(int) });
                var set = AccessTools.Method(api, "SetSection", new[] { typeof(string), typeof(string) });
                if (add == null || set == null) { Plugin.Log.LogInfo("Store Sections is older than 0.2.0: Extermination Crew's store lines stay in OTHER"); return; }
                add.Invoke(null, new object[] { Section, Section, 615 });   // after Pegasus (610), before Silver Bars (620)
                foreach (var name in new[] { ShipWitchName, ShipPheroName, HuntName, GearItems.WitchName, GearItems.PheroName }) set.Invoke(null, new object[] { name, Section });
            }
            catch (Exception e) { Plugin.Log.LogWarning("Couldn't give Extermination Crew its Store Sections section: " + e.Message); }
        }

        // ---------------- what the crew has ----------------
        enum Buy { ShipWitch = 0, ShipPhero = 1, Hunt = 2, Witch = 3, Phero = 4 }
        static readonly bool[] bought = new bool[3];
        static readonly string[] SaveKeys = { "ExterminationCrew_ShipWitchstone", "ExterminationCrew_ShipPheromones", "ExterminationCrew_HuntList" };
        static int witchUsed, pheroUsed;   // today (the host's count, sent to everyone)
        static readonly List<ulong> toClear = new List<ulong>();   // a guest: the host's list of monsters that count, alive

        /// <summary>How a thing is had, by the host's setting: Store, CompanyRnD (only with Company R&amp;D; else Store), AutoOn or Disabled.</summary>
        static string Mode(Buy b)
        {
            var e = b == Buy.ShipWitch ? ShipWitchGet : b == Buy.ShipPhero ? ShipPheroGet : b == Buy.Witch ? WitchGet : b == Buy.Phero ? PheroGet : HuntUnlock;
            string v = HostRules.Value(e);
            if (b == Buy.Hunt) return v == Free ? Always : v;
            bool crd = b == Buy.Witch || b == Buy.Phero ? Crd && crdGear : Crd;
            return v == ByResearch && !crd ? ByStore : v;
        }
        static bool ShipHas(Buy b, string id)
        {
            switch (Mode(b))
            {
                case Always: return true;
                case ByResearch: return Researched(id) || bought[(int)b];
                case ByStore: return bought[(int)b];
                default: return false;
            }
        }
        internal static bool ShipWitchUnlocked => ShipHas(Buy.ShipWitch, ShipWitchId);
        internal static bool ShipPheroUnlocked => ShipHas(Buy.ShipPhero, ShipPheroId);
        internal static bool ShipWitchOff => Mode(Buy.ShipWitch) == Never;
        internal static bool ShipPheroOff => Mode(Buy.ShipPhero) == Never;
        internal static string Unlock() => HostRules.Value(HuntUnlock);
        static bool HuntByResearch => HostRules.Value(HuntUnlock) == ByResearch && Crd;
        static bool HuntByStore => HostRules.Value(HuntUnlock) == ByStore || HostRules.Value(HuntUnlock) == ByResearch && !Crd;
        internal static bool HuntUnlocked => HostRules.Value(HuntUnlock) == Free || (HuntByResearch ? Researched(HuntId) : bought[2]);
        static bool ForSale(Buy b) => b == Buy.Hunt ? HuntByStore && !bought[2] : b >= Buy.Witch ? Mode(b) == ByStore : Mode(b) == ByStore && !bought[(int)b];
        static int Price(Buy b) => b == Buy.ShipWitch ? HostRules.Value(ShipWitchPrice) : b == Buy.ShipPhero ? HostRules.Value(ShipPheroPrice)
            : b == Buy.Witch ? HostRules.Value(WitchPrice) : b == Buy.Phero ? HostRules.Value(PheroPrice) : HostRules.Value(HuntPrice);
        static string NameOf(Buy b) => b == Buy.ShipWitch ? ShipWitchName : b == Buy.ShipPhero ? ShipPheroName : b == Buy.Witch ? GearItems.WitchName : b == Buy.Phero ? GearItems.PheroName : HuntName;

        // ---------------- the day ----------------
        // Patched because a new day begins here: the ship gear's uses for the day start again.
        [HarmonyPrefix, HarmonyPatch(typeof(RoundManager), nameof(RoundManager.LoadNewLevel))]
        static void NewDay()
        {
            Lure.DayOver(); Sight.Stop();
            if (!Hunt.IsServer) return;
            witchUsed = pheroUsed = 0;
            Changed();
        }

        // Patched because the day is over when the ship has left: lures and sight stop.
        [HarmonyPostfix, HarmonyPatch(typeof(StartOfRound), nameof(StartOfRound.ShipHasLeft))]
        static void DayOver() { Lure.DayOver(); Sight.Stop(); if (Hunt.IsServer) Changed(); }

        // Patched because ResetShip is the game's "fired": the bought ship upgrades go with the ship.
        [HarmonyPostfix, HarmonyPatch(typeof(StartOfRound), "ResetShip")]
        static void Fired()
        {
            if (bought.Any(b => b)) Plugin.Log.LogInfo("Gear: fired, the bought ship upgrades went with the ship");
            for (int i = 0; i < bought.Length; i++) bought[i] = false;
            if (Hunt.IsServer) { Save(); Changed(); }
        }

        static void Save()
        {
            try { string file = GameNetworkManager.Instance.currentSaveFileName; for (int i = 0; i < bought.Length; i++) ES3.Save(SaveKeys[i], bought[i], file); }
            catch (Exception e) { Plugin.Log.LogWarning("Gear: couldn't save the purchases: " + e.Message); }
        }

        // ---------------- messages ----------------
        const string StateMsg = "ExterminationCrew.Gear", AskMsg = "ExterminationCrew.GearAsk", FxMsg = "ExterminationCrew.GearFx";
        static bool dirty;
        static float nextSend;

        internal static void Changed() => dirty = true;

        // Patched because a lobby begins here: the gear's state starts clean and its messages are listened for.
        [HarmonyPostfix, HarmonyPatch(typeof(StartOfRound), "Start")]
        static void Hook()
        {
            for (int i = 0; i < bought.Length; i++) bought[i] = false;
            witchUsed = pheroUsed = 0; toClear.Clear(); Lure.DayOver(); Sight.Stop();
            var nm = NetworkManager.Singleton; var msg = nm?.CustomMessagingManager;
            if (msg == null) return;
            if (nm.IsServer)
            {
                try { string file = GameNetworkManager.Instance.currentSaveFileName; for (int i = 0; i < bought.Length; i++) bought[i] = ES3.Load(SaveKeys[i], file, false); }
                catch (Exception e) { Plugin.Log.LogWarning("Gear: couldn't load the purchases: " + e.Message); }
                msg.RegisterNamedMessageHandler(AskMsg, (from, r) => { r.ReadValueSafe(out int what); HostDo(from, what); });
            }
            else
            {
                msg.RegisterNamedMessageHandler(StateMsg, (_, r) => Read(r));
                msg.RegisterNamedMessageHandler(FxMsg, (_, r) => { r.ReadValueSafe(out int kind); r.ReadValueSafe(out float s); Fx(kind, s); });
                msg.RegisterNamedMessageHandler(PlaceMsg, (_, r) => Placed(r));
            }
            dirty = true;
        }

        // Patched because a lobby ends here: the handlers belong to that lobby.
        [HarmonyPrefix, HarmonyPatch(typeof(StartOfRound), "OnDestroy")]
        static void Unhook()
        {
            var msg = NetworkManager.Singleton?.CustomMessagingManager;
            if (msg != null) foreach (var m in new[] { StateMsg, AskMsg, FxMsg, PlaceMsg }) msg.UnregisterNamedMessageHandler(m);
            Lure.DayOver(); Sight.Stop(); toClear.Clear();
        }

        /// <summary>Every frame (Ticker).</summary>
        internal static void Tick()
        {
            Lure.Tick(); Sight.Tick();
            if (dirty && Hunt.IsServer && Time.time >= nextSend) { dirty = false; nextSend = Time.time + 0.25f; Send(null); }
        }

        /// <summary>Host: everything a guest needs (to all, or to one that just joined).</summary>
        internal static void Send(ulong? to)
        {
            var nm = NetworkManager.Singleton;
            if (nm?.CustomMessagingManager == null || !nm.IsServer) return;
            var lures = Lure.Items.Where(g => g.NetworkObject != null && g.IsSpawned).Select(g => g.NetworkObjectId).ToList();
            var left = MonstersToClear().Where(e => e.NetworkObject != null && e.IsSpawned).Select(e => e.NetworkObjectId).ToList();
            using (var w = new FastBufferWriter(64 + 8 * (lures.Count + left.Count), Allocator.Temp))
            {
                foreach (var b in bought) w.WriteValueSafe(b);
                w.WriteValueSafe(witchUsed); w.WriteValueSafe(pheroUsed);
                w.WriteValueSafe(Lure.ShipLeft);
                w.WriteValueSafe(lures.Count); foreach (var id in lures) w.WriteValueSafe(id);
                w.WriteValueSafe(left.Count); foreach (var id in left) w.WriteValueSafe(id);
                if (to.HasValue) { if (to.Value != NetworkManager.ServerClientId) nm.CustomMessagingManager.SendNamedMessage(StateMsg, to.Value, w); }
                else Hunt.ToClients(StateMsg, w);
            }
        }

        static void Read(FastBufferReader r)
        {
            for (int i = 0; i < bought.Length; i++) { r.ReadValueSafe(out bool b); bought[i] = b; }
            r.ReadValueSafe(out witchUsed); r.ReadValueSafe(out pheroUsed);
            r.ReadValueSafe(out float shipLeft);
            r.ReadValueSafe(out int n);
            var sm = NetworkManager.Singleton.SpawnManager; var lures = new List<GrabbableObject>();
            for (int i = 0; i < n; i++) { r.ReadValueSafe(out ulong id); if (sm.SpawnedObjects.TryGetValue(id, out var no) && no != null && no.TryGetComponent<GrabbableObject>(out var g)) lures.Add(g); }
            Lure.Set(lures, shipLeft);
            r.ReadValueSafe(out int m);
            toClear.Clear();
            for (int i = 0; i < m; i++) { r.ReadValueSafe(out ulong id); toClear.Add(id); }
        }

        /// <summary>The monsters still to kill for the full clear: the ones the reward counts ("counts"), alive. On a guest, the host's list.</summary>
        internal static List<EnemyAI> MonstersToClear()
        {
            if (Hunt.IsServer) return Hunt.All.Where(t => !t.Dead && t.Ai != null && !t.Ai.isEnemyDead && Hunt.Required(t.Ai)).Select(t => t.Ai).ToList();
            var sm = NetworkManager.Singleton?.SpawnManager; var list = new List<EnemyAI>();
            if (sm == null) return list;
            foreach (var id in toClear) if (sm.SpawnedObjects.TryGetValue(id, out var no) && no != null && no.TryGetComponent<EnemyAI>(out var e) && !e.isEnemyDead) list.Add(e);
            return list;
        }

        // asks: 1-3 buy (Buy + 1), 11 use Ship Witchstone, 12 use Ship Pheromones
        static void Ask(int what)
        {
            var nm = NetworkManager.Singleton;
            if (nm == null) return;
            if (nm.IsServer) { HostDo(NetworkManager.ServerClientId, what); return; }
            using (var w = new FastBufferWriter(8, Allocator.Temp)) { w.WriteValueSafe(what); nm.CustomMessagingManager.SendNamedMessage(AskMsg, NetworkManager.ServerClientId, w); }
        }

        static void HostDo(ulong from, int what)
        {
            if (what >= 1 && what <= 5)
            {
                var b = (Buy)(what - 1);
                var term = Object.FindObjectOfType<Terminal>();
                int price = Price(b);
                if (term == null || !ForSale(b) || term.groupCredits < price) return;
                term.groupCredits -= price;
                term.SyncGroupCreditsClientRpc(term.groupCredits, term.numberOfItemsInDropship);
                if (b >= Buy.Witch) Deliver(b == Buy.Witch ? GearItems.WitchItem : GearItems.PheroItem);
                else { bought[(int)b] = true; Save(); Changed(); }
                Plugin.Log.LogInfo($"Gear: {NameOf(b)} bought for ${price} by {Hunt.PlayerName((int)PlayerOf(from))}");
                return;
            }
            bool witch = what == 11;
            if (!witch && what != 12) return;
            var sor = StartOfRound.Instance;
            string why = !(witch ? ShipWitchUnlocked : ShipPheroUnlocked) ? "isn't unlocked"
                : sor == null || !sor.shipHasLanded || sor.inShipPhase || sor.shipIsLeaving ? "only works while the ship is on a moon"
                : (witch ? witchUsed >= HostRules.Value(ShipWitchUses) : pheroUsed >= HostRules.Value(ShipPheroUses)) ? "is used up for today" : null;
            if (why != null) { Plugin.Log.LogInfo($"Gear: {(witch ? ShipWitchName : ShipPheroName)} {why}"); return; }
            if (witch) witchUsed++; else pheroUsed++;
            float s = witch ? ShipWitchSeconds.Value : ShipPheroSeconds.Value;
            if (!witch) Lure.ShipRelease(s);
            using (var w = new FastBufferWriter(16, Allocator.Temp)) { w.WriteValueSafe(witch ? 1 : 2); w.WriteValueSafe(s); Hunt.ToClients(FxMsg, w); }
            Fx(witch ? 1 : 2, s);
            Changed();
        }

        // ---------------- a bought Witchstone or bottle: straight into the ship ----------------
        // Bought for credits in this store (Acquire = Store), it appears on the ship's floor at once; with Company R&D it is marked
        // bought, so it can't be researched (the owner's rule: money buys gear, scrap buys progression). Company R&D's own store
        // (Acquire = CompanyRnD) delivers it on the dropship the way it delivers all its gear.
        const string PlaceMsg = "ExterminationCrew.GearPlace";

        static void Deliver(Item it)
        {
            var sor = StartOfRound.Instance;
            if (it?.spawnPrefab == null || sor?.elevatorTransform == null) return;
            var at = sor.shipInnerRoomBounds != null ? sor.shipInnerRoomBounds.bounds.center : sor.elevatorTransform.position;
            at += new Vector3(UnityEngine.Random.Range(-0.6f, 0.6f), 0f, UnityEngine.Random.Range(-0.6f, 0.6f));
            var go = Object.Instantiate(it.spawnPrefab, at, Quaternion.identity, sor.elevatorTransform);
            var g = go.GetComponent<GrabbableObject>();
            g.fallTime = 0f; g.isInShipRoom = true; g.isInElevator = true; g.scrapPersistedThroughRounds = true;
            go.GetComponent<NetworkObject>().Spawn();
            try { crdMarkBought?.Invoke(null, new object[] { g }); } catch { /* Company R&D couldn't mark it bought: the item is delivered all the same */ }
            Place(g, null);
        }

        // our items don't sync their parent: tell every guest the item is in the ship (and again to one who joins later)
        static void Place(GrabbableObject g, ulong? to)
        {
            var nm = NetworkManager.Singleton;
            if (nm?.CustomMessagingManager == null || !nm.IsServer || g == null || !g.IsSpawned) return;
            using (var w = new FastBufferWriter(8, Allocator.Temp))
            {
                w.WriteValueSafe(g.NetworkObjectId);
                if (to.HasValue) { if (to.Value != NetworkManager.ServerClientId) nm.CustomMessagingManager.SendNamedMessage(PlaceMsg, to.Value, w); }
                else Hunt.ToClients(PlaceMsg, w);
            }
        }

        internal static void PlaceAll(ulong to)
        {
            var ship = StartOfRound.Instance?.elevatorTransform;
            if (ship == null) return;
            foreach (var g in Object.FindObjectsOfType<GrabbableObject>())
                if ((g is Witchstone || g is PheromoneBottle) && g.playerHeldBy == null && g.transform.parent == ship) Place(g, to);
        }

        static void Placed(FastBufferReader r)
        {
            r.ReadValueSafe(out ulong id);
            var sor = StartOfRound.Instance;
            if (sor == null || !NetworkManager.Singleton.SpawnManager.SpawnedObjects.TryGetValue(id, out var no) || no == null) return;
            var g = no.GetComponent<GrabbableObject>();
            if (g == null || g.playerHeldBy != null || g.transform.parent == sor.elevatorTransform) return;
            g.transform.SetParent(sor.elevatorTransform, true);
            g.isInElevator = true; g.isInShipRoom = true; g.scrapPersistedThroughRounds = true;
            g.startFallingPosition = g.transform.localPosition;
            g.FallToGround(false, false);
        }

        static ulong PlayerOf(ulong client)
        {
            var all = StartOfRound.Instance?.allPlayerScripts;
            if (all != null) foreach (var p in all) if (p != null && p.actualClientId == client && (p.isPlayerControlled || p.isPlayerDead)) return p.playerClientId;
            return 0;
        }

        /// <summary>Everyone: a ship upgrade was used.</summary>
        static void Fx(int kind, float s)
        {
            if (kind == 1)
            {
                Sight.Show(s);
                Tip(ShipWitchName, $"Every monster on your side of the walls glows for {s:0} seconds.");
                Api.RaiseWitchstone(null);
            }
            else Tip(ShipPheroName, s <= 0f ? "Monsters are drawn to the ship and the main entrance for the rest of the day." : $"Monsters are drawn to the ship and the main entrance for {s:0} seconds.");
        }

        internal static void Tip(string head, string body) { try { HUDManager.Instance?.DisplayTip(head, body); } catch { /* no HUD (a tip while the lobby is closing): nothing to show it on */ } }

        /// <summary>Host (API): a ship upgrade's effect without the terminal or the daily limit.</summary>
        internal static void HostFx(bool witch, float seconds)
        {
            if (!Hunt.IsServer) return;
            if (!witch) Lure.ShipRelease(seconds);
            using (var w = new FastBufferWriter(16, Allocator.Temp)) { w.WriteValueSafe(witch ? 1 : 2); w.WriteValueSafe(seconds); Hunt.ToClients(FxMsg, w); }
            Fx(witch ? 1 : 2, seconds);
            Changed();
        }

        // ---------------- the terminal ----------------
        static TerminalNode node;

        static TerminalNode Page(string text)
        {
            if (node == null) { node = ScriptableObject.CreateInstance<TerminalNode>(); node.name = "ExterminationCrewGear"; node.hideFlags = HideFlags.HideAndDontSave; }
            node.clearPreviousText = true; node.maxCharactersToType = 35;
            node.displayText = "\n\n\n" + text + "\n\n";
            return node;
        }

        static string Words(string typed) => string.Join(" ", new string((typed ?? "").ToLowerInvariant().Where(ch => char.IsLetter(ch) || ch == ' ').ToArray()).Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries));

        // Patched early because the game turns what was typed into a page here: the gear's own words are answered before the game's store reads them.
        [HarmonyPrefix, HarmonyPatch(typeof(Terminal), nameof(Terminal.ParsePlayerSentence)), HarmonyPriority(Priority.High)]
        static bool Parse(Terminal __instance, ref TerminalNode __result)
        {
            if (!Plugin.On || __instance.currentNode != null && __instance.currentNode.overrideOptions) return true;
            string all = __instance.screenText != null ? __instance.screenText.text : "";
            if (__instance.textAdded <= 0 || __instance.textAdded > all.Length) return true;
            string w = Words(all.Substring(all.Length - __instance.textAdded));
            TerminalNode answer = null;
            switch (w)
            {
                case "hunt": case "hunt list": case "huntlist": answer = Page(HuntPage()); break;
                case "witchstone": case "ship witchstone": if (!ShipWitchOff) answer = Page(Use(true)); break;
                case "pheromones": case "ship pheromones": case "pheromone": if (!ShipPheroOff) answer = Page(Use(false)); break;
                case "buy ship witchstone": if (!ShipWitchOff) answer = Page(Purchase(__instance, Buy.ShipWitch)); break;
                case "buy ship pheromones": if (!ShipPheroOff) answer = Page(Purchase(__instance, Buy.ShipPhero)); break;
                // the gear items: with CompanyRnD, Company R&D's store answers (its own BUY); else ours
                case "buy witchstone": case "buy witchstones": if (Mode(Buy.Witch) != ByResearch) answer = Page(Purchase(__instance, Buy.Witch)); break;
                case "buy pheromones": case "buy pheromone": if (Mode(Buy.Phero) != ByResearch) answer = Page(Purchase(__instance, Buy.Phero)); break;
                case "buy hunt list": case "buy hunt": answer = Page(Purchase(__instance, Buy.Hunt)); break;
            }
            if (answer == null) return true;
            __result = answer;
            return false;
        }

        static string HowToGet(Buy b)
        {
            string m = Mode(b);
            if (m == Never) return $"{NameOf(b)} is turned off for this crew.";
            if (b == Buy.Hunt && HuntByResearch || b != Buy.Hunt && m == ByResearch) return $"Research {NameOf(b)} with Company R&D (paid in scrap) to unlock it.";
            return $"Buy it in the store: BUY {NameOf(b).ToUpperInvariant()} (${Price(b)}).";
        }

        static string Use(bool witch)
        {
            var b = witch ? Buy.ShipWitch : Buy.ShipPhero;
            string name = NameOf(b).ToUpperInvariant();
            if (!(witch ? ShipWitchUnlocked : ShipPheroUnlocked)) return $"{name}\n\nYour ship doesn't have it yet. {HowToGet(b)}";
            var sor = StartOfRound.Instance;
            if (sor == null || !sor.shipHasLanded || sor.inShipPhase || sor.shipIsLeaving) return $"{name}\n\nIt only works while the ship is on a moon.";
            int uses = witch ? HostRules.Value(ShipWitchUses) : HostRules.Value(ShipPheroUses), used = witch ? witchUsed : pheroUsed;
            if (used >= uses) return $"{name}\n\nUsed up for today ({uses} a day). It's ready again on the next moon.";
            Ask(witch ? 11 : 12);
            return witch ? $"{name}\n\nActivated. Everyone on the moon sees the monsters on their side of the walls glow." : $"{name}\n\nReleased. Monsters that see nobody head for the ship and the main entrance.";
        }

        static string Purchase(Terminal term, Buy b)
        {
            string name = NameOf(b);
            if (b == Buy.Hunt && HostRules.Value(HuntUnlock) == Free) return "The HUNT page is free: type HUNT.";
            if (!ForSale(b)) return (b == Buy.Hunt ? HuntUnlocked : b == Buy.ShipWitch ? ShipWitchUnlocked : b == Buy.ShipPhero ? ShipPheroUnlocked : false) ? $"Your ship already has {name}." : $"{name} isn't sold here. {HowToGet(b)}";
            int price = Price(b);
            if (term.groupCredits < price) return $"You don't have enough credits. {name} costs ${price}, and you have ${term.groupCredits}.";
            Ask((int)b + 1);
            if (b >= Buy.Witch) return $"Bought a {(b == Buy.Witch ? "Witchstone" : "bottle of Pheromones")} for ${price}. It's waiting on the ship's floor.";
            return $"Bought {name} for ${price}. It stays with the ship.\n\n" + (b == Buy.Hunt ? "Type HUNT to see the monsters still to kill." : $"Use it from this terminal: {(b == Buy.ShipWitch ? "WITCHSTONE" : "PHEROMONES")}.");
        }

        internal static string HuntPage()
        {
            string s = "HUNT LIST\n\n";
            if (!HuntUnlocked) return s + "Your ship doesn't have the hunt list yet. " + HowToGet(Buy.Hunt);
            var c = Hunt.Now;
            if (!c.OnMoon) return s + "You aren't on a moon with monsters right now.";
            var left = MonstersToClear();
            s += $"Monsters still to kill for a full clear: {left.Count}\n";
            if (c.Cleared) s += "MOON CLEARED!\n";
            else if (c.LastHour >= 24) s += "Monsters keep spawning until midnight here, so this moon can't be cleared.\n";
            else if (!c.SpawningOver) s += $"More can come until {Names.Clock(c.LastHour)}.\n";
            foreach (var (head, inside) in new[] { ("INSIDE", true), ("OUTSIDE", false) })
            {
                var here = left.Where(e => e.isOutside != inside).GroupBy(Shown).OrderByDescending(g => g.Count()).ThenBy(g => g.Key).ToList();
                s += $"\n{head} ({here.Sum(g => g.Count())})\n";
                if (here.Count == 0) s += "  none\n";
                foreach (var g in here) s += $"* {g.Key}{(g.Count() > 1 ? $" x{g.Count()}" : "")}\n";
            }
            return s.TrimEnd('\n');
        }

        static string Shown(EnemyAI e)
        {
            var scan = e.GetComponentInChildren<ScanNodeProperties>();
            return scan != null && !string.IsNullOrEmpty(scan.headerText) ? scan.headerText : Names.Describe(e);
        }

        /// <summary>The store page: the purchases for sale, at the end of the item list (Store Sections moves them to EXTERMINATION).</summary>
        [HarmonyPrefix, HarmonyPatch(typeof(Terminal), "TextPostProcess")]
        static void StoreLines(ref string modifiedDisplayText)
        {
            const string items = "[buyableItemsList]";
            if (!Plugin.On || modifiedDisplayText == null || !modifiedDisplayText.Contains(items)) return;
            string add = "";
            foreach (Buy b in new[] { Buy.Witch, Buy.Phero, Buy.ShipWitch, Buy.ShipPhero, Buy.Hunt }) if (ForSale(b)) add += $"\n* {NameOf(b)}  //  Price: ${Price(b)}";
            if (add.Length > 0) modifiedDisplayText = modifiedDisplayText.Replace(items, items + add);
        }

        /// <summary>The OTHER page lists the commands, after MONSTERS.</summary>
        [HarmonyPostfix, HarmonyPatch(typeof(Terminal), nameof(Terminal.TextPostProcess)), HarmonyPriority(Priority.Low)]
        static void Help(ref string __result)
        {
            if (!Plugin.On || __result == null || __result.Contains(">HUNT")) return;
            const string after = ">MONSTERS\nHow many monsters are left to kill today.\n\n";
            int at = __result.IndexOf(after, StringComparison.Ordinal);
            if (at < 0) return;
            string ship = ShipWitchOff && ShipPheroOff ? "" : ShipWitchOff ? ">PHEROMONES\nUse the ship's Pheromones upgrade.\n\n"
                : ShipPheroOff ? ">WITCHSTONE\nUse the ship's Witchstone upgrade.\n\n" : ">WITCHSTONE / PHEROMONES\nUse the ship's Witchstone or Pheromones upgrade.\n\n";
            __result = __result.Insert(at + after.Length, ">HUNT\nThe monsters still to kill for a full clear, inside and outside.\n\n" + ship);
        }
    }
}
