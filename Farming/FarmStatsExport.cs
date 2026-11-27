using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using UnityEngine;

namespace LetItGrow.Farming
{
    // BarrkBOT farming export - v4 of the export contract
    // (WindowsDEV/Discord-BarrkBOT/docs/MOD_EXPORT_CONTRACT.md; see this repo's
    // BARRKBOT_CONTRACT.md for the field meanings). BarrkBOT reads JSON off the server filesystem
    // on a 60s sweep and nothing else, so this writes
    // BepInEx/config/LetItGrow/barrkbot_farming.json once a minute, temp-then-rename so a sweep
    // never reads a half-written file. Server-only: the automation is server-authoritative, so the
    // server is the one machine on which these counters are complete.
    //
    // Totals are since session start, the ShadowsOfMidgard precedent: parsing our own previous
    // output back in is how a parse defect corrupts history silently forever. BarrkBOT sweeps far
    // more often than the server restarts and keeps its own history.
    public static class FarmStatsExport
    {
        private const int WriteSeconds = 60;
        private const int SchemaVersion = 4;

        private class FarmRow
        {
            public Vector3 Position;
            public string CropDisplayName;   // null = no crop assigned (explicitly, per contract)
            public bool Enabled;
            public float Radius;             // farthest reach of the area (a circle's radius, a box's corner)
            public string AreaShape = "circle";
            public string AreaText;
            public int SilosLinked;
            public int SilosInRange;
            public int SeedStock;
            public int ProduceStock;
            public bool SiloFull;
            public int CropsWaitingOnSilo;
            public int PlantableSpots;
            public int SeedRatio;
            public long Harvested;
            public long Planted;
            public long SeedPlants;
            public long Swept;
            public DateTime LastReportedAtUtc;     // default = this Scarecrow has not ticked this session

            // 0.2.8 - the fields BarrkBOT needs to see a farm going wrong BEFORE it reaches the
            // state that took the Wonderland server down (39k stacked crops on one farm).
            public int CropsStanding;              // standing (mature or regrowing) crops tracked in range
            public int PlantsGrowing;              // saplings in range still growing
            public string ReplantNote;             // why replanting is paused, null while planting
            public string HarvestNote;             // why harvest is held, null while picking freely
            public string AwayTendingNote;         // the keeper's last verdict on this site
            public int ObjectsInZones = -1;        // every ZDO in the ring the keeper would load; -1 = never counted
            public int IdleLapsLeft;               // rotations the keeper will still skip this site
            public DateTime AwayTendingCheckedAtUtc; // default = the keeper has not looked at it this session
        }

        private static readonly Dictionary<ZDOID, FarmRow> Rows = new Dictionary<ZDOID, FarmRow>();
        private static DateTime _sessionStartedUtc;
        private static Coroutine _loop;

        public static void Start()
        {
            Stop();
            Rows.Clear();
            _sessionStartedUtc = DateTime.UtcNow;
            if (Plugin.Instance != null)
            {
                _loop = Plugin.Instance.StartCoroutine(WriteLoop());
            }
        }

        public static void Stop()
        {
            if (_loop != null && Plugin.Instance != null)
            {
                Plugin.Instance.StopCoroutine(_loop);
            }
            _loop = null;
        }

        private static FarmRow RowFor(ScarecrowController scarecrow)
        {
            ZNetView view = scarecrow.GetComponent<ZNetView>();
            if (view == null || !view.IsValid())
            {
                return null;
            }
            return RowFor(view.GetZDO().m_uid);
        }

        private static FarmRow RowFor(ZDOID id)
        {
            if (!Rows.TryGetValue(id, out FarmRow row))
            {
                Rows[id] = row = new FarmRow();
            }
            return row;
        }

