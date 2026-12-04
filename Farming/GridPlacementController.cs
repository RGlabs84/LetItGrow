using System.Collections.Generic;
using System.Linq;
using LetItGrow.UI;
using UnityEngine;

namespace LetItGrow.Farming
{
    // Grid-mode state and the actual per-cell placement logic for the Cultivator extension.
    // Deliberately does NOT drive the vanilla ghost/raycast machinery (TryPlacePiece/
    // UpdatePlacementGhost/PieceRayTest) - that's hard-wired to one camera ray and one ghost
    // instance. Instead it reads the ghost's current, already-computed position/rotation and calls
    // the same public Player.PlacePiece/ConsumeResources/HaveRequirements methods vanilla itself
    // uses, once per grid cell.
    public static class GridPlacementController
    {
        private const float PickRange = 10f;
        private const float CellOccupiedCheckRadius = 0.3f;

        // Planted wild pickables around the grid origin, refreshed once per preview frame / confirm.
        private const float PlantedScanRadius = 40f;
        private static readonly List<ZDO> _plantedNearby = new List<ZDO>();

        // Vanilla's Plant.m_spaceMask layer set - see IsLegal for why an unmasked query is wrong here.
        private static int _spaceMask;
        private static int SpaceMask
        {
            get
            {
                if (_spaceMask == 0)
                {
                    _spaceMask = LayerMask.GetMask("Default", "static_solid", "Default_small", "piece", "piece_nonsolid");
                }
                return _spaceMask;
            }
        }
        private static readonly Collider[] SpaceHits = new Collider[128];

        // Where a MATURE crop's collider lives - vanilla's own scythe sweep mask (Attack.m_harvestRayMask).
        // Not the same set as SpaceMask: "item" is in here and not in there, and that gap is how a
        // grown Jotun Puff reads as an empty cell. See ScarecrowController's stacking note (0.2.8).
        private static int _cropMask;
        private static int CropMask
        {
            get
            {
                if (_cropMask == 0)
                {
                    _cropMask = LayerMask.GetMask("piece", "piece_nonsolid", "item");
                }
                return _cropMask;
            }
        }

        public static bool GridModeActive { get; private set; }
        public static int Rows { get; private set; } = 2;
        public static int Columns { get; private set; } = 2;
        public static float Spacing { get; private set; }
        public static Container SeedSourceContainer { get; private set; }

        private static bool _initialized;

        // Ghost-clone preview: one stripped copy of the placement ghost per grid cell, tinted by
        // the same IsLegal check Confirm uses, so what you see green is exactly what will plant.
        private struct PreviewCell
        {
            public GameObject Go;
            public Renderer[] Renderers;
        }
        private static readonly List<PreviewCell> _previewCells = new List<PreviewCell>();
        private static GameObject _previewSource;
        private static MaterialPropertyBlock _previewBlock;
        private static readonly Color PreviewOkColor = new Color(0.45f, 1f, 0.55f, 0.7f);
        private static readonly Color PreviewBadColor = new Color(1f, 0.35f, 0.3f, 0.7f);

