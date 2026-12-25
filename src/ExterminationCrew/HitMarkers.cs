using System;
using System.Collections.Generic;
using System.Linq;
using BepInEx.Configuration;
using GameNetcodeStuff;
using HarmonyLib;
using TMPro;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.UI;

namespace ExterminationCrew
{
    /// <summary>Hit markers, damage lines and kill lines (queue 24c, her words 2026-12-12: "We should also have EC cover what the hitmarker
    /// mod does too, honestly. One huge mod that covers all the bases for making killing monsters feel better in lc"; and "Yes, it should
    /// switch off hitmarker. EC should print a warning whenever a redundant mod that it's turning off is detected").
    /// Our own code, drawn to lethal-company/STYLEBOOK.md (terminal font, orange, square lines):
    /// - a mark on the crosshair the moment your hit lands, red and larger on your kill, with a short tick made in code;
    /// - a damage line for the hitter, with the health left from the host's own count ("HOARDING BUG -1  (2 LEFT)");
    /// - kill lines ("ZMAJ KILLED HOARDING BUG"), for everyone or only your own, from the host's kill record (Hunt.Died), so the
    ///   killer is the real one for every monster.
    /// When Hitmarker (Zehs) is installed and any of these is on, its patches are removed at the main menu, with a warning.</summary>
    [HarmonyPatch]
    internal static class HitMarkers
    {
        internal const string HitmarkerGuid = "com.github.zehsteam.Hitmarker";
        const string HitBackMsg = "ExterminationCrew.HitBack", KillMsg = "ExterminationCrew.KillLine";
        static readonly Color Orange = new Color(1f, 0.416f, 0f), Red = new Color(1f, 0f, 0f);

        internal static ConfigEntry<bool> Marker, Sound, DamageLine;
        internal static ConfigEntry<string> KillLines;
        internal static ConfigEntry<float> Duration;
        static bool warned;

        internal static bool AnyOn => Plugin.On && Marker != null && (Marker.Value || Sound.Value || DamageLine.Value || KillLines.Value != "Off");

        internal static void Bind(ConfigFile cfg)
        {
            Marker = cfg.Bind("Hit markers", "HitMarker", true, "A mark on the crosshair when your hit lands on a monster; red and larger when your hit kills it. Your own setting.");
            Sound = cfg.Bind("Hit markers", "HitSound", true, "A short tick when your hit lands (a lower one on a kill). Your own setting.");
            DamageLine = cfg.Bind("Hit markers", "DamageLine", true, "A line under the crosshair with the damage you did and the health it has left. Your own setting.");
            KillLines = cfg.Bind("Hit markers", "KillLines", "Everyone", new ConfigDescription(
                "Lines saying who killed which monster: Everyone's kills, only Mine, or Off. Your own setting.",
                new AcceptableValueList<string>("Everyone", "Mine", "Off")));
            Duration = cfg.Bind("Hit markers", "LineSeconds", 4f, new ConfigDescription("How long a damage or kill line stays.", new AcceptableValueRange<float>(1f, 15f)));
        }

        // ---------- Hitmarker does the same job: one mod should draw these ----------
        [HarmonyPrefix, HarmonyPatch(typeof(MenuManager), "Start")]
        static void AtMenu()
        {
            if (!AnyOn || !BepInEx.Bootstrap.Chainloader.PluginInfos.ContainsKey(HitmarkerGuid)) return;
            try
            {
                int patched = Harmony.GetAllPatchedMethods().Count(m => { var i = Harmony.GetPatchInfo(m); return i != null && i.Owners.Contains(HitmarkerGuid); });
                if (patched == 0) return;
                Harmony.UnpatchID(HitmarkerGuid);
                if (!warned) { warned = true; Plugin.Log.LogWarning($"Hitmarker is installed: Extermination Crew turned it off ({patched} game methods un-patched) and shows hit markers, damage and kill lines itself. Turn off everything under \"Hit markers\" to let that mod do it instead."); }
            }
            catch (Exception e) { Plugin.Log.LogError("Couldn't turn off Hitmarker: " + e.Message); }
        }

