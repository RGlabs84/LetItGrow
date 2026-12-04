using System.Collections.Generic;
using System.Linq;
using LetItGrow.UI;
using SharedUI;
using UnityEngine;

namespace LetItGrow.Farming
{
    // Per-Scarecrow config panel, opened by ScarecrowController.Interact. Styled with the shared
    // "gilt picture-frame" theme (libs-Tools/SharedUI/GiltFrameTheme.cs) used across the rest of this
    // mod stable (Fatty's Feast Ledger, TortalPortal, etc.) instead of a bare, unstyled GUILayout
    // window - the raw default IMGUI skin read as out of place next to every other mod's UI.
    public static class ScarecrowUI
    {
        private static readonly Color ThemeGold = new Color(0.80f, 0.62f, 0.26f, 1f);

        private static bool _open;
        private static ScarecrowController _target;

        // Read by the input patches (Patches/GuiInputPatches.cs): while true, the cursor is freed
        // and player input is blocked, so this panel works on its own - WITHOUT the inventory open
        // underneath it.
        public static bool IsOpen => _open;
        // 300px was too narrow for the theme's own title band: DrawWindow insets the title by
        // CornerExtent (74px) on BOTH sides for the corner ornaments, leaving only ~152px of usable
        // text width for a 25pt bold heading - "SCARECROW" clipped. 440 leaves ~292px, which fits the
        // heading with room to spare and gives the steppers and the tooltip footer a sane line length.
        // Height grew 470 -> 540 when the seed-loop label and Seed Ratio stepper were added, and
        // 540 -> 720 in 0.3.0 for the shape row, the second dimension, rotation, the reach line and
        // the Silo Range / Link Silos row (a rectangle with a seed loop is the tallest it gets).
        private const float DesignHeight = 720f;
        private static Rect _windowRect = new Rect(20f, 20f, 440f, DesignHeight);

        // 0.4.1: the panel moves and remembers where it was put. Drag it by any part that is not a control
        // (GUI.DragWindow over the whole window runs LAST, so buttons/toggles take their clicks first).
        // The spot is saved to two local config entries ONCE, when the mouse button is let go - a
        // ConfigEntry setter rewrites the whole .cfg (SaveOnConfigSet), so a per-frame write while
        // dragging is a per-frame file write (BarrkUI audit, libs-Tools/IMPLEMENTATIONS/BarrkUI.md §4).
        // Every draw clamps the window onto the screen, so a spot saved at a bigger resolution comes back.
        private static bool _positionDirty;
        private static float _bodyWidth = 360f;
        private static Vector2 _bodyScroll;

        public static void Open(ScarecrowController target)
        {
            _target = target;
            _open = true;
            _bodyScroll = Vector2.zero;
            float x = ConfigManager.ScarecrowWindowX?.Value ?? -1f;
            float y = ConfigManager.ScarecrowWindowY?.Value ?? -1f;
            _windowRect.x = x >= 0f ? x : 20f;
            _windowRect.y = y >= 0f ? y : 20f;
            FitToScreen();
            RadiusRing.Show(target);
        }

        public static void Close()
        {
            SavePositionIfMoved();
            _open = false;
            _target = null;
            InventoryPickerGUI.Close();
            SiloLinkUI.Close();
            RadiusRing.Hide();
        }