        public static void HandleInput(Player player)
        {
            if (!_initialized)
            {
                Spacing = ConfigManager.GridPlacementDefaultSpacing.Value;
                _initialized = true;
            }

            if (Input.GetKeyDown(ConfigManager.GridModeToggleKey.Value))
            {
                GridModeActive = !GridModeActive;
                Message(LigText.L(GridModeActive ? "lig_grid_on" : "lig_grid_off"));
                // Field-debuggable over remote play: the HUD message is easy to miss on a stream,
                // the log line is not.
                Plugin.Log.LogInfo($"LetItGrow: grid mode {(GridModeActive ? "ON" : "OFF")} " +
                    $"({Rows}x{Columns} @ {Spacing:0.0}m, preview {(ConfigManager.GridShowPreview.Value ? "on" : "off")}).");
            }

            if (!GridModeActive)
            {
                return;
            }

            if (Input.GetKeyDown(ConfigManager.GridRowsIncreaseKey.Value))
            {
                Rows = Mathf.Clamp(Rows + 1, 1, ConfigManager.GridPlacementMaxRows.Value);
                Message(LigText.L("lig_grid_size", Rows, Columns, Spacing.ToString("0.0")));
            }
            if (Input.GetKeyDown(ConfigManager.GridRowsDecreaseKey.Value))
            {
                Rows = Mathf.Clamp(Rows - 1, 1, ConfigManager.GridPlacementMaxRows.Value);
                Message(LigText.L("lig_grid_size", Rows, Columns, Spacing.ToString("0.0")));
            }
            if (Input.GetKeyDown(ConfigManager.GridColumnsIncreaseKey.Value))
            {
                Columns = Mathf.Clamp(Columns + 1, 1, ConfigManager.GridPlacementMaxColumns.Value);
                Message(LigText.L("lig_grid_size", Rows, Columns, Spacing.ToString("0.0")));
            }
            if (Input.GetKeyDown(ConfigManager.GridColumnsDecreaseKey.Value))
            {
                Columns = Mathf.Clamp(Columns - 1, 1, ConfigManager.GridPlacementMaxColumns.Value);
                Message(LigText.L("lig_grid_size", Rows, Columns, Spacing.ToString("0.0")));
            }
            if (Input.GetKeyDown(ConfigManager.GridSpacingIncreaseKey.Value))
            {
                Spacing = Mathf.Clamp(Spacing + 0.25f, 0.5f, 5f);
                Message(LigText.L("lig_grid_size", Rows, Columns, Spacing.ToString("0.0")));
            }
            if (Input.GetKeyDown(ConfigManager.GridSpacingDecreaseKey.Value))
            {
                Spacing = Mathf.Clamp(Spacing - 0.25f, 0.5f, 5f);
                Message(LigText.L("lig_grid_size", Rows, Columns, Spacing.ToString("0.0")));
            }
            if (Input.GetKeyDown(ConfigManager.GridSeedSourceKey.Value))
            {
                OpenSeedSourcePicker(player);
            }
            if (Input.GetKeyDown(ConfigManager.GridConfirmKey.Value))
            {
                Confirm(player);
            }
        }

        public static void ClearPreview()
        {
            if (_previewCells.Count == 0 && _previewSource == null)
            {
                return;
            }
            foreach (PreviewCell cell in _previewCells)
            {
                if (cell.Go != null)
                {
                    Object.Destroy(cell.Go);
                }
            }
            _previewCells.Clear();
            _previewSource = null;
        }

        // Called every frame from the UpdatePlacement postfix while the Cultivator table is up.
        public static void UpdatePreview(Player player)
        {
            if (!GridModeActive || !ConfigManager.GridShowPreview.Value)
            {
                ClearPreview();
                return;
            }

            GameObject ghost = player.m_placementGhost;
            Piece piece = player.m_buildPieces?.GetSelectedPrefab()?.GetComponent<Piece>();
            if (ghost == null || piece == null || piece.m_resources == null || piece.m_resources.Length == 0)
            {
                ClearPreview();
                return;
            }

            // Selection changes recreate the vanilla ghost, so a stale reference means stale
            // meshes; a size change means a wrong cell count. Both just rebuild the pool.
            if (_previewSource != ghost || _previewCells.Count != Rows * Columns)
            {
                ClearPreview();
                _previewSource = ghost;
                for (int i = 0; i < Rows * Columns; i++)
                {
                    _previewCells.Add(CreateCellGhost(ghost));
                }
                Plugin.Log.LogInfo($"LetItGrow: grid preview built {_previewCells.Count} cell ghosts " +
                    $"from '{ghost.name}' ({_previewCells[0].Renderers.Length} renderers each).");
            }

            Vector3 origin = ghost.transform.position;
            Quaternion rotation = ghost.transform.rotation;
            Vector3 right = ghost.transform.right;
            Vector3 forward = ghost.transform.forward;
            float spacing = EffectiveSpacing(piece);
            NaturePickables.CollectPlanted(origin, PlantedScanRadius, _plantedNearby);

            int index = 0;
            for (int r = 0; r < Rows; r++)
            {
                for (int c = 0; c < Columns; c++)
                {
                    PreviewCell cell = _previewCells[index++];
                    if (cell.Go == null)
                    {
                        continue;
                    }

                    Vector3 offset = right * ((c - (Columns - 1) / 2f) * spacing) + forward * ((r - (Rows - 1) / 2f) * spacing);

                    // The centre cell of an odd grid coincides with the real ghost - hide the clone
                    // there or the two overlap and z-fight (vanilla's ghost shows its own validity).
                    if (offset.sqrMagnitude < 0.0001f)
                    {
                        cell.Go.SetActive(false);
                        continue;
                    }

                    Vector3 cellPos = origin + offset;
                    if (Heightmap.GetHeight(cellPos, out float groundY))
                    {
                        cellPos.y = groundY;
                    }

                    cell.Go.SetActive(true);
                    cell.Go.transform.SetPositionAndRotation(cellPos, rotation);
                    Tint(cell, IsLegal(piece, cellPos));
                }
            }
        }

