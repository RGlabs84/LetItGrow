using HarmonyLib;
using LetItGrow.Farming;

namespace LetItGrow.Patches
{
    // Ownership assignment is centralized on the server: ZDOMan.Update runs ReleaseZDOS only when
    // IsServer(), and every 2s it hands each ZDO near a player to that player's client unless the
    // current owner's active area covers the sector - the dedicated server's reference position
    // never does, so the tick's claim on the Scarecrow was stolen back within 2s of every reclaim
    // and the server-authoritative tick never caught an owning tick: the farm froze exactly while
    // someone stood there watching it (observed live: zero automation lines during a 3-minute
    // player visit, bracketed by normal away-visit bursts).
    //
    // ONLY the Scarecrow is pinned. The Farm Silo must NOT be: vanilla's chest-open handshake has
    // the owner hand the container to the opener (Container.RPC_RequestOpen ends in
    // `GetZDO().SetOwner(uid)`), and blocking that leaves the opener granted-but-not-owner - the
    // silo simply refuses to open (field-verified on 0.0.10, where the silo WAS pinned). Deposits
    // instead claim the silo at write time, skipping silos a player is browsing - see
    // ScarecrowController.DepositIntoSilos.
    //
    // Blocking at ZDO.SetOwner catches both halves of the vanilla handoff (the release-to-0 when
    // the server's own area doesn't cover the farm, and the assign-to-peer right after) while
    // leaving network-applied ownership (SetOwnerInternal) and our own claims untouched. Players
    // never need local ownership of the Scarecrow: settings go through ScarecrowSettingsRpc and
    // damage through WearNTear's owner-routed RPCs.
    [HarmonyPatch(typeof(ZDO), nameof(ZDO.SetOwner))]
    public static class ZDO_SetOwner_Patch
    {
        private static readonly int ScarecrowHash = FarmPrefabManager.ScarecrowPrefabName.GetStableHashCode();

        [HarmonyPrefix]
        public static bool Prefix(ZDO __instance, long uid)
        {
            if (ZNet.instance == null || !ZNet.instance.IsServer())
            {
                return true;
            }
            if (uid == ZDOMan.GetSessionID())
            {
                return true;
            }
            return __instance.GetPrefab() != ScarecrowHash;
        }
    }
}
