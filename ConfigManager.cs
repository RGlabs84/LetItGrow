using BepInEx.Configuration;
using ServerSync;
using UnityEngine;

namespace LetItGrow
{
    public static class ConfigManager
    {
        private static readonly ConfigSync configSync = new ConfigSync(Plugin.PluginGUID)
        {
            DisplayName = Plugin.PluginName,
            CurrentVersion = Plugin.PluginVersion,
            // 0.1.3 is a server-side terrain-safety fix; a 0.1.2 client is not made unsafe by it,
            // so the minimum stays at 0.1.2 and nobody is locked out while Hexium catches up.
            // 0.1.5's silo-full hold and 0.2.0's planted wild pickables are decided on the server
            // and put only VANILLA objects in the world, so an old client still sees a world it
            // understands - it just cannot plant them, and shows no regrow timer, until it updates.
            // 0.3.0 RAISES IT: the Scarecrow settings RPC now carries a farm AREA (shape, half-width,
            // half-length, rotation) where it carried one radius. ZPackage fields are positional, so
            // either side mis-reads the other's block - see ScarecrowSettingsRpc. Server and clients
            // move together.
            // 0.4.0 RAISES IT AGAIN: a planted Magecap or Jotun Puffs now stays in the world and regrows.
            // Vanilla - and every copy before 0.4.0 - DESTROYS a picked one-shot pickable when it wakes,
            // so one old client loading the zone would delete the crop.
            MinimumRequiredVersion = "0.4.0",
            // For the same reason a server requires it: a game with NO copy deletes the crop too. Only the
            // server's side of the requirement is kept - see Patches/JoinRulePatches.cs.
            ModRequired = true
        };

        private static SyncedConfigEntry<T> config<T>(string group, string name, T value, ConfigDescription description, bool synchronizedSetting = true)
        {
            ConfigEntry<T> configEntry = Plugin.Instance.Config.Bind(group, name, value, description);
            SyncedConfigEntry<T> syncedConfigEntry = configSync.AddConfigEntry(configEntry);
            syncedConfigEntry.SynchronizedConfig = synchronizedSetting;
            return syncedConfigEntry;
        }

        private static SyncedConfigEntry<T> config<T>(string group, string name, T value, string description, bool synchronizedSetting = true) =>
            config(group, name, value, new ConfigDescription(description), synchronizedSetting);

        // 1 - General
        public static SyncedConfigEntry<bool> LockConfiguration = null;

        // 2 - Growth Speed
        public static SyncedConfigEntry<float> GrowthSpeedMultiplier = null;

        // 3 - Growing Conditions
        public static SyncedConfigEntry<bool> IgnoreSunRequirement = null;
        public static SyncedConfigEntry<bool> IgnoreSpaceRequirement = null;
        public static SyncedConfigEntry<bool> IgnoreBiomeRequirement = null;
        public static SyncedConfigEntry<bool> IgnoreCultivationRequirement = null;
        public static SyncedConfigEntry<bool> IgnoreHeatRequirement = null;
        public static SyncedConfigEntry<bool> IgnoreColdRequirement = null;
        public static SyncedConfigEntry<bool> IgnoreAttachRequirement = null;

        // 4 - Hover Timer
        public static SyncedConfigEntry<bool> ShowGrowTimer = null;

        // 5 - Automation - General
        public static SyncedConfigEntry<bool> EnableAutomation = null;
        public static SyncedConfigEntry<float> ScarecrowTickInterval = null;
        public static SyncedConfigEntry<float> ScarecrowRescanInterval = null;
        public static SyncedConfigEntry<bool> VacuumHarvestIntoSilo = null;

        // 6 - Automation - Scarecrow
        public static SyncedConfigEntry<float> DefaultScanRadius = null;
        public static SyncedConfigEntry<float> MaxScanRadius = null;
        public static SyncedConfigEntry<int> ScarecrowHarvestBudgetPerTick = null;
        public static SyncedConfigEntry<int> ScarecrowReplantBudgetPerTick = null;
        public static SyncedConfigEntry<bool> SeedRatioSectioned = null;
        public static SyncedConfigEntry<int> ScarecrowMaxTrackedCrops = null;

