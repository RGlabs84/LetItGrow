// Phase U (menus schema v2, Let It Grow 0.5.1): the Scarecrow panel, the crop list and the Silo link window against
// libs-Tools/IMPLEMENTATIONS/MENUS-SCHEMA-V2.md (rules 1/3/4/5/8a/8b/9/10/10b/11/12, checklist step 7). Adapted from
// AwayFromHome's tools/afh-autotest/src/PhaseU.cs. The pause menu is read with Menu.IsActive() a few frames later, never
// Menu.IsVisible() (it stays true while m_hiddenFrames <= 2, decompile 1.0.32 Menu.cs), and Esc is a real keypress for
// one frame that LIG's Plugin.Update and vanilla's Menu.Update both read (Farm.cs).
using System.Collections;
using System.Collections.Generic;
using LetItGrow;
using LetItGrow.Farming;
using LetItGrow.Patches;
using LetItGrow.UI;
using UnityEngine;

namespace LigClientTest
{
    public partial class AutoTest
    {
        static bool PauseUp() => Menu.IsActive();

        static IEnumerator HidePause()
        {
            if (Menu.instance != null && Menu.IsActive()) Menu.instance.Hide();
            yield return null;
            yield return null;
            yield return null;
        }

        IEnumerator PhaseU()
        {
            Player p = Player.m_localPlayer;
            if (Scarecrow == null || Silo == null) { Result("SKIP", "U: the windows", "no farm (phase S failed)"); yield break; }
            float wasX = ConfigManager.ScarecrowWindowX.Value, wasY = ConfigManager.ScarecrowWindowY.Value;
            bool inputBefore = p.TakeInput();
            GameObject spare = null;
            try
            {
                // U1/U2: opens at the default spot (-1), on the screen, never taller than it (rules 3, 4, 5)
                ConfigManager.ScarecrowWindowX.Value = -1f;
                ConfigManager.ScarecrowWindowY.Value = -1f;
                ScarecrowUI.Open(Scarecrow);
                yield return Sec(0.5f);
                Rect r = ScarecrowUI._windowRect;
                float wantY = Mathf.Min(20f, Mathf.Max(0f, Screen.height - r.height));   // a 720 px panel on a 720 px screen sits at y 0 (rule 4)
                Check(ScarecrowUI.IsOpen && r.x == 20f && r.y == wantY, "U1 the Scarecrow panel opens at its default spot when none is saved (kept on the screen)", $"{R(r)} (want 20,{wantY:0}), open {ScarecrowUI.IsOpen}");
                Check(OnScreen(r), "U2 the Scarecrow panel is on the screen and no taller than it", $"{R(r)} on {Screen.width}x{Screen.height}");
                yield return Shot("U-scarecrow-panel");

                // U3: modal (rule 8a): no player input, a free cursor; a pause-menu attempt is refused (rule 8b)
                bool takes = p.TakeInput();
                Menu.instance.Show();
                yield return null; yield return null; yield return null;
                bool pause = PauseUp();
                if (pause) yield return HidePause();
                Check(!takes && Cursor.visible && Cursor.lockState == CursorLockMode.None && !pause,
                    "U3 while open the player takes no input, the cursor is free and the pause menu is refused (rules 8a, 8b)",
                    $"Player.TakeInput {takes} (before opening: {inputBefore}), cursor {Cursor.lockState} visible {Cursor.visible}, pause menu active {pause}");

                // U4: rule 8b with a real Esc. Control first: with no panel open the injected Esc opens the pause menu.
                ScarecrowUI.Close();
                yield return Sec(0.4f);
                yield return PressEsc();
                bool controlPause = PauseUp();
                yield return HidePause();
                yield return Sec(0.3f);
                ScarecrowUI.Open(Scarecrow);
                yield return Sec(0.4f);
                yield return PressEsc();
                bool closed = !ScarecrowUI.IsOpen, pauseAfter = PauseUp();
                if (pauseAfter) yield return HidePause();
                if (!controlPause) Result("SKIP", "U4 Esc closes the panel and does not open the pause menu (rule 8b)",
                    "control failed: the injected Esc did not open the pause menu with no panel open, so the Esc test proves nothing");
                else Check(closed && !pauseAfter, "U4 Esc closes the panel and does not open the pause menu (rule 8b)",
                    $"control (no panel): Esc opened the pause menu {controlPause}; with the panel: closed {closed}, pause menu active {pauseAfter}");

                // U5: a moved panel saves its spot once, when the mouse button is up (rule 3)
                ScarecrowUI.Open(Scarecrow);
                yield return Sec(0.3f);
                // a spot the panel can keep on this screen (rule 4 clamps anything lower)
                float spotY = Mathf.Min(45f, Mathf.Max(0f, Screen.height - ScarecrowUI._windowRect.height));
                ScarecrowUI._windowRect.x = 123f;
                ScarecrowUI._windowRect.y = spotY;
                ScarecrowUI._positionDirty = true;
                yield return Sec(0.4f);
                Check(ConfigManager.ScarecrowWindowX.Value == 123f && ConfigManager.ScarecrowWindowY.Value == spotY, "U5 a moved panel remembers its spot",
                    $"config X {ConfigManager.ScarecrowWindowX.Value}, Y {ConfigManager.ScarecrowWindowY.Value} (want 123, {spotY:0})");
                ScarecrowUI.Close();
                yield return null;
                ScarecrowUI.Open(Scarecrow);
                yield return Sec(0.3f);
                Rect back = ScarecrowUI._windowRect;
                Check(back.x == 123f && back.y == spotY, "U6 it opens where it was left", $"{R(back)} (want 123,{spotY:0})");
                ScarecrowUI.Close();
                ConfigManager.ScarecrowWindowX.Value = 99999f;
                ConfigManager.ScarecrowWindowY.Value = 99999f;
                ScarecrowUI.Open(Scarecrow);
                yield return Sec(0.3f);
                Rect clamped = ScarecrowUI._windowRect;
                Check(OnScreen(clamped), "U7 a spot saved off the screen is pulled back on (rule 4)", $"saved 99999, 99999 -> {R(clamped)}");
                ConfigManager.ScarecrowWindowX.Value = -1f;
                ConfigManager.ScarecrowWindowY.Value = -1f;

                // U8: a vanilla menu opening closes it (rule 9)
                InventoryGui.instance.Show(null);
                yield return Sec(0.5f);
                bool closedByInventory = !ScarecrowUI.IsOpen;
                InventoryGui.instance.Hide();
                yield return Sec(0.6f);
                Check(closedByInventory, "U8 the inventory opening closes the panel (rule 9)", closedByInventory ? "closed" : "still open with the inventory up");

                // U9: the Close click is queued in the window callback and run at the top of the next OnGUI (rules 10b, 11)
                ScarecrowUI.Open(Scarecrow);
                yield return Sec(0.3f);
                GuiQueue.Defer(ScarecrowUI.Close);            // what the Close button's click does
                bool stillOpenSameFrame = ScarecrowUI.IsOpen;
                yield return Sec(0.3f);
                Check(stillOpenSameFrame && !ScarecrowUI.IsOpen, "U9 a Close click is queued and closes the panel on the next pass (rules 10b, 11)",
                    $"open right after the click {stillOpenSameFrame}, open a pass later {ScarecrowUI.IsOpen}");

                // U10: the crop list opens beside the panel, on the screen, lists the stocked seeds; a picked row sets the crop
                ScarecrowUI.Open(Scarecrow);
                yield return Sec(0.3f);
                GuiQueue.Defer(ScarecrowUI.OpenCropPicker);   // what Assign Crop's click does
                yield return Sec(0.5f);
                Rect panel = ScarecrowUI._windowRect;
                Rect list = InventoryPickerGUI.Place(InventoryPickerGUI._size.x, InventoryPickerGUI._size.y);
                int rows = InventoryPickerGUI._rows.Count;
                bool beside = list.x >= panel.xMax - 0.5f || list.xMax <= panel.x + 0.5f;
                Check(InventoryPickerGUI.IsOpen && rows >= 2 && OnScreen(list) && beside, "U10 the crop list opens beside the panel, on the screen, with the stocked seeds",
                    $"open {InventoryPickerGUI.IsOpen}, {rows} row(s), list {R(list)}, panel {R(panel)}");
                yield return Shot("U-crop-list");
                string pick = rows > 0 ? InventoryPickerGUI._rows[0].Item2 as string : null;
                System.Action<object> onPick = InventoryPickerGUI._onPick;
                GuiQueue.Defer(() => { InventoryPickerGUI.Close(); onPick?.Invoke(pick); });   // what a row's click does
                yield return Sec(1.5f);
                string crop = Scarecrow.GetCropPrefabName();
                Check(!InventoryPickerGUI.IsOpen && ScarecrowUI.IsOpen && pick != null && crop == pick, "U11 a picked row closes the list, keeps the panel and sets the crop",
                    $"list open {InventoryPickerGUI.IsOpen}, panel open {ScarecrowUI.IsOpen}, picked {pick}, crop now {crop}");

                // U12: the Silo link window opens beside the panel, on the screen; Esc closes every LIG window and no pause menu
                Rect at = ScarecrowUI._windowRect;
                GuiQueue.Defer(() => SiloLinkUI.OpenForScarecrow(Scarecrow, at));   // what Link Silos' click does
                yield return Sec(0.5f);
                Rect links = SiloLinkUI._windowRect;
                Check(SiloLinkUI.IsOpen && OnScreen(links), "U12 the Silo link window opens on the screen", $"open {SiloLinkUI.IsOpen}, {R(links)}");
                yield return Shot("U-silo-links");
                yield return PressEsc();
                bool allClosed = !ScarecrowUI.IsOpen && !SiloLinkUI.IsOpen && !InventoryPickerGUI.IsOpen && !GuiInputPatches.AnyOpen;
                bool pause2 = PauseUp();
                if (pause2) yield return HidePause();
                if (!controlPause) Result("SKIP", "U13 Esc with two LIG windows open closes both and opens no pause menu", "the Esc control failed (U4)");
                else Check(allClosed && !pause2, "U13 Esc with two LIG windows open closes both and opens no pause menu",
                    $"all closed {allClosed}, pause menu active {pause2}");

                // U14: one window at a time - opening the Silo's own link window (Alt + E on a Silo) closes the Scarecrow panel
                ScarecrowUI.Open(Scarecrow);
                yield return Sec(0.3f);
                SiloLinkUI.OpenForSilo(Silo);
                yield return Sec(0.4f);
                Check(SiloLinkUI.IsOpen && !ScarecrowUI.IsOpen, "U14 the Silo's link window closes the Scarecrow panel (one window at a time, rule 10)",
                    $"Silo window {SiloLinkUI.IsOpen}, Scarecrow panel {ScarecrowUI.IsOpen}");
                yield return Shot("U-silo-own-links");
                SiloLinkUI.Close();
                yield return Sec(0.3f);

                // U15: the target goes -> the panel closes and gives the input back (rule 12)
                Vector3 fwd = p.transform.forward; fwd.y = 0f; fwd.Normalize();
                spare = Build(FarmPrefabManager.ScarecrowPrefabName, OnGround(p.transform.position - fwd * 4f), Quaternion.identity);
                yield return Sec(1f);
                ScarecrowController spareSc = spare != null ? spare.GetComponent<ScarecrowController>() : null;
                if (spareSc == null) Result("FAIL", "U15 a second Scarecrow for the target-gone check", "could not build one");
                else
                {
                    ScarecrowUI.Open(spareSc);
                    yield return Sec(0.3f);
                    ZNetScene.instance.Destroy(spare);
                    spare = null;
                    yield return Sec(0.6f);
                    Check(!ScarecrowUI.IsOpen && !GuiInputPatches.AnyOpen, "U15 the panel closes when its Scarecrow is torn down (rule 12)", $"open {ScarecrowUI.IsOpen}");
                }

                Check(p.TakeInput() == inputBefore, "U16 after closing, the player takes input again", $"Player.TakeInput {p.TakeInput()} (before: {inputBefore})");
            }
            finally
            {
                ScarecrowUI.Close();
                SiloLinkUI.Close();
                InventoryPickerGUI.Close();
                ConfigManager.ScarecrowWindowX.Value = wasX;
                ConfigManager.ScarecrowWindowY.Value = wasY;
                if (spare != null && ZNetScene.instance != null) ZNetScene.instance.Destroy(spare);
            }
        }

        static bool OnScreen(Rect r) =>
            r.x >= 0f && r.y >= 0f && r.xMax <= Screen.width + 0.5f && r.yMax <= Screen.height + 0.5f && r.height <= Screen.height;

        static string R(Rect r) => $"({r.x:0},{r.y:0} {r.width:0}x{r.height:0})";
    }
}