        public static void Draw()
        {
            // Never reached on a dedicated server, where InventoryGui/Menu have no instance -
            // matches Fatty's FeastLedgerGui.CollapseWhenGameResumes guard.
            if (Player.m_localPlayer == null)
            {
                return;
            }

            CollapseWhenVanillaUiOpens();

            if (!_open)
            {
                return;
            }
            if (_target == null)
            {
                // The Scarecrow was destroyed or unloaded while the panel was open. Close properly, or
                // _open stays true and the cursor and the player's input stay captured until Esc.
                Close();
                return;
            }

            GiltFrameTheme.EnsureBuilt(ThemeGold);

            // Blank window style: GiltFrameTheme.DrawWindow paints the panel fill, ornament frame and
            // title text itself, and a themed window should show none of Unity's own default chrome
            // (the grey box + default-skin titlebar) underneath it.
            FitToScreen();
            Rect before = _windowRect;
            _windowRect = GUI.Window(
                "LetItGrow_ScarecrowUI".GetHashCode(),
                _windowRect,
                DrawWindow,
                GUIContent.none,
                GUIStyle.none);
            if (_windowRect.x != before.x || _windowRect.y != before.y)
            {
                FitToScreen();
                _positionDirty = true;
            }
            if (_positionDirty && !Input.GetMouseButton(0))
            {
                SavePositionIfMoved();
            }

            // The crop list sits beside this panel, so it follows the panel while it is dragged.
            InventoryPickerGUI.FollowAnchor(_windowRect);
        }

        // Height never taller than the screen (the body scrolls instead, see DrawWindow), and the whole
        // window kept on it.
        private static void FitToScreen()
        {
            _windowRect.height = Mathf.Min(DesignHeight, Mathf.Max(200f, Screen.height));
            _windowRect.x = Mathf.Clamp(_windowRect.x, 0f, Mathf.Max(0f, Screen.width - _windowRect.width));
            _windowRect.y = Mathf.Clamp(_windowRect.y, 0f, Mathf.Max(0f, Screen.height - _windowRect.height));
        }

        private static void SavePositionIfMoved()
        {
            if (!_positionDirty)
            {
                return;
            }
            _positionDirty = false;
            if (ConfigManager.ScarecrowWindowX == null || ConfigManager.ScarecrowWindowY == null)
            {
                return;
            }
            float x = Mathf.Round(_windowRect.x);
            float y = Mathf.Round(_windowRect.y);
            if (ConfigManager.ScarecrowWindowX.Value != x) ConfigManager.ScarecrowWindowX.Value = x;
            if (ConfigManager.ScarecrowWindowY.Value != y) ConfigManager.ScarecrowWindowY.Value = y;
        }

        // Closes the panel the INSTANT any vanilla cursor-freeing UI comes up (Esc's pause menu,
        // Tab's inventory, a container). This REVERSED the 0.0.6 falling-edge behavior on purpose,
        // and it is the fix for "using the scarecrow menu throws my items out": the panel used to
        // coexist with the inventory - it even depended on the inventory being open to have a free
        // cursor at all - and clicks on the panel fell straight through Unity's IMGUI into the
        // vanilla inventory beneath it, grabbing items and then "dropping them outside", i.e.
        // throwing them on the ground. Now the two can never be open together: the panel frees the
        // cursor and blocks player input by itself (Patches/GuiInputPatches.cs), and any vanilla
        // menu opening dismisses it first.
        private static void CollapseWhenVanillaUiOpens()
        {
            if (_open && (InventoryGui.IsVisible() || Menu.IsVisible()))
            {
                Close();
            }
        }

