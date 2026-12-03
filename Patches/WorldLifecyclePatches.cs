using System;
using HarmonyLib;
using LetItGrow.Farming;

namespace LetItGrow.Patches
{
    // Wires the Scarecrow away-tending keeper to the world's own lifecycle: starts once a world
    // (singleplayer, host, or client session) is actually up, stops the instant it tears down.
    // Adapted from AwayFromHome/LifecyclePatch.cs.
    [HarmonyPatch]
    public static class WorldLifecyclePatches
    {
        [HarmonyPatch(typeof(ZNet), nameof(ZNet.Start))]
        [HarmonyPostfix]
        public static void ZNet_Start_Postfix()
        {
            try
            {
                ScarecrowKeeper.Start();

                // Both sides register: the server registers the configure handler, every client
                // registers the reply handler that shows the server's verdict as a toast.
                ScarecrowSettingsRpc.OnZNetStart();
                // The admin crop-purge request rides the same routed-RPC path (handler is a no-op
                // off the server; replies come back through ScarecrowSettingsRpc's toast).
                CropPurge.OnZNetStart();
                // Every peer registers (felling clients send, the server records and regrows).
                StumpRegrow.OnZNetStart();

                // Only the server holds the whole ZDO table, so only the server can enumerate every
                // standing Scarecrow; a client never needs the full list (it only ever interacts with
                // whichever Scarecrow it is standing next to, which already works via the normal
                // loaded-zone path).
                if (ZNet.instance != null && ZNet.instance.IsServer() && Plugin.Instance != null)
                {
                    Plugin.Instance.StartCoroutine(ScarecrowRegistry.ScanLoop());
                    FarmStatsExport.Start();
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError($"LetItGrow: {nameof(ZNet_Start_Postfix)} failed. {ex}");
            }
        }

        [HarmonyPatch(typeof(ZNet), "Shutdown")]
        [HarmonyPostfix]
        public static void ZNet_Shutdown_Postfix()
        {
            try
            {
                ScarecrowKeeper.Stop();
                FarmStatsExport.Stop();
                StumpRegrow.OnZNetShutdown();
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError($"LetItGrow: {nameof(ZNet_Shutdown_Postfix)} failed (non-fatal). {ex}");
            }
        }
    }
}