        // ---------- your hit, on your machine ----------
        [HarmonyPrefix, HarmonyPatch(typeof(EnemyAI), nameof(EnemyAI.HitEnemyOnLocalClient)), HarmonyPriority(Priority.Low)]
        static void LocalHit(EnemyAI __instance, int force, PlayerControllerB playerWhoHit)
        {
            try
            {
                if (!AnyOn || __instance == null || __instance.isEnemyDead || force <= 0) return;
                var me = GameNetworkManager.Instance?.localPlayerController;
                if (me == null || playerWhoHit != me) return;
                View.Get().Mark(false);
                if (Sound.Value) Tick(false);
                // with Extermination Crew counting health the host sends the line back (with the health left); otherwise only the damage is known
                if (DamageLine.Value && !Killable.Active) View.Get().Line($"{Name(__instance)} -{force}");
            }
            catch (Exception e) { Plugin.Log.LogWarning("Hit marker failed: " + e.Message); }
        }

        /// <summary>A punch that landed but only added a fraction of a damage point (it carries to the next punch): the
        /// marker and tick still show, no damage line.</summary>
        internal static void Glance(EnemyAI ai, PlayerControllerB playerWhoHit)
        {
            try
            {
                if (!AnyOn || ai == null || ai.isEnemyDead) return;
                var me = GameNetworkManager.Instance?.localPlayerController;
                if (me == null || playerWhoHit != me) return;
                View.Get().Mark(false);
                if (Sound.Value) Tick(false);
            }
            catch (Exception e) { Plugin.Log.LogWarning("Hit marker failed: " + e.Message); }
        }

        /// <summary>Host, from Killable.Take: tells the hitter how much health is left.</summary>
        internal static void HitBack(EnemyAI ai, int force, int by, float left)
        {
            if (by < 0) return;
            var all = StartOfRound.Instance?.allPlayerScripts;
            if (all == null || by >= all.Length || all[by] == null) return;
            ulong to = all[by].actualClientId;
            string name = Name(ai);
            int l = Mathf.Max(0, Mathf.CeilToInt(left));
            var nm = NetworkManager.Singleton;
            if (to == nm.LocalClientId) { GotHitBack(name, force, l); return; }
            using (var w = new FastBufferWriter(256, Allocator.Temp))
            {
                w.WriteValueSafe(name); w.WriteValueSafe(force); w.WriteValueSafe(l);
                nm.CustomMessagingManager.SendNamedMessage(HitBackMsg, to, w);
            }
        }

        static void GotHitBack(string name, int force, int left)
        {
            if (!AnyOn || !DamageLine.Value) return;
            View.Get().Line(left > 0 ? $"{name} -{force}  ({left} left)" : $"{name} -{force}");
        }

        /// <summary>Host, from Hunt.Died: everyone hears who killed what.</summary>
        internal static void Killed(string name, int by, bool recent, int left, bool more)
        {
            var nm = NetworkManager.Singleton;
            if (nm == null || !nm.IsServer) return;
            int who = recent ? by : Hunt.ByNobody;
            GotKill(name, who, left, more);
            using (var w = new FastBufferWriter(256, Allocator.Temp))
            {
                w.WriteValueSafe(name); w.WriteValueSafe(who);
                w.WriteValueSafe(left); w.WriteValueSafe(more);   // a joiner older than 0.4.35 reads only the first two
                Hunt.ToClients(KillMsg, w);   // not to the host itself: it has just shown the line above (to all, the host saw it twice)
            }
        }

        /// <summary>"(3 remaining)": monsters on the moon that still count towards clearing it (her ask 2026-12-20, play night);
        /// "more to come" while the moon can still spawn. -1 = an older host that didn't send it: no count.</summary>
        internal static string Remaining(int left, bool more) =>
            left < 0 ? "" : more ? $" ({left} remaining, more to come)" : $" ({left} remaining)";

        static void GotKill(string name, int who, int left, bool more)
        {
            if (!AnyOn) return;
            var me = GameNetworkManager.Instance?.localPlayerController;
            bool mine = me != null && who >= 0 && who == (int)me.playerClientId;
            if (mine)
            {
                if (Marker.Value) View.Get().Mark(true);
                if (Sound.Value) Tick(true);
            }
            string k = KillLines.Value;
            if (k == "Off" || (k == "Mine" && !mine)) return;
            string line = mine ? $"You killed {name}"
                : who >= 0 ? $"{Hunt.PlayerName(who)} killed {name}"
                : who == Hunt.ByMonster ? $"{name} killed by another monster"
                : who == Hunt.ByTrap ? $"{name} killed by a trap or explosion"
                : $"{name} died";
            View.Get().Line(line + Remaining(left, more), mine);
        }

