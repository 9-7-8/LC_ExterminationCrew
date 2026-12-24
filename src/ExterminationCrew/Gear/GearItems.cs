using System.Collections.Generic;
using System.Linq;
using Unity.Netcode;
using UnityEngine;

namespace ExterminationCrew
{
    /// <summary>0.4.39: the two scrap items, built in code like the monster bodies (no asset bundle). Their looks are placeholders made
    /// here: a six-sided violet crystal for the Witchstone and a small pink glass bottle for the Pheromones, on the game's own HDRP/Lit
    /// material (copied from a loaded vanilla material and tinted), so there's no model or texture from anyone else.</summary>
    internal static class GearItems
    {
        internal static GameObject WitchPrefab, PheroPrefab;
        internal static Item WitchItem, PheroItem;
        internal const string WitchName = "Witchstone", PheroName = "Pheromones";
        static bool added;

        internal static void Create()
        {
            var holder = new GameObject("ExterminationCrewGear") { hideFlags = HideFlags.HideAndDontSave };
            holder.SetActive(false);
            Object.DontDestroyOnLoad(holder);
            WitchPrefab = Make(holder, "ExterminationCrew_Witchstone", 0x45431B0E, Crystal(), new Vector3(0.18f, 0.3f, 0.18f), out var witchBody, typeof(Witchstone));
            PheroPrefab = Make(holder, "ExterminationCrew_Pheromones", 0x45431B0F, Bottle(), new Vector3(0.16f, 0.3f, 0.16f), out var pheroBody, typeof(PheromoneBottle));

            WitchItem = NewItem(WitchName, WitchPrefab, Gear.WitchWeight.Value);
            WitchItem.requiresBattery = true;      // it can be charged (the ship's charger)
            WitchItem.itemIsTrigger = true;        // each use takes one charge (batteryUsage = a share of a full battery)
            WitchItem.batteryUsage = 1f / 3f + 0.0001f;
            WitchItem.automaticallySetUsingPower = false;
            WitchItem.syncUseFunction = false;     // only the one who uses it sees the glow
            WitchItem.toolTips = new[] { "See monsters : [LMB]" };

            PheroItem = NewItem(PheroName, PheroPrefab, Gear.PheroWeight.Value);
            PheroItem.syncUseFunction = true;      // the host hears the use (and every game runs it)
            PheroItem.saveItemVariable = true;     // spent or not
            PheroItem.toolTips = new[] { "Release : [LMB]" };

            witchBody.itemProperties = WitchItem; pheroBody.itemProperties = PheroItem;
            Values();
        }

        /// <summary>Prices from the settings (the game multiplies scrap by its scrap value setting, 0.4 by default).</summary>
        internal static void Values()
        {
            if (WitchItem == null) return;
            WitchItem.minValue = Mathf.RoundToInt(Gear.WitchMin.Value * 2.5f); WitchItem.maxValue = Mathf.Max(WitchItem.minValue, Mathf.RoundToInt(Gear.WitchMax.Value * 2.5f));
            PheroItem.minValue = Mathf.RoundToInt(Gear.PheroMin.Value * 2.5f); PheroItem.maxValue = Mathf.Max(PheroItem.minValue, Mathf.RoundToInt(Gear.PheroMax.Value * 2.5f));
            WitchItem.weight = 1f + Gear.WitchWeight.Value / 105f; PheroItem.weight = 1f + Gear.PheroWeight.Value / 105f;
        }

        static Item NewItem(string name, GameObject prefab, float pounds)
        {
            var it = ScriptableObject.CreateInstance<Item>();
            it.name = "ExterminationCrew_" + name;
            it.itemName = name;
            it.spawnPrefab = prefab;
            it.isScrap = true;
            it.weight = 1f + pounds / 105f;
            it.twoHanded = it.twoHandedAnimation = false;
            it.grabAnim = "";
            it.itemSpawnsOnGround = true;
            it.requiresBattery = false;
            it.verticalOffset = 0.08f;
            it.restingRotation = Vector3.zero;
            it.positionOffset = new Vector3(0f, 0.05f, 0.05f);
            it.rotationOffset = Vector3.zero;
            it.meshVariants = new Mesh[0]; it.materialVariants = new Material[0]; it.clinkAudios = new AudioClip[0];
            it.spawnPositionTypes = new List<ItemGroup>();   // any scrap spot
            it.canBeGrabbedBeforeGameStart = true;
            return it;
        }