        private static void DrawWindow(int id)
        {
            Rect win = new Rect(0f, 0f, _windowRect.width, _windowRect.height);
            LigGui.DrawWindow(win, LigText.L("lig_sc_title"));

            Rect body = GiltFrameTheme.Body(win);
            _bodyWidth = body.width;
            GUILayout.BeginArea(body);
            GUILayout.BeginVertical();

            // 0.4.1: everything above the Close button sits in a scroll view of fixed height. At the
            // design height it all fits and no bar shows; on a screen shorter than the panel
            // (FitToScreen shrinks it) the body scrolls instead of running off the bottom.
            float closeRow = GiltFrameTheme.Button.CalcHeight(new GUIContent(LigText.L("lig_ui_close")), body.width) + 8f;
            _bodyScroll = GUILayout.BeginScrollView(_bodyScroll, false, false, GUIStyle.none, GUI.skin.verticalScrollbar,
                GUIStyle.none, GUILayout.Height(Mathf.Max(40f, body.height - closeRow)));

            // While the panel is open the Silos it uses are joined to it by vanilla's workbench beam.
            List<FarmSilo> silos = _target.GetSilosInRange();
            if (Event.current.type == EventType.Repaint)
            {
                _target.PulseLinkBeams(silos);
            }
            bool linkedMode = _target.GetSiloLinks().Count > 0;
            float siloRange = _target.GetSiloRange();
            Label(silos.Count == 0 ? LigText.L("lig_sc_silos_none", _target.DescribeNoSilo())
                    : linkedMode ? LigText.L("lig_sc_silos_linked", silos.Count)
                    : LigText.L("lig_sc_silos_in_range", silos.Count),
                linkedMode
                    ? LigText.L("lig_sc_silos_linked_tip")
                    : LigText.L("lig_sc_silos_auto_tip", siloRange.ToString("0")));
            // 0.5.2: the range and its steppers on one row, Link Silos on its own below - in Russian the longer label
            // pushed the button off the panel (0.5.1 in-game screenshots).
            GUILayout.BeginHorizontal();
            GUILayout.Label(new GUIContent(LigText.L("lig_sc_silo_range", siloRange.ToString("0")), SiloRangeTooltip), LigGui.WrapValue, GUILayout.ExpandWidth(true));
            if (GUILayout.Button(new GUIContent("-", SiloRangeTooltip), GiltFrameTheme.Button, GUILayout.Width(30f)))
            {
                Send(siloRange: Mathf.Clamp(Mathf.Round(siloRange) - 1f, SiloLinks.MinRange, SiloLinks.MaxRange));
            }
            if (GUILayout.Button(new GUIContent("+", SiloRangeTooltip), GiltFrameTheme.Button, GUILayout.Width(30f)))
            {
                Send(siloRange: Mathf.Clamp(Mathf.Round(siloRange) + 1f, SiloLinks.MinRange, SiloLinks.MaxRange));
            }
            GUILayout.EndHorizontal();
            string link = LigText.L("lig_sc_link_silos");
            if (GUILayout.Button(new GUIContent(link, LigText.L("lig_sc_link_silos_tip")), LigGui.Fit(GiltFrameTheme.Button, link, body.width - 20f)))
            {
                ScarecrowController target = _target;
                Rect at = _windowRect;
                GuiQueue.Defer(() => SiloLinkUI.OpenForScarecrow(target, at));
            }
            if (_target.IsSiloFull())
            {
                Label(LigText.L("lig_sc_full"), LigText.L("lig_sc_full_tip"));
            }

            GUILayout.Space(6f);

            string crop = _target.GetCropPrefabName();
            CropInfo info = string.IsNullOrEmpty(crop) ? null : CropRegistry.FindByPiecePrefabName(crop);
            Label(
                info != null && silos.Count > 0 ? LigText.L("lig_sc_crop_stock", info.SeedDisplayName, ScarecrowController.CountInSilos(silos, info.SeedItemName))
                    : info != null ? LigText.L("lig_sc_crop", info.SeedDisplayName)
                    : string.IsNullOrEmpty(crop) ? LigText.L("lig_sc_crop_none") : LigText.L("lig_sc_crop", LocalizedCropName(crop)),
                LigText.L("lig_sc_crop_tip"));

            if (info != null)
            {
                Label($"   {info.RatioText}",
                    info.RegrowsInPlace
                        ? LigText.L("lig_sc_regrows_tip")
                        : info.SelfSustaining
                        ? LigText.L("lig_sc_self_tip")
                        : LigText.L("lig_sc_restock_tip"));
            }

            if (Button(LigText.L("lig_sc_assign"), LigText.L("lig_sc_assign_tip")))
            {
                GuiQueue.Defer(OpenCropPicker);
            }

            GUILayout.Space(6f);

            bool enabled = _target.IsEnabled();
            bool newEnabled = GUILayout.Toggle(enabled,
                new GUIContent(LigText.L("lig_sc_enabled"), LigText.L("lig_sc_enabled_tip")));
            if (newEnabled != enabled)
            {
                Send(enabled: newEnabled);
            }

            GUILayout.Space(6f);

            DrawAreaControls();
            DrawStepper(LigText.L("lig_sc_seeds_per_plant"), _target.GetSeedsPerPlant(), 1, 20, 1,
                LigText.L("lig_sc_seeds_per_plant_tip"),
                v => Send(seedsPerPlant: (int)v));
            DrawStepper(LigText.L("lig_sc_min_reserve"), _target.GetMinReserve(), 0, 200, 1,
                LigText.L("lig_sc_min_reserve_tip"),
                v => Send(minReserve: (int)v));

            // Only meaningful for crops with a seed-producing counterpart (carrot/turnip/onion
            // families). Barley and flax ARE their own seed, and FindPartner correctly returns null
            // for them - hiding the stepper beats showing a knob that can never do anything.
            CropInfo partner = CropRegistry.FindPartner(info);
            if (partner != null)
            {
                int breakEven = CropRegistry.BreakEvenRatio(info, partner);
                int ratio = _target.GetSeedRatio();
                Label("   " + LigText.L("lig_sc_seed_loop", partner.SeedDisplayName, partner.HarvestAmount, info.SeedDisplayName),
                    LigText.L("lig_sc_seed_loop_tip", breakEven));
                DrawStepper(LigText.L(ratio == 0 ? "lig_sc_seed_ratio_off" : "lig_sc_seed_ratio"), ratio, 0, 20, 1,
                    LigText.L("lig_sc_seed_ratio_tip", partner.SeedDisplayName, info.SeedDisplayName, breakEven),
                    v => Send(seedRatio: (int)v));
            }

            GUILayout.EndScrollView();
            GUILayout.FlexibleSpace();

            // Queued, run at the start of the next pass (menus schema v2 rule 11), never inside this callback.
            if (Button(LigText.L("lig_ui_close"), LigText.L("lig_sc_close_tip")))
            {
                GuiQueue.Defer(Close);
            }

            GUILayout.EndVertical();
            GUILayout.EndArea();

            DrawFloatingTooltip(win);

            // LAST, over the whole window: every control above has already used its own click, so only a
            // press on empty panel (title, frame, labels, gaps) starts a drag.
            GUI.DragWindow(new Rect(0f, 0f, win.width, win.height));
        }

