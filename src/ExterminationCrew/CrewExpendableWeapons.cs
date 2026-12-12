using System;
using System.Reflection;
using BepInEx.Bootstrap;

namespace ExterminationCrew
{
    /// <summary>With Crew Expendable (0.3.0 or later) installed, its dead crews carry weapons more often (QUEUE 18, her ask
    /// 2026-12-12: "we want there to usually be at least one extra weapon in the facility, so even if they completely run out of
    /// credits, there's at least one [weapon] they can find"). Through Crew Expendable's public API
    /// (CrewExpendable.Api.SetCategoryWeight), found by reflection: no dependency, and nothing happens without it.
    /// Why 3 by default: in the pack's gear table weapons (shovel, stun grenade, zap gun, shotgun, knife) are about 13% of the
    /// draws, so a facility whose bodies carry 6 pieces has at least one weapon about 56% of the time. x2 makes that about 79%,
    /// x3 about 89% (and 97% at 9 pieces, a usual Experimentation), x5 about 96% but then over 40% of all found gear is a weapon,
    /// crowding out flashlights and walkie-talkies.</summary>
    internal static class CrewExpendableWeapons
    {
        internal const string Guid = "nine78.crewexpendable";
        const string Owner = "Extermination Crew";
        static MethodInfo setCategory, clear;
        internal static float Applied = -1f;

        internal static void Start()
        {
            if (!Chainloader.PluginInfos.TryGetValue(Guid, out var info) || info.Instance == null) return;
            var api = info.Instance.GetType().Assembly.GetType("CrewExpendable.Api");
            setCategory = api?.GetMethod("SetCategoryWeight", new[] { typeof(string), typeof(string), typeof(float) });
            clear = api?.GetMethod("ClearWeights", new[] { typeof(string) });
            if (setCategory == null || clear == null)
            {
                Plugin.Log.LogInfo($"Crew Expendable {info.Metadata.Version} has no gear-weight API (0.3.0 or later has): its weapons stay as they are");
                return;
            }
            Apply();
            Plugin.CrewWeapons.SettingChanged += (_, __) => Apply();
            Plugin.Enabled.SettingChanged += (_, __) => Apply();
        }

        static void Apply()
        {
            try
            {
                float x = Plugin.On ? Plugin.CrewWeapons.Value : 1f;
                if (x == 1f) clear.Invoke(null, new object[] { Owner });
                else setCategory.Invoke(null, new object[] { Owner, "weapons", x });
                Applied = x;
                Plugin.Log.LogInfo($"Crew Expendable's bodies: weapons x{x:0.##} (from the next landing)");
            }
            catch (Exception e) { Plugin.Log.LogWarning("Couldn't set Crew Expendable's weapon weight: " + (e.InnerException ?? e).Message); }
        }
    }
}
