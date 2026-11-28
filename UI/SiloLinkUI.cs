using System.Collections.Generic;
using LetItGrow.Farming;
using SharedUI;
using UnityEngine;

namespace LetItGrow.UI
{
    // The link panel, reachable from both ends of a link:
    //   * from a Scarecrow ("Link Silos" in its panel): every Silo inside that Scarecrow's Silo Range,
    //     plus any linked Silo that has since been torn down, each with Link / Unlink;
    //   * from a Silo (Shift+E on it, see Patches/SiloPatches.cs): every loaded Scarecrow within the
    //     server's Max Silo Range of it, each with Link / Unlink.
    // Rows name the other piece by distance and compass bearing, and while the panel is open vanilla's
    // workbench beam joins the piece to each piece it is linked to - so "which Silo is '8m NE'" is
    // answered by looking. Every change is a request to the server (ScarecrowSettingsRpc.RequestLink),
    // which owns the rules; the rows re-read the synced state each frame.
    //
    // Same modal contract as ScarecrowUI: while open, the cursor is free and player input blocked
    // (GuiInputPatches.AnyOpen), and any vanilla menu opening closes it.
    public static class SiloLinkUI
    {
        private static readonly Color ThemeGold = new Color(0.80f, 0.62f, 0.26f, 1f);
        private const float Width = 470f;
        private const float RowHeight = 30f;
        private const int MaxVisibleRows = 7;

        private static bool _open;
        private static ScarecrowController _scarecrow;   // set in Scarecrow mode
        private static FarmSilo _silo;                   // set in Silo mode
        private static Rect _windowRect = new Rect(480f, 20f, Width, 480f);
        private static Vector2 _scroll;
        private static readonly List<ZDOID> LinkedScratch = new List<ZDOID>();

        public static bool IsOpen => _open;

        public static void OpenForScarecrow(ScarecrowController scarecrow, Rect besides)
        {
            if (scarecrow == null) return;
            _scarecrow = scarecrow;
            _silo = null;
            Place(besides);
        }

        public static void OpenForSilo(FarmSilo silo)
        {
            if (silo == null) return;
            ScarecrowUI.Close();
            _silo = silo;
            _scarecrow = null;
            Place(new Rect(20f, 20f, 0f, 0f));
        }

        private static void Place(Rect besides)
        {
            // Right of the panel it came from, else left of it (0.4.1: the Scarecrow panel can now be
            // dragged to the right edge), and always on the screen.
            float w = _windowRect.width;
            _windowRect.x = besides.xMax + 10f + w <= Screen.width ? besides.xMax + 10f
                : besides.x - 10f - w >= 0f ? besides.x - 10f - w
                : Mathf.Max(0f, Screen.width - w);
            _windowRect.y = Mathf.Clamp(besides.y, 0f, Mathf.Max(0f, Screen.height - _windowRect.height));
            _scroll = Vector2.zero;
            _open = true;
        }

        public static void Close()
        {
            _open = false;
            _scarecrow = null;
            _silo = null;
        }

        public static void Draw()
        {
            if (Player.m_localPlayer == null) return;
            if (_open && (InventoryGui.IsVisible() || Menu.IsVisible())) Close();
            if (!_open) return;
            if (_scarecrow == null && _silo == null)
            {
                Close();      // the piece unloaded or was torn down
                return;
            }

            GiltFrameTheme.EnsureBuilt(ThemeGold);
            _windowRect = GUI.Window("LetItGrow_SiloLinkUI".GetHashCode(), _windowRect, DrawWindow, GUIContent.none, GUIStyle.none);
        }

        private struct Row
        {
            public string Label;
            public string Tooltip;
            public bool Linked;
            public bool CanLink;
            public ScarecrowController Scarecrow;
            public FarmSilo Silo;
            public Vector3 SiloPos;
        }

        private static readonly List<Row> Rows = new List<Row>();

