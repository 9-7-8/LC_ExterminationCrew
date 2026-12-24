using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using Unity.Collections;
using Unity.Netcode;

namespace ExterminationCrew
{
    /// <summary>0.4.38: settings where the host's value counts for everyone, sent to every guest when they join and again whenever the
    /// host changes one (LethalConfig). Each is sent by its "Section/Key" name with its value as a number, so a guest on another version
    /// simply skips names it doesn't know. Read them with <see cref="Value(ConfigEntry{float})"/> and the others: the host's value on a
    /// guest once it has come, else the guest's own.</summary>
    internal static class HostRules
    {
        const string Msg = "ExterminationCrew.HostRules";
        static readonly List<ConfigEntryBase> entries = new List<ConfigEntryBase>();
        static readonly Dictionary<string, float> host = new Dictionary<string, float>();
        /// <summary>Everyone: the host's values just came (or changed).</summary>
        internal static event Action Changed;

        static string Name(ConfigEntryBase e) => e.Definition.Section + "/" + e.Definition.Key;

        /// <summary>Add settings the host decides. Changing one on the host sends them all again.</summary>
        internal static void Add(params ConfigEntryBase[] list)
        {
            foreach (var e in list)
            {
                if (e == null || entries.Contains(e)) continue;
                entries.Add(e);
                switch (e)
                {
                    case ConfigEntry<bool> b: b.SettingChanged += (_, __) => HostChanged(); break;
                    case ConfigEntry<int> i: i.SettingChanged += (_, __) => HostChanged(); break;
                    case ConfigEntry<float> f: f.SettingChanged += (_, __) => HostChanged(); break;
                    case ConfigEntry<string> s: s.SettingChanged += (_, __) => HostChanged(); break;   // strings: an index into AcceptableValueList
                }
            }
        }

        static void HostChanged()
        {
            var nm = NetworkManager.Singleton;
            if (nm == null || !nm.IsListening) { Raise(); return; }   // in the menu: our own values
            if (!nm.IsServer) return;   // a guest's own change doesn't count while in a game
            Send(null);
            Raise();
        }

        static void Raise() { try { Changed?.Invoke(); } catch (Exception e) { Plugin.Log.LogWarning("Host settings: a listener failed: " + e.Message); } }

        static float Number(ConfigEntryBase e)
        {
            switch (e)
            {
                case ConfigEntry<bool> b: return b.Value ? 1f : 0f;
                case ConfigEntry<int> i: return i.Value;
                case ConfigEntry<float> f: return f.Value;
                case ConfigEntry<string> s when s.Description?.AcceptableValues is AcceptableValueList<string> l: return Array.IndexOf(l.AcceptableValues, s.Value);
            }
            return 0f;
        }

        static bool Host(ConfigEntryBase e, out float v)
        {
            v = 0f;
            var nm = NetworkManager.Singleton;
            return nm != null && nm.IsListening && !nm.IsServer && host.TryGetValue(Name(e), out v);
        }

        internal static float Value(ConfigEntry<float> e) => Host(e, out float v) ? v : e.Value;
        internal static int Value(ConfigEntry<int> e) => Host(e, out float v) ? (int)Math.Round(v) : e.Value;
        internal static bool Value(ConfigEntry<bool> e) => Host(e, out float v) ? v > 0.5f : e.Value;
        internal static string Value(ConfigEntry<string> e)
        {
            if (Host(e, out float v) && e.Description?.AcceptableValues is AcceptableValueList<string> l && v >= 0 && v < l.AcceptableValues.Length) return l.AcceptableValues[(int)v];
            return e.Value;
        }

        /// <summary>Host: the settings to every guest, or to one that just joined.</summary>
        internal static void Send(ulong? to)
        {
            var nm = NetworkManager.Singleton;
            if (nm?.CustomMessagingManager == null || !nm.IsServer) return;
            int size = 8;
            foreach (var e in entries) size += 8 + Name(e).Length * 4;
            using (var w = new FastBufferWriter(size, Allocator.Temp))
            {
                w.WriteValueSafe(entries.Count);
                foreach (var e in entries) { w.WriteValueSafe(Name(e)); w.WriteValueSafe(Number(e)); }
                if (to.HasValue) { if (to.Value != NetworkManager.ServerClientId) nm.CustomMessagingManager.SendNamedMessage(Msg, to.Value, w); }
                else Hunt.ToClients(Msg, w);
            }
        }

        internal static void Hook(bool server)
        {
            host.Clear();
            if (server) return;
            NetworkManager.Singleton?.CustomMessagingManager?.RegisterNamedMessageHandler(Msg, (_, r) =>
            {
                r.ReadValueSafe(out int n);
                for (int i = 0; i < n; i++) { r.ReadValueSafe(out string k); r.ReadValueSafe(out float v); host[k] = v; }
                Plugin.Log.LogInfo($"Host settings: {n} came from the host");
                Raise();
            });
        }

        internal static void Unhook()
        {
            NetworkManager.Singleton?.CustomMessagingManager?.UnregisterNamedMessageHandler(Msg);
            host.Clear();
        }
    }
}
