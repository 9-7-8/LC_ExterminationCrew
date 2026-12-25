using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using HarmonyLib;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;

namespace ExterminationCrew
{
    /// <summary>Killed monsters leave a body you can carry back and sell (5hx: this takes over the Sell Bodies fork). The body
    /// is the monster's own model as it lay dead (her pick, 2026-12-10: "Our own bodies"), shrunk to a size a person can carry, so
    /// modded monsters get their own body too. Values, weights, two-handedness and which monsters leave a body are settings,
    /// with Sell Bodies' defaults; Masked leave their mask. Bodies come on top of the scrap a kill drops (her Q52).</summary>
    internal static class Bodies
    {
        const string BodyMsg = "ExterminationCrew.Body", AskMsg = "ExterminationCrew.BodyAsk";

        // ---------------- settings, read as tables ----------------
        // Sell Bodies' defaults (Entity378's SellBodiesFixed 1.14.1, the fork's settings), by the game's monster names.
        internal const string DefaultValues = "Centipede = 45-70, Hoarding bug = 55-90, Bunker Spider = 70-110, Crawler = 120-160, Nutcracker = 125-150, " +
            "Flowerman = 100-140, Baboon hawk = 105-155, MouthDog = 175-200, Spring = 145-195, Girl = 200-250, ForestGiant = 225-275, Jester = 215-245, " +
            "Blob = 75-120, Puffer = 85-105, Manticoil = 10-15, RadMech = 250-300, Tulip Snake = 25-40, Clay Surgeon = 150-200, Bush Wolf = 125-150, " +
            "Maneater = 120-145, Stingray = 45-60, Cadaver Bloom = 115-130, Feiopar = 145-160";
        internal const string DefaultModdedValues = "1 = 75-100, 2 = 125-150, 3 = 175-200";
        // Urchin = 1 (the owner, 2026-12-18: "urchin bodies should weigh WAY less, like nearly nothing"; it was 35, the unlisted default)
        internal const string DefaultWeights = "Centipede = 35, Hoarding bug = 50, Bunker Spider = 69, Crawler = 85, Nutcracker = 90, Flowerman = 80, " +
            "Baboon hawk = 105, MouthDog = 130, Spring = 100, Girl = 7, ForestGiant = 90, Jester = 100, Blob = 55, Puffer = 75, Manticoil = 12, " +
            "RadMech = 65, Tulip Snake = 7, Clay Surgeon = 80, Bush Wolf = 35, Maneater = 35, Stingray = 35, Cadaver Bloom = 26, Feiopar = 47, Urchin = 1";
        internal const string OldDefaultWeights = "Centipede = 35, Hoarding bug = 50, Bunker Spider = 69, Crawler = 85, Nutcracker = 90, Flowerman = 80, " +
            "Baboon hawk = 105, MouthDog = 130, Spring = 100, Girl = 7, ForestGiant = 90, Jester = 100, Blob = 55, Puffer = 75, Manticoil = 12, " +
            "RadMech = 65, Tulip Snake = 7, Clay Surgeon = 80, Bush Wolf = 35, Maneater = 35, Stingray = 35, Cadaver Bloom = 26, Feiopar = 47";
        internal const string DefaultModdedWeights = "1 = 35, 2 = 55, 3 = 90";
        internal const string DefaultTwoHanded = "Hoarding bug, Bunker Spider, Crawler, Nutcracker, MouthDog, Baboon hawk, Flowerman, Spring, Jester, Blob, Puffer, Clay Surgeon, Feiopar";

        /// <summary>"Name = a-b, ..." or "Name = n, ..." as a lookup by normalised name.</summary>
        static Dictionary<string, string> Table(string s)
        {
            var d = new Dictionary<string, string>();
            foreach (var part in Names.Split(s))
            {
                int eq = part.IndexOf('=');
                if (eq <= 0) continue;
                d[Names.Norm(part.Substring(0, eq))] = part.Substring(eq + 1).Trim();
            }
            return d;
        }

        static string Find(Dictionary<string, string> table, EnemyAI e, string enemyName)
        {
            if (e != null) foreach (var n in Names.Of(e)) if (table.TryGetValue(n, out var v)) return v;
            return table.TryGetValue(Names.Norm(enemyName), out var w) ? w : null;
        }

        static string Modded(Dictionary<string, string> table, float power)
        {
            string key = power <= 1f ? "1" : power <= 2f ? "2" : "3";
            return table.TryGetValue(key, out var v) ? v : null;
        }

        static bool Range(string s, out int lo, out int hi)
        {
            lo = hi = 0;
            if (s == null) return false;
            var p = s.Split('-');
            if (!int.TryParse(p[0].Trim(), out lo)) return false;
            hi = p.Length > 1 && int.TryParse(p[1].Trim(), out var h) ? h : lo;
            if (hi < lo) (lo, hi) = (hi, lo);
            return true;
        }

        /// <summary>A known monster (its own line in BodyValues, or a body value in the monster table)? Otherwise its body is valued by power level.</summary>
        internal static bool Listed(EnemyAI e, string enemyName) => Find(Table(Plugin.BodyValues.Value), e, enemyName) != null || Hand(e, enemyName)?.BodyMin != null || Shipped(e) != null;

        /// <summary>The body value monsters.json gives this monster (the monsters that ship unkillable, priced for their new health), or null.</summary>
        static string Shipped(EnemyAI e)
        {
            var v = e?.enemyType != null ? MonsterDatabase.Of(e.enemyType)?.bodyValue : null;
            return string.IsNullOrWhiteSpace(v) ? null : v.Trim();
        }