        private static void DrawWindow(int id)
        {
            Rect win = new Rect(0f, 0f, _windowRect.width, _windowRect.height);
            GiltFrameTheme.DrawWindow(win, _scarecrow != null ? "LINKED SILOS" : "FARM SILO");

            // Rows are rebuilt on Layout only and reused for the events after it, so the number of
            // controls cannot change between IMGUI's layout and input passes within one frame.
            if (Event.current.type == EventType.Layout)
            {
                BuildRows();
            }

            Rect body = GiltFrameTheme.Body(win);
            GUILayout.BeginArea(body);
            GUILayout.BeginVertical();

            DrawHeader();
            GUILayout.Space(4f);

            if (Rows.Count == 0)
            {
                GUILayout.Label(_scarecrow != null
                    ? $"No Farm Silo within this Scarecrow's {_scarecrow.GetSiloRange():0}m Silo Range. Raise the range or build a Silo closer."
                    : $"No Scarecrow within {SiloLinks.MaxRange:0}m of this Silo is loaded.", GiltFrameTheme.Note);
            }
            else
            {
                _scroll = GUILayout.BeginScrollView(_scroll, GUILayout.Height(Mathf.Min(MaxVisibleRows, Rows.Count) * RowHeight + 8f));
                foreach (Row row in Rows)
                {
                    DrawRow(row);
                }
                GUILayout.EndScrollView();
            }

            GUILayout.FlexibleSpace();
            GUILayout.BeginHorizontal();
            if (GUILayout.Button(new GUIContent("Unlink all", _scarecrow != null
                    ? "Drops every link on this Scarecrow; it goes back to using every unreserved Silo in range."
                    : "Frees this Silo from every Scarecrow that linked it; it goes back to being shared."), GiltFrameTheme.Button))
            {
                if (_scarecrow != null) ScarecrowSettingsRpc.RequestLink(_scarecrow, null, Vector3.zero, link: false, clearAll: true);
                else ScarecrowSettingsRpc.RequestLink(null, _silo, _silo.transform.position, link: false, clearAll: true);
                SiloLinks.Invalidate();
            }
            if (GUILayout.Button(new GUIContent("Close", "Closes this panel. Esc or Tab closes it too."), GiltFrameTheme.Button))
            {
                Close();
            }
            GUILayout.EndHorizontal();

            GUILayout.EndVertical();
            GUILayout.EndArea();
            GUI.DragWindow(new Rect(0f, 0f, win.width, GiltFrameTheme.Band + GiltFrameTheme.TitleHeight));

            if (Event.current.type == EventType.Repaint)
            {
                PulseBeams();
            }
        }

        private static void DrawHeader()
        {
            if (_scarecrow != null)
            {
                bool linkedMode = _scarecrow.GetSiloLinks().Count > 0;
                GUILayout.Label(linkedMode
                        ? "Linked: this Scarecrow uses ONLY the Silos marked Linked."
                        : "Automatic: this Scarecrow uses every Silo in range that no Scarecrow has linked. Link one to choose exactly which.",
                    GiltFrameTheme.Note);
                return;
            }

            SiloLinks.LinkedScarecrows(_silo.transform.position, _silo.Creator, LinkedScratch);
            GUILayout.Label(LinkedScratch.Count == 0
                    ? "Shared: any nearby Scarecrow without links uses this Silo. Link it to reserve it."
                    : $"Reserved: only the {LinkedScratch.Count} linked Scarecrow{(LinkedScratch.Count == 1 ? "" : "s")} use this Silo.",
                GiltFrameTheme.Note);
        }

        private static void DrawRow(Row row)
        {
            GUILayout.BeginHorizontal(GUILayout.Height(RowHeight - 4f));
            GUILayout.Label(new GUIContent(row.Label, row.Tooltip), GiltFrameTheme.Value, GUILayout.ExpandWidth(true));
            GUI.enabled = row.Linked || row.CanLink;
            if (GUILayout.Button(new GUIContent(row.Linked ? "Unlink" : "Link", row.Tooltip),
                    row.Linked ? GiltFrameTheme.Primary : GiltFrameTheme.Button, GUILayout.Width(90f)))
            {
                ScarecrowSettingsRpc.RequestLink(row.Scarecrow, row.Silo, row.SiloPos, link: !row.Linked);
                SiloLinks.Invalidate();
            }
            GUI.enabled = true;
            GUILayout.EndHorizontal();
        }

