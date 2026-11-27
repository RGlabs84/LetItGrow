using HarmonyLib;
using LetItGrow.Farming;
using UnityEngine;

namespace LetItGrow.Patches
{
    // Grid-mode input, gated strictly to the Cultivator's own PieceTable so a player who never
    // presses the grid toggle key sees zero behavior change while building anything else.
    [HarmonyPatch(typeof(Player), "UpdatePlacement")]
    public static class Player_UpdatePlacement_GridPatch
    {
        private static PieceTable _cultivatorTable;
        private static bool _resolvedTable;

        [HarmonyPostfix]
        public static void Postfix(Player __instance, bool takeInput)
        {
            if (__instance != Player.m_localPlayer)
            {
                return;
            }

            if (!__instance.InPlaceMode() || !IsCultivatorTableActive(__instance))
            {
                GridPlacementController.ClearPreview();
                return;
            }

            if (takeInput && (Chat.instance == null || !Chat.instance.HasFocus()))
            {
                GridPlacementController.HandleInput(__instance);
                HandleCultivatorRemoval(__instance);
            }

            // Outside the input gate on purpose: the preview must track the ghost every frame,
            // including frames where a menu holds input, or it visibly freezes mid-air.
            GridPlacementController.UpdatePreview(__instance);
        }

        // ONCE PER RELEASE, exactly as vanilla. Player.UpdatePlacement stamps m_removePressedTime
        // when the Remove button (or JoyRemove) is RELEASED, and only if Shift+MMB copy-piece has
        // not blocked it; it then consumes the stamp for tables that can remove pieces. The
        // Cultivator's cannot, so the stamp is still there for this postfix in the same frame,
        // inside vanilla's own 0.2 s window. 0.2.4/0.2.5 also accepted the button DOWN and HELD
        // and the raw middle mouse button: a held MMB re-entered here every m_removeDelay (0.25 s) and
        // mowed the neighbouring plants, a quick click could fire twice (press, then the un-consumed
        // release stamp), and a rebound Remove key was ignored. m_lastToolUseTime is no longer stamped
        // here either - Remove/RemoveCropPiece stamp it when something actually came out, so a click at
        // nothing does not hold up planting for m_placeDelay.
        private static void HandleCultivatorRemoval(Player player)
        {
            if (Hud.IsPieceSelectionVisible())
            {
                return;
            }

            // Grid mode confirms on the DOWN of its confirm key (default: middle mouse, the same button
            // as Remove); the release of that same press would otherwise remove the plant under the
            // crosshair - possibly the one just planted. The frame the confirm key comes up is the
            // grid's, not ours.
            if (GridPlacementController.GridModeActive && Input.GetKeyUp(ConfigManager.GridConfirmKey.Value))
            {
                player.m_removePressedTime = -9999f;
                return;
            }

            if (Time.time - player.m_removePressedTime >= 0.2f
                || Time.time - player.m_lastToolUseTime <= player.m_removeDelay)
            {
                return;
            }

            player.m_removePressedTime = -9999f;

            if (player.m_hovering != null)
            {
                Pickable hPickable = player.m_hovering.GetComponentInParent<Pickable>();
                if (hPickable != null && NaturePickables.IsRemovableByUs(hPickable))
                {
                    NaturePickables.Remove(player, hPickable);
                    return;
                }

                Piece hPiece = player.m_hovering.GetComponentInParent<Piece>();
                if (hPiece != null && FarmingTargeting.IsRemovableCrop(hPiece))
                {
                    NaturePickables.RemoveCropPiece(player, hPiece);
                    return;
                }
            }

            if (FarmingTargeting.FindRemovalTarget(player, cultivatorMode: true, out Pickable pickable, out Piece piece))
            {
                if (pickable != null && NaturePickables.IsRemovableByUs(pickable))
                {
                    NaturePickables.Remove(player, pickable);
                }
                else if (piece != null && FarmingTargeting.IsRemovableCrop(piece))
                {
                    NaturePickables.RemoveCropPiece(player, piece);
                }
            }
        }

        public static bool IsCultivatorTableActive(Player player)
        {
            if (player == null)
            {
                return false;
            }

            ItemDrop.ItemData right = player.GetRightItem();
            if (right != null && (right.m_dropPrefab?.name == "Cultivator" || right.m_shared?.m_name == "$item_cultivator"))
            {
                return true;
            }

            PieceTable table = player.m_buildPieces;
            if (table != null && (table.name.StartsWith("_CultivatorPieceTable") || table.name.StartsWith("PieceTableCultivator")))
            {
                return true;
            }

            if (!_resolvedTable)
            {
                GameObject cultivatorPrefab = ObjectDB.instance?.GetItemPrefab("Cultivator");
                _cultivatorTable = cultivatorPrefab?.GetComponent<ItemDrop>()?.m_itemData?.m_shared?.m_buildPieces;
                _resolvedTable = _cultivatorTable != null;
            }

            return _cultivatorTable != null && player.m_buildPieces == _cultivatorTable;
        }
    }

    // With grid mode on, the normal place action IS the grid confirm - what the preview shows is
    // what left-click plants. Prefix instead of postfix so vanilla's single placement (and its
    // resource debit) never runs alongside the grid's own placement + debit. The selected piece is
    // re-derived from the build table rather than binding TryPlacePiece's parameter by name, so a
    // vanilla rename of the parameter can't silently break the patch bind.
    [HarmonyPatch(typeof(Player), "TryPlacePiece")]
    public static class Player_TryPlacePiece_GridPatch
    {
        [HarmonyPrefix]
        public static bool Prefix(Player __instance, ref bool __result)
        {
            if (!GridPlacementController.GridModeActive
                || __instance != Player.m_localPlayer
                || !Player_UpdatePlacement_GridPatch.IsCultivatorTableActive(__instance))
            {
                return true;
            }

            Piece piece = __instance.m_buildPieces?.GetSelectedPrefab()?.GetComponent<Piece>();
            if (piece == null || piece.m_resources == null || piece.m_resources.Length == 0)
            {
                // Not a plantable (cultivate/grass) - vanilla handles it even in grid mode.
                return true;
            }

            // True only when something planted: vanilla then plays the use animation and drains
            // one use of durability for the whole grid, same as a single successful placement.
            __result = GridPlacementController.Confirm(__instance);
            return false;
        }
    }
}