        /// <summary>The lines of a "Name = value" setting the pack added or changed (its own choices, which beat the monster table).</summary>
        static Dictionary<string, string> PackLines(BepInEx.Configuration.ConfigEntry<string> e)
        {
            var def = Table(e.DefaultValue as string);
            return Table(e.Value).Where(kv => !def.TryGetValue(kv.Key, out var d) || d.Replace(" ", "") != kv.Value.Replace(" ", "")).ToDictionary(kv => kv.Key, kv => kv.Value);
        }

        /// <summary>The monster table's entry (API or ecstats.json) for a monster, by the live monster or its name.</summary>
        static MonsterStats Hand(EnemyAI e, string enemyName) => (e != null ? MonsterTable.For(e) : null) ?? MonsterTable.Get(Names.Norm(enemyName), out _);

        // ---------------- harmless monsters ----------------
        // her words (2026-12-12): "all the F tier mob bodies need to be worth WAY less, the urchins multiply on their own"
        internal static bool Harmless(EnemyAI e) => e?.enemyType != null && (Danger.IsF(e.enemyType) || Names.In(e, Plugin.HarmlessExtra));

        /// <summary>A harmless monster's body or drop: a roll in its range, every kill (her words, 2026-12-12: "there should never be a
        /// daily limit on monsters").</summary>
        internal static int HarmlessValue(string range)
        {
            if (!Range(range, out int lo, out int hi)) { lo = 4; hi = 10; }
            return Random.Range(lo, hi + 1);
        }

        internal static bool Wanted(EnemyAI e)
        {
            if (!Plugin.BodiesOn.Value || e?.enemyType == null || Names.In(e, Plugin.NoBody)) return false;
            if (IsMasked(e)) return Plugin.MaskedMask.Value;
            return Listed(e, e.enemyType.enemyName) || Plugin.ModdedBodies.Value;
        }

        static bool IsMasked(EnemyAI e) => e is MaskedPlayerEnemy;

        /// <summary>The price the way Sell Bodies works it out: a roll in the range, times the multipliers.</summary>
        internal static int Price(EnemyAI e, string enemyName, float power)
        {
            // first found: a line the pack added to BodyValues; a name the pack added to HarmlessMonsters; the monster table (API, then
            // ecstats.json); harmless (tier F or the default HarmlessMonsters); monsters.json's bodyValue; EC's own BodyValues;
            // UnlistedBodyValues by power level
            var s = Find(PackLines(Plugin.BodyValues), e, enemyName);
            if (s == null && e != null && Names.InAdded(e, Plugin.HarmlessExtra)) return HarmlessValue(Plugin.HarmlessBodyValues.Value);
            var hand = s == null ? Hand(e, enemyName) : null;
            if (hand?.BodyMin != null) s = $"{hand.BodyMin}-{hand.BodyMax}";
            if (s == null && Harmless(e)) return HarmlessValue(Plugin.HarmlessBodyValues.Value);
            s = s ?? Shipped(e) ?? Find(Table(Plugin.BodyValues.Value), e, enemyName) ?? Modded(Table(Plugin.ModdedBodyValues.Value), power);
            if (!Range(s, out int lo, out int hi)) { lo = 75; hi = 100; }
            int roll = Random.Range(lo, hi);   // as Sell Bodies: the top of the range is never rolled
            float m = Plugin.BodyMultiplier.Value;
            var level = StartOfRound.Instance?.currentLevel;
            if (Plugin.MoonDangerMultiplier.Value && level != null) m *= 1f + (level.maxEnemyPowerCount + level.maxOutsideEnemyPowerCount - 10) / 100f;
            if (Plugin.GameScrapMultiplier.Value && RoundManager.Instance != null) m *= RoundManager.Instance.scrapValueMultiplier * 2.5f;
            return Mathf.Max(0, (int)(roll * m));
        }

        /// <summary>Weight in pounds (as the game shows it) and two-handedness for this kind of body.</summary>
        internal static void Carry(EnemyType type, out float pounds, out bool twoHanded)
        {
            string name = type != null ? type.enemyName : "";
            float power = type != null ? type.PowerLevel : 1f;
            var hand = MonsterTable.For(type);
            // the pack's own lines, then the monster table, then EC's defaults, then by power level
            var w = Find(PackLines(Plugin.BodyWeights), null, name)
                ?? (hand?.BodyWeight != null ? hand.BodyWeight.Value.ToString(CultureInfo.InvariantCulture) : null)
                ?? Find(Table(Plugin.BodyWeights.Value), null, name) ?? Modded(Table(Plugin.ModdedBodyWeights.Value), power);
            if (w == null || !float.TryParse(w, NumberStyles.Float, CultureInfo.InvariantCulture, out pounds)) pounds = 40f;
            string n = Names.Norm(name);
            var two = Names.Set(Plugin.TwoHandedBodies);
            if (Names.Added(Plugin.TwoHandedBodies).Contains(n)) twoHanded = true;
            else if (Names.Removed(Plugin.TwoHandedBodies).Contains(n)) twoHanded = false;
            else if (hand?.TwoHanded != null) twoHanded = hand.TwoHanded.Value;
            else twoHanded = two.Contains(n) || (Find(Table(Plugin.BodyValues.Value), null, name) == null && hand?.BodyMin == null && Names.Set(Plugin.TwoHandedModdedBodies).Contains(power <= 1f ? "1" : power <= 2f ? "2" : "3"));
        }

        // ---------------- host: a kill ----------------
        internal static void For(Hunt.Tracked t)
        {
            var e = t.Ai;
            if (e == null || !Wanted(e) || Traps.Is(e)) return;   // traps leave no body
            if (IsMasked(e)) { Ticker.Run(Mask((MaskedPlayerEnemy)e, t.At)); return; }
            ulong source = e.NetworkObject != null ? e.NetworkObject.NetworkObjectId : 0;
            int kind = Kinds.Of(e.enemyType);
            int price = Price(e, e.enemyType.enemyName, e.enemyType.PowerLevel);
            bool inside = Drops.Inside(t.At);
            Ticker.Run(Spawn(e, source, kind, price, t.At, inside, t.Name));
        }