        // A real floating tooltip at the cursor instead of the old fixed footer strip, which
        // clipped anything longer than two lines. GUI.tooltip is only populated during the repaint
        // pass AFTER the hovered control drew, which is why this runs last in the window. Window-
        // local coordinates throughout (Event.current.mousePosition is window-local inside a
        // GUI.Window callback), clamped so the box never leaves the window, and flipped above the
        // cursor when there is no room below.
        private static GUIStyle _tooltipStyle;

        private static void DrawFloatingTooltip(Rect win)
        {
            if (string.IsNullOrEmpty(GUI.tooltip))
            {
                return;
            }

            if (_tooltipStyle == null)
            {
                Texture2D bg = new Texture2D(1, 1);
                bg.SetPixel(0, 0, new Color(0.10f, 0.08f, 0.05f, 0.97f));
                bg.Apply();
                _tooltipStyle = new GUIStyle(GiltFrameTheme.Note)
                {
                    wordWrap = true,
                    padding = new RectOffset(9, 9, 7, 7),
                    normal = { background = bg, textColor = new Color(0.92f, 0.87f, 0.74f, 1f) },
                };
            }

            GUIContent content = new GUIContent(GUI.tooltip);
            float width = Mathf.Min(280f, win.width - 24f);
            float height = _tooltipStyle.CalcHeight(content, width);
            Vector2 mouse = Event.current.mousePosition;

            Rect box = new Rect(mouse.x + 16f, mouse.y + 24f, width, height);
            if (box.xMax > win.width - 8f)
            {
                box.x = Mathf.Max(8f, win.width - 8f - width);
            }
            if (box.yMax > win.height - 8f)
            {
                box.y = mouse.y - height - 10f;
            }

            GUI.Label(box, content, _tooltipStyle);
        }