        // 7 - Automation - Farm Silo
        public static SyncedConfigEntry<int> FarmSiloRows = null;
        public static SyncedConfigEntry<int> FarmSiloColumns = null;
        public static SyncedConfigEntry<float> SiloLinkRange = null;
        public static SyncedConfigEntry<float> MaxSiloRange = null;

        // 12 - Telemetry
        public static SyncedConfigEntry<bool> TelemetryExport = null;

        // 13 - Nature Pickables
        public static SyncedConfigEntry<bool> NaturePickablesEnabled = null;
        public static SyncedConfigEntry<string> NaturePickableList = null;
        public static SyncedConfigEntry<int> NaturePickableCost = null;
        public static SyncedConfigEntry<bool> NaturePickableStartPicked = null;
        public static SyncedConfigEntry<bool> NaturePickableCultivatedOnly = null;
        public static SyncedConfigEntry<float> NaturePickableSproutScale = null;
        public static SyncedConfigEntry<string> RegrowInPlaceList = null;
        public static SyncedConfigEntry<float> RegrowInPlaceMinutes = null;
        public static SyncedConfigEntry<bool> PlantModdedPickables = null;
        public static SyncedConfigEntry<string> NaturePickableExcludeList = null;

        // 8 - Grid Placement (Cultivator)
        public static SyncedConfigEntry<int> GridPlacementMaxRows = null;
        public static SyncedConfigEntry<int> GridPlacementMaxColumns = null;
        public static SyncedConfigEntry<int> GridPlacementMaxCellsPerConfirm = null;
        public static SyncedConfigEntry<float> GridPlacementDefaultSpacing = null;
        // Unsynced - local hotkeys, matching the existing DebugLogging/codebase-wide convention.
        public static SyncedConfigEntry<KeyCode> GridModeToggleKey = null;
        public static SyncedConfigEntry<KeyCode> GridRowsIncreaseKey = null;
        public static SyncedConfigEntry<KeyCode> GridRowsDecreaseKey = null;
        public static SyncedConfigEntry<KeyCode> GridColumnsIncreaseKey = null;
        public static SyncedConfigEntry<KeyCode> GridColumnsDecreaseKey = null;
        public static SyncedConfigEntry<KeyCode> GridSpacingIncreaseKey = null;
        public static SyncedConfigEntry<KeyCode> GridSpacingDecreaseKey = null;
        public static SyncedConfigEntry<KeyCode> GridConfirmKey = null;
        public static SyncedConfigEntry<KeyCode> GridSeedSourceKey = null;
        public static SyncedConfigEntry<bool> GridShowPreview = null;

        // 9 - Debug
        public static SyncedConfigEntry<bool> DebugLogging = null;

        // 10 - Automation - Away Tending
        public static SyncedConfigEntry<bool> AwayTendingEnabled = null;
        public static SyncedConfigEntry<int> AwayTendingRing = null;
        public static SyncedConfigEntry<float> AwayTendingDwellSeconds = null;
        public static SyncedConfigEntry<float> AwayTendingSettleTimeoutSeconds = null;
        public static SyncedConfigEntry<float> AwayTendingScanIntervalSeconds = null;
        public static SyncedConfigEntry<float> AwayTendingMinimumCycleSeconds = null;
        public static SyncedConfigEntry<bool> AwayTendingTimeFlows = null;
        public static SyncedConfigEntry<int> AwayTendingMaxObjectsPerSite = null;
        public static SyncedConfigEntry<int> AwayTendingIdleSkipLaps = null;

        // 11 - Visual Tuning (Local)
        public static SyncedConfigEntry<float> ScarecrowVisualYOffset = null;
        public static SyncedConfigEntry<float> FarmSiloVisualYOffset = null;
        public static SyncedConfigEntry<bool> ShowRadiusRing = null;

        // 14 - Window (Local) - where the player last dragged the Scarecrow panel. Never synced: where you
        // put your own window is personal. Written once per drag, on mouse release (see ScarecrowUI).
        public static SyncedConfigEntry<float> ScarecrowWindowX = null;
        public static SyncedConfigEntry<float> ScarecrowWindowY = null;

