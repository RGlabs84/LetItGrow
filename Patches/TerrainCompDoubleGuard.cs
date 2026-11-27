using System;
using HarmonyLib;
using UnityEngine;

namespace LetItGrow.Patches
{
    // Last line of defence for the zone terrain record, sitting under vanilla TerrainComp.Awake.
    //
    // Vanilla no longer destroys the compiler already registered in the zone from inside Awake:
    // since Valheim 1.0 Awake only adds both to a pending-duplicates set there. The actual
    // clean-up happens a frame later, in the ARRIVING compiler's own Start, which sorts every
    // pending duplicate (globally, not just this zone) by its operation count and destroys all but
    // the one with the most - a tie goes to the later arrival. That destroy still goes through
    // ZNetScene.Destroy, which also destroys the loser's ZDO when this machine owns it (claiming it
    // first if nobody does). That is fine for the case vanilla wrote it for (a client's placeholder
    // compiler being superseded by the real one arriving from the server). It is catastrophic in
    // the case ZNetScene can also produce: ONE ZDO instantiated TWICE, because it was listed
    // twice in the create list. Then "the other compiler" is a second GameObject wrapped around
    // the SAME ZDO, and losing that tie destroys the zone's only terrain data. That is exactly what
    // happened on the Wonderland server on 04 Sep (three zones of a player's base, one tick),
    // when a Scarecrow visit and an AwayFromHome site anchored the same zone. ZoneAnchor now
    // prevents the double listing; this guard makes sure that even if something else ever
    // double-instantiates a compiler, the worst outcome is one stray GameObject.
    //
    // Same-ZDO case: detach the stale first instance from the ZDO immediately, in Awake, rather
    // than waiting for vanilla's own Start-time clean-up. The detached instance is inert for the
    // frame it spends waiting for that clean-up to run: Update only calls CheckLoad while
    // m_nview.IsValid(), which is false once m_zdo is null. Both instances read the same ZDO, so
    // their operation counts tie and vanilla's sort keeps the later arrival - the one this guard
    // did NOT detach - so the swap vanilla intended still happens, minus the data loss: its Destroy
    // sees a ZNetView with no ZDO, skips DestroyZDO, and just destroys the GameObject. The detach
    // writes m_zdo directly rather than calling ZNetView.ResetZDO(): ResetZDO also flips
    // zdo.Created back to false, and ZNetScene would instantiate the ZDO a THIRD time next frame,
    // forever.
    //
    // Different-ZDO case (a real duplicate pair in the world): vanilla's choice is left alone -
    // second-guessing it from a prefix means replacing Awake, which is more blast radius than a
    // guard should carry - but which of the two vanilla keeps now depends on their operation
    // counts, not simply which was registered first, so the warning reads both ZDOs' operation
    // counts and logs which one is about to lose and whether that loser's ZDO goes with it.
    [HarmonyPatch(typeof(TerrainComp), "Awake")]
    public static class TerrainCompDoubleGuard
    {
        // How many terrain operations a compiler ZDO holds - the header TerrainComp.Load reads into m_operations.
        private static int TerrainOps(ZDO zdo)
        {
            byte[] data = zdo != null ? zdo.GetByteArray(ZDOVars.s_TCData) : null;
            if (data == null) return 0;
            ZPackage pkg = new ZPackage(Utils.Decompress(data));
            pkg.ReadInt();          // format version
            return pkg.ReadInt();   // operations
        }

        [HarmonyPrefix]
        [HarmonyPriority(Priority.First)]
        public static void Prefix(TerrainComp __instance)
        {
            try
            {
                if (__instance == null) return;
                ZNetView view = __instance.GetComponent<ZNetView>();
                ZDO zdo = view != null ? view.GetZDO() : null;
                if (zdo == null) return;

                TerrainComp existing = TerrainComp.FindTerrainCompiler(__instance.transform.position);
                if (existing == null || existing == __instance) return;

                ZNetView existingView = existing.m_nview != null ? existing.m_nview : existing.GetComponent<ZNetView>();
                ZDO existingZdo = existingView != null ? existingView.GetZDO() : null;

                if (existingZdo == zdo)
                {
                    existingView.m_zdo = null;
                    Plugin.Log.LogWarning(
                        $"LetItGrow: terrain compiler ZDO {zdo.m_uid} at {__instance.transform.position} was instantiated twice; detached the stale first instance so vanilla's clean-up destroys only a GameObject, not the zone's terrain data.");
                    return;
                }

                bool existingHasData = existingZdo != null && existingZdo.GetByteArray(ZDOVars.s_TCData) != null;
                bool incomingHasData = zdo.GetByteArray(ZDOVars.s_TCData) != null;
                int existingOps = TerrainOps(existingZdo);
                int incomingOps = TerrainOps(zdo);
                bool existingLoses = existingOps <= incomingOps;
                ZDO loserZdo = existingLoses ? existingZdo : zdo;
                bool loserHasOwner = loserZdo != null && loserZdo.HasOwner();
                bool loserOwnedHere = loserZdo != null && loserZdo.IsOwner();
                bool loserZdoDies = !loserHasOwner || loserOwnedHere;
                Plugin.Log.LogWarning(
                    $"LetItGrow: two different terrain compiler ZDOs in the zone at {__instance.transform.position}. " +
                    $"Registered: {(existingZdo != null ? existingZdo.m_uid.ToString() : "?")} (has terrain data: {existingHasData}, {existingOps} operations). " +
                    $"Arriving: {zdo.m_uid} (has terrain data: {incomingHasData}, {incomingOps} operations). " +
                    $"Valheim 1.0 keeps whichever holds more operations (a tie favours the arriving one), so vanilla will destroy {(existingLoses ? "the registered one" : "the arriving one")}" +
                    $"{(loserZdoDies ? " - ITS ZDO WILL BE DESTROYED" : " - ZDO survives (owned by another peer; only this machine's GameObject is removed)")}.");
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError($"LetItGrow: the terrain compiler double-instantiation guard failed, letting vanilla run. {ex}");
            }
        }
    }
}