        // Full-state settings request to the server (see ScarecrowSettingsRpc): every call sends
        // the complete current block with just the changed field overridden, so the server's write
        // is idempotent and a lost packet can't leave settings half-applied. The ZDO updates when
        // the server's authoritative write syncs back, which is what the panel reads next frame.
        private static string SiloRangeTooltip => LigText.L("lig_sc_silo_range_tip");

        private static void Send(string crop = null, bool? enabled = null, FarmShape? shape = null,
            float? halfX = null, float? halfZ = null, float? yaw = null, float? siloRange = null,
            int? seedsPerPlant = null, int? minReserve = null, int? seedRatio = null)
        {
            FarmArea area = _target.GetArea();
            ScarecrowSettingsRpc.Request(_target,
                crop ?? _target.GetCropPrefabName(),
                enabled ?? _target.IsEnabled(),
                shape ?? area.Shape,
                halfX ?? area.HalfX,
                halfZ ?? area.HalfZ,
                yaw ?? area.Yaw,
                siloRange ?? -1f,   // -1 = unchanged; see RPC_Configure
                seedsPerPlant ?? _target.GetSeedsPerPlant(),
                minReserve ?? _target.GetMinReserve(),
                seedRatio ?? _target.GetSeedRatio());
        }

        // Status lines wrap (menus schema v2 rule 13; 0.5.2: the Russian reach line ran off the panel in 0.5.1).
        private static void Label(string text, string tooltip) =>
            GUILayout.Label(new GUIContent(text, tooltip), LigGui.WrapValue);

        private static bool Button(string text, string tooltip) =>
            GUILayout.Button(new GUIContent(text, tooltip), GiltFrameTheme.Button);

        private static void DrawStepper(string label, float value, float min, float max, float step, string tooltip, System.Action<float> set)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label(new GUIContent($"{label}: {value:0.#}", tooltip), LigGui.WrapValue, GUILayout.Width(180f));
            if (GUILayout.Button(new GUIContent("-", tooltip), GiltFrameTheme.Button, GUILayout.Width(30f)))
            {
                set(Mathf.Clamp(value - step, min, max));
            }
            if (GUILayout.Button(new GUIContent("+", tooltip), GiltFrameTheme.Button, GUILayout.Width(30f)))
            {
                set(Mathf.Clamp(value + step, min, max));
            }
            GUILayout.EndHorizontal();
        }

