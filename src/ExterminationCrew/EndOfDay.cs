using HarmonyLib;
using TMPro;
using UnityEngine;

namespace ExterminationCrew
{
    /// <summary>The end-of-day screen gets one more line under the scrap collected: "Monsters killed: 4 of 6", and
    /// "MOON CLEARED" when it was (her Q49 answer: "also in the end-of-day stats"). The line is a copy of the screen's own
    /// text, so it has the game's font and colour (stylebook).</summary>
    [HarmonyPatch]
    internal static class EndOfDay
    {
        static TextMeshProUGUI line;

        [HarmonyPostfix, HarmonyPatch(typeof(HUDManager), nameof(HUDManager.FillEndGameStats))]
        static void Fill(HUDManager __instance)
        {
            var c = Hunt.Now;
            bool show = Plugin.On && Plugin.ShowEndOfDay.Value && (c.Killed + c.Left > 0 || c.Cleared);
            var src = __instance.statsUIElements?.quotaNumerator;
            if (src == null) return;
            if (line == null)
            {
                line = Object.Instantiate(src.gameObject, src.transform.parent).GetComponent<TextMeshProUGUI>();
                line.name = "ExterminationCrewLine";
                var r = line.rectTransform;
                r.anchoredPosition = src.rectTransform.anchoredPosition + new Vector2(0f, -src.rectTransform.rect.height * 1.1f);
                r.sizeDelta = new Vector2(Mathf.Max(src.rectTransform.sizeDelta.x, 400f), src.rectTransform.sizeDelta.y);
                line.fontSize = src.fontSize * 0.55f;
                line.enableAutoSizing = false;
                line.enableWordWrapping = false;
                line.alignment = TextAlignmentOptions.Left;
            }
            line.gameObject.SetActive(show);
            if (show) line.text = Text(c);
        }

        internal static string Text(Hunt.Tally c) =>
            $"Monsters killed: {c.Killed} of {c.Killed + c.Left}" + (c.Cleared ? "  MOON CLEARED" : "");
    }
}