        // Measured in the Virox stress test of 2026-12-17 (30 drones dying at once gave one 183 ms frame): bodies come out at most
        // one a frame, in kill order, each after its BodyDelay; a lone kill keeps its timing
        static int lastBodyFrame = -1, queued, burst, burstStart;

        static IEnumerator Spawn(EnemyAI e, ulong source, int kind, int price, Vector3 at, bool inside, string name)
        {
            yield return new WaitForSeconds(Plugin.BodyDelay.Value);
            queued++;
            if (queued == 1) { burst = 0; burstStart = Time.frameCount; }
            while (lastBodyFrame == Time.frameCount) yield return null;
            lastBodyFrame = Time.frameCount;
            queued--; burst++;
            if (queued == 0 && burst > 1) Plugin.Log.LogInfo($"Bodies: {burst} came out one a frame over {Time.frameCount - burstStart + 1} frames");
            if (StartOfRound.Instance == null || RoundManager.Instance == null || !NetworkManager.Singleton.IsServer) yield break;
            if (e != null) at = e.transform.position;
            var go = Object.Instantiate(MonsterBody.Prefab, at + Vector3.up * 0.8f, Quaternion.Euler(0f, Random.Range(0f, 360f), 0f), RoundManager.Instance.spawnedScrapContainer);
            var b = go.GetComponent<MonsterBody>();
            b.Kind = kind; b.Source = source;
            b.fallTime = 0f;
            b.isInFactory = inside;
            go.GetComponent<NetworkObject>().Spawn();
            Values.Set(b, price, true);
            b.Dress();
            Tell(b, null);
            Plugin.Log.LogInfo($"{name} left a body worth {price}");
            Api.RaiseBody(e, b);
            // the corpse goes away (as Sell Bodies does), unless it still holds an item (a Nutcracker's gun)
            if (e != null && e.isEnemyDead && e.GetComponentInChildren<GrabbableObject>() == null)
            {
                yield return null;
                if (e == null) yield break;
                if (e.enemyType != null && e.enemyType.enemyName == "Blob") { e.NetworkObject.Despawn(); yield break; }
                Release(e); // again on the host, just before the move, in case someone got on since it died
                e.transform.position = new Vector3(-10000f, -10000f, -10000f);
                e.SyncPositionToClients();
            }
        }

        /// <summary>A Masked leaves the mask it wore (Comedy or Tragedy), as in Sell Bodies.</summary>
        static IEnumerator Mask(MaskedPlayerEnemy m, Vector3 at)
        {
            yield return new WaitForSeconds(0.1f);
            bool comedy = m != null && m.maskTypes != null && m.maskTypes.Length > 0 && m.maskTypes[0] != null ? m.maskTypes[0].activeSelf : Random.value < 0.5f;
            var item = Names.Item(comedy ? "Comedy" : "Tragedy") ?? Names.Item(comedy ? "Tragedy" : "Comedy");
            if (item == null) { Plugin.Log.LogWarning("No Comedy or Tragedy mask in this game: the Masked left nothing"); yield break; }
            float mult = RoundManager.Instance != null ? RoundManager.Instance.scrapValueMultiplier : 0.4f;
            int value = Mathf.RoundToInt(Random.Range(item.minValue, item.maxValue) * mult);
            var g = Drops.Spawn(item, (m != null ? m.transform.position : at) + Vector3.up * 1.5f, RoundManager.Instance.spawnedScrapContainer, Drops.Inside(at), value, true);
            if (g != null) Plugin.Log.LogInfo($"A Masked left its mask ({item.itemName}) worth {value}");
            Api.RaiseBody(m, g);
        }

        /// <summary>Everyone: a dead Masked's mask is taken off its face (and off the body of a player it took), as in Sell Bodies.</summary>
        [HarmonyPostfix, HarmonyPatch(typeof(MaskedPlayerEnemy), nameof(MaskedPlayerEnemy.KillEnemy))]
        static void MaskOff(MaskedPlayerEnemy __instance)
        {
            if (!Plugin.On || !Plugin.BodiesOn.Value || !Plugin.MaskedMask.Value || __instance == null || Names.In(__instance, Plugin.NoBody)) return;
            foreach (var m in __instance.maskTypes ?? new GameObject[0]) if (m != null) m.SetActive(false);
            var dead = __instance.mimickingPlayer != null && __instance.mimickingPlayer.isPlayerDead ? __instance.mimickingPlayer.deadBody : null;
            var onBody = dead != null ? dead.transform.Find("spine.001/spine.002/spine.003/spine.004/HeadMask") : null;
            if (onBody != null) onBody.gameObject.SetActive(false);
        }

        // ---------------- everyone: what each body is ----------------
        struct Info { public int Kind; public ulong Source; public float Until; }
        static readonly Dictionary<ulong, Info> waiting = new Dictionary<ulong, Info>();

        /// <summary>Host: tell everyone (or one player) which monster a body is from.</summary>
        internal static void Tell(MonsterBody b, ulong? to)
        {
            var nm = NetworkManager.Singleton;
            if (nm?.CustomMessagingManager == null || !nm.IsServer || b == null || !b.IsSpawned) return;
            using (var w = new FastBufferWriter(24, Allocator.Temp))
            {
                w.WriteValueSafe(b.NetworkObjectId); w.WriteValueSafe(b.Kind); w.WriteValueSafe(b.Source);
                if (to.HasValue) { if (to.Value != NetworkManager.ServerClientId) nm.CustomMessagingManager.SendNamedMessage(BodyMsg, to.Value, w); }
                else Hunt.ToClients(BodyMsg, w);
            }
        }

