using HarmonyLib;
using LetItGrow.Farming;
using UnityEngine;

namespace LetItGrow.Patches
{
    // Restores hover detection in place mode for removable farming targets. In vanilla Valheim,
    // Player.UpdateHover sets m_hovering = null whenever InPlaceMode() is true, so pickables and
    // crops receive zero hover text and the crosshair stays white. When holding the Cultivator
    // or Hammer, this postfix routes through FarmingTargeting to assign m_hovering to the targeted
    // planted pickable or crop, turning the crosshair yellow and showing its name and remove prompt.
    [HarmonyPatch(typeof(Player), "UpdateHover")]
    public static class Player_UpdateHover_FarmingPatch
    {
        [HarmonyPostfix]
        public static void Postfix(Player __instance)
        {
            if (__instance != Player.m_localPlayer || !__instance.InPlaceMode() || __instance.IsDead())
            {
                return;
            }

            bool isCultivator = Player_UpdatePlacement_GridPatch.IsCultivatorTableActive(__instance);
            bool isHammer = !isCultivator && __instance.m_buildPieces != null && __instance.m_buildPieces.m_canRemovePieces;

            if (!isCultivator && !isHammer)
            {
                return;
            }

            if (FarmingTargeting.FindRemovalTarget(__instance, isCultivator, out Pickable pickable, out Piece piece))
            {
                if (pickable != null)
                {
                    __instance.m_hovering = pickable.gameObject;
                }
                else if (piece != null)
                {
                    __instance.m_hovering = piece.gameObject;
                }
            }
        }
    }
}
