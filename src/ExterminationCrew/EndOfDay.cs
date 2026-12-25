using HarmonyLib;
using TMPro;
using UnityEngine;

namespace ExterminationCrew
{
    /// <summary>The end-of-day screen gets one more line beside the scrap collected: "Monsters killed: 4 of 6", and
    /// "MOON CLEARED" when it was (her Q49 answer: "also in the end-of-day stats"). The line is a copy of the screen's own
    /// text, so it has the game's font and colour (stylebook).</summary>
    [HarmonyPatch]
    internal static class EndOfDay
    {
        static TextMeshProUGUI line;

        // Patched because the game fills its end-of-day screen here: the monsters line is added to it.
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
                // to the left of the COLLECTED box, right-aligned against it (inside the box there's no room)
                var r = line.rectTransform;
                // The collected number and the total below it sit inside the box, which starts about one number-width to
                // their left (measured in the game, 1920x1080): the line ends just left of the box, level with its middle.
                var k = new Vector3[4];
                src.rectTransform.GetWorldCorners(k);   // bottom-left, top-left, top-right, bottom-right
                r.pivot = new Vector2(1f, 0.5f);
                r.sizeDelta = new Vector2(600f, src.rectTransform.sizeDelta.y * 2f);
                r.position = k[0] - (k[3] - k[0]) * 1.2f;
                line.fontSize = src.fontSize * 0.5f;
                line.enableAutoSizing = false;
                line.enableWordWrapping = false;
                line.alignment = TextAlignmentOptions.Right;
            }
            line.gameObject.SetActive(show);
            if (show) line.text = Text(c);
        }

        internal static string Text(Hunt.Tally c) =>
            $"Monsters killed: {c.Killed} of {c.Killed + c.Left}" + (c.Cleared ? "\nMOON CLEARED" : "");
    }
}
