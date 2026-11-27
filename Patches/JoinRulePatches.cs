using HarmonyLib;

namespace LetItGrow.Patches
{
    // THE JOIN RULE (0.4.0): a SERVER running this mod requires it of every player; a PLAYER who has it
    // can still join a server that does not.
    //
    // ConfigManager sets ModRequired, because a game without this mod destroys a bare regrowing Magecap
    // the moment its area loads. ServerSync applies that flag to both ends, so on its own it would also
    // log a player out of every server without the mod. This undoes only that half: IsVersionOk with
    // nothing received is reached only on a joining client (the server asks it once it HAS the client's
    // version, and refuses a client that never sent one without asking it at all).
    [HarmonyPatch(typeof(ServerSync.VersionCheck), "IsVersionOk")]
    public static class VersionCheck_ServerWithoutTheMod_Patch
    {
        [HarmonyPostfix]
        public static void Postfix(string ___ReceivedMinimumRequiredVersion, ref bool __result)
        {
            if (___ReceivedMinimumRequiredVersion == null)
            {
                __result = true;
            }
        }
    }
}