        // The keeper's side of the row, written whether or not the Scarecrow ever ticks - a site
        // the object cap refuses NEVER ticks, and that is exactly the site BarrkBOT most needs to
        // hear about. A row created this way carries the crop and switch straight off the ZDO
        // (both are stored on it) and null for reported_at until a real tick fills the rest in.
        public static void ReportSite(ZDOID id, Vector3 pos, string note, int objectsInZones, int idleLapsLeft)
        {
            try
            {
                FarmRow row = RowFor(id);
                if (row.LastReportedAtUtc == default)
                {
                    row.Position = pos;
                    ZDO zdo = ZDOMan.instance?.GetZDO(id);
                    if (zdo != null)
                    {
                        row.Enabled = zdo.GetBool("lig_enabled", true);
                        FarmArea area = ScarecrowController.AreaFromZdo(zdo, pos);
                        row.Radius = area.OuterRadius;
                        row.AreaShape = area.ShapeName;
                        row.AreaText = area.Describe();
                        row.SilosLinked = SiloLinks.For(zdo).Count;
                        row.SeedRatio = zdo.GetInt("lig_seedRatio", 0);
                        row.CropDisplayName = CropRegistry.FindByPiecePrefabName(zdo.GetString("lig_crop", ""))?.SeedDisplayName;
                    }
                }
                row.AwayTendingNote = note;
                if (objectsInZones >= 0)
                {
                    row.ObjectsInZones = objectsInZones;
                }
                row.IdleLapsLeft = idleLapsLeft;
                row.AwayTendingCheckedAtUtc = DateTime.UtcNow;
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning($"LetItGrow: recording a keeper visit for the farming export failed (non-fatal). {ex}");
            }
        }

        // Called from the Scarecrow's own server-side tick, so the snapshot fields are at most one
        // tick old when the writer fires.
        public static void ReportFarm(ScarecrowController scarecrow, List<FarmSilo> silos, int plantableSpots)
        {
            FarmRow row = RowFor(scarecrow);
            if (row == null)
            {
                return;
            }

            row.Position = scarecrow.transform.position;
            row.Enabled = scarecrow.IsEnabled();
            FarmArea farmArea = scarecrow.GetArea();
            row.Radius = farmArea.OuterRadius;
            row.AreaShape = farmArea.ShapeName;
            row.AreaText = farmArea.Describe();
            row.SilosLinked = scarecrow.GetSiloLinks().Count;
            row.SilosInRange = silos.Count;
            row.PlantableSpots = plantableSpots;
            row.CropsWaitingOnSilo = scarecrow.CropsWaitingOnSilo;
            row.SiloFull = row.CropsWaitingOnSilo > 0;
            row.SeedRatio = scarecrow.GetSeedRatio();
            row.CropsStanding = scarecrow.StandingCropCount;
            row.PlantsGrowing = scarecrow.GrowingPlantCount;
            row.ReplantNote = scarecrow.ReplantNote;
            row.HarvestNote = scarecrow.HarvestNote;
            row.LastReportedAtUtc = DateTime.UtcNow;

            CropInfo crop = CropRegistry.FindByPiecePrefabName(scarecrow.GetCropPrefabName());
            row.CropDisplayName = crop?.SeedDisplayName;
            row.SeedStock = crop != null ? ScarecrowController.CountInSilos(silos, crop.SeedItemName) : 0;
            row.ProduceStock = crop?.HarvestItemName != null
                ? ScarecrowController.CountInSilos(silos, crop.HarvestItemName)
                : 0;
        }

        public static void CountHarvest(ScarecrowController scarecrow, int amount)
        {
            FarmRow row = RowFor(scarecrow);
            if (row != null)
            {
                row.Harvested += amount;
            }
        }

        public static void CountPlant(ScarecrowController scarecrow, int amount, int seedPlants)
        {
            FarmRow row = RowFor(scarecrow);
            if (row != null)
            {
                row.Planted += amount;
                row.SeedPlants += seedPlants;
            }
        }

        public static void CountSweep(ScarecrowController scarecrow, int amount)
        {
            FarmRow row = RowFor(scarecrow);
            if (row != null)
            {
                row.Swept += amount;
            }
        }

        private static IEnumerator WriteLoop()
        {
            while (true)
            {
                yield return new WaitForSeconds(WriteSeconds);
                try
                {
                    if (ConfigManager.TelemetryExport.Value
                        && ZNet.instance != null && ZNet.instance.IsServer())
                    {
                        WriteFile();
                    }
                }
                catch (Exception ex)
                {
                    Plugin.Log.LogWarning($"LetItGrow: barrkbot farming export failed, will retry in {WriteSeconds}s. {ex}");
                }
            }
        }

