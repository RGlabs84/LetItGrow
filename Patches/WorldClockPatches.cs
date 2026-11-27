using HarmonyLib;

namespace LetItGrow.Patches
{
    // ZNet.UpdateNetTime() only advances m_netTime (the world clock) while GetNrOfPlayers() > 0 -
    // an empty dedicated server's clock is frozen. Plant.TimeSincePlanted() measures a crop's age
    // against that clock, so a crop planted during an away-tend visit with nobody online stays
    // seconds old forever and the maturity gate in both vanilla SUpdate and our GrowthPass can
    // never pass (observed live: probe pinned at 4s across hours of real time, growTime 121s).
    // Running after vanilla, we add the frame's dt in exactly the one case vanilla skipped:
    // server-side with zero players. Clients and populated servers are untouched, and the clock
    // still persists through the normal world save (m_netTime is part of the save payload).
    [HarmonyPatch(typeof(ZNet), "UpdateNetTime")]
    public static class ZNet_UpdateNetTime_Patch
    {
        [HarmonyPostfix]
        public static void Postfix(ZNet __instance, float dt)
        {
            if (!ConfigManager.AwayTendingTimeFlows.Value)
            {
                return;
            }
            if (!__instance.IsServer() || __instance.GetNrOfPlayers() > 0)
            {
                return;
            }
            __instance.m_netTime += dt;
        }
    }
}