        // Patched because a lobby begins here: the hit and kill messages are listened for.
        [HarmonyPostfix, HarmonyPatch(typeof(StartOfRound), "Start")]
        static void Hook()
        {
            var msg = NetworkManager.Singleton?.CustomMessagingManager;
            if (msg == null) return;
            if (!NetworkManager.Singleton.IsServer)
            {
                msg.RegisterNamedMessageHandler(HitBackMsg, (_, r) => { r.ReadValueSafe(out string n); r.ReadValueSafe(out int f); r.ReadValueSafe(out int l); GotHitBack(n, f, l); });
                msg.RegisterNamedMessageHandler(KillMsg, (_, r) =>
                {
                    r.ReadValueSafe(out string n); r.ReadValueSafe(out int w); int left = -1; bool more = false;
                    if (r.TryBeginRead(sizeof(int) + 1)) { r.ReadValue(out left); r.ReadValue(out more); }
                    GotKill(n, w, left, more);
                });
            }
        }

        // Patched because a lobby ends here: the handlers belong to that lobby.
        [HarmonyPrefix, HarmonyPatch(typeof(StartOfRound), "OnDestroy")]
        static void Unhook()
        {
            var msg = NetworkManager.Singleton?.CustomMessagingManager;
            msg?.UnregisterNamedMessageHandler(HitBackMsg);
            msg?.UnregisterNamedMessageHandler(KillMsg);
        }

        static string Name(EnemyAI ai)
        {
            string n = ai?.enemyType?.enemyName;
            try { var s = ai?.GetComponentInChildren<ScanNodeProperties>(); if (s != null && !string.IsNullOrEmpty(s.headerText)) n = s.headerText; } catch { /* a monster being destroyed as it is named: its type's name is used */ }
            return string.IsNullOrEmpty(n) ? "Monster" : n;
        }

        // ---------- the tick: made in code, no sound file ----------
        static AudioClip hitClip, killClip;
        static void Tick(bool kill)
        {
            var src = HUDManager.Instance?.UIAudio;
            if (src == null) return;
            if (hitClip == null) { hitClip = MakeTick("EC hit tick", 2600f, 0.045f); killClip = MakeTick("EC kill tick", 1300f, 0.11f); }
            src.PlayOneShot(kill ? killClip : hitClip, 0.6f);
        }