        private static void WriteFile()
        {
            string dir = Path.Combine(BepInEx.Paths.ConfigPath, "LetItGrow");
            Directory.CreateDirectory(dir);
            string path = Path.Combine(dir, "barrkbot_farming.json");
            string tmp = path + ".tmp";

            File.WriteAllText(tmp, BuildJson());
            if (File.Exists(path))
            {
                File.Replace(tmp, path, null);
            }
            else
            {
                File.Move(tmp, path);
            }
        }

        private static string Iso(DateTime utc) =>
            utc.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);

        private static string Num(long v) => v.ToString(CultureInfo.InvariantCulture);
        private static string Num(int v) => v.ToString(CultureInfo.InvariantCulture);
        private static string Num(float v) => v.ToString("0.###", CultureInfo.InvariantCulture);

        private static string Str(string s)
        {
            if (s == null)
            {
                return "null";
            }
            StringBuilder sb = new StringBuilder("\"");
            foreach (char c in s)
            {
                if (c == '"' || c == '\\')
                {
                    sb.Append('\\').Append(c);
                }
                else if (c < ' ')
                {
                    sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                }
                else
                {
                    sb.Append(c);
                }
            }
            return sb.Append('"').ToString();
        }

        private static string BuildJson()
        {
            StringBuilder sb = new StringBuilder(4096);
            sb.Append("{\n");
            sb.Append("  \"schema_version\": ").Append(Num(SchemaVersion)).Append(",\n");
            sb.Append("  \"part\": 1,\n  \"part_of\": 1,\n");
            sb.Append("  \"generated_at\": ").Append(Str(Iso(DateTime.UtcNow))).Append(",\n");
            sb.Append("  \"source\": ").Append(Str($"Let It Grow {Plugin.PluginVersion}")).Append(",\n");
            sb.Append("  \"intervals\": { \"write_seconds\": ").Append(Num(WriteSeconds)).Append(" },\n");
            sb.Append("  \"session_started_at\": ").Append(Str(Iso(_sessionStartedUtc))).Append(",\n");
            sb.Append("  \"counter_notes\": ")
              .Append(Str("All *_since_session counters reset when the server restarts. A farm row exists once its Scarecrow has ticked this session OR once the away-tending keeper has evaluated the site (reported_at is null in the second case until a tick fills the row in); an empty farms map means nothing has run yet, never that no farms exist. crops_harvested counts picked plants, not items - one harvest can yield several items, which items_swept_to_silo counts."))
              .Append(",\n");
            sb.Append("  \"away_tending_notes\": ")
              .Append(Str("crops_standing is a point-in-time count of mature or regrowing crops inside the Scarecrow's area (circle, square or rectangle - see area_shape); a healthy farm holds at most one per planting cell, so a value far above plantable_spots_open + plants_growing means crops are stacked. objects_in_zones is everything (not just crops) in the 3x3 zones the keeper force-loads to tend the farm headless; above objects_cap the keeper REFUSES to load it (away_tending_note says so) and the farm is not tended until an admin clears it ('letitgrow purge') or raises the cap. idle_laps_left > 0 means the keeper is deliberately skipping a farm that can do nothing until a player intervenes. replant_note / harvest_note are null while the farm is planting / picking freely."))
              .Append(",\n");

            List<KeyValuePair<ZDOID, FarmRow>> rows = Rows.ToList();
            sb.Append("  \"totals\": {\n");
            sb.Append("    \"farms_reporting\": ").Append(Num(rows.Count)).Append(",\n");
            sb.Append("    \"crops_harvested\": ").Append(Num(rows.Sum(r => r.Value.Harvested))).Append(",\n");
            sb.Append("    \"crops_planted\": ").Append(Num(rows.Sum(r => r.Value.Planted))).Append(",\n");
            sb.Append("    \"items_swept_to_silo\": ").Append(Num(rows.Sum(r => r.Value.Swept))).Append("\n");
            sb.Append("  },\n");

            sb.Append("  \"farms\": {");
            bool first = true;
            foreach (KeyValuePair<ZDOID, FarmRow> pair in rows)
            {
                FarmRow r = pair.Value;
                // The key is the subject; members talk about farms by where they are.
                string key = string.Format(CultureInfo.InvariantCulture,
                    "Farm at ({0:0}, {1:0})", r.Position.x, r.Position.z);
                sb.Append(first ? "\n" : ",\n");
                first = false;
                sb.Append("    ").Append(Str(key)).Append(": {\n");
                sb.Append("      \"crop\": ").Append(Str(r.CropDisplayName)).Append(",\n");
                sb.Append("      \"automation_enabled\": ").Append(r.Enabled ? "true" : "false").Append(",\n");
                sb.Append("      \"radius_meters\": ").Append(Num(r.Radius)).Append(",\n");
                sb.Append("      \"area_shape\": ").Append(Str(r.AreaShape)).Append(",\n");
                sb.Append("      \"area\": ").Append(Str(r.AreaText)).Append(",\n");
                sb.Append("      \"silos_in_range\": ").Append(Num(r.SilosInRange)).Append(",\n");
                sb.Append("      \"silos_linked\": ").Append(Num(r.SilosLinked)).Append(",\n");
                sb.Append("      \"seed_stock\": ").Append(Num(r.SeedStock)).Append(",\n");
                sb.Append("      \"produce_stock\": ").Append(Num(r.ProduceStock)).Append(",\n");
                sb.Append("      \"silo_full\": ").Append(r.SiloFull ? "true" : "false").Append(",\n");
                sb.Append("      \"crops_waiting_on_silo\": ").Append(Num(r.CropsWaitingOnSilo)).Append(",\n");
                sb.Append("      \"plantable_spots_open\": ").Append(Num(r.PlantableSpots)).Append(",\n");
                sb.Append("      \"seed_ratio\": ").Append(Num(r.SeedRatio)).Append(",\n");
                sb.Append("      \"crops_harvested_since_session\": ").Append(Num(r.Harvested)).Append(",\n");
                sb.Append("      \"crops_planted_since_session\": ").Append(Num(r.Planted)).Append(",\n");
                sb.Append("      \"seed_plants_since_session\": ").Append(Num(r.SeedPlants)).Append(",\n");
                sb.Append("      \"items_swept_to_silo_since_session\": ").Append(Num(r.Swept)).Append(",\n");
                sb.Append("      \"crops_standing\": ").Append(Num(r.CropsStanding)).Append(",\n");
                sb.Append("      \"plants_growing\": ").Append(Num(r.PlantsGrowing)).Append(",\n");
                sb.Append("      \"replant_note\": ").Append(Str(r.ReplantNote)).Append(",\n");
                sb.Append("      \"harvest_note\": ").Append(Str(r.HarvestNote)).Append(",\n");
                sb.Append("      \"away_tending_note\": ").Append(Str(r.AwayTendingNote)).Append(",\n");
                sb.Append("      \"objects_in_zones\": ").Append(r.ObjectsInZones >= 0 ? Num(r.ObjectsInZones) : "null").Append(",\n");
                sb.Append("      \"objects_cap\": ").Append(Num(ConfigManager.AwayTendingMaxObjectsPerSite.Value)).Append(",\n");
                sb.Append("      \"idle_laps_left\": ").Append(Num(r.IdleLapsLeft)).Append(",\n");
                sb.Append("      \"away_tending_checked_at\": ").Append(r.AwayTendingCheckedAtUtc == default ? "null" : Str(Iso(r.AwayTendingCheckedAtUtc))).Append(",\n");
                sb.Append("      \"reported_at\": ").Append(r.LastReportedAtUtc == default ? "null" : Str(Iso(r.LastReportedAtUtc))).Append("\n");
                sb.Append("    }");
            }
            sb.Append(first ? "}\n" : "\n  }\n");
            sb.Append("}\n");
            return sb.ToString();
        }
    }
}
