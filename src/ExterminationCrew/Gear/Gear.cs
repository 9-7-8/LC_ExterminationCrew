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
    /// <summary>0.4.39: the hunter's gear. Two scrap items (the Witchstone and Monster Pheromones, <see cref="GearItems"/>), their ship
    /// versions, used from the ship's terminal, and the HUNT page that lists the monsters still to kill for a full clear.
    /// The owner's rule for her pack: money buys gear, scrap buys progression. So the ship versions are Company R&amp;D research
    /// projects (paid in scrap) when Company R&amp;D is installed, and store purchases (paid in credits) without it. The HUNT page is free
    /// by default; it can be put behind research or a purchase. The host decides everything and tells everyone.</summary>
    [HarmonyPatch]
    internal static class Gear
    {
        // ---------------- settings ----------------
        internal static ConfigEntry<int> WitchRarity, PheroRarity, WitchMin, WitchMax, PheroMin, PheroMax, WitchCharges, OrdersPerFrame,
            ShipWitchUses, ShipPheroUses, ShipWitchPrice, ShipPheroPrice, HuntPrice;
        internal static ConfigEntry<float> WitchSeconds, WitchWeight, PheroWeight, ShipWitchSeconds, ShipPheroSeconds;
        internal static ConfigEntry<string> HuntUnlock;

        internal const string ShipWitchId = "ec_ship_witchstone", ShipPheroId = "ec_ship_pheromones", HuntId = "ec_hunt_list";
        internal const string ShipWitchName = "Ship Witchstone", ShipPheroName = "Ship Pheromones", HuntName = "Hunt list";
        const string StoreGuid = "nine78.storesections", Section = "EXTERMINATION";

        internal static void Bind(ConfigFile cfg)
        {
            const string W = "Witchstone", P = "Pheromones", S = "Ship upgrades";
            WitchRarity = cfg.Bind(W, "Rarity", 6, new ConfigDescription("How often a Witchstone is among a moon's scrap (the game's rarity weight; most vanilla scrap is 5 to 60). 0 = never. The host's setting counts.", new AcceptableValueRange<int>(0, 100)));
            WitchMin = cfg.Bind(W, "MinValue", 40, new ConfigDescription("Least a Witchstone is worth (credits, at the game's usual scrap value).", new AcceptableValueRange<int>(0, 1000)));
            WitchMax = cfg.Bind(W, "MaxValue", 80, new ConfigDescription("Most a Witchstone is worth.", new AcceptableValueRange<int>(0, 1000)));
            WitchCharges = cfg.Bind(W, "Charges", 3, new ConfigDescription("Uses on a full charge. It charges at the ship's charger like a flashlight. The host's setting counts.", new AcceptableValueRange<int>(1, 20)));
            WitchSeconds = cfg.Bind(W, "Seconds", 20f, new ConfigDescription("How long one use shows the monsters (seconds): every live monster on your side of the walls glows white through walls, wherever it is (inside the facility only inside ones, outside only outside ones). Only the one who used it sees it. The host's setting counts.", new AcceptableValueRange<float>(1f, 300f)));
            WitchWeight = cfg.Bind(W, "WeightPounds", 5f, new ConfigDescription("How heavy a Witchstone is (pounds). Read at start.", new AcceptableValueRange<float>(0f, 100f)));
            PheroRarity = cfg.Bind(P, "Rarity", 6, new ConfigDescription("How often Monster Pheromones are among a moon's scrap (rarity weight). 0 = never. The host's setting counts.", new AcceptableValueRange<int>(0, 100)));
            PheroMin = cfg.Bind(P, "MinValue", 30, new ConfigDescription("Least a bottle of Pheromones is worth (credits, at the game's usual scrap value).", new AcceptableValueRange<int>(0, 1000)));
            PheroMax = cfg.Bind(P, "MaxValue", 70, new ConfigDescription("Most a bottle of Pheromones is worth.", new AcceptableValueRange<int>(0, 1000)));
            PheroWeight = cfg.Bind(P, "WeightPounds", 3f, new ConfigDescription("How heavy a bottle of Pheromones is (pounds). Read at start.", new AcceptableValueRange<float>(0f, 100f)));
            OrdersPerFrame = cfg.Bind(P, "OrdersPerFrame", 4, new ConfigDescription("While pheromones are out, how many monsters each game sends towards them per frame at most (each monster's own AI step asks; the orders are spread over the next frames). Lower = lighter on big packs of monsters. The host's setting counts.", new AcceptableValueRange<int>(1, 50)));
            ShipWitchSeconds = cfg.Bind(S, "ShipWitchstoneSeconds", 30f, new ConfigDescription("Ship Witchstone, used at the ship's terminal (WITCHSTONE): everyone on the moon sees the monsters on their own side glow for this long. The host's setting counts.", new AcceptableValueRange<float>(1f, 600f)));
            ShipWitchUses = cfg.Bind(S, "ShipWitchstoneUsesPerDay", 1, new ConfigDescription("How many times a day Ship Witchstone can be used. The host's setting counts.", new AcceptableValueRange<int>(1, 20)));
            ShipWitchPrice = cfg.Bind(S, "ShipWitchstonePrice", 400, new ConfigDescription("Without Company R&D: what Ship Witchstone costs in the store (with it, it's researched with scrap). The host's setting counts.", new AcceptableValueRange<int>(0, 10000)));
            ShipPheroSeconds = cfg.Bind(S, "ShipPheromonesSeconds", 120f, new ConfigDescription("Ship Pheromones, used at the ship's terminal (PHEROMONES): monsters that see nobody are drawn to the ship (outside) and to the main entrance (inside) for this long. 0 = the rest of the day. The host's setting counts.", new AcceptableValueRange<float>(0f, 1200f)));
            ShipPheroUses = cfg.Bind(S, "ShipPheromonesUsesPerDay", 1, new ConfigDescription("How many times a day Ship Pheromones can be used. The host's setting counts.", new AcceptableValueRange<int>(1, 20)));
            ShipPheroPrice = cfg.Bind(S, "ShipPheromonesPrice", 350, new ConfigDescription("Without Company R&D: what Ship Pheromones cost in the store. The host's setting counts.", new AcceptableValueRange<int>(0, 10000)));
            HuntUnlock = cfg.Bind("Terminal", "HuntListUnlock", "Free", new ConfigDescription("The HUNT page (the monsters still to kill for a full clear, inside and outside): Free; CompanyRnD = researched with Company R&D (a store purchase if it isn't installed); Store = bought in the store. The host's setting counts.", new AcceptableValueList<string>("Free", "CompanyRnD", "Store")));
            HuntPrice = cfg.Bind("Terminal", "HuntListPrice", 150, new ConfigDescription("With HuntListUnlock = Store: what the HUNT page costs. The host's setting counts.", new AcceptableValueRange<int>(0, 10000)));
            HostRules.Add(WitchRarity, PheroRarity, WitchCharges, WitchSeconds, OrdersPerFrame, ShipWitchSeconds, ShipWitchUses, ShipWitchPrice, ShipPheroSeconds, ShipPheroUses, ShipPheroPrice, HuntUnlock, HuntPrice);
            foreach (var e in new ConfigEntryBase[] { WitchMin, WitchMax, PheroMin, PheroMax }) ((ConfigEntry<int>)e).SettingChanged += (_, __) => GearItems.Values();
            HuntUnlock.SettingChanged += (_, __) => HideHuntProject();
            HostRules.Changed += HideHuntProject;
        }

        internal static readonly string[] LiveKeys =
        {
            "Witchstone/Rarity", "Witchstone/MinValue", "Witchstone/MaxValue", "Witchstone/Charges", "Witchstone/Seconds",
            "Pheromones/Rarity", "Pheromones/MinValue", "Pheromones/MaxValue", "Pheromones/OrdersPerFrame",
            "Ship upgrades/ShipWitchstoneSeconds", "Ship upgrades/ShipWitchstoneUsesPerDay", "Ship upgrades/ShipWitchstonePrice",
            "Ship upgrades/ShipPheromonesSeconds", "Ship upgrades/ShipPheromonesUsesPerDay", "Ship upgrades/ShipPheromonesPrice",
            "Terminal/HuntListUnlock", "Terminal/HuntListPrice",
        };

        // ---------------- Company R&D (soft) ----------------
        static Type crdApi;
        static MethodInfo crdResearched, crdHide, crdShow;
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
                    if (add == null || crdResearched == null) { crdApi = null; crdResearched = null; }
                    else
                    {
                        add.Invoke(null, new object[] { ShipWitchId, ShipWitchName, "Use WITCHSTONE at the ship's terminal: everyone on the moon sees the monsters on their side glow through walls for a while. Once a day.", new string[0], new[] { GearItems.WitchName, "Magnifying glass", "Laser pointer", "Old phone" } });
                        add.Invoke(null, new object[] { ShipPheroId, ShipPheroName, "Use PHEROMONES at the ship's terminal: monsters that see nobody come to the ship (outside) and the main entrance (inside) for a while. Once a day.", new string[0], new[] { GearItems.PheroName, "Perfume bottle", "Chemical jug", "Bottles" } });
                        add.Invoke(null, new object[] { HuntId, HuntName, "The HUNT page on the terminal lists the monsters still to kill for a full clear, inside and outside.", new string[0], new[] { "Clipboard", "Sticky note", "Old phone", "Magnifying glass" } });
                        foreach (var id in new[] { ShipWitchId, ShipPheroId, HuntId }) section?.Invoke(null, new object[] { id, "gear" });
                        HideHuntProject();
                        Plugin.Log.LogInfo("Gear: Ship Witchstone, Ship Pheromones and the Hunt list are Company R&D research projects");
                    }
                }
                catch (Exception e) { crdApi = null; crdResearched = null; Plugin.Log.LogWarning("Gear: couldn't add the research to Company R&D: " + (e.InnerException ?? e).Message); }
            }
            if (!Crd) Plugin.Log.LogWarning("Gear: Company R&D isn't installed (or has no research API): Ship Witchstone and Ship Pheromones are sold in the store instead of researched");
            StoreSections();
        }

        static void HideHuntProject()
        {
            if (!Crd || crdHide == null || crdShow == null) return;
            try
            {
                bool research = HostRules.Value(HuntUnlock) == "CompanyRnD";
                (research ? crdShow : crdHide).Invoke(null, new object[] { HuntId, "Extermination Crew: Terminal/HuntListUnlock isn't CompanyRnD" });
            }
            catch { }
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
                foreach (var name in new[] { ShipWitchName, ShipPheroName, HuntName }) set.Invoke(null, new object[] { name, Section });
            }
            catch (Exception e) { Plugin.Log.LogWarning("Couldn't give Extermination Crew its Store Sections section: " + e.Message); }
        }

        // ---------------- what the crew has ----------------
        enum Buy { ShipWitch = 0, ShipPhero = 1, Hunt = 2 }
        static readonly bool[] bought = new bool[3];
        static readonly string[] SaveKeys = { "ExterminationCrew_ShipWitchstone", "ExterminationCrew_ShipPheromones", "ExterminationCrew_HuntList" };
        static int witchUsed, pheroUsed;   // today (the host's count, sent to everyone)
        static readonly List<ulong> toClear = new List<ulong>();   // a guest: the host's list of monsters that count, alive

        internal static bool ShipWitchUnlocked => Crd ? Researched(ShipWitchId) || bought[0] : bought[0];
        internal static bool ShipPheroUnlocked => Crd ? Researched(ShipPheroId) || bought[1] : bought[1];
        internal static string Unlock() => HostRules.Value(HuntUnlock);
        static bool HuntByResearch => HostRules.Value(HuntUnlock) == "CompanyRnD" && Crd;
        static bool HuntByStore => HostRules.Value(HuntUnlock) == "Store" || HostRules.Value(HuntUnlock) == "CompanyRnD" && !Crd;
        internal static bool HuntUnlocked => HostRules.Value(HuntUnlock) == "Free" || (HuntByResearch ? Researched(HuntId) : bought[2]);
        static bool ForSale(Buy b) => b == Buy.Hunt ? HuntByStore && !bought[2] : !Crd && !bought[(int)b];
        static int Price(Buy b) => b == Buy.ShipWitch ? HostRules.Value(ShipWitchPrice) : b == Buy.ShipPhero ? HostRules.Value(ShipPheroPrice) : HostRules.Value(HuntPrice);
        static string NameOf(Buy b) => b == Buy.ShipWitch ? ShipWitchName : b == Buy.ShipPhero ? ShipPheroName : HuntName;

        // ---------------- the day ----------------
        [HarmonyPrefix, HarmonyPatch(typeof(RoundManager), nameof(RoundManager.LoadNewLevel))]
        static void NewDay(SelectableLevel newLevel)
        {
            Lure.DayOver(); Sight.Stop();
            if (!Hunt.IsServer) return;
            witchUsed = pheroUsed = 0;
            if (Plugin.On) GearItems.OnMoon(newLevel);
            Changed();
        }

        [HarmonyPostfix, HarmonyPatch(typeof(StartOfRound), nameof(StartOfRound.ShipHasLeft))]
        static void DayOver() { Lure.DayOver(); Sight.Stop(); if (Hunt.IsServer) Changed(); }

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
            }
            dirty = true;
        }

        [HarmonyPrefix, HarmonyPatch(typeof(StartOfRound), "OnDestroy")]
        static void Unhook()
        {
            var msg = NetworkManager.Singleton?.CustomMessagingManager;
            if (msg != null) foreach (var m in new[] { StateMsg, AskMsg, FxMsg }) msg.UnregisterNamedMessageHandler(m);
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
            if (Hunt.IsServer) return Hunt.All.Where(t => !t.Dead && t.Ai != null && !t.Ai.isEnemyDead && Hunt.Counts(t.Ai)).Select(t => t.Ai).ToList();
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
            if (what >= 1 && what <= 3)
            {
                var b = (Buy)(what - 1);
                var term = Object.FindObjectOfType<Terminal>();
                int price = Price(b);
                if (term == null || !ForSale(b) || term.groupCredits < price) return;
                term.groupCredits -= price;
                term.SyncGroupCreditsClientRpc(term.groupCredits, term.numberOfItemsInDropship);
                bought[(int)b] = true; Save(); Changed();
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
            var nm = NetworkManager.Singleton;
            using (var w = new FastBufferWriter(16, Allocator.Temp)) { w.WriteValueSafe(witch ? 1 : 2); w.WriteValueSafe(s); Hunt.ToClients(FxMsg, w); }
            Fx(witch ? 1 : 2, s);
            Changed();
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

        internal static void Tip(string head, string body) { try { HUDManager.Instance?.DisplayTip(head, body); } catch { } }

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
                case "witchstone": case "ship witchstone": answer = Page(Use(true)); break;
                case "pheromones": case "ship pheromones": case "pheromone": answer = Page(Use(false)); break;
                case "buy ship witchstone": answer = Page(Purchase(__instance, Buy.ShipWitch)); break;
                case "buy ship pheromones": answer = Page(Purchase(__instance, Buy.ShipPhero)); break;
                case "buy hunt list": case "buy hunt": answer = Page(Purchase(__instance, Buy.Hunt)); break;
            }
            if (answer == null) return true;
            __result = answer;
            return false;
        }

        static string HowToGet(Buy b)
        {
            if (b == Buy.Hunt && HuntByResearch || b != Buy.Hunt && Crd) return $"Research {NameOf(b)} with Company R&D (paid in scrap) to unlock it.";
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
            if (b == Buy.Hunt && HostRules.Value(HuntUnlock) == "Free") return "The HUNT page is free: type HUNT.";
            if (!ForSale(b)) return (b == Buy.Hunt ? HuntUnlocked : b == Buy.ShipWitch ? ShipWitchUnlocked : ShipPheroUnlocked) ? $"Your ship already has {name}." : $"{name} isn't sold here. {HowToGet(b)}";
            int price = Price(b);
            if (term.groupCredits < price) return $"You don't have enough credits. {name} costs ${price}, and you have ${term.groupCredits}.";
            Ask((int)b + 1);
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
            foreach (Buy b in new[] { Buy.ShipWitch, Buy.ShipPhero, Buy.Hunt }) if (ForSale(b)) add += $"\n* {NameOf(b)}  //  Price: ${Price(b)}";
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
            __result = __result.Insert(at + after.Length, ">HUNT\nThe monsters still to kill for a full clear, inside and outside.\n\n>WITCHSTONE / PHEROMONES\nUse the ship's Witchstone or Pheromones upgrade.\n\n");
        }
    }
}