        // THE FARM AREA. Sizes are shown and stepped in FULL metres across for a box ("a 20 m field"),
        // and as a radius for a circle (what it has always said); FarmArea holds half-extents and the
        // conversion happens here and nowhere else. The upper bound of each stepper is the largest value
        // the server will accept GIVEN the other dimension, because Max Scan Radius caps the farthest
        // corner - so "+" stops where the server would clamp instead of sending a value that bounces.
        private static void DrawAreaControls()
        {
            FarmArea area = _target.GetArea();
            float cap = ConfigManager.MaxScanRadius.Value;

            GUILayout.BeginHorizontal();
            DrawShapeButton(area, FarmShape.Circle, LigText.L("lig_sc_circle"));
            DrawShapeButton(area, FarmShape.Square, LigText.L("lig_sc_square"));
            DrawShapeButton(area, FarmShape.Rectangle, LigText.L("lig_sc_rectangle"));
            GUILayout.EndHorizontal();

            switch (area.Shape)
            {
                case FarmShape.Circle:
                    DrawStepper(LigText.L("lig_sc_radius"), area.HalfX, FarmArea.MinRadius, cap, 1f,
                        LigText.L("lig_sc_radius_tip"),
                        v => Send(halfX: v));
                    break;

                case FarmShape.Square:
                    DrawStepper(LigText.L("lig_sc_side"), area.HalfX * 2f, FarmArea.MinHalfExtent * 2f, Top(cap / Mathf.Sqrt(2f) * 2f, area.HalfX * 2f), 1f,
                        LigText.L("lig_sc_side_tip"),
                        v => Send(halfX: v / 2f));
                    break;

                default:
                    DrawStepper(LigText.L("lig_sc_width"), area.HalfX * 2f, FarmArea.MinHalfExtent * 2f, Top(FarmArea.MaxHalfFor(area.HalfZ, cap) * 2f, area.HalfX * 2f), 1f,
                        LigText.L("lig_sc_width_tip"),
                        v => Send(halfX: v / 2f));
                    DrawStepper(LigText.L("lig_sc_length"), area.HalfZ * 2f, FarmArea.MinHalfExtent * 2f, Top(FarmArea.MaxHalfFor(area.HalfX, cap) * 2f, area.HalfZ * 2f), 1f,
                        LigText.L("lig_sc_length_tip"),
                        v => Send(halfZ: v / 2f));
                    break;
            }

            if (area.Shape != FarmShape.Circle)
            {
                float period = area.Shape == FarmShape.Square ? 90f : 180f;
                DrawWrappingStepper(LigText.L("lig_sc_rotation"), area.Yaw, RotationStep, period,
                    LigText.L("lig_sc_rotation_tip"),
                    v => Send(yaw: v));
            }

            Label("   " + LigText.L("lig_sc_reaches", area.OuterRadius.ToString("0.#"), cap.ToString("0")),
                LigText.L("lig_sc_reaches_tip"));
        }

        private const float RotationStep = 5f;

        private static string ShapeTooltip => LigText.L("lig_sc_shape_tip");

        private static void DrawShapeButton(FarmArea area, FarmShape shape, string label)
        {
            bool selected = area.Shape == shape;
            // three buttons share the row: each gets a third, and a word too long for it is drawn smaller (0.5.2: the
            // Russian "Прямоугольник" was cut off in 0.5.1)
            float third = Mathf.Floor((_bodyWidth - 8f) / 3f);
            GUIStyle style = LigGui.Fit(selected ? GiltFrameTheme.Primary : GiltFrameTheme.Button, label, third);
            if (GUILayout.Button(new GUIContent(label, ShapeTooltip), style, GUILayout.Width(third))
                && !selected)
            {
                // Size and rotation carried across; the server clamps (a 40 m circle becomes the largest
                // square whose corner still fits). A box switched from a circle starts square, because
                // FarmArea collapses a circle's length onto its width. Back to a circle, the box's REACH
                // becomes the radius, so circle -> square -> circle round-trips to the same 40 m rather
                // than shrinking to the square's half-side.
                if (shape == FarmShape.Circle)
                {
                    Send(shape: shape, halfX: area.OuterRadius);
                }
                else
                {
                    Send(shape: shape);
                }
            }
        }

        // The stepper's top: whole metres rounded DOWN, so "+" never asks for a fraction past what the
        // server keeps - but never BELOW the current value either. A server-clamped size is fractional
        // (a 40 m cap gives a 56.57 m square), and a top of 56 would make "+" clamp down to 56 and
        // shrink the field.
        private static float Top(float exact, float current) => Mathf.Max(current, Mathf.Max(1f, Mathf.Floor(exact + 0.001f)));