        /// <summary>A player: ask the host about a body we know nothing of (joined late, or loaded with the ship).</summary>
        internal static void Ask(ulong id)
        {
            var nm = NetworkManager.Singleton;
            if (nm?.CustomMessagingManager == null || nm.IsServer || !nm.IsConnectedClient) return;
            using (var w = new FastBufferWriter(8, Allocator.Temp)) { w.WriteValueSafe(id); nm.CustomMessagingManager.SendNamedMessage(AskMsg, NetworkManager.ServerClientId, w); }
        }

        internal static void Hook(bool server)
        {
            var msg = NetworkManager.Singleton?.CustomMessagingManager;
            if (msg == null) return;
            if (server)
                msg.RegisterNamedMessageHandler(AskMsg, (c, r) =>
                {
                    r.ReadValueSafe(out ulong id);
                    if (NetworkManager.Singleton.SpawnManager.SpawnedObjects.TryGetValue(id, out var no) && no != null && no.TryGetComponent<MonsterBody>(out var b)) Tell(b, c);
                });
            else
                msg.RegisterNamedMessageHandler(BodyMsg, (_, r) =>
                {
                    r.ReadValueSafe(out ulong id); r.ReadValueSafe(out int kind); r.ReadValueSafe(out ulong source);
                    var i = new Info { Kind = kind, Source = source, Until = Time.time + 10f };
                    if (!TryApply(id, i)) waiting[id] = i;
                });
        }

        internal static void Unhook()
        {
            var msg = NetworkManager.Singleton?.CustomMessagingManager;
            if (msg != null) { msg.UnregisterNamedMessageHandler(BodyMsg); msg.UnregisterNamedMessageHandler(AskMsg); }
            waiting.Clear(); Snapshots.Clear();
        }

        static bool TryApply(ulong id, Info i)
        {
            var sm = NetworkManager.Singleton?.SpawnManager;
            if (sm == null || !sm.SpawnedObjects.TryGetValue(id, out var no) || no == null) return false;
            if (no.TryGetComponent<MonsterBody>(out var b)) { b.Kind = i.Kind; b.Source = i.Source; b.Dress(); }
            return true;
        }

        internal static void Tick()
        {
            if (waiting.Count > 0)
                foreach (var kv in waiting.ToList())
                    if (TryApply(kv.Key, kv.Value) || Time.time > kv.Value.Until) waiting.Remove(kv.Key);
            Snapshots.Tick();
        }

        // ---------------- saving ----------------
        // Each kind of body has its own Item (weight, two hands, name), but the game saves an item only if its Item is in the
        // game's list; for the save, every body is the one listed Item, and the kind is saved with it.
        static readonly List<(MonsterBody b, Item own)> swapped = new List<(MonsterBody, Item)>();

        // Patched because the game saves the ship's items here: for the save, every body is the one Item the game's list knows.
        [HarmonyPrefix, HarmonyPatch(typeof(GameNetworkManager), "SaveItemsInShip")]
        internal static void BeforeSave()
        {
            swapped.Clear();
            foreach (var b in MonsterBody.All)
                if (b != null && b.itemProperties != MonsterBody.BaseItem) { swapped.Add((b, b.itemProperties)); b.itemProperties = MonsterBody.BaseItem; }
        }

        // a finalizer, so the bodies get their own Item back even when the save (or another mod's part of it) throws; a held
        // body left as the listed Item would weigh 42 lb when dropped, whatever it weighed when picked up
        [HarmonyFinalizer, HarmonyPatch(typeof(GameNetworkManager), "SaveItemsInShip")]
        internal static void AfterSave()
        {
            foreach (var (b, own) in swapped) if (b != null) b.itemProperties = own;
            swapped.Clear();
        }

        // Patched because the network manager exists from here on: the bodies' and gear's network prefabs are added before any lobby.
        [HarmonyPostfix, HarmonyPatch(typeof(GameNetworkManager), "Start")]
        static void RegisterPrefab() { MonsterBody.AddPrefab(); GearItems.AddPrefabs(); Weights.PatchOthers(Plugin.Harmony); }   // every mod has loaded by now

        // Patched because the game's item list is first there in StartOfRound.Awake: the body and gear Items join it, so they are saved.
        [HarmonyPostfix, HarmonyPatch(typeof(StartOfRound), "Awake")]
        static void RegisterItem() { MonsterBody.AddItem(); GearItems.AddItems(); }

        /// <summary>Everyone: a monster removed at the moment it dies leaves nothing to copy later, so its look is kept now.</summary>
        [HarmonyPrefix, HarmonyPatch(typeof(EnemyAI), nameof(EnemyAI.KillEnemy))]
        static void Keep(EnemyAI __instance, bool destroy)
        {
            if (!destroy || !Plugin.On || __instance == null || __instance.NetworkObject == null || !Wanted(__instance) || IsMasked(__instance)) return;
            Snapshots.Take(__instance);
        }

        /// <summary>Everyone: a dead monster you can stand on (a Mobile Turret) stops carrying players. Its corpse is moved far
        /// away once its body is out, and a player standing on it went with it (2026-12-20 play night: she died at -10000).</summary>
        [HarmonyPostfix, HarmonyPatch(typeof(EnemyAI), nameof(EnemyAI.KillEnemy))]
        static void LetGo(EnemyAI __instance) { if (Plugin.On && Plugin.BodiesOn.Value && __instance != null) Release(__instance); }