        // Preview cells are renderers and nothing else. The clone is built under an INACTIVE parent
        // so no Awake runs, every behaviour/collider/rigidbody is removed immediately (not deferred),
        // and only then is it released and switched on. The previous version cloned the live ghost
        // with deferred Destroy calls: when vanilla happened to have the ghost switched off at that
        // moment, the components were still present at the cell's first SetActive(true) and woke up
        // - a Pickable with no ZNetView threw on every cell, every time grid mode came on.
        private static GameObject _previewHolder;

        private static PreviewCell CreateCellGhost(GameObject source)
        {
            if (_previewHolder == null)
            {
                _previewHolder = new GameObject("LetItGrow_GridPreviewHolder");
                _previewHolder.SetActive(false);
                Object.DontDestroyOnLoad(_previewHolder);
            }

            GameObject clone = Object.Instantiate(source, _previewHolder.transform, false);
            clone.name = "LetItGrow_GridPreviewCell";
            foreach (MonoBehaviour behaviour in clone.GetComponentsInChildren<MonoBehaviour>(true))
            {
                Object.DestroyImmediate(behaviour);
            }
            foreach (Collider collider in clone.GetComponentsInChildren<Collider>(true))
            {
                Object.DestroyImmediate(collider);
            }
            foreach (Rigidbody body in clone.GetComponentsInChildren<Rigidbody>(true))
            {
                Object.DestroyImmediate(body);
            }

            clone.transform.SetParent(null, false);
            clone.SetActive(true);
            return new PreviewCell
            {
                Go = clone,
                Renderers = clone.GetComponentsInChildren<Renderer>(true),
            };
        }

        private static void Tint(PreviewCell cell, bool legal)
        {
            if (_previewBlock == null)
            {
                _previewBlock = new MaterialPropertyBlock();
            }
            Color color = legal ? PreviewOkColor : PreviewBadColor;
            foreach (Renderer renderer in cell.Renderers)
            {
                if (renderer == null)
                {
                    continue;
                }
                renderer.GetPropertyBlock(_previewBlock);
                _previewBlock.SetColor("_Color", color);
                renderer.SetPropertyBlock(_previewBlock);
            }
        }

        private static void OpenSeedSourcePicker(Player player)
        {
            List<(string, object)> rows = new List<(string, object)> { (LigText.L("lig_grid_player_inventory"), null) };

            Collider[] hits = Physics.OverlapSphere(player.transform.position, PickRange);
            HashSet<Container> seen = new HashSet<Container>();
            foreach (Collider hit in hits)
            {
                Container container = hit.GetComponentInParent<Container>();
                if (container != null && seen.Add(container))
                {
                    float dist = Vector3.Distance(player.transform.position, container.transform.position);
                    rows.Add(($"{Localization.instance.Localize(container.m_name)} ({dist:0.0}m)", container));   // the IMGUI list shows text as is: no raw "$piece_chest" token
                }
            }

            Rect anchor = new Rect(Screen.width / 2f, Screen.height / 2f, 1f, 1f);
            InventoryPickerGUI.Open(LigText.L("lig_grid_source_title"), rows, anchor, picked =>
            {
                SeedSourceContainer = picked as Container;
                Message(SeedSourceContainer == null ? LigText.L("lig_grid_source_player") : LigText.L("lig_grid_source", SeedSourceContainer.m_name));
            });
        }