        static GameObject Make(GameObject holder, string name, uint hash, Mesh mesh, Vector3 box, out GrabbableObject body, System.Type kind)
        {
            var go = new GameObject(name);
            go.transform.SetParent(holder.transform, false);
            var no = go.AddComponent<NetworkObject>();
            no.GlobalObjectIdHash = hash;   // fixed: the same on every player's game
            no.AutoObjectParentSync = false;
            int props = LayerMask.NameToLayer("Props");
            if (props >= 0) go.layer = props;
            go.tag = "PhysicsProp";
            var col = go.AddComponent<BoxCollider>();
            col.size = box; col.center = new Vector3(0f, box.y / 2f, 0f);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            var scan = new GameObject("ScanNode");
            scan.transform.SetParent(go.transform, false);
            int scanLayer = LayerMask.NameToLayer("ScanNode"); if (scanLayer >= 0) scan.layer = scanLayer;
            var sc = scan.AddComponent<BoxCollider>(); sc.isTrigger = true; sc.size = Vector3.one * 0.4f; sc.center = new Vector3(0f, 0.15f, 0f);
            var node = scan.AddComponent<ScanNodeProperties>();
            node.headerText = name.Replace("ExterminationCrew_", ""); node.subText = "Value: "; node.nodeType = 2; node.minRange = 1; node.maxRange = 13; node.requiresLineOfSight = true;
            var audio = go.AddComponent<AudioSource>();
            audio.playOnAwake = false; audio.spatialBlend = 1f; audio.rolloffMode = AudioRolloffMode.Linear; audio.maxDistance = 20f;
            body = (GrabbableObject)go.AddComponent(kind);
            body.grabbable = true; body.grabbableToEnemies = true; body.mainObjectRenderer = mr;
            body.useCooldown = 1f;   // a second between uses
            return go;
        }

        internal static void AddPrefabs()
        {
            var nm = NetworkManager.Singleton;
            if (nm == null || WitchPrefab == null || added) return;
            nm.AddNetworkPrefab(WitchPrefab); nm.AddNetworkPrefab(PheroPrefab);
            added = true;
        }

        /// <summary>StartOfRound.Awake: in the game's item list (for the save), with icons and sounds borrowed from look-alike vanilla scrap.</summary>
        internal static void AddItems()
        {
            var list = StartOfRound.Instance?.allItemsList?.itemsList;
            if (list == null || WitchItem == null) return;
            foreach (var (it, like) in new[] { (WitchItem, "Magnifying glass"), (PheroItem, "Perfume bottle") })
            {
                if (!list.Contains(it)) list.Add(it);
                var v = list.FirstOrDefault(i => i != null && i.itemName == like);
                if (v != null) { it.itemIcon = v.itemIcon; it.grabSFX = v.grabSFX; it.dropSFX = v.dropSFX; it.pocketSFX = v.pocketSFX; }
            }
        }

        /// <summary>Host, as a moon loads: both items are in its scrap list with the set rarity (0 = not on moons).</summary>
        internal static void OnMoon(SelectableLevel level)
        {
            if (level?.spawnableScrap == null || WitchItem == null) return;
            foreach (var (it, rarity) in new[] { (WitchItem, Gear.WitchRarity.Value), (PheroItem, Gear.PheroRarity.Value) })
            {
                level.spawnableScrap.RemoveAll(s => s != null && s.spawnableItem == it);
                if (rarity > 0) level.spawnableScrap.Add(new SpawnableItemWithRarity(it, rarity));
            }
        }

