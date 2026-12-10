using System.Collections.Generic;
using System.Linq;
using BepInEx.Configuration;
using UnityEngine;

namespace ExterminationCrew
{
    /// <summary>Monster, moon and item names as the settings write them: spaces, dashes and capitals don't matter.</summary>
    internal static class Names
    {
        public static string Norm(string s) => s == null ? "" : new string(s.Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant();

        static readonly Dictionary<ConfigEntry<string>, (string raw, HashSet<string> set)> sets = new Dictionary<ConfigEntry<string>, (string, HashSet<string>)>();

        /// <summary>A setting's list, read again whenever the setting changes.</summary>
        public static HashSet<string> Set(ConfigEntry<string> e)
        {
            if (e == null) return new HashSet<string>();
            if (sets.TryGetValue(e, out var c) && c.raw == e.Value) return c.set;
            var set = new HashSet<string>(Split(e.Value).Select(Norm).Where(n => n != ""));
            sets[e] = (e.Value, set);
            return set;
        }

        public static IEnumerable<string> Split(string s) => (s ?? "").Split(',', ';').Select(x => x.Trim()).Where(x => x != "");

        /// <summary>The names a monster goes by: its own (enemyName) and what its scan says.</summary>
        public static IEnumerable<string> Of(EnemyAI e)
        {
            if (e?.enemyType != null) yield return Norm(e.enemyType.enemyName);
            var scan = e != null ? e.GetComponentInChildren<ScanNodeProperties>(true) : null;
            if (scan != null && !string.IsNullOrEmpty(scan.headerText)) yield return Norm(scan.headerText);
        }

        public static bool In(EnemyAI e, ConfigEntry<string> list) { var s = Set(list); return Of(e).Any(s.Contains); }

        /// <summary>A moon's name without the number in front ("41 Experimentation" → "experimentation").</summary>
        public static string Moon(SelectableLevel l) => l == null ? "" : Norm(l.PlanetName.TrimStart("0123456789 ".ToCharArray()));

        /// <summary>A vanilla item by name ("Gold bar", "goldbar" or the item's own name).</summary>
        public static Item Item(string name)
        {
            var list = StartOfRound.Instance?.allItemsList?.itemsList;
            if (list == null) return null;
            string n = Norm(name);
            return list.FirstOrDefault(i => i != null && i.spawnPrefab != null && Norm(i.itemName) == n)
                ?? list.FirstOrDefault(i => i != null && i.spawnPrefab != null && Norm(i.name) == n);
        }

        public static string Describe(EnemyAI e) => e?.enemyType != null ? e.enemyType.enemyName : "?";

        public static string Clock(int hour24) { int h = hour24 % 12 == 0 ? 12 : hour24 % 12; return $"{h} {(hour24 % 24 < 12 ? "AM" : "PM")}"; }

        public static Vector3 Jitter(Vector3 at, float r) => at + new Vector3(Random.Range(-r, r), 0f, Random.Range(-r, r));
    }
}