        // Public because vanilla's own place action routes here while grid mode is on (the
        // TryPlacePiece prefix) - left-click plants the grid, exactly like the preview promises.
        // Returns whether anything was planted so the caller can decide if the tool was "used".
        public static bool Confirm(Player player)
        {
            Piece piece = player.m_buildPieces?.GetSelectedPrefab()?.GetComponent<Piece>();
            if (piece == null || piece.m_resources == null || piece.m_resources.Length == 0)
            {
                Message(LigText.L("lig_grid_no_piece"));
                return false;
            }

            GameObject ghost = player.m_placementGhost;
            if (ghost == null)
            {
                return false;
            }

            Vector3 origin = ghost.transform.position;
            Quaternion rotation = ghost.transform.rotation;
            Vector3 right = ghost.transform.right;
            Vector3 forward = ghost.transform.forward;
            float spacing = EffectiveSpacing(piece);
            NaturePickables.CollectPlanted(origin, PlantedScanRadius, _plantedNearby);

            Piece.Requirement requirement = piece.m_resources[0];
            string seedName = requirement.m_resItem != null ? requirement.m_resItem.m_itemData.m_shared.m_name : null;

            // Container debits follow the same two rules as the Scarecrow's silo writes (the
            // 70-Barley lesson): (1) a Container's Inventory is a cache of the ZDO - reload it if
            // the persisted revision moved, or the counts lie and the debit below saves stale
            // contents over someone's deposit; (2) only the ZDO owner's saves replicate, so claim
            // before removing or the seeds silently come back on the next reload. A chest someone
            // is browsing is refused outright rather than yanked from under them.
            Inventory sourceInventory = null;
            if (SeedSourceContainer != null)
            {
                ZNetView sourceView = SeedSourceContainer.m_nview;
                if (sourceView == null || !sourceView.IsValid()
                    || sourceView.GetZDO().GetInt(ZDOVars.s_inUse) == 1)
                {
                    Message(LigText.L("lig_grid_chest_busy"));
                    return false;
                }
                if (SeedSourceContainer.m_lastRevision != sourceView.GetZDO().DataRevision)
                {
                    SeedSourceContainer.Load();
                }
                if (!sourceView.IsOwner())
                {
                    sourceView.ClaimOwnership();
                }
                sourceInventory = SeedSourceContainer.GetInventory();
            }

            int maxCells = ConfigManager.GridPlacementMaxCellsPerConfirm.Value;
            int planted = 0, blocked = 0, outOfSeeds = 0, skippedByCap = 0;

            for (int r = 0; r < Rows; r++)
            {
                for (int c = 0; c < Columns; c++)
                {
                    if (planted + blocked + outOfSeeds >= maxCells)
                    {
                        skippedByCap++;
                        continue;
                    }

                    Vector3 offset = right * ((c - (Columns - 1) / 2f) * spacing) + forward * ((r - (Rows - 1) / 2f) * spacing);
                    Vector3 cellPos = origin + offset;

                    // The ghost's own Y is only correct AT the ghost - cultivated ground is rarely
                    // flat across a whole grid, so every other cell needs its own height sampled
                    // rather than inheriting the centre's, or off-centre cells plant floating/buried.
                    if (Heightmap.GetHeight(cellPos, out float groundY))
                    {
                        cellPos.y = groundY;
                    }

                    if (!IsLegal(piece, cellPos))
                    {
                        blocked++;
                        continue;
                    }

                    bool affordable = SeedSourceContainer == null
                        ? player.HaveRequirements(piece, Player.RequirementMode.CanBuild)
                        : sourceInventory != null && seedName != null && sourceInventory.CountItems(seedName) >= requirement.m_amount;

                    if (!affordable)
                    {
                        outOfSeeds++;
                        continue;
                    }

                    player.PlacePiece(piece, cellPos, rotation, doAttack: false);

                    if (SeedSourceContainer == null)
                    {
                        player.ConsumeResources(piece.m_resources, 0);
                    }
                    else
                    {
                        sourceInventory.RemoveItem(seedName, requirement.m_amount);
                    }

                    planted++;
                }
            }

            // Shown in the player's language, logged in English (9L).
            string Summary(bool english)
            {
                string s = LigText.Pick(english, "lig_grid_planted", planted, Rows * Columns);
                if (blocked > 0) s += LigText.Pick(english, "lig_grid_blocked", blocked);
                if (outOfSeeds > 0) s += LigText.Pick(english, "lig_grid_no_seeds", outOfSeeds);
                if (skippedByCap > 0) s += LigText.Pick(english, "lig_grid_capped", skippedByCap);
                return s;
            }
            Message(Summary(false));
            Plugin.Log.LogInfo($"LetItGrow: grid confirm - {Summary(true).ToLowerInvariant()}.");
            return planted > 0;
        }