        // ---------------- looks ----------------
        static Material lit;

        /// <summary>A copy of a vanilla HDRP/Lit material, tinted, no textures; glow if asked.</summary>
        internal static Material Tinted(Color c, Color glow)
        {
            if (lit == null)
                lit = Resources.FindObjectsOfTypeAll<Material>().FirstOrDefault(m => m != null && m.shader != null && m.shader.name == "HDRP/Lit");
            var m = lit != null ? new Material(lit) : new Material(Shader.Find("HDRP/Lit"));
            m.name = "EC gear";
            foreach (var p in new[] { "_BaseColor", "_Color" }) if (m.HasProperty(p)) m.SetColor(p, c);
            foreach (var p in new[] { "_BaseColorMap", "_MainTex", "_NormalMap", "_MaskMap", "_EmissiveColorMap" }) if (m.HasProperty(p)) m.SetTexture(p, null);
            if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", 0.8f);
            try { UnityEngine.Rendering.HighDefinition.HDMaterial.SetEmissiveColor(m, glow); } catch { if (m.HasProperty("_EmissiveColor")) m.SetColor("_EmissiveColor", glow); }
            return m;
        }

        /// <summary>A long six-sided crystal: points top and bottom, flat faces.</summary>
        static Mesh Crystal()
        {
            const int n = 6; const float r = 0.07f, mid = 0.12f, top = 0.3f, bottom = 0.02f, ring2 = 0.2f;
            var ring = new List<Vector3>(); var ringHi = new List<Vector3>();
            for (int i = 0; i < n; i++) { float a = i * Mathf.PI * 2f / n; ring.Add(new Vector3(Mathf.Cos(a) * r, mid, Mathf.Sin(a) * r)); ringHi.Add(new Vector3(Mathf.Cos(a) * r * 0.85f, ring2, Mathf.Sin(a) * r * 0.85f)); }
            var tris = new List<Vector3>();
            for (int i = 0; i < n; i++)
            {
                int j = (i + 1) % n;
                tris.AddRange(new[] { new Vector3(0, bottom, 0), ring[j], ring[i] });                  // lower point
                tris.AddRange(new[] { ring[i], ring[j], ringHi[j] }); tris.AddRange(new[] { ring[i], ringHi[j], ringHi[i] });   // the sides
                tris.AddRange(new[] { ringHi[i], ringHi[j], new Vector3(0, top, 0) });                // upper point
            }
            return Flat("EC witchstone", tris);
        }

        /// <summary>A small eight-sided bottle with a neck and a cap.</summary>
        static Mesh Bottle()
        {
            const int n = 8;
            var rings = new[] { (0f, 0.06f), (0.16f, 0.07f), (0.2f, 0.03f), (0.24f, 0.025f), (0.245f, 0.035f), (0.29f, 0.035f), (0.29f, 0f) };
            var tris = new List<Vector3>();
            Vector3 P(int k, int i) { float a = i * Mathf.PI * 2f / n; return new Vector3(Mathf.Cos(a) * rings[k].Item2, rings[k].Item1, Mathf.Sin(a) * rings[k].Item2); }
            for (int i = 0; i < n; i++) { int j = (i + 1) % n; tris.AddRange(new[] { Vector3.zero, P(0, i), P(0, j) }); }
            for (int k = 0; k + 1 < rings.Length; k++)
                for (int i = 0; i < n; i++) { int j = (i + 1) % n; tris.AddRange(new[] { P(k, i), P(k + 1, j), P(k, j) }); tris.AddRange(new[] { P(k, i), P(k + 1, i), P(k + 1, j) }); }
            return Flat("EC pheromones", tris);
        }

