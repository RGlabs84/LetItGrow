using System;
using System.Collections.Generic;
using SharedUI;
using UnityEngine;

namespace LetItGrow.UI
{
    // A small reusable "click a row to pick it" list, modeled on BarrkUI's PlayerPicker.cs shape.
    // Used both for the Scarecrow's crop-assignment picker and (later) the grid tool's seed-source
    // picker, so the open/close/draw interaction is written and tested exactly once. Styled with the
    // shared "gilt picture-frame" theme (same as ScarecrowUI) so a popup opened from a themed window
    // doesn't suddenly drop back to a bare default-skin box.
    public static class InventoryPickerGUI
    {
        private const float RowHeight = 26f;
        // Wide enough for a crop row's name plus its seed:harvest ratio on one line without eliding.
        private const float Width = 470f;
        private const int MaxVisibleRows = 8;
        private static readonly Color ThemeGold = new Color(0.80f, 0.62f, 0.26f, 1f);

        private static bool _open;
        private static string _title = "";

        // Read by the input patches (Patches/GuiInputPatches.cs) - same modal contract as
        // ScarecrowUI: open picker = free cursor, blocked player input.
        public static bool IsOpen => _open;
        private static List<(string label, object value)> _rows = new List<(string, object)>();
        private static Action<object> _onPick;
        private static Vector2 _scroll;
        private static Rect _anchor;

        public static void Open(string title, List<(string label, object value)> rows, Rect anchor, Action<object> onPick)
        {
            _title = title;
            _rows = rows ?? new List<(string, object)>();
            _anchor = anchor;
            _onPick = onPick;
            _scroll = Vector2.zero;
            _open = true;
        }

        public static void Close()
        {
            _open = false;
            _onPick = null;
        }

        public static void Draw()
        {
            // Self-contained close the instant vanilla UI opens, same reversal as ScarecrowUI (see
            // its CollapseWhenVanillaUiOpens for the thrown-items bug this fixes) - this picker is
            // also opened independently by GridPlacementController, so it can't rely on a caller to
            // close it. Never reached on a dedicated server, where InventoryGui/Menu have no instance.
            if (Player.m_localPlayer != null && _open
                && (InventoryGui.IsVisible() || Menu.IsVisible()))
            {
                Close();
            }

            if (!_open)
            {
                return;
            }

            GiltFrameTheme.EnsureBuilt(ThemeGold);

            int visibleRows = Mathf.Min(MaxVisibleRows, Mathf.Max(1, _rows.Count));
            float margin = GiltFrameTheme.Band + GiltFrameTheme.Pad;
            float contentHeight = 28f + visibleRows * RowHeight + 36f;
            float width = Width + margin * 2f;
            float height = contentHeight + margin * 2f;

            float x = _anchor.x;
            float y = _anchor.y + _anchor.height;
            if (y + height > Screen.height)
            {
                y = _anchor.y - height;
            }

            Rect win = new Rect(x, y, width, height);
            GiltFrameTheme.DrawPanelFill(win);
            GiltFrameTheme.DrawFrame(win);

            // ABSOLUTE SCREEN COORDINATES, not window-relative. This picker is drawn straight from
            // Plugin.OnGUI rather than inside a GUI.Window, so there is no window-local coordinate
            // space for GUILayout.BeginArea to inherit - passing a rect at (margin, margin) put every
            // row at the TOP-LEFT CORNER OF THE SCREEN while the frame drew correctly somewhere else
            // entirely. It looked exactly like an empty list, which is how it was reported.
            Rect content = new Rect(win.x + margin, win.y + margin, width - 2f * margin, height - 2f * margin);
            GUILayout.BeginArea(content);
            GUILayout.Label(_title, GiltFrameTheme.Header);

            _scroll = GUILayout.BeginScrollView(_scroll, GUILayout.Height(visibleRows * RowHeight));
            if (_rows.Count == 0)
            {
                GUILayout.Label("(nothing found)", GiltFrameTheme.Note);
            }
            foreach ((string label, object value) row in _rows)
            {
                if (GUILayout.Button(row.label, GiltFrameTheme.Row, GUILayout.Height(RowHeight)))
                {
                    Action<object> callback = _onPick;
                    object picked = row.value;
                    Close();
                    callback?.Invoke(picked);
                }
            }
            GUILayout.EndScrollView();

            if (GUILayout.Button("Cancel", GiltFrameTheme.Button))
            {
                Close();
            }
            GUILayout.EndArea();
        }
    }
}