        private static bool IsLegal(Piece piece, Vector3 pos)
        {
            // Same trap as the Scarecrow's scan had: an UNMASKED CheckSphere tests against the terrain
            // collider too, and every cell here sits on the terrain surface by construction, so every
            // cell registered as blocked. Uses vanilla's own Plant.m_spaceMask layer set and the
            // crop's own grow radius, so a grid cell is judged by exactly the rule the plant itself
            // will apply once it's in the ground.
            Plant plant = piece.GetComponent<Plant>();
            float growRadius = plant != null ? Mathf.Max(0.1f, plant.m_growRadius)
                : NaturePickables.IsNaturePiece(piece.gameObject) ? Footprint(piece)
                : CellOccupiedCheckRadius;

            int count = Physics.OverlapSphereNonAlloc(pos, growRadius, SpaceHits, SpaceMask);
            for (int i = 0; i < count; i++)
            {
                Plant other = SpaceHits[i].GetComponent<Plant>();
                if (other == null || other.GetStatus() == Plant.Status.Healthy)
                {
                    return false;
                }
            }

            // A planted wild pickable that is bare right now has no collider - vanilla hides the
            // whole visual while it regrows - so it is checked through the ZDO layer instead.
            if (NaturePickables.HasPlantedWithin(_plantedNearby, pos, Mathf.Max(growRadius, CellOccupiedCheckRadius)))
            {
                return false;
            }

            // A standing crop in the cell blocks it, whatever layer it is on (0.2.8). Vanilla lets a
            // sapling go in on top of a mature mushroom - its collider is not on Plant.m_spaceMask -
            // and the grid tool used to follow suit, which is one more way a field stacks. The
            // Scarecrow's own scan applies the same rule; the two agree on what an empty cell is.
            count = Physics.OverlapSphereNonAlloc(pos, growRadius, SpaceHits, CropMask);
            for (int i = 0; i < count; i++)
            {
                Pickable standing = SpaceHits[i].GetComponentInParent<Pickable>();
                if (standing != null && (standing.m_harvestable || NaturePickables.IsPlanted(standing)))
                {
                    return false;
                }
            }

            if (!piece.m_cultivatedGroundOnly)
            {
                return true;
            }

            Heightmap heightmap = Heightmap.FindHeightmap(pos);
            return heightmap != null && heightmap.IsCultivated(pos);
        }

        // A planted wild pickable has no grow radius - its footprint is its own colliders (a berry
        // bush is ~1.5 m across, a mushroom a hand's width). The grid honours that: cells are judged
        // occupied within the footprint, and the chosen spacing is floored at one footprint per cell
        // so a 1 m grid of bushes never stacks them into each other. Crops are unaffected.
        private static float Footprint(Piece piece) =>
            Mathf.Max(CellOccupiedCheckRadius, ScarecrowController.GetColliderExtent(piece.gameObject));

        private static float EffectiveSpacing(Piece piece) =>
            piece != null && NaturePickables.IsNaturePiece(piece.gameObject)
                ? Mathf.Max(Spacing, Footprint(piece) * 2f + 0.2f)
                : Spacing;

        private static void Message(string text)
        {
            MessageHud.instance?.ShowMessage(MessageHud.MessageType.TopLeft, text);
        }
    }
}
