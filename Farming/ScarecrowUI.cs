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
            GiltFrameTheme.DrawWindow(win, "SCARECROW");

            Rect body = GiltFrameTheme.Body(win);
            GUILayout.BeginArea(body);
            GUILayout.BeginVertical();

            // 0.4.1: everything above the Close button sits in a scroll view of fixed height. At the
            // design height it all fits and no bar shows; on a screen shorter than the panel
            // (FitToScreen shrinks it) the body scrolls instead of running off the bottom.
            float closeRow = GiltFrameTheme.Button.CalcHeight(new GUIContent("Close"), body.width) + 8f;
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
            Label(silos.Count == 0 ? $"Farm Silos: none ({_target.DescribeNoSilo()})"
                    : linkedMode ? $"Farm Silos: {silos.Count} linked"
                    : $"Farm Silos: {silos.Count} in range",
                linkedMode
                    ? "This Scarecrow uses ONLY its linked Silos (the beams show which). Seeds are drawn from and harvests stored in the nearest one with room. Use 'Link Silos' to change them."
                    : $"Automatic: every Farm Silo within {siloRange:0}m is used, except Silos another Scarecrow has linked (those are reserved for it). Seeds are drawn from and harvests stored in the nearest one with room. Link specific Silos to choose exactly which ones.");
            GUILayout.BeginHorizontal();
            GUILayout.Label(new GUIContent($"Silo Range: {siloRange:0}m", SiloRangeTooltip), GiltFrameTheme.Value, GUILayout.Width(140f));
            if (GUILayout.Button(new GUIContent("-", SiloRangeTooltip), GiltFrameTheme.Button, GUILayout.Width(30f)))
            {
                Send(siloRange: Mathf.Clamp(Mathf.Round(siloRange) - 1f, SiloLinks.MinRange, SiloLinks.MaxRange));
            }
            if (GUILayout.Button(new GUIContent("+", SiloRangeTooltip), GiltFrameTheme.Button, GUILayout.Width(30f)))
            {
                Send(siloRange: Mathf.Clamp(Mathf.Round(siloRange) + 1f, SiloLinks.MinRange, SiloLinks.MaxRange));
            }
            if (GUILayout.Button(new GUIContent("Link Silos", "Choose exactly which Silos this Scarecrow uses. A linked Silo is reserved: only the Scarecrows linked to it use it."), GiltFrameTheme.Button))
            {
                SiloLinkUI.OpenForScarecrow(_target, _windowRect);
            }
            GUILayout.EndHorizontal();
            if (_target.IsSiloFull())
            {
                Label("<color=orange>Silos full - harvest paused.</color> Mature crops stay in the ground until there is room.",
                    "The farm never drops produce on the floor: when no Silo in range can take a crop's yield, that crop is left standing and picked the moment a Silo has space. Empty a Silo or place another one nearby to resume.");
            }

            GUILayout.Space(6f);

            string crop = _target.GetCropPrefabName();
            CropInfo info = string.IsNullOrEmpty(crop) ? null : CropRegistry.FindByPiecePrefabName(crop);
            string stock = info != null && silos.Count > 0
                ? $"  ({ScarecrowController.CountInSilos(silos, info.SeedItemName)} in Silos)"
                : "";
            Label(
                info != null ? $"Crop: {info.SeedDisplayName}{stock}"
                    : string.IsNullOrEmpty(crop) ? "Crop: none" : $"Crop: {LocalizedCropName(crop)}",
                "What this Scarecrow replants. Stock the matching seed in the linked Silo - the picker names the exact item to stock.");

            if (info != null)
            {
                Label($"   {info.RatioText}",
                    info.RegrowsInPlace
                        ? "Once grown it stays in the ground and regrows after each harvest. Seeds are only spent on empty spots."
                        : info.SelfSustaining
                        ? "This crop harvests back into the same item it costs to plant, so the Silo refills itself - stock it once and leave it."
                        : "This crop does NOT harvest back into its own seed, so the Silo will run down and need restocking by hand.");
            }

            if (Button("Assign Crop", "Pick which crop to replant. Lists every plantable crop with its seed-to-harvest ratio; self-sustaining ones are listed first."))
            {
                OpenCropPicker();
            }

            GUILayout.Space(6f);

            bool enabled = _target.IsEnabled();
            bool newEnabled = GUILayout.Toggle(enabled,
                new GUIContent("Enabled", "Turns this one Scarecrow's automation on or off, without affecting any other. Applied by the server - only the Scarecrow's builder or an admin may change settings."));
            if (newEnabled != enabled)
            {
                Send(enabled: newEnabled);
            }

            GUILayout.Space(6f);

            DrawAreaControls();
            DrawStepper("Seeds/Plant", _target.GetSeedsPerPlant(), 1, 20, 1,
                "How many seeds to take from the Silos per plant. Leave at 1 unless you want planting to cost extra.",
                v => Send(seedsPerPlant: (int)v));
            DrawStepper("Min Reserve", _target.GetMinReserve(), 0, 200, 1,
                "Seeds the Scarecrow will never spend, so a stock you're saving isn't planted away. 0 means it may use everything.",
                v => Send(minReserve: (int)v));

            // Only meaningful for crops with a seed-producing counterpart (carrot/turnip/onion
            // families). Barley and flax ARE their own seed, and FindPartner correctly returns null
            // for them - hiding the stepper beats showing a knob that can never do anything.
            CropInfo partner = CropRegistry.FindPartner(info);
            if (partner != null)
            {
                int breakEven = CropRegistry.BreakEvenRatio(info, partner);
                int ratio = _target.GetSeedRatio();
                Label($"   Seed loop: 1 {partner.SeedDisplayName} -> {partner.HarvestAmount} {info.SeedDisplayName}",
                    $"Some of the harvest can be replanted to grow new seeds, closing the loop. At a ratio of {breakEven} or less the farm fully sustains itself.");
                DrawStepper($"Seed Ratio{(ratio == 0 ? " (off)" : "")}", ratio, 0, 20, 1,
                    $"Plants 1 seed-making '{partner.SeedDisplayName}' for every N '{info.SeedDisplayName}'. " +
                    $"{breakEven} or less keeps the Silos' seeds from ever running out; 0 disables the loop. " +
                    "When seeds DO run out and the loop is on, harvest stock is replanted for seeds automatically.",
                    v => Send(seedRatio: (int)v));
            }

            GUILayout.EndScrollView();
            GUILayout.FlexibleSpace();

            // Close() inside a GUILayout scope is safe here: it only clears flags, and the scopes below
            // still close in this same pass.
            if (Button("Close", "Closes this panel. Esc or Tab closes it too. Drag the panel by any empty part to move it; it opens there next time."))
            {
                Close();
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
        private const string SiloRangeTooltip =
            "How far away a Silo can be for this Scarecrow to use or link it, in meters. Capped by the server's Max Silo Range.";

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

        private static void Label(string text, string tooltip) =>
            GUILayout.Label(new GUIContent(text, tooltip), GiltFrameTheme.Value);

        private static bool Button(string text, string tooltip) =>
            GUILayout.Button(new GUIContent(text, tooltip), GiltFrameTheme.Button);

        private static void DrawStepper(string label, float value, float min, float max, float step, string tooltip, System.Action<float> set)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label(new GUIContent($"{label}: {value:0.#}", tooltip), GiltFrameTheme.Value, GUILayout.Width(180f));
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
            DrawShapeButton(area, FarmShape.Circle, "Circle");
            DrawShapeButton(area, FarmShape.Square, "Square");
            DrawShapeButton(area, FarmShape.Rectangle, "Rectangle");
            GUILayout.EndHorizontal();

            switch (area.Shape)
            {
                case FarmShape.Circle:
                    DrawStepper("Radius", area.HalfX, FarmArea.MinRadius, cap, 1f,
                        "How far out from the Scarecrow to harvest and replant, in meters. Only cultivated ground inside this circle is used.",
                        v => Send(halfX: v));
                    break;

                case FarmShape.Square:
                    DrawStepper("Side", area.HalfX * 2f, FarmArea.MinHalfExtent * 2f, Top(cap / Mathf.Sqrt(2f) * 2f, area.HalfX * 2f), 1f,
                        "Width of the square field in meters, centred on the Scarecrow. Only cultivated ground inside the square is used.",
                        v => Send(halfX: v / 2f));
                    break;

                default:
                    DrawStepper("Width", area.HalfX * 2f, FarmArea.MinHalfExtent * 2f, Top(FarmArea.MaxHalfFor(area.HalfZ, cap) * 2f, area.HalfX * 2f), 1f,
                        "Width of the field in meters, side to side, centred on the Scarecrow. Width and length share one cap: the farther corner may be at most the server's Max Scan Radius from the Scarecrow.",
                        v => Send(halfX: v / 2f));
                    DrawStepper("Length", area.HalfZ * 2f, FarmArea.MinHalfExtent * 2f, Top(FarmArea.MaxHalfFor(area.HalfX, cap) * 2f, area.HalfZ * 2f), 1f,
                        "Length of the field in meters, front to back, centred on the Scarecrow. Width and length share one cap: the farther corner may be at most the server's Max Scan Radius from the Scarecrow.",
                        v => Send(halfZ: v / 2f));
                    break;
            }

            if (area.Shape != FarmShape.Circle)
            {
                float period = area.Shape == FarmShape.Square ? 90f : 180f;
                DrawWrappingStepper("Rotation", area.Yaw, RotationStep, period,
                    "Turns the field around the Scarecrow, in 5 degree steps, so it can line up with your fences. The planting rows turn with it.",
                    v => Send(yaw: v));
            }

            Label($"   Reaches {area.OuterRadius:0.#}m at its farthest (server cap {cap:0}m)",
                "Distance from the Scarecrow to the farthest point of the field - a circle's edge or a box's corner. The server's Max Scan Radius caps this, not the side length, so a square tops out at about 1.41x the cap across.");
        }

        private const float RotationStep = 5f;

        private const string ShapeTooltip =
            "The outline the Scarecrow farms inside, centred on itself. The green line on the ground shows it while this panel is open. Switching shape keeps the size as close as the server's cap allows.";

        private static void DrawShapeButton(FarmArea area, FarmShape shape, string label)
        {
            bool selected = area.Shape == shape;
            if (GUILayout.Button(new GUIContent(label, ShapeTooltip), selected ? GiltFrameTheme.Primary : GiltFrameTheme.Button)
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
            GUILayout.Label(new GUIContent($"{label}: {value:0}°", tooltip), GiltFrameTheme.Value, GUILayout.Width(180f));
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
                    $"{r.crop.SeedDisplayName}  [{r.stock} in Silos]  ({r.crop.RatioText})",
                    (object)r.crop.PiecePrefab.name))
                .ToList();

            string title = rows.Count > 0 ? "Pick a crop  -  only seeds stocked in a Silo are shown"
                : silos.Count == 0 ? $"No Silo to draw from - {_target.DescribeNoSilo()}"
                : "Nothing plantable stocked - put seeds in a Silo in range first";

            InventoryPickerGUI.Open(title, rows, _windowRect, picked =>
            {
                string prefabName = (string)picked;
                Send(crop: prefabName);

                CropInfo chosen = CropRegistry.FindByPiecePrefabName(prefabName);
                if (chosen != null)
                {
                    Message(chosen.RegrowsInPlace
                        ? $"Crop set: {chosen.SeedDisplayName}. Each one stays and regrows - stock the Silo to fill the field."
                        : chosen.SelfSustaining
                        ? $"Crop set: {chosen.SeedDisplayName}. Self-sustaining - stock the Silo once to start it off."
                        : $"Crop set: {chosen.SeedDisplayName}. Stock '{chosen.SeedDisplayName}' in the Silo; it harvests into "
                          + $"{(chosen.IsHarvestable ? chosen.HarvestDisplayName : "nothing pickable")}, so it will need restocking.");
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
