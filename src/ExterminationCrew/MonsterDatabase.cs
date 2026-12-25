using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using BepInEx;
using UnityEngine;

namespace ExterminationCrew
{
    /// <summary>The monster database (queue 23b, her design 2026-12-12): "detailed health / movement speed / attack speed / attack damage
    /// profiles for all the monsters into a json we ship with EC. If a monster is not in our database, then it attempts to estimate it from
    /// what it can ask the other mod at runtime" and "our database needs to also save what version of the mod it was decompiled from. If it
    /// sees a newer version of the mod, it'll try to read new numbers from it, but if it fails, it'll fall back to the old database numbers".
    /// monsters.json ships beside the DLL. Each entry is a monster's own numbers (its prefab's health, not EverythingCanDie's), keyed by
    /// the monster's name and its mod, with the mod version they were checked against. At launch the mod also writes every monster it
    /// knows to BepInEx/ExterminationCrew-monsters.json in the same shape, which is how new entries are made.</summary>
    internal static class MonsterDatabase
    {
        [Serializable]
        internal class Entry
        {
            public string name, mod, modVersion, aiClass;
            public bool canHurt, canDie, killsOutright;
            public bool trap;                     // can't move at all: a trap, not a monster (Traps.cs)
            public int health, damage;            // damage per hit, 100 for a kill; 0 = not known
            public float cooldown, speed;         // seconds between hits; NavMeshAgent speed (m/s)
            public float chaseSpeed, powerLevel;  // agent speed the code sets while chasing (0 = the prefab's); the game's PowerLevel (info only)
            public int maxCount;                  // the game's MaxCount (info only)
            public string source, notes;          // where the numbers came from
            // The owner, 2026-12-23: EC's own numbers for a monster that ships unkillable, used whatever the mod's version
            public int ecHealth;                  // its health under EC (0 = none; see Killable.DefaultHealth)
#pragma warning disable CS0649   // only ever filled in by JsonUtility, from monsters.json
            public int balanceHealth;             // EC's health for a killable monster that's too tough in the pack (0 = its own)
#pragma warning restore CS0649
            public string bodyValue;              // its body's worth "least-most" before the multipliers (empty = BodyValues / by power level)
        }

        [Serializable]
        internal class Book { public string ecVersion; public Entry[] monsters; }

        static Dictionary<string, Entry> shipped;

        static string Key(string name, string mod) => (name ?? "").Trim().ToLowerInvariant() + "|" + (mod ?? "").Trim().ToLowerInvariant();

        internal static Entry Find(string name, string mod)
        {
            if (shipped == null)
            {
                shipped = new Dictionary<string, Entry>();
                try
                {
                    string file = Path.Combine(Path.GetDirectoryName(typeof(MonsterDatabase).Assembly.Location) ?? "", "monsters.json");
                    if (File.Exists(file))
                    {
                        var book = JsonUtility.FromJson<Book>(File.ReadAllText(file));
                        foreach (var e in book?.monsters ?? new Entry[0]) if (e != null) shipped[Key(e.name, e.mod)] = e;
                        Plugin.Log.LogInfo($"Monster database: {shipped.Count} monsters (made with Extermination Crew {book?.ecVersion}).");
                    }
                    else Plugin.Log.LogWarning("Monster database: monsters.json isn't beside the DLL; every monster is read from its code.");
                }
                catch (Exception x) { Plugin.Log.LogError("Monster database: couldn't read monsters.json; every monster is read from its code. " + x.Message); }
            }
            return shipped.TryGetValue(Key(name, mod), out var found) ? found : null;
        }

        /// <summary>A monster kind's entry, by its enemyName and the mod of its prefab's AI (any version), or null.</summary>
        internal static Entry Of(EnemyType t)
        {
            var ai = t != null && t.enemyPrefab != null ? t.enemyPrefab.GetComponentInChildren<EnemyAI>(true) : null;
            if (ai == null) return null;
            var a = ai.GetType().Assembly;
            return Find(t.enemyName, a == typeof(EnemyAI).Assembly ? "the game" : a.GetName().Name);
        }