        static AudioClip MakeTick(string name, float hz, float seconds)
        {
            const int rate = 44100;
            int n = (int)(rate * seconds);
            var data = new float[n];
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)rate;
                float env = Mathf.Exp(-t * 60f / seconds / 10f) * Mathf.Clamp01(i / 40f);
                data[i] = env * (Mathf.Sin(2f * Mathf.PI * hz * t) * 0.7f + Mathf.Sin(2f * Mathf.PI * hz * 1.5f * t) * 0.3f);
            }
            var c = AudioClip.Create(name, n, 1, rate, false);
            c.SetData(data, 0);
            return c;
        }

        // ---------- drawing ----------
        internal class View : MonoBehaviour
        {
            static View me;
            RectTransform mark;
            readonly Image[] arms = new Image[4];
            float markUntil, markLong;
            bool markKill;
            RectTransform lines;
            readonly List<(TextMeshProUGUI Text, float Until)> shown = new List<(TextMeshProUGUI, float)>();

            internal static View Get()
            {
                if (me != null) return me;
                var go = new GameObject("Extermination Crew hit markers");
                DontDestroyOnLoad(go);
                var canvas = go.AddComponent<Canvas>();
                canvas.renderMode = RenderMode.ScreenSpaceOverlay;
                canvas.sortingOrder = 40;
                var scaler = go.AddComponent<CanvasScaler>();
                scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
                scaler.referenceResolution = new Vector2(1920, 1080);
                scaler.matchWidthOrHeight = 0.5f;
                me = go.AddComponent<View>();
                me.Build();
                return me;
            }

            void Build()
            {
                mark = new GameObject("mark", typeof(RectTransform)).GetComponent<RectTransform>();
                mark.SetParent(transform, false);
                mark.sizeDelta = Vector2.zero;
                for (int i = 0; i < 4; i++)
                {
                    var a = new GameObject("arm", typeof(RectTransform), typeof(Image));
                    var rt = a.GetComponent<RectTransform>();
                    rt.SetParent(mark, false);
                    rt.sizeDelta = new Vector2(12f, 3f);
                    float ang = 45f + 90f * i;
                    rt.localRotation = Quaternion.Euler(0, 0, ang);
                    rt.anchoredPosition = new Vector2(Mathf.Cos(ang * Mathf.Deg2Rad), Mathf.Sin(ang * Mathf.Deg2Rad)) * 14f;
                    arms[i] = a.GetComponent<Image>();
                    arms[i].raycastTarget = false;
                }
                mark.gameObject.SetActive(false);
                lines = new GameObject("lines", typeof(RectTransform), typeof(VerticalLayoutGroup)).GetComponent<RectTransform>();
                lines.SetParent(transform, false);
                lines.anchoredPosition = new Vector2(0f, -150f);
                lines.sizeDelta = new Vector2(900f, 200f);
                lines.pivot = new Vector2(0.5f, 1f);
                var v = lines.GetComponent<VerticalLayoutGroup>();
                v.childAlignment = TextAnchor.UpperCenter; v.spacing = 2f; v.childControlHeight = true; v.childControlWidth = true; v.childForceExpandHeight = false;
            }

            internal static IEnumerable<string> Texts => me == null ? Enumerable.Empty<string>() : me.shown.Where(x => x.Text != null).Select(x => x.Text.text).ToList();
            internal static bool Marked => me != null && me.mark.gameObject.activeSelf;
            internal static bool KillMarked => Marked && me.markKill;

            internal void Mark(bool kill)
            {
                if (!Marker.Value) return;
                markKill = kill || (markKill && Time.time < markUntil);
                markLong = markKill ? 0.6f : 0.3f;
                markUntil = Time.time + markLong;
                mark.localScale = Vector3.one * (markKill ? 1.4f : 1f);
                mark.gameObject.SetActive(true);
            }

            internal void Line(string text, bool mine = false)
            {
                var go = new GameObject("line", typeof(RectTransform), typeof(TextMeshProUGUI));
                go.transform.SetParent(lines, false);
                var t = go.GetComponent<TextMeshProUGUI>();
                var f = Font();
                if (f != null) t.font = f;
                t.fontSize = 24f;
                t.alignment = TextAlignmentOptions.Center;
                t.enableWordWrapping = false;
                t.raycastTarget = false;
                t.color = mine ? Red : Orange;
                t.text = text.ToUpperInvariant();
                shown.Add((t, Time.time + Duration.Value));
                while (shown.Count > 4) { Destroy(shown[0].Text.gameObject); shown.RemoveAt(0); }
            }

            static TMP_FontAsset font;
            static TMP_FontAsset Font()
            {
                if (font != null) return font;
                try { font = FindObjectOfType<Terminal>()?.screenText?.textComponent?.font; } catch { /* no terminal in this scene: the HUD's font is tried next */ }
                if (font == null) try { font = HUDManager.Instance?.controlTipLines?.FirstOrDefault(x => x != null)?.font; } catch { /* no HUD yet: asked again on the next line shown */ }
                return font;
            }

            void Update()
            {
                if (mark.gameObject.activeSelf)
                {
                    float left = markUntil - Time.time;
                    if (left <= 0f) { mark.gameObject.SetActive(false); markKill = false; }
                    else { var c = markKill ? Red : Orange; c.a = Mathf.Clamp01(left / markLong * 1.5f); foreach (var a in arms) a.color = c; }
                }
                for (int i = shown.Count - 1; i >= 0; i--)
                {
                    var (t, until) = shown[i];
                    if (t == null) { shown.RemoveAt(i); continue; }
                    float left = until - Time.time;
                    if (left <= 0f) { Destroy(t.gameObject); shown.RemoveAt(i); continue; }
                    if (left < 0.5f) { var c = t.color; c.a = left / 0.5f; t.color = c; }
                }
            }
        }
    }
}