        internal static void Release(EnemyAI e)
        {
            var sor = StartOfRound.Instance;
            if (e == null || sor == null) return;
            foreach (var r in e.GetComponentsInChildren<PlayerPhysicsRegion>(true))
            {
                if (r == null) continue;
                r.disablePhysicsRegion = true;
                if (r.physicsCollider != null) r.physicsCollider.enabled = false;
                sor.CurrentPlayerPhysicsRegions?.Remove(r);
                var holder = r.physicsTransform != null ? r.physicsTransform : r.transform;
                foreach (var pl in sor.allPlayerScripts)
                    if (pl != null && pl.transform.parent != null && pl.transform.parent.IsChildOf(holder))
                    {
                        pl.transform.SetParent(null, true);
                        Plugin.Log.LogInfo($"{pl.playerUsername} was standing on {e.enemyType?.enemyName} as it died, and was let go");
                    }
            }
        }
    }

    /// <summary>Kinds of monster by a number that stays the same between games (a hash of the monster's name), so a saved body
    /// knows what it was.</summary>
    internal static class Kinds
    {
        static Dictionary<int, EnemyType> byKind;

        internal static int Of(EnemyType t) => t == null ? 0 : Hash(t.enemyName);

        static int Hash(string s)
        {
            unchecked
            {
                uint h = 2166136261;
                foreach (char c in s ?? "") { h ^= c; h *= 16777619; }
                return (int)(h & 0x7fffffff) | 1;   // never 0 (0 = unknown)
            }
        }

        internal static EnemyType Get(int kind)
        {
            if (kind == 0) return null;
            if (byKind == null || !byKind.ContainsKey(kind))
            {
                byKind = new Dictionary<int, EnemyType>();
                foreach (var t in Resources.FindObjectsOfTypeAll<EnemyType>())
                    if (t != null && t.enemyPrefab != null) byKind[Of(t)] = t;
            }
            return byKind.TryGetValue(kind, out var r) ? r : null;
        }
    }

    /// <summary>Copies of a dead monster's visible model: each part as a still mesh with its own materials.</summary>
    internal class Snapshot
    {
        public readonly List<(Mesh mesh, Material[] mats, Matrix4x4 at, bool own)> Parts = new List<(Mesh, Material[], Matrix4x4, bool)>();
        public float Until;
    }

    internal static class Snapshots
    {
        static readonly Dictionary<ulong, Snapshot> kept = new Dictionary<ulong, Snapshot>();

        internal static void Take(EnemyAI e)
        {
            var s = Of(e.gameObject, live: true);
            if (s.Parts.Count == 0) return;
            ulong id = e.NetworkObject.NetworkObjectId;
            if (kept.TryGetValue(id, out var old)) Free(old);   // KillEnemy ran twice for it
            s.Until = Time.time + 60f;
            kept[id] = s;
        }

        /// <summary>Hands a kept look over to the body that will show it, or null. It is the body's from then on: left here, its
        /// meshes were destroyed 60 s later while the body still showed them.</summary>
        internal static Snapshot Claim(ulong id)
        {
            if (!kept.TryGetValue(id, out var s)) return null;
            kept.Remove(id);
            return s;
        }

        internal static void Tick()
        {
            if (kept.Count == 0) return;
            foreach (var kv in kept.ToList()) if (Time.time > kv.Value.Until) { Free(kv.Value); kept.Remove(kv.Key); }
        }

        internal static void Clear() { foreach (var s in kept.Values) Free(s); kept.Clear(); }

        /// <summary>Destroys the meshes a snapshot made itself (a live monster's posed parts). The monster's own shared meshes are left alone.</summary>
        internal static void Free(Snapshot s) { if (s != null) foreach (var p in s.Parts) if (p.own && p.mesh != null) Object.Destroy(p.mesh); }

        /// <summary>The visible parts of a model, placed relative to its root (with the root's own scale). A live monster's skinned
        /// parts are copied in the pose they're in; a prefab's are in their resting pose.</summary>
        internal static Snapshot Of(GameObject root, bool live)
        {
            var s = new Snapshot();
            var rt = root.transform;
            var toRoot = Matrix4x4.TRS(Vector3.zero, Quaternion.Inverse(rt.rotation), Vector3.one) * Matrix4x4.Translate(-rt.position);
            var skip = new HashSet<Renderer>();
            foreach (var lod in root.GetComponentsInChildren<LODGroup>(true))
            {
                var levels = lod.GetLODs();
                for (int i = 1; i < levels.Length; i++) foreach (var r in levels[i].renderers) if (r != null) skip.Add(r);
            }
            // only what a player's eyes see: not the red dot the ship's map draws for monsters (layer MapRadar) or other helpers
            var cam = StartOfRound.Instance?.localPlayerController?.gameplayCamera;
            int seen = cam != null ? cam.cullingMask : ~0, radar = LayerMask.NameToLayer("MapRadar");
            foreach (var r in root.GetComponentsInChildren<Renderer>(true))
            {
                if (r == null || skip.Contains(r) || !r.enabled || !Shown(r.transform, rt) || r.gameObject.name == "EC glow") continue;   // not the Witchstone's glow
                if (r.gameObject.layer == radar || (seen & (1 << r.gameObject.layer)) == 0) continue;
                if (r.sharedMaterials == null || r.sharedMaterials.Length == 0 || r.sharedMaterials.All(m => m == null)) continue;
                if (r.GetComponent<ScanNodeProperties>() != null) continue;
                if (r is SkinnedMeshRenderer sk)
                {
                    if (sk.sharedMesh == null) continue;
                    if (live)
                    {
                        var m = new Mesh { name = sk.sharedMesh.name + " (body)" };
                        try { sk.BakeMesh(m, true); } catch { /* a mesh that can't be baked (not readable, or its renderer is half torn down) leaves m empty: the shared mesh below is used */ }
                        if (m.vertexCount > 0) { s.Parts.Add((m, sk.sharedMaterials, toRoot * Matrix4x4.TRS(sk.transform.position, sk.transform.rotation, Vector3.one), true)); continue; }
                        Object.Destroy(m);
                    }
                    s.Parts.Add((sk.sharedMesh, sk.sharedMaterials, toRoot * sk.transform.localToWorldMatrix, false));
                }
                else if (r is MeshRenderer)
                {
                    var mf = r.GetComponent<MeshFilter>();
                    if (mf == null || mf.sharedMesh == null) continue;
                    s.Parts.Add((mf.sharedMesh, r.sharedMaterials, toRoot * r.transform.localToWorldMatrix, false));
                }
            }
            return s;
        }