        /// <summary>The version of the mod a monster class comes from: its BepInEx plugin's version, or the game's version for vanilla.</summary>
        internal static string VersionOf(Type t)
        {
            if (t.Assembly == typeof(EnemyAI).Assembly)
                return "game " + (GameNetworkManager.Instance != null ? GameNetworkManager.Instance.gameVersionNum.ToString() : "?");
            foreach (var p in BepInEx.Bootstrap.Chainloader.PluginInfos.Values)
                if (p?.Instance != null && p.Instance.GetType().Assembly == t.Assembly) return p.Metadata.Version.ToString();
            return t.Assembly.GetName().Version?.ToString() ?? "?";
        }

        /// <summary>The database has this monster's numbers, checked against this very version of its mod. <see cref="Merge"/> then
        /// takes every number from the database, so the caller needn't read the monster's code first.</summary>
        internal static bool Checked(string name, string mod, string modVersion) => Find(name, mod)?.modVersion == modVersion;

        /// <summary>Puts the database's numbers into a rating read from code: all of them when the mod's version matches the one they were
        /// checked against; otherwise only where the code reading failed (damage not found, or "can't hurt" for a monster the database
        /// says can).</summary>
        internal static void Merge(Danger.Rating r)
        {
            var e = Find(r.Name, r.Mod);
            if (e == null) { r.Source = "read from its code"; return; }
            bool same = e.modVersion == r.ModVersion;
            bool failed = (r.CanHurt && r.Damage <= 0) || (!r.CanHurt && e.canHurt);
            if (!same && !failed) { r.Source = $"read from its code (database has {e.modVersion}, this is {r.ModVersion})"; return; }
            r.CanHurt = e.canHurt; r.Kills = e.killsOutright;
            r.Damage = e.damage; r.Cooldown = e.cooldown > 0 ? e.cooldown : 1f; r.CooldownFound = e.cooldown > 0;
            r.OwnHealth = e.health; r.OwnCanDie = e.canDie;
            if (e.speed > 0) r.Speed = e.speed;
            if (e.chaseSpeed > 0) r.ChaseSpeed = e.chaseSpeed;
            r.Source = same ? $"database ({e.source})" : $"database for {e.modVersion}, its code ({r.ModVersion}) couldn't be read ({e.source})";
            r.How = !r.CanHurt ? "can't hurt players" : r.Kills ? $"kills outright, every {r.Cooldown:0.##} s" : $"hits for {r.Damage}, every {r.Cooldown:0.##} s";
            if (!string.IsNullOrEmpty(e.notes)) r.How += "; " + e.notes;
        }

        /// <summary>Writes every rated monster in the database's shape (own numbers, not EverythingCanDie's).</summary>
        internal static void Export(IEnumerable<Danger.Rating> ratings)
        {
            var book = new Book
            {
                ecVersion = Plugin.Version,
                monsters = ratings.Select(r => new Entry
                {
                    name = r.Name,
                    mod = r.Mod,
                    modVersion = r.ModVersion,
                    aiClass = r.Class,
                    canHurt = r.CanHurt,
                    canDie = r.OwnCanDie,
                    killsOutright = r.Kills,
                    trap = r.Trap,
                    health = r.OwnHealth,
                    damage = r.Damage,
                    cooldown = r.CooldownFound ? r.Cooldown : 0f,
                    speed = r.Speed,
                    chaseSpeed = r.ChaseSpeed,
                    powerLevel = r.Type.PowerLevel,
                    maxCount = r.Type.MaxCount,
                    source = r.Source,
                    notes = Find(r.Name, r.Mod)?.notes ?? "",
                    ecHealth = Find(r.Name, r.Mod)?.ecHealth ?? 0,
                    bodyValue = Find(r.Name, r.Mod)?.bodyValue ?? "",
                }).ToArray(),
            };
            File.WriteAllText(Path.Combine(Paths.BepInExRootPath, "ExterminationCrew-monsters.json"), JsonUtility.ToJson(book, true));
        }
    }
}