        // 15 - Stump Regrowth
        public static SyncedConfigEntry<bool> StumpRegrowEnabled = null;
        public static SyncedConfigEntry<float> StumpRegrowSeconds = null;

        public static void Init()
        {
            // Read before the first Bind, which rewrites the file: a config that exists but has never
            // heard of the 0.4.0 settings was written by an older copy, and gets the list upgrade once.
            string configPath = Plugin.Instance.Config.ConfigFilePath;
            bool configFromBefore040 = System.IO.File.Exists(configPath)
                && !System.IO.File.ReadAllText(configPath).Contains("Regrow In Place List");

            // ─────────────────────────────────────────────────────────
            // 1 - General
            // ─────────────────────────────────────────────────────────
            LockConfiguration = config("1 - General", "Lock Configuration", true,
                "If on, these settings can only be changed by server admins in multiplayer.");
            configSync.AddLockingConfigEntry(LockConfiguration.SourceConfig);

            // ─────────────────────────────────────────────────────────
            // 2 - Growth Speed
            // ─────────────────────────────────────────────────────────
            GrowthSpeedMultiplier = config("2 - Growth Speed", "Growth Speed Multiplier", 18f,
                new ConfigDescription(
                    "Multiplies how fast planted crops and tree saplings grow - and how fast PLANTED wild pickables (berry bushes, mushrooms, thistle...) and regrow-in-place plants regrow; wild ones keep vanilla pace. Defaults to 18 - a barley field turns over in a few in-game hours instead of days, a planted berry bush regrows in ~17 minutes instead of 300. 1 = vanilla, 0.5 = half as fast. [Range: 0.1 - 100]",
                    new AcceptableValueRange<float>(0.1f, 100f)));

            // ─────────────────────────────────────────────────────────
            // 3 - Growing Conditions
            // ─────────────────────────────────────────────────────────
            IgnoreSunRequirement = config("3 - Growing Conditions", "Ignore Sun Requirement", true,
                "Plants grow even when covered by a roof. On by default - covered greenhouses just work.");
            IgnoreSpaceRequirement = config("3 - Growing Conditions", "Ignore Space Requirement", false,
                "Plants grow even when crowded by neighboring plants.");
            IgnoreBiomeRequirement = config("3 - Growing Conditions", "Ignore Biome Requirement", true,
                "Plants grow outside their native biome. On by default - grow anything anywhere.");
            IgnoreCultivationRequirement = config("3 - Growing Conditions", "Ignore Cultivation Requirement", false,
                "Plants grow on uncultivated ground.");
            IgnoreHeatRequirement = config("3 - Growing Conditions", "Ignore Heat Requirement", true,
                "Plants grow in the Ashlands without a shield generator. On by default - grow anything anywhere.");
            IgnoreColdRequirement = config("3 - Growing Conditions", "Ignore Cold Requirement", true,
                "Plants grow in the Mountains/Deep North without a shield generator. On by default - grow anything anywhere.");
            IgnoreAttachRequirement = config("3 - Growing Conditions", "Ignore Attach Requirement", false,
                "Vine-like plants grow even without a valid piece to attach to.");

            // ─────────────────────────────────────────────────────────
            // 4 - Hover Timer
            // ─────────────────────────────────────────────────────────
            ShowGrowTimer = config("4 - Hover Timer", "Show Grow Timer", true,
                "Show time remaining until harvest when hovering over a planted crop or sapling.");

            // ─────────────────────────────────────────────────────────
            // 5 - Automation - General
            // ─────────────────────────────────────────────────────────
            EnableAutomation = config("5 - Automation - General", "Enable Automation", true,
                "Master switch for Scarecrow auto-harvest/auto-replant. Pieces still exist when off - only the tick behavior stops.");
            ScarecrowTickInterval = config("5 - Automation - General", "Scarecrow Tick Interval", 5f,
                new ConfigDescription("Seconds between each Scarecrow's harvest/replant pass. [Range: 1 - 60]", new AcceptableValueRange<float>(1f, 60f)));
            ScarecrowRescanInterval = config("5 - Automation - General", "Scarecrow Rescan Interval", 15f,
                new ConfigDescription("Seconds between rebuilding a Scarecrow's list of nearby harvestables/empty slots. Keep higher than Tick Interval - rescanning is the expensive half. [Range: 5 - 600]", new AcceptableValueRange<float>(5f, 600f)));
            VacuumHarvestIntoSilo = config("5 - Automation - General", "Vacuum Harvest Into Silo", true,
                "When a Scarecrow auto-harvests a crop, sweep the resulting dropped item(s) into its linked Farm Silo instead of leaving them on the ground.");

            // ─────────────────────────────────────────────────────────
            // 6 - Automation - Scarecrow
            // ─────────────────────────────────────────────────────────
            DefaultScanRadius = config("6 - Automation - Scarecrow", "Default Scan Radius", 12f,
                new ConfigDescription("Scan radius given to a newly-placed Scarecrow (it starts as a circle; the shape is chosen per Scarecrow in its panel). [Range: 1 - 50]", new AcceptableValueRange<float>(1f, 50f)));
            MaxScanRadius = config("6 - Automation - Scarecrow", "Max Scan Radius", 40f,
                new ConfigDescription("Server-enforced cap on how far any Scarecrow's farm area reaches from it: a circle's radius, or the distance to a square's or rectangle's farthest corner (so a square tops out at about 1.41x this across). [Range: 1 - 50]", new AcceptableValueRange<float>(1f, 50f)));
            ScarecrowHarvestBudgetPerTick = config("6 - Automation - Scarecrow", "Harvest Budget Per Tick", 10,
                new ConfigDescription("Max crops a single Scarecrow will harvest in one tick, to spread load. [Range: 1 - 50]", new AcceptableValueRange<int>(1, 50)));
            SeedRatioSectioned = config("6 - Automation - Scarecrow", "Sectioned Seed Planting", true,
                "When a Seed Ratio is set, seed-loop plants go in the open spots CLOSEST to the Scarecrow and regular crops in the ones FARTHEST, so the two grow in clean sections instead of scattered through each other.");
            ScarecrowReplantBudgetPerTick = config("6 - Automation - Scarecrow", "Replant Budget Per Tick", 10,
                new ConfigDescription("Max seeds a single Scarecrow will replant in one tick, to spread load. [Range: 1 - 50]", new AcceptableValueRange<int>(1, 50)));
            ScarecrowMaxTrackedCrops = config("6 - Automation - Scarecrow", "Max Tracked Crops Per Scarecrow", 6000,
                new ConfigDescription(
                    "Backstop: when a Scarecrow's scan finds more standing crops than this in its radius, it keeps harvesting but REFUSES to replant until the count drops. A legitimately full field never gets near it (a 40 m radius at the tightest crop spacing holds ~6,000 cells); a field that does is stacked, and stacking is what took the Wonderland server to 39,000 mushrooms on one farm in 0.2.7. [Range: 100 - 50000]",
                    new AcceptableValueRange<int>(100, 50000)));

            // ─────────────────────────────────────────────────────────
            // 7 - Automation - Farm Silo
            // ─────────────────────────────────────────────────────────
            FarmSiloRows = config("7 - Automation - Farm Silo", "Farm Silo Rows", 8,
                new ConfigDescription(
                    "Inventory rows for the Farm Silo. Applies live to every placed silo (never shrinks below an occupied slot). [Range: 1 - 8]",
                    new AcceptableValueRange<int>(1, 8)));
            FarmSiloRows.SourceConfig.SettingChanged += (_, _) => Farming.FarmSilo.ReapplyAll();
            FarmSiloColumns = config("7 - Automation - Farm Silo", "Farm Silo Columns", 8,
                new ConfigDescription(
                    "Inventory columns for the Farm Silo. Applies live to every placed silo (never shrinks below an occupied slot). [Range: 1 - 8]",
                    new AcceptableValueRange<int>(1, 8)));
            FarmSiloColumns.SourceConfig.SettingChanged += (_, _) => Farming.FarmSilo.ReapplyAll();
            SiloLinkRange = config("7 - Automation - Farm Silo", "Silo Link Range", 10f,
                new ConfigDescription(
                    "The Silo Range a newly-placed Scarecrow starts with, and the one every Scarecrow from before 0.3.0 keeps: it uses every Farm Silo within this many meters (except Silos another Scarecrow has linked), nearest with room first. Each Scarecrow can change its own range in its panel, up to Max Silo Range. [Range: 2 - 30]",
                    new AcceptableValueRange<float>(2f, 30f)));
            // 50 m ceiling for the same reason as Max Scan Radius: a Silo has to be LOADED to be used,
            // and the away-tending keeper's force-loaded ring only guarantees ~64 m around the Scarecrow.
            MaxSiloRange = config("7 - Automation - Farm Silo", "Max Silo Range", 40f,
                new ConfigDescription(
                    "Server-enforced cap on any Scarecrow's own Silo Range - how far away a Silo it uses or links can be. Kept under one zone so the Silo is always loaded when the Scarecrow is tended away from players. [Range: 2 - 50]",
                    new AcceptableValueRange<float>(2f, 50f)));

            // ─────────────────────────────────────────────────────────
            // 8 - Grid Placement (Cultivator)
            // ─────────────────────────────────────────────────────────
            GridPlacementMaxRows = config("8 - Grid Placement (Cultivator)", "Max Rows", 10,
                new ConfigDescription("Server-enforced cap on grid rows per placement. [Range: 1 - 50]", new AcceptableValueRange<int>(1, 50)));
            GridPlacementMaxColumns = config("8 - Grid Placement (Cultivator)", "Max Columns", 10,
                new ConfigDescription("Server-enforced cap on grid columns per placement. [Range: 1 - 50]", new AcceptableValueRange<int>(1, 50)));
            GridPlacementMaxCellsPerConfirm = config("8 - Grid Placement (Cultivator)", "Max Cells Per Confirm", 64,
                new ConfigDescription("Server-enforced cap on total plants placed in one grid confirm. [Range: 1 - 400]", new AcceptableValueRange<int>(1, 400)));
            GridPlacementDefaultSpacing = config("8 - Grid Placement (Cultivator)", "Default Spacing", 1f,
                new ConfigDescription("Starting spacing (meters) between grid cells. Adjustable in-game with the spacing keys. [Range: 0.5 - 5]", new AcceptableValueRange<float>(0.5f, 5f)));

            GridModeToggleKey = config("8 - Grid Placement (Cultivator)", "Grid Mode Toggle Key", KeyCode.G,
                "Toggles grid placement mode while the Cultivator is equipped.", synchronizedSetting: false);
            GridRowsIncreaseKey = config("8 - Grid Placement (Cultivator)", "Grid Rows Increase Key", KeyCode.RightBracket,
                "Increases grid rows.", synchronizedSetting: false);
            GridRowsDecreaseKey = config("8 - Grid Placement (Cultivator)", "Grid Rows Decrease Key", KeyCode.LeftBracket,
                "Decreases grid rows.", synchronizedSetting: false);
            GridColumnsIncreaseKey = config("8 - Grid Placement (Cultivator)", "Grid Columns Increase Key", KeyCode.Equals,
                "Increases grid columns.", synchronizedSetting: false);
            GridColumnsDecreaseKey = config("8 - Grid Placement (Cultivator)", "Grid Columns Decrease Key", KeyCode.Minus,
                "Decreases grid columns.", synchronizedSetting: false);
            GridSpacingIncreaseKey = config("8 - Grid Placement (Cultivator)", "Grid Spacing Increase Key", KeyCode.Period,
                "Increases spacing between grid cells.", synchronizedSetting: false);
            GridSpacingDecreaseKey = config("8 - Grid Placement (Cultivator)", "Grid Spacing Decrease Key", KeyCode.Comma,
                "Decreases spacing between grid cells.", synchronizedSetting: false);
            GridConfirmKey = config("8 - Grid Placement (Cultivator)", "Grid Confirm Key", KeyCode.Mouse2,
                "Plants the whole grid at the current placement position.", synchronizedSetting: false);
            GridSeedSourceKey = config("8 - Grid Placement (Cultivator)", "Grid Seed Source Key", KeyCode.P,
                "Opens the picker for which inventory/container the grid draws seeds from.", synchronizedSetting: false);
            GridShowPreview = config("8 - Grid Placement (Cultivator)", "Show Grid Preview", true,
                "Shows a ghost of every grid cell while grid mode is on - green where the crop will plant, red where it is blocked.", synchronizedSetting: false);

            // ─────────────────────────────────────────────────────────
            // 9 - Debug
            // ─────────────────────────────────────────────────────────
            DebugLogging = config("9 - Debug", "Debug Logging", false,
                "Log every Plant status override to the BepInEx console.", false);

            // ─────────────────────────────────────────────────────────
            // 10 - Automation - Away Tending
            // ─────────────────────────────────────────────────────────
            AwayTendingEnabled = config("10 - Automation - Away Tending", "Away Tending Enabled", true,
                "Master switch for visiting Scarecrows nobody is near. Off means a Scarecrow only ticks while its zone is already loaded (a player nearby). On, the server periodically force-loads each Scarecrow's zone in turn, just long enough for one harvest/replant pass, then moves on.");
            AwayTendingRing = config("10 - Automation - Away Tending", "Ring", 1,
                new ConfigDescription("How many zones out from a Scarecrow to force-load (1 = 3x3 zones, 2 = 5x5). Hard-capped at 2 - wider is a guaranteed hitch on any hardware. [Range: 1 - 2]", new AcceptableValueRange<int>(1, 2)));
            AwayTendingDwellSeconds = config("10 - Automation - Away Tending", "Dwell Seconds", 30f,
                new ConfigDescription("How long to hold a Scarecrow's zone loaded once claimed - kept at least Scarecrow Tick Interval + 2s so at least one real tick fires. [Range: 5 - 60]", new AcceptableValueRange<float>(5f, 60f)));
            AwayTendingSettleTimeoutSeconds = config("10 - Automation - Away Tending", "Settle Timeout Seconds", 40f,
                new ConfigDescription("Max time to wait for a Scarecrow's zone to finish loading before skipping it for this rotation and retrying next time. [Range: 5 - 60]", new AcceptableValueRange<float>(5f, 60f)));
            AwayTendingScanIntervalSeconds = config("10 - Automation - Away Tending", "Scan Interval Seconds", 120f,
                new ConfigDescription("How often the server rescans the world for placed/removed Scarecrows. [Range: 10 - 600]", new AcceptableValueRange<float>(10f, 600f)));
            AwayTendingMinimumCycleSeconds = config("10 - Automation - Away Tending", "Minimum Cycle Seconds", 300f,
                new ConfigDescription("Floor on how often a full rotation of every Scarecrow repeats - paces the rotation so idle farms are not loaded/unloaded needlessly often. [Range: 10 - 3600]", new AcceptableValueRange<float>(10f, 3600f)));
            AwayTendingTimeFlows = config("10 - Automation - Away Tending", "Time Flows While Empty", true,
                "Vanilla freezes the world clock the moment the last player logs out, and a plant's age is measured against that clock - so nothing planted or tended on an empty server can EVER mature, no matter how long it sits (this is why away-tended crops stayed saplings). On, a dedicated server keeps the clock running while empty, so crops age, pickables respawn, and away tending has something to tend. Off restores the vanilla freeze.");
            AwayTendingMaxObjectsPerSite = config("10 - Automation - Away Tending", "Max Objects Per Site", 10000,
                new ConfigDescription(
                    "THE HARD GUARD. Before force-loading a Scarecrow's zones the keeper counts the objects in them (every ZDO in the ring, counted from the server's own table - nothing is instantiated to find out). Above this many, the visit is REFUSED and a warning is logged at most every 10 minutes: every visit would instantiate and destroy all of them, ~9 times an hour, and Unity does not give all of that memory back (a 39,000-object farm cost the Wonderland server ~1 GB per visit and an OOM kill a night). The site stays in the rotation and is re-checked every lap, so it resumes the moment the field is cleared ('letitgrow purge' in the console, standing at the farm, as an admin) or this cap is raised. A normal 3x3-zone site holds a few thousand objects. [Range: 500 - 50000]",
                    new AcceptableValueRange<int>(500, 50000)));
            AwayTendingIdleSkipLaps = config("10 - Automation - Away Tending", "Idle Site Skip Laps", 6,
                new ConfigDescription(
                    "A farm that can do nothing until a player intervenes - every mature crop held back by full Silos and replanting blocked (no room, no seeds, or the Silos full for that crop), or nothing planted and no seeds, or its Scarecrow switched off - is skipped for this many rotations before it is looked at again (6 laps is ~40 minutes at the default pacing). A player arriving at the farm cancels the skip on the next lap. Force-loading a site that has nothing to do is the one cost away tending can avoid entirely. 0 = never skip. [Range: 0 - 50]",
                    new AcceptableValueRange<int>(0, 50)));

            // ─────────────────────────────────────────────────────────
            // 11 - Visual Tuning (Local)
            // ─────────────────────────────────────────────────────────
            ScarecrowVisualYOffset = config("11 - Visual Tuning (Local)", "Scarecrow Visual Y Offset", -1f,
                new ConfigDescription(
                    "Nudges the Scarecrow's model up(+)/down(-) in meters, on top of its automatic ground-fit. Defaults to -1, which was measured in-game as sitting flush: the automatic fit lifts a model by its own lowest vertex, and the Scarecrow's lowest vertices are a buried post-tip rather than the point meant to meet the terrain, so it floated by almost exactly that much. Local/unsynced, and applies live (no relog needed) to the shared piece template, but only to pieces placed AFTER the change - anything already placed keeps its old position until removed and replaced. [Range: -2 - 2]",
                    new AcceptableValueRange<float>(-2f, 2f)),
                synchronizedSetting: false);
            FarmSiloVisualYOffset = config("11 - Visual Tuning (Local)", "Farm Silo Visual Y Offset", 0f,
                new ConfigDescription(
                    "Same idea as the Scarecrow's offset, for the Farm Silo. Sits correctly at 0 as of this version - only touch it if a future art update needs correcting. [Range: -2 - 2]",
                    new AcceptableValueRange<float>(-2f, 2f)),
                synchronizedSetting: false);
            ShowRadiusRing = config("11 - Visual Tuning (Local)", "Show Radius Ring", true,
                "Draw the outline of a Scarecrow's farm area on the ground (circle, square or rectangle) while its panel is open. Purely visual, purely local.",
                synchronizedSetting: false);

            // ─────────────────────────────────────────────────────────
            // 12 - Telemetry
            // ─────────────────────────────────────────────────────────
            TelemetryExport = config("12 - Telemetry", "Telemetry Export", true,
                "Write farming statistics for BarrkBOT to BepInEx/config/LetItGrow/barrkbot_farming.json once a minute (server-side only). See BARRKBOT_CONTRACT.md.");

            // ─────────────────────────────────────────────────────────
            // 13 - Nature Pickables
            // ─────────────────────────────────────────────────────────
            NaturePickablesEnabled = config("13 - Nature Pickables", "Plant Nature Pickables", true,
                "Adds the wild pickables listed below to the Cultivator as plantable pieces (berry bushes, mushrooms, thistle, dandelions, fiddleheads). They cost their own item to plant; what is placed is the VANILLA object, which then regrows on its own and is harvested by Scarecrows. Restart after changing.");
            NaturePickableList = config("13 - Nature Pickables", "Nature Pickable List", Farming.NaturePickables.DefaultList,
                "Comma-separated prefab names of wild pickables to make plantable. Only pickables that REGROW qualify - a one-shot pickable (stone, flint, ore) is skipped with a log line. Additions and removals apply live (a removed name leaves the Cultivator; ones already planted stay).");
            NaturePickableCost = config("13 - Nature Pickables", "Planting Cost", 1,
                new ConfigDescription("How many of the pickable's own item it costs to plant one (1 = one Raspberries plants a raspberry bush). Applies live. [Range: 1 - 10]", new AcceptableValueRange<int>(1, 10)));
            NaturePickableStartPicked = config("13 - Nature Pickables", "Start Bare", true,
                "A freshly planted pickable starts bare (already picked) and must regrow before its first harvest, the way a sapling has to grow. A bare bush shows the bush; a bare thistle, mushroom, dandelion or fiddlehead shows a sprout (see Sprout Scale). Off places it ready to pick the moment it is planted.");
            NaturePickableSproutScale = config("13 - Nature Pickables", "Sprout Scale", 0.5f,
                new ConfigDescription("How big a bare planted thistle/mushroom/dandelion/fiddlehead is drawn while it regrows, as a fraction of full size - vanilla hides these completely, which looks like nothing was planted. 1 = full size (but still unpickable until it regrows). [Range: 0.1 - 1]", new AcceptableValueRange<float>(0.1f, 1f)));
            NaturePickableCultivatedOnly = config("13 - Nature Pickables", "Cultivated Ground Only", true,
                "Planted pickables need cultivated ground like any crop. Off lets them go anywhere there is ground. Applies live to new placements.");
            RegrowInPlaceList = config("13 - Nature Pickables", "Regrow In Place List", Farming.NaturePickables.DefaultRegrowInPlace,
                "Comma-separated prefab names of GROWN one-time plants that stay and regrow after picking when YOU grew them from a sapling (vanilla destroys them). Defaults to Magecap and Jotun Puffs. Wild ones are never touched. Empty = off; ones already regrowing keep regrowing.");
            RegrowInPlaceMinutes = config("13 - Nature Pickables", "Regrow In Place Minutes", 240f,
                new ConfigDescription("Minutes a plant from the Regrow In Place List takes to regrow, before Growth Speed Multiplier divides it (240 = the same as a wild mushroom). [Range: 1 - 5000]",
                    new AcceptableValueRange<float>(1f, 5000f)));

            // ─────────────────────────────────────────────────────────
            // 14 - Window (Local)
            // ─────────────────────────────────────────────────────────
            ScarecrowWindowX = config("14 - Window (Local)", "Scarecrow Panel X", -1f,
                "Where the Scarecrow panel opens, in pixels from the left of the screen. Saved for you when you drag the panel by any empty part of it. -1 = the default spot. A spot off the screen is pulled back on.",
                synchronizedSetting: false);
            ScarecrowWindowY = config("14 - Window (Local)", "Scarecrow Panel Y", -1f,
                "Where the Scarecrow panel opens, in pixels from the top of the screen. Saved for you when you drag the panel. -1 = the default spot.",
                synchronizedSetting: false);

            PlantModdedPickables = config("13 - Nature Pickables", "Plant Modded Pickables", true,
                "Also makes plantable every regrowing wild plant ANOTHER MOD adds (its bushes, berries, mushrooms, herbs, flowers), found by itself when the world loads - no list editing. Only plants count: the item is a food, or the name says bush, berry, shrub, herb, flower, mushroom, plant, fern, fruit or similar. Vanilla's own are left to the Nature Pickable List. 'letitgrow pickables' in the console lists what was found. Applies live; the server's value wins.");
            NaturePickableExcludeList = config("13 - Nature Pickables", "Exclude List", "",
                "Comma-separated prefab names never to make plantable, even when the Nature Pickable List or Plant Modded Pickables would. For a modded pickable you do not want farmed. Takes it out of the Cultivator live; already planted ones stay as they are.");

            // 15 - Stump Regrowth (0.5.0) - see Farming/StumpRegrow.cs
            StumpRegrowEnabled = config("15 - Stump Regrowth", "Stump Regrowth Enabled", true,
                "A felled tree's stump grows back into the same tree after 'Stump Regrow Seconds' of real time (server-side; nobody has to be near). A stump someone chops away does not come back, and a falling or rolling log no longer breaks stumps while this is on. Off: vanilla stumps.");
            StumpRegrowSeconds = config("15 - Stump Regrowth", "Stump Regrow Seconds", 360f,
                new ConfigDescription("Real seconds from felling until the stump is a tree again. Counts while the server is empty or down. Not changed by the Growth Speed Multiplier. [Range: 30 - 604800]",
                    new AcceptableValueRange<float>(30f, 604800f)));

            if (configFromBefore040)
            {
                Farming.NaturePickables.UpgradeSavedList();
            }
        }
    }
}