        // Rotation has no ends - 175 + 5 on a rectangle is 0 again - so it wraps instead of clamping.
        private static void DrawWrappingStepper(string label, float value, float step, float period, string tooltip, System.Action<float> set)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label(new GUIContent($"{label}: {value:0}°", tooltip), LigGui.WrapValue, GUILayout.Width(180f));
            if (GUILayout.Button(new GUIContent("-", tooltip), GiltFrameTheme.Button, GUILayout.Width(30f)))
            {
                set(Mathf.Repeat(Mathf.Round((value - step) / step) * step, period));
            }
            if (GUILayout.Button(new GUIContent("+", tooltip), GiltFrameTheme.Button, GUILayout.Width(30f)))
            {
                set(Mathf.Repeat(Mathf.Round((value + step) / step) * step, period));
            }
            GUILayout.EndHorizontal();
        }

        private static void Message(string text) =>
            MessageHud.instance?.ShowMessage(MessageHud.MessageType.Center, text);

        // Lists ONLY crops with stock in a Silo in range - explicitly requested ("everything needs
        // to disappear except what is avail in the silo") after one release of showing everything.
        // The earlier empty-picker complaint this reversal seems to conflict with was really about
        // an empty list with NO explanation on a mis-linked silo; with automatic proximity silos
        // and the title spelling out WHY the list is empty and what to do, an empty state is now
        // informative instead of dead-ended.
        private static void OpenCropPicker()
        {
            if (!_open || _target == null) return;   // queued: the panel may have closed since the click
            // Rebuild the list on every open: a crop added by a mod that finished loading after the
            // first scan would otherwise be missing for the rest of the session.
            CropRegistry.Invalidate();

            List<FarmSilo> silos = _target.GetSilosInRange();

            // Each row names the item STOCKED (localized - never the raw "$item_..." token), its
            // live count across every Silo in range, then the crop's seed:harvest ratio - the ratio
            // is the entire answer to whether a farm will run unattended. Self-sustaining crops
            // sort first, so the working choice is at the top rather than deduced.
            List<(string, object)> rows = CropRegistry.Crops.Values
                .Select(c => (crop: c, stock: ScarecrowController.CountInSilos(silos, c.SeedItemName)))
                .Where(r => r.stock > 0)
                .OrderBy(r => r.crop.Rank)
                .ThenBy(r => r.crop.SeedDisplayName)
                .Select(r => (
                    LigText.L("lig_sc_pick_row", r.crop.SeedDisplayName, r.stock, r.crop.RatioText),
                    (object)r.crop.PiecePrefab.name))
                .ToList();

            string title = rows.Count > 0 ? LigText.L("lig_sc_pick_title")
                : silos.Count == 0 ? LigText.L("lig_sc_pick_no_silo", _target.DescribeNoSilo())
                : LigText.L("lig_sc_pick_nothing");

            InventoryPickerGUI.Open(title, rows, _windowRect, picked =>
            {
                string prefabName = (string)picked;
                Send(crop: prefabName);

                CropInfo chosen = CropRegistry.FindByPiecePrefabName(prefabName);
                if (chosen != null)
                {
                    Message(chosen.RegrowsInPlace
                        ? LigText.L("lig_sc_set_regrows", chosen.SeedDisplayName)
                        : chosen.SelfSustaining
                        ? LigText.L("lig_sc_set_self", chosen.SeedDisplayName)
                        : LigText.L("lig_sc_set_restock", chosen.SeedDisplayName,
                            chosen.IsHarvestable ? chosen.HarvestDisplayName : LigText.L("lig_sc_nothing_pickable")));
                }
            });
        }

        // The stored crop is a PIECE PREFAB name (e.g. "sapling_carrot"), used directly for
        // ZNetScene.GetPrefab at replant time - resolved back through the piece's own Piece.m_name
        // just for display, so the "Crop: X" label reads like the picker's labels do instead of a
        // raw internal prefab name.
        private static string LocalizedCropName(string prefabName)
        {
            GameObject prefab = CropRegistry.FindPiecePrefab(prefabName);
            Piece piece = prefab != null ? prefab.GetComponent<Piece>() : null;
            return piece != null && !string.IsNullOrEmpty(piece.m_name)
                ? Localization.instance.Localize(piece.m_name)
                : prefabName;
        }

    }
}
