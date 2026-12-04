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
            _contentWidth = 0f;
            _open = true;
        }

        private static float _contentWidth;

        public static void Close()
        {
            _open = false;
            _onPick = null;
        }

        // ScarecrowUI calls this every frame, so the list stays beside the panel while the panel is dragged.
        public static void FollowAnchor(Rect anchor)
        {
            if (_open && _anchor.width > 1f)
            {
                _anchor = anchor;
            }
        }

        // 0.4.1 PLACEMENT GUARD. Up to 0.4.0 the list opened BELOW its anchor and, when that ran off the
        // bottom, flipped ABOVE it - and above a 720 px Scarecrow panel at the top of the screen is a
        // negative y. A Silo stocked with many kinds of seed made the list tall enough to flip, so it
        // opened mostly off the top of the screen. Now:
        //   * a panel anchor (the Scarecrow window) puts the list BESIDE it - right, else left, else on
        //     top of it - top-aligned with the panel;
        //   * a point anchor (the grid tool's screen centre) centres the list on that point;
        //   * the list is never taller than the screen: rows past what fits scroll, with the vertical
        //     bar always shown when they do, and a "scroll for more" line saying so;
        //   * the final rect is clamped onto the screen in both axes.
        private static Rect Place(float width, float height)
        {
            float x, y;
            if (_anchor.width > 1f)
            {
                const float gap = 10f;
                if (_anchor.xMax + gap + width <= Screen.width) x = _anchor.xMax + gap;
                else if (_anchor.x - gap - width >= 0f) x = _anchor.x - gap - width;
                else x = _anchor.x;
                y = _anchor.y;
            }
            else
            {
                x = _anchor.x - width / 2f;
                y = _anchor.y - height / 2f;
            }
            x = Mathf.Clamp(x, 0f, Mathf.Max(0f, Screen.width - width));
            y = Mathf.Clamp(y, 0f, Mathf.Max(0f, Screen.height - height));
            return new Rect(x, y, width, height);
        }

        private static float _margin;
        private static Vector2 _size;
        private static int _visibleRows;
        private static bool _overflow;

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

            _margin = GiltFrameTheme.Band + GiltFrameTheme.Pad;
            float chrome = TitleHeight + FooterHeight + _margin * 2f;
            int fitRows = Mathf.Max(1, Mathf.FloorToInt((Screen.height - 20f - chrome - NoteHeight) / RowHeight));
            _visibleRows = Mathf.Min(MaxVisibleRows, fitRows, Mathf.Max(1, _rows.Count));
            _overflow = _rows.Count > _visibleRows;

            // 0.5.2: as wide as its longest row and its title need (at least the old 470 px), as far as the screen allows -
            // in 0.5.1 Russian and German rows were cut at the right edge. Measured once per open (Open resets it).
            if (_contentWidth <= 0f)
            {
                float need = GiltFrameTheme.Header.CalcSize(new GUIContent(_title)).x;
                foreach ((string label, object value) row in _rows)
                    need = Mathf.Max(need, GiltFrameTheme.Row.CalcSize(new GUIContent(row.label)).x);
                _contentWidth = Mathf.Max(Width, need + 28f);   // + the vertical scroll bar
            }
            float width = Mathf.Min(_contentWidth + _margin * 2f, Screen.width - 20f);
            float height = chrome + _visibleRows * RowHeight + (_overflow ? NoteHeight : 0f);

            // A GUI.Window since 0.4.1, not a bare draw from OnGUI: IMGUI draws and hit-tests every window
            // AFTER all non-window GUI, so a bare picker that overlapped the Scarecrow window (a narrow
            // screen) was under it and lost its clicks to it. Brought to the front every frame.
            int id = "LetItGrow_InventoryPicker".GetHashCode();
            _size = new Vector2(width, height);
            GUI.Window(id, Place(width, height), DrawWindow, GUIContent.none, GUIStyle.none);
            GUI.BringWindowToFront(id);
        }

        private const float TitleHeight = 28f;
        private const float FooterHeight = 36f;
        private const float NoteHeight = 20f;

        private static void DrawWindow(int id)
        {
            // Window-local coordinates from here on (inside a GUI.Window callback).
            Rect win = new Rect(0f, 0f, _size.x, _size.y);
            GiltFrameTheme.DrawPanelFill(win);
            GiltFrameTheme.DrawFrame(win);

            Rect content = new Rect(_margin, _margin, win.width - 2f * _margin, win.height - 2f * _margin);
            GUILayout.BeginArea(content);
            GUILayout.Label(_title, GiltFrameTheme.Header);

            // No horizontal bar ever (rows clip to the width); the vertical one is forced on when rows
            // overflow, so it is plain that the list goes on. The mouse wheel scrolls it too.
            _scroll = GUILayout.BeginScrollView(_scroll, false, _overflow, GUIStyle.none, GUI.skin.verticalScrollbar,
                GUI.skin.scrollView, GUILayout.Height(_visibleRows * RowHeight));
            if (_rows.Count == 0)
            {
                GUILayout.Label(LigText.L("lig_pick_nothing"), GiltFrameTheme.Note);
            }
            object picked = null;
            bool pickedAny = false;
            foreach ((string label, object value) row in _rows)
            {
                if (GUILayout.Button(row.label, GiltFrameTheme.Row, GUILayout.Height(RowHeight)))
                {
                    picked = row.value;
                    pickedAny = true;
                }
            }
            GUILayout.EndScrollView();

            if (_overflow)
            {
                GUILayout.Label(LigText.L("lig_pick_more", _rows.Count), GiltFrameTheme.Note, GUILayout.Height(NoteHeight));
            }

            bool cancel = GUILayout.Button(LigText.L("lig_ui_cancel"), GiltFrameTheme.Button);
            GUILayout.EndArea();

            // Queued and run at the start of the next OnGUI pass (menus schema v2 rules 10b + 11): a pick can open,
            // close or change windows, which must never happen inside a window callback.
            if (pickedAny)
            {
                Action<object> callback = _onPick;
                GuiQueue.Defer(() => { Close(); callback?.Invoke(picked); });
            }
            else if (cancel)
            {
                GuiQueue.Defer(Close);
            }
        }
    }
}