        /// <summary>Every object from the part up to the root is switched on (works for prefabs too, which aren't in a scene).</summary>
        static bool Shown(Transform t, Transform root)
        {
            for (; t != null; t = t.parent) { if (!t.gameObject.activeSelf) return false; if (t == root) return true; }
            return true;
        }
    }

    /// <summary>A dead monster's body: scrap built in code (no asset bundle). Its look is copied from the monster when it's
    /// made; a body loaded with the ship, or seen by a player who joined later, takes the monster's resting look.</summary>
    internal class MonsterBody : PhysicsProp
    {
        internal static GameObject Prefab;
        const float BasePounds = 42f;
        internal static Item BaseItem;
        internal static readonly HashSet<MonsterBody> All = new HashSet<MonsterBody>();
        static readonly Dictionary<int, Item> kindItems = new Dictionary<int, Item>();
        static bool added;

        public int Kind;        // which monster (Kinds); saved with the ship
        public ulong Source;    // the monster it came from, while that still exists
        GameObject model;
        Snapshot shown;         // the look the model is built from; its posed meshes are this body's to destroy
        int dressedAs;
        float askAgain;

        // ---------------- the item ----------------
        internal static void Create()
        {
            var holder = new GameObject("ExterminationCrewPrefabs") { hideFlags = HideFlags.HideAndDontSave };
            holder.SetActive(false);
            Object.DontDestroyOnLoad(holder);
            Prefab = new GameObject("ExterminationCrew_MonsterBody");
            Prefab.transform.SetParent(holder.transform, false);
            var no = Prefab.AddComponent<NetworkObject>();
            no.GlobalObjectIdHash = 0x45431B0D;   // fixed: the same on every player's game
            // the game parents items itself on every player's game, so Netcode must not (5ej, Crew Expendable)
            no.AutoObjectParentSync = false;
            int props = LayerMask.NameToLayer("Props");
            if (props >= 0) Prefab.layer = props;
            Prefab.tag = "PhysicsProp";
            var box = Prefab.AddComponent<BoxCollider>();
            box.center = new Vector3(0f, 0.25f, 0f); box.size = new Vector3(0.6f, 0.5f, 0.6f);
            Prefab.AddComponent<MeshFilter>();
            var blank = Prefab.AddComponent<MeshRenderer>();   // the game wants a renderer on every item; the model is added later

            var scan = new GameObject("ScanNode");
            scan.transform.SetParent(Prefab.transform, false);
            int scanLayer = LayerMask.NameToLayer("ScanNode"); if (scanLayer >= 0) scan.layer = scanLayer;
            var sc = scan.AddComponent<BoxCollider>(); sc.isTrigger = true; sc.size = Vector3.one * 0.6f; sc.center = new Vector3(0f, 0.3f, 0f);
            var node = scan.AddComponent<ScanNodeProperties>();
            node.headerText = "Body"; node.subText = "Value: "; node.nodeType = 2; node.minRange = 1; node.maxRange = 13; node.requiresLineOfSight = true;
            var audio = Prefab.AddComponent<AudioSource>();
            audio.playOnAwake = false; audio.spatialBlend = 1f; audio.rolloffMode = AudioRolloffMode.Linear; audio.maxDistance = 25f;

            BaseItem = ScriptableObject.CreateInstance<Item>();
            BaseItem.name = "ExterminationCrew_MonsterBody";
            BaseItem.itemName = "Monster body";
            BaseItem.spawnPrefab = Prefab;
            BaseItem.isScrap = true;            // the ship keeps it and the Company buys it; it's never in a moon's scrap list
            BaseItem.minValue = 10; BaseItem.maxValue = 20;
            BaseItem.weight = 1f + BasePounds / 105f;   // a body whose kind isn't known yet; Bodies/BodyWeightMultiplier is applied in Reweigh
            BaseItem.twoHanded = BaseItem.twoHandedAnimation = true;
            BaseItem.grabAnim = "HoldLung";
            BaseItem.itemSpawnsOnGround = true;
            BaseItem.saveItemVariable = true;
            BaseItem.requiresBattery = false;
            BaseItem.verticalOffset = 0.05f;
            BaseItem.restingRotation = Vector3.zero;
            BaseItem.positionOffset = new Vector3(0f, 0.1f, 0.3f);
            BaseItem.toolTips = new string[0];
            BaseItem.meshVariants = new Mesh[0]; BaseItem.materialVariants = new Material[0]; BaseItem.clinkAudios = new AudioClip[0];
            BaseItem.spawnPositionTypes = new List<ItemGroup>();

            var body = Prefab.AddComponent<MonsterBody>();
            body.grabbable = true; body.grabbableToEnemies = true;
            body.itemProperties = BaseItem; body.mainObjectRenderer = blank;
        }

        internal static void AddPrefab()
        {
            var nm = NetworkManager.Singleton;
            if (nm == null || Prefab == null || added) return;
            nm.AddNetworkPrefab(Prefab);
            added = true;
        }