        private static void BuildRows()
        {
            Rows.Clear();
            if (_scarecrow != null)
            {
                Vector3 from = _scarecrow.transform.position;
                List<SiloLink> links = _scarecrow.GetSiloLinks();
                var matched = new HashSet<int>();
                foreach (FarmSilo silo in _scarecrow.GetSiloCandidates())
                {
                    Vector3 pos = silo.transform.position;
                    int index = SiloLinks.IndexOf(links, silo);
                    if (index >= 0) matched.Add(index);
                    bool reservedElsewhere = index < 0 && SiloLinks.IsReserved(silo);
                    Rows.Add(new Row
                    {
                        Label = $"Silo {SiloLinks.Where(from, pos)}  ·  {Stock(silo)}" +
                                (index >= 0 ? "  ·  <color=#8fe08f>linked</color>" : reservedElsewhere ? "  ·  reserved by another" : ""),
                        Tooltip = index >= 0 ? "Linked to this Scarecrow. Unlink to stop using it."
                            : reservedElsewhere ? "Another Scarecrow has linked this Silo. Linking it here too shares it between them."
                            : "Not linked. Link it to reserve it for this Scarecrow.",
                        Linked = index >= 0,
                        CanLink = true,
                        Scarecrow = _scarecrow,
                        Silo = silo,
                        SiloPos = pos,
                    });
                }
                // Linked positions with no Silo standing in range: torn down, or now beyond the range.
                for (int i = 0; i < links.Count; i++)
                {
                    if (matched.Contains(i)) continue;
                    Rows.Add(new Row
                    {
                        Label = $"Silo {SiloLinks.Where(from, links[i].Pos)}  ·  <color=orange>missing or out of range</color>",
                        Tooltip = "This link points at a Silo that is gone, was rebuilt by someone else, or is beyond the Silo Range. Unlink it, or raise the range.",
                        Linked = true,
                        Scarecrow = _scarecrow,
                        SiloPos = links[i].Pos,
                    });
                }
                return;
            }

            Vector3 siloPos = _silo.transform.position;
            float maxRange = SiloLinks.MaxRange;
            var scarecrows = new List<ScarecrowController>();
            foreach (ScarecrowController s in ScarecrowController.Instances)
            {
                if (s != null && s.GetZdo() != null && (s.transform.position - siloPos).sqrMagnitude <= maxRange * maxRange)
                    scarecrows.Add(s);
            }
            scarecrows.Sort((a, b) => (a.transform.position - siloPos).sqrMagnitude.CompareTo((b.transform.position - siloPos).sqrMagnitude));

            foreach (ScarecrowController s in scarecrows)
            {
                bool linked = SiloLinks.IndexOf(s.GetSiloLinks(), _silo) >= 0;
                float range = s.GetSiloRange();
                bool inRange = Vector3.Distance(s.transform.position, siloPos) <= range;
                string crop = CropRegistry.FindByPiecePrefabName(s.GetCropPrefabName())?.SeedDisplayName ?? "no crop";
                Rows.Add(new Row
                {
                    Label = $"Scarecrow {SiloLinks.Where(siloPos, s.transform.position)}  ·  {crop}" +
                            (linked ? "  ·  <color=#8fe08f>linked</color>" : !inRange ? $"  ·  beyond its {range:0}m range" : ""),
                    Tooltip = linked ? "This Scarecrow is linked to this Silo. Unlink to free the Silo from it (if it was that Scarecrow's last link, it goes back to using every unreserved Silo in range)."
                        : inRange ? "Link to reserve this Silo for that Scarecrow."
                        : $"This Silo is outside that Scarecrow's {range:0}m Silo Range. Raise its range in its own panel first.",
                    Linked = linked,
                    CanLink = inRange,
                    Scarecrow = s,
                    Silo = _silo,
                    SiloPos = siloPos,
                });
            }
        }

        private static string Stock(FarmSilo silo)
        {
            Inventory inventory = silo.Container?.GetInventory();
            if (inventory == null) return "?";
            int items = 0;
            foreach (ItemDrop.ItemData item in inventory.GetAllItems()) items += item.m_stack;
            return items == 0 ? "empty" : $"{items} item{(items == 1 ? "" : "s")}";
        }

        // Beams to every LINKED partner while the panel is open (in Scarecrow mode, to every Silo it
        // actually uses - which in automatic mode is every unreserved Silo in range).
        private static void PulseBeams()
        {
            if (_scarecrow != null)
            {
                _scarecrow.PulseLinkBeams();
                return;
            }
            foreach (Row row in Rows)
            {
                if (row.Linked && row.Scarecrow != null) LinkBeams.Pulse(row.Scarecrow, _silo);
            }
        }
    }
}