        static Mesh Flat(string name, List<Vector3> tris)
        {
            var m = new Mesh { name = name };
            m.SetVertices(tris);
            var idx = Enumerable.Range(0, tris.Count).ToArray();
            // the triangles above are wound for outward faces seen from outside with Unity's clockwise rule; flip any that face inward
            var centre = new Vector3(0f, 0.15f, 0f);
            for (int t = 0; t + 2 < idx.Length; t += 3)
            {
                var n = Vector3.Cross(tris[t + 1] - tris[t], tris[t + 2] - tris[t]);
                var c = (tris[t] + tris[t + 1] + tris[t + 2]) / 3f;
                if (Vector3.Dot(n, c - centre) < 0f) { int s = idx[t + 1]; idx[t + 1] = idx[t + 2]; idx[t + 2] = s; }
            }
            m.SetTriangles(idx, 0);
            m.RecalculateNormals(); m.RecalculateBounds();
            return m;
        }
    }

    /// <summary>The Witchstone: each use (one charge) shows every monster on your side of the facility walls (inside or outside) with a
    /// white glow, through walls, for a while. Only the one who used it sees it.</summary>
    internal class Witchstone : PhysicsProp
    {
        bool dressed;
        void Awake() { if (insertedBattery == null) insertedBattery = new Battery(false, 1f); }   // made in code: no battery from a prefab
        public override void Start() { base.Start(); Dress(); itemProperties.batteryUsage = 1f / Mathf.Max(1, HostRules.Value(Gear.WitchCharges)) + 0.0001f; }
        void Dress()
        {
            if (dressed || mainObjectRenderer == null) return;
            dressed = true;
            mainObjectRenderer.sharedMaterial = GearItems.Tinted(new Color(0.45f, 0.2f, 0.75f), new Color(0.6f, 0.3f, 1f) * 2f);
        }

        public override void ItemActivate(bool used, bool buttonDown = true)
        {
            base.ItemActivate(used, buttonDown);
            if (!buttonDown || !IsOwner || playerHeldBy == null) return;
            itemProperties.batteryUsage = 1f / Mathf.Max(1, HostRules.Value(Gear.WitchCharges)) + 0.0001f;   // the next use's share
            if (insertedBattery != null) SyncBatteryServerRpc(Mathf.RoundToInt(insertedBattery.charge * 100f));
            float s = HostRules.Value(Gear.WitchSeconds);
            Sight.Show(s);
            Gear.Tip("Witchstone", $"The monsters {(playerHeldBy.isInsideFactory ? "in the facility" : "outside")} glow for {s:0} seconds.");
            Api.RaiseWitchstone(this);
        }

        public override void ChargeBatteries() { base.ChargeBatteries(); itemProperties.batteryUsage = 1f / Mathf.Max(1, HostRules.Value(Gear.WitchCharges)) + 0.0001f; }
    }

    /// <summary>Monster Pheromones: released once, they draw every monster on their side (inside or outside) for the rest of the day.
    /// Monsters still chase any player they see first.</summary>
    internal class PheromoneBottle : PhysicsProp
    {
        public bool Spent;
        bool dressed;
        public override void Start() { base.Start(); Dress(); }
        void Dress()
        {
            if (dressed || mainObjectRenderer == null) return;
            dressed = true;
            mainObjectRenderer.sharedMaterial = GearItems.Tinted(new Color(0.95f, 0.45f, 0.65f), new Color(0.9f, 0.3f, 0.5f) * 0.6f);
        }

        public override int GetItemDataToSave() => Spent ? 1 : 0;
        public override void LoadItemSaveData(int saveData) { Spent = saveData == 1; }

        public override void ItemActivate(bool used, bool buttonDown = true)
        {
            base.ItemActivate(used, buttonDown);
            if (!buttonDown) return;
            if (IsOwner && (Spent || Lure.Has(this))) { Gear.Tip("Pheromones", Lure.Has(this) ? "Already released: they last the rest of the day." : "This bottle is empty."); return; }
            if (NetworkManager.Singleton != null && NetworkManager.Singleton.IsServer) Lure.Release(this);   // the host decides; everyone hears it
            if (IsOwner) Gear.Tip("Pheromones", "Released. Monsters that don't see anyone come to it, for the rest of the day.");
        }
    }
}