        internal static void AddItem()
        {
            var list = StartOfRound.Instance?.allItemsList?.itemsList;
            if (list == null || BaseItem == null) return;
            if (!list.Contains(BaseItem)) list.Add(BaseItem);
            // carried and heard like scrap of the same build
            var two = list.FirstOrDefault(i => i != null && i.itemName == "V-type engine");
            if (two != null) { BaseItem.itemIcon = two.itemIcon; BaseItem.grabSFX = two.grabSFX; BaseItem.dropSFX = two.dropSFX; BaseItem.pocketSFX = two.pocketSFX; }
            kindItems.Clear();
            Reweigh();   // the listed body's own weight, with the multiplier
            Storage.Reset();
        }

        /// <summary>The Item for a kind of body: its own name, weight and hands.</summary>
        internal static Item ItemFor(EnemyType type)
        {
            int kind = Kinds.Of(type);
            if (kindItems.TryGetValue(kind, out var it)) return it;
            Bodies.Carry(type, out float pounds, out bool two);
            it = Object.Instantiate(BaseItem);
            it.name = BaseItem.name;
            it.itemName = BodyName(type);
            it.weight = Weight(pounds);
            it.twoHanded = it.twoHandedAnimation = two;
            var list = StartOfRound.Instance?.allItemsList?.itemsList;
            var like = list?.FirstOrDefault(i => i != null && i.itemName == (two ? "V-type engine" : "Bottles"));
            if (like != null)
            {
                it.grabAnim = like.grabAnim; it.itemIcon = like.itemIcon;
                it.grabSFX = like.grabSFX; it.dropSFX = like.dropSFX; it.pocketSFX = like.pocketSFX;
            }
            if (!two) it.positionOffset = new Vector3(0f, 0.05f, 0.15f);
            Storage.Tag(it);
            kindItems[kind] = it;
            return it;
        }

        /// <summary>A body's Item.weight for its pounds, after Bodies/BodyWeightMultiplier (the owner: "can we halve the
        /// weight of all corpses"; the host's value counts).</summary>
        internal static float Weight(float pounds) => 1f + Mathf.Max(0f, pounds) * Mathf.Max(0f, HostRules.Value(Plugin.BodyWeightMultiplier)) / 105f;

        /// <summary>The body weight settings changed (or the host's came): every kind of body made so far takes its new weight, and
        /// anyone holding one carries the difference, so dropping it later takes off what it weighs then.</summary>
        internal static void Reweigh()
        {
            if (BaseItem != null)
            {
                float was = BaseItem.weight, now = Weight(BasePounds);
                if (Mathf.Abs(now - was) > 0.0001f) { BaseItem.weight = now; foreach (var b in All) if (b != null && b.itemProperties == BaseItem) Weights.Changed(b, was, now); }
            }
            foreach (var kv in kindItems.ToList())
            {
                var type = Kinds.Get(kv.Key);
                if (type == null || kv.Value == null) continue;
                Bodies.Carry(type, out float pounds, out _);
                float before = kv.Value.weight, after = Weight(pounds);
                if (Mathf.Abs(after - before) < 0.0001f) continue;
                kv.Value.weight = after;
                foreach (var b in All) if (b != null && b.itemProperties == kv.Value) Weights.Changed(b, before, after);
                Plugin.Log.LogInfo($"Bodies: {kv.Value.itemName} now weighs {Mathf.RoundToInt((after - 1f) * 105f)} lb");
            }
        }

        internal static string BodyName(EnemyType type)
        {
            string n = type?.enemyPrefab != null ? type.enemyPrefab.GetComponentInChildren<ScanNodeProperties>(true)?.headerText : null;
            if (string.IsNullOrEmpty(n)) n = type != null ? type.enemyName : "Monster";
            return n + " body";
        }

        // ---------------- saving ----------------
        public override int GetItemDataToSave() => Kind;
        public override void LoadItemSaveData(int saveData) { Kind = saveData; }

        // ---------------- life ----------------
        void Awake() { gameObject.hideFlags = HideFlags.None; }

        public override void Start()
        {
            base.Start();
            All.Add(this);
            Dress();
        }

        public override void OnDestroy() { All.Remove(this); Snapshots.Free(shown); shown = null; base.OnDestroy(); }

        public override void Update()
        {
            base.Update();
            if (Kind != 0 || NetworkManager.Singleton == null || NetworkManager.Singleton.IsServer || !IsSpawned || Time.time < askAgain) return;
            askAgain = Time.time + 2f;
            Bodies.Ask(NetworkObjectId);
        }

        /// <summary>Takes on the monster's look: from the monster itself while it's there, else from the look kept when it
        /// was removed, else from the monster's resting model.</summary>
        internal void Dress()
        {
            if (Kind == 0 || dressedAs == Kind && model != null) return;
            var type = Kinds.Get(Kind);
            if (type == null) { Plugin.Log.LogWarning($"A body of an unknown monster (kind {Kind}): its mod isn't installed?"); return; }
            dressedAs = Kind;
            // swapped at once even while held (it used to wait for the drop, which only the holder's own game saw); the holder's
            // carried weight takes the difference, so the drop takes off the same amount
            var own = ItemFor(type);
            if (itemProperties != own)
            {
                float before = itemProperties != null ? itemProperties.weight : own.weight;
                itemProperties = own;
                Weights.Changed(this, before, own.weight);
                if (isHeld && playerHeldBy != null && (object)playerHeldBy.currentlyHeldObjectServer == this) { playerHeldBy.twoHanded = own.twoHanded; playerHeldBy.twoHandedAnimation = own.twoHandedAnimation; }
            }
            var scan = GetComponentInChildren<ScanNodeProperties>();
            if (scan != null) scan.headerText = itemProperties.itemName;

            Snapshot look = null;
            GameObject corpse = null;
            if (Source != 0 && NetworkManager.Singleton.SpawnManager.SpawnedObjects.TryGetValue(Source, out var no) && no != null && no.GetComponent<EnemyAI>() != null)
            {
                corpse = no.gameObject;
                look = Snapshots.Of(corpse, live: true);
            }
            if ((look == null || look.Parts.Count == 0) && Source != 0) look = Snapshots.Claim(Source);
            // a monster that shrinks as it dies (the Urchin) would leave a body too small to see: under half its own size, use its prefab's look
            Snapshot whole = type.enemyPrefab != null ? Snapshots.Of(type.enemyPrefab, live: false) : null;
            if (look != null && look.Parts.Count > 0 && whole != null && whole.Parts.Count > 0 && Longest(look) < 0.5f * Longest(whole))
            {
                Plugin.Log.LogInfo($"{type.enemyName}'s dead model is under half its size (it shrinks as it dies): its body uses its full-size look.");
                Snapshots.Free(look);
                look = whole;
            }
            if ((look == null || look.Parts.Count == 0) && whole != null) look = whole;
            if (whole != null && look != whole) Snapshots.Free(whole);
            grey = Plugin.GreyBodies.Value.Split(',').Any(n => string.Equals(n.Trim(), type.enemyName, System.StringComparison.OrdinalIgnoreCase));
            if (look == null || look.Parts.Count == 0) { Plugin.Log.LogWarning($"{type.enemyName} has no model to make a body from"); return; }
            Build(look);
            // the dead monster disappears where the body takes its place, on every screen
            if (corpse != null) foreach (var r in corpse.GetComponentsInChildren<Renderer>()) r.enabled = false;
        }

