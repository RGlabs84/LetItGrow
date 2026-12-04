using HarmonyLib;
using LetItGrow.Farming;
using LetItGrow.UI;
using UnityEngine;

namespace LetItGrow.Patches
{
    // Makes the Scarecrow panel and the crop/seed picker MODAL, standalone windows. Without these
    // patches an IMGUI overlay is unusable on its own in Valheim - the cursor stays locked to the
    // camera unless some VANILLA menu is up - so the panel silently depended on the player opening
    // their inventory to get a cursor, and every click on the panel then fell through to the
    // inventory UI stacked beneath it: items got grabbed and "dropped outside", thrown on the
    // ground. That was the reported bug. Now: our UI open = cursor free + player input (movement,
    // attacks, camera look) blocked, exactly as if it were a vanilla menu, and the panel never
    // coexists with one (it dismisses itself the moment vanilla UI opens - see
    // ScarecrowUI.CollapseWhenVanillaUiOpens).
    public static class GuiInputPatches
    {
        public static bool AnyOpen => ScarecrowUI.IsOpen || InventoryPickerGUI.IsOpen || SiloLinkUI.IsOpen;

        // Vanilla relocks the cursor every frame unless one of ITS OWN windows is visible; ours
        // aren't on its list, so free the cursor after it decides. Visibility is unconditional -
        // not vanilla's `ZInput.IsMouseActive()` - because that gate inherits gamepad-mode's
        // no-cursor behavior, and anything that makes ZInput think a pad is active (a controller
        // plugged in, a streaming client's virtual gamepad) would leave the panel with a cursor
        // that exists but can't be seen. Field-reported as "mouse stuck center".
        [HarmonyPatch(typeof(GameCamera), nameof(GameCamera.UpdateMouseCapture))]
        public static class GameCamera_UpdateMouseCapture_Patch
        {
            // Skip vanilla's body entirely while our UI is open, instead of letting it lock and
            // then unlocking after it. The lock-then-unlock flip-flop happened WITHIN every frame,
            // and a remote-streaming host that latches "the game entered relative mouse mode" on
            // the lock edge re-captures the pointer each frame regardless of the final state -
            // reported as a cursor pinned to screen center over remote play even with the
            // unconditional postfix in 0.0.10.
            [HarmonyPrefix]
            public static bool Prefix()
            {
                if (!AnyOpen)
                {
                    return true;
                }
                EnforceFreeCursor();
                return false;
            }

            [HarmonyPostfix]
            public static void Postfix()
            {
                EnforceFreeCursor();
            }
        }

        // Called from the patch above and from Plugin.OnGUI: OnGUI runs after every
        // Update/LateUpdate writer in the frame, so re-asserting there wins against any OTHER
        // mod's per-frame relock, not just vanilla's. Writes only on actual change - a no-op
        // Cursor write is still an engine call a streaming layer may react to.
        public static void EnforceFreeCursor()
        {
            if (!AnyOpen)
            {
                return;
            }
            if (Cursor.lockState != CursorLockMode.None)
            {
                Cursor.lockState = CursorLockMode.None;
            }
            if (!Cursor.visible)
            {
                Cursor.visible = true;
            }
        }

        // Player.TakeInput gates attacks, hotbar, interaction AND camera look; PlayerController's
        // gates movement. Both return "no input" while any vanilla menu is up - our panel joins
        // that list, so clicking a stepper can't also swing the equipped axe at the Scarecrow.
        [HarmonyPatch(typeof(Player), "TakeInput")]
        public static class Player_TakeInput_Patch
        {
            [HarmonyPostfix]
            public static void Postfix(ref bool __result)
            {
                __result &= !AnyOpen;
            }
        }

        [HarmonyPatch(typeof(PlayerController), "TakeInput")]
        public static class PlayerController_TakeInput_Patch
        {
            [HarmonyPostfix]
            public static void Postfix(ref bool __result)
            {
                __result &= !AnyOpen;
            }
        }

        // 0.4.1: the panels' lists scroll with the mouse wheel, and GameCamera.UpdateCamera (decompile 1.0.31
        // line 254) reads the wheel for zoom WITHOUT asking TakeInput - its gate lists vanilla's own menus,
        // never ours. So scrolling a long crop list also zoomed the camera. The wheel reads 0 to the game
        // while one of our panels is open; IMGUI's scroll views read Event.ScrollWheel, not ZInput, so they
        // still scroll. Patched on the private Internal_ method (assembly_utils), not the public one-line
        // GetMouseScrollWheel wrapper, which is small enough for the JIT to inline past a patch.
        [HarmonyPatch(typeof(ZInput), "Internal_GetMouseScrollWheel")]
        public static class ZInput_MouseScrollWheel_Patch
        {
            [HarmonyPostfix]
            public static void Postfix(ref float __result)
            {
                if (AnyOpen)
                {
                    __result = 0f;
                }
            }
        }

        // 0.5.1, menus schema v2 rule 8b (libs-Tools/IMPLEMENTATIONS/MENUS-SCHEMA-V2.md): Esc closes OUR panels, not our
        // panels AND the pause menu. Up to 0.5.0 LIG had no Esc handler of its own: Esc opened vanilla's pause menu
        // (Menu.Update, decompile 1.0.32 Menu.cs:388-391) and the panels closed because a vanilla menu had come up, so one
        // Esc closed the panel and left the game paused behind it. Now Plugin.Update closes every LIG panel on Esc (or the
        // pad's menu button, which reaches the same Menu.Show) and Menu.Show is refused while one is open and on the frame
        // Esc closed it: Menu.Update may run before or after Plugin.Update in a frame.
        public static int ClosedByEscFrame = -1;

        public static void CloseOnEsc()
        {
            if (!AnyOpen)
            {
                return;
            }
            if (!ZInput.GetKeyDown(KeyCode.Escape) && !ZInput.GetButtonDown("JoyMenu"))
            {
                return;
            }
            ClosedByEscFrame = Time.frameCount;
            ScarecrowUI.Close();
            SiloLinkUI.Close();
            InventoryPickerGUI.Close();
        }

        [HarmonyPatch(typeof(Menu), nameof(Menu.Show))]
        public static class Menu_Show_Patch
        {
            [HarmonyPrefix]
            public static bool Prefix() => !AnyOpen && Time.frameCount != ClosedByEscFrame;
        }
    }
}
