using System;
using HarmonyLib;

namespace LetItGrow.Patches
{
    // Plant.GetGrowTime() lerps between m_growTime and m_growTimeMax using the plant's own seed,
    // then Plant.SUpdate() compares elapsed time against that value to decide when to call Grow().
    // Dividing the result scales the wait proportionally for every prefab, regardless of its
    // individual grow-time range.
    [HarmonyPatch(typeof(Plant), "GetGrowTime")]
    public static class Plant_GetGrowTime_Patch
    {
        [HarmonyPostfix]
        public static void Postfix(ref float __result)
        {
            float multiplier = ConfigManager.GrowthSpeedMultiplier.Value;
            if (multiplier > 0f)
            {
                __result /= multiplier;
            }
        }
    }

    // Plant.UpdateHealth() sets the private m_status field to the FIRST condition that fails
    // (NoSun, NoSpace, WrongBiome, NotCultivated, TooHot, TooCold, NoAttachPiece) or Healthy if
    // none do. Running after it lets us override just the reasons the config asks to ignore,
    // without reimplementing Valheim's own growing-condition logic (which would go stale on updates).
    [HarmonyPatch(typeof(Plant), nameof(Plant.UpdateHealth))]
    public static class Plant_UpdateHealth_Patch
    {
        [HarmonyPostfix]
        public static void Postfix(Plant __instance)
        {
            Plant.Status original = __instance.m_status;
            Plant.Status overridden = original switch
            {
                Plant.Status.NoSun when ConfigManager.IgnoreSunRequirement.Value => Plant.Status.Healthy,
                Plant.Status.NoSpace when ConfigManager.IgnoreSpaceRequirement.Value => Plant.Status.Healthy,
                Plant.Status.WrongBiome when ConfigManager.IgnoreBiomeRequirement.Value => Plant.Status.Healthy,
                Plant.Status.NotCultivated when ConfigManager.IgnoreCultivationRequirement.Value => Plant.Status.Healthy,
                Plant.Status.TooHot when ConfigManager.IgnoreHeatRequirement.Value => Plant.Status.Healthy,
                Plant.Status.TooCold when ConfigManager.IgnoreColdRequirement.Value => Plant.Status.Healthy,
                Plant.Status.NoAttachPiece when ConfigManager.IgnoreAttachRequirement.Value => Plant.Status.Healthy,
                _ => original,
            };

            if (overridden == original)
            {
                return;
            }

            __instance.m_status = overridden;

            if (ConfigManager.DebugLogging.Value)
            {
                Plugin.Log.LogInfo($"LetItGrow: overrode {__instance.m_name} status {original} -> {overridden}");
            }
        }
    }

    // Plant.GetHoverText() is public and already vanilla-composed from m_status (see the patch above).
    // Appending here rather than reimplementing the method means this line always reflects whatever
    // GrowthSpeedMultiplier/status-override patches already changed, since GetGrowTime() picks up the
    // Plant_GetGrowTime_Patch postfix's scaling automatically (Harmony postfixes chain on the same call).
    [HarmonyPatch(typeof(Plant), nameof(Plant.GetHoverText))]
    public static class Plant_GetHoverText_Patch
    {
        [HarmonyPostfix]
        public static void Postfix(Plant __instance, ref string __result)
        {
            if (!ConfigManager.ShowGrowTimer.Value)
            {
                return;
            }

            double remaining = __instance.GetGrowTime() - __instance.TimeSincePlanted();
            __result += remaining <= 0.0
                ? "\nReady to harvest"
                : $"\nReady in {FormatRemaining(remaining)}";

            Player local = Player.m_localPlayer;
            if (local != null && local.InPlaceMode() && (Player_UpdatePlacement_GridPatch.IsCultivatorTableActive(local) || (local.m_buildPieces != null && local.m_buildPieces.m_canRemovePieces)))
            {
                __result += Localization.instance != null
                    ? Localization.instance.Localize("\n[<color=yellow><b>$KEY_Remove</b></color>] $hud_remove")
                    : "\n[<color=yellow><b>MMB</b></color>] Remove";
            }
        }

        private static string FormatRemaining(double seconds)
        {
            TimeSpan t = TimeSpan.FromSeconds(seconds);
            return t.TotalHours >= 1.0 ? $"{(int)t.TotalHours}h {t.Minutes}m" : $"{t.Minutes}m {t.Seconds}s";
        }
    }
}