        /// <summary>The longest side of a snapshot's parts together, in the units Build uses.</summary>
        static float Longest(Snapshot look)
        {
            var b = new Bounds(); bool any = false;
            foreach (var (mesh, _, at, _) in look.Parts)
            {
                if (mesh == null) continue;
                var mb = mesh.bounds;
                for (int i = 0; i < 8; i++)
                {
                    var c = mb.center + Vector3.Scale(mb.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                    var w = at.MultiplyPoint3x4(c);
                    if (!any) { b = new Bounds(w, Vector3.zero); any = true; } else b.Encapsulate(w);
                }
            }
            return any ? Mathf.Max(b.size.x, b.size.y, b.size.z) : 0f;
        }

        bool grey;
        static Material greyMat;

        /// <summary>Her ask 2026-12-12: "Make the dead urchin grey colored so you can tell it's a dead one". A body on the GreyBodies list is
        /// drawn in one flat grey (the game's own HDRP/Lit shader, no texture, no glow).</summary>
        static Material[] Grey(Material[] mats)
        {
            if (greyMat == null)
            {
                var src = mats.FirstOrDefault(m => m != null);
                greyMat = src != null ? new Material(src) : new Material(Shader.Find("HDRP/Lit"));
                greyMat.name = "EC dead grey";
                var g = new Color(0.32f, 0.32f, 0.32f, 1f);
                foreach (var p in new[] { "_BaseColor", "_Color" }) if (greyMat.HasProperty(p)) greyMat.SetColor(p, g);
                foreach (var p in new[] { "_BaseColorMap", "_MainTex", "_EmissiveColorMap" }) if (greyMat.HasProperty(p)) greyMat.SetTexture(p, null);
                foreach (var p in new[] { "_EmissiveColor", "_EmissionColor" }) if (greyMat.HasProperty(p)) greyMat.SetColor(p, Color.black);
                greyMat.DisableKeyword("_EMISSION");
            }
            return mats.Select(_ => greyMat).ToArray();
        }

        void Build(Snapshot look)
        {
            if (model != null) Destroy(model);
            if (shown != look) Snapshots.Free(shown);
            shown = look;
            model = new GameObject("Model");
            model.transform.SetParent(transform, false);
            var inner = new GameObject("Parts");
            inner.transform.SetParent(model.transform, false);
            var b = new Bounds(); bool any = false;
            foreach (var (mesh, mats, at, _) in look.Parts)
            {
                var p = new GameObject(mesh.name);
                p.layer = gameObject.layer;
                p.transform.SetParent(inner.transform, false);
                p.transform.localPosition = at.GetColumn(3);
                p.transform.localRotation = at.rotation;
                p.transform.localScale = at.lossyScale;
                p.AddComponent<MeshFilter>().sharedMesh = mesh;
                var mr = p.AddComponent<MeshRenderer>();
                mr.sharedMaterials = grey ? Grey(mats) : mats;
                mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
                var mb = mesh.bounds;
                for (int i = 0; i < 8; i++)
                {
                    var c = mb.center + Vector3.Scale(mb.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                    var w = at.MultiplyPoint3x4(c);
                    if (!any) { b = new Bounds(w, Vector3.zero); any = true; } else b.Encapsulate(w);
                }
            }
            // a size a person can carry: the longest side at most BodyMaxSize, never made bigger; standing on the floor
            float longest = Mathf.Max(b.size.x, b.size.y, b.size.z);
            float s = longest > Plugin.BodyMaxSize.Value && longest > 0.001f ? Plugin.BodyMaxSize.Value / longest : 1f;
            inner.transform.localPosition = -new Vector3(b.center.x, b.min.y, b.center.z);
            model.transform.localScale = Vector3.one * s;
            var size = b.size * s;
            var box = GetComponent<BoxCollider>();
            if (box != null) { box.size = new Vector3(Mathf.Max(0.3f, size.x), Mathf.Max(0.2f, size.y), Mathf.Max(0.3f, size.z)); box.center = new Vector3(0f, box.size.y / 2f, 0f); }
            var scan = GetComponentInChildren<ScanNodeProperties>();
            if (scan != null) scan.transform.localPosition = new Vector3(0f, size.y / 2f, 0f);
            // the game shows and hides an item's renderers (pocketing, the ship's map); it finds them again here
            mainObjectRenderer = model.GetComponentInChildren<MeshRenderer>();
            Size = size;
        }

        internal Vector3 Size;
    }
}
