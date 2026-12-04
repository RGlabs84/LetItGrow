using System;
using System.Collections.Generic;
using System.Linq;
using Splatform;
using UnityEngine;

namespace LetItGrow.Farming
{
    // The automation core. Ticks on its own ZDO owner, harvests mature crops in its radius, and
    // replants empty cultivated spots from its linked Farm Silo's seed stock.
    //
    // Harvest bypasses Player entirely (Pickable.RPC_Pick is called directly - it's now public via
    // Publicize and never touches its caller beyond the two args), and replant resolves ANY
    // connected player's instance rather than Player.m_localPlayer, because a true dedicated server
    // has no "local" player even with people connected - m_localPlayer is a client-only concept.
    // Replanting still needs some Player instance to call PlacePiece on, so it pauses (not crashes)
    // on a completely empty server and resumes the moment anyone logs in; harvesting is unaffected.
    public class ScarecrowController : MonoBehaviour, Interactable, Hoverable
    {
        private const string CropKey = "lig_crop";
        private const string SeedsPerPlantKey = "lig_seedsPerPlant";
        private const string MinReserveKey = "lig_minReserve";
        private const string EnabledKey = "lig_enabled";
        // lig_radius keeps its old name and meaning: a circle's radius, and since 0.3.0 also a box's
        // HALF-width. Renaming it would turn every Scarecrow placed before shapes into a default-radius
        // farm. The three shape keys are absent on those Scarecrows, and absent reads as Circle.
        internal const string RadiusKey = "lig_radius";
        internal const string ShapeKey = "lig_shape";
        internal const string HalfZKey = "lig_halfZ";
        internal const string YawKey = "lig_yaw";
        private const string SeedRatioKey = "lig_seedRatio";
        private const string RatioCounterKey = "lig_ratioCounter";
        // Server-written, client-read: 1 while mature crops are being left standing because no
        // Silo in range has room for their yield. Hover text and the panel show it without the
        // client needing the server's tracked-pickable list.
        private const string SiloFullKey = "lig_siloFull";

        // Floor on the clearance between a plant's grow sphere and the next plant's collider. A
        // neighbour is only "in the way" if its COLLIDER intrudes into this plant's grow radius, so
        // the minimum legal spacing is growRadius + that collider's radius - NOT growRadius * 2. The
        // REAL margin is measured off the crop prefab's own colliders (GetColliderExtent below); this
        // constant only floors it. The original version used 0.4 as the whole margin, assuming every
        // sapling collider is smaller than that - crops whose collider is bigger were planted in a
        // grid where every plant's collider sat inside its neighbours' grow spheres, all of them went
        // Status.NoSpace, and m_destroyIfCantGrow silently deleted them at grow time. That was one of
        // the ways seeds burned with nothing to show for it.
        private const float SpacingMargin = 0.4f;

        // Slack added on top of the measured collider extent, so physics jitter at the boundary
        // doesn't flip a legal grid cell into a blocking one.
        private const float SpacingSlack = 0.15f;

        private ZNetView _nview;
        private readonly List<Pickable> _trackedPickables = new List<Pickable>();
        // Square/rectangle only: crops the sweep found just OUTSIDE the line. Never harvested - they are
        // not this farm's - but they still occupy their spot, so the edge cells beside them are not
        // planted on top of them (a field turned 5 degrees, or two rectangles side by side).
        private readonly List<Pickable> _edgePickables = new List<Pickable>();
        private readonly List<Plant> _trackedPlants = new List<Plant>();
        private readonly List<Vector3> _trackedEmptySlots = new List<Vector3>();
        // Planted wild pickables in range, by ZDO - a bare one has no collider to find.
        private readonly List<ZDO> _plantedWild = new List<ZDO>();
        private float _rescanAt;
        // True once a scan has actually completed on this instance. Until then the tracked lists
        // are empty because nothing has been LOOKED AT, not because the field is empty - and the
        // keeper must not read that as an idle farm (see RecordTickOutcome).
        private bool _hasScanned;

        // Scan-time dedupe. The physics sweep returns one hit per COLLIDER, and a mature crop has
        // several; List.Contains on the tracked list made the sweep O(n^2) - 39,000 standing
        // mushrooms on one Wonderland farm meant ~1.5 billion comparisons per rescan.
        private readonly HashSet<Pickable> _seenPickables = new HashSet<Pickable>();
        private readonly HashSet<Plant> _seenPlants = new HashSet<Plant>();

        // Where the standing crops are, bucketed on a horizontal grid one exclusion radius wide, so
        // asking "is a mature crop standing in this cell" costs a 3x3 bucket lookup per cell instead
        // of a pass over every tracked pickable. See IsUnderStandingCrop for why this exists at all.
        private readonly Dictionary<long, List<Vector3>> _cropOccupancy = new Dictionary<long, List<Vector3>>();
        private float _occupancyBucket = 1f;

        // Vanilla's own "is there room for a plant here" layer set, copied from Plant.HaveGrowSpace
        // (assembly_valheim: Plant.m_spaceMask). Using an UNMASKED Physics.CheckSphere here - which is
        // what this did originally - tests against every collider in the scene INCLUDING THE TERRAIN
        // ITSELF. Since each candidate spot is placed exactly on the terrain surface by design, the
        // terrain collider was hit every single time, every candidate was rejected, and the Scarecrow
        // silently reported "no empty cultivated ground" forever while standing in the middle of an
        // empty field. That was the real reason nothing was ever planted.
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

        // Mirrors Plant.HaveGrowSpace exactly, including its one non-obvious rule: a collider with no
        // Plant component blocks outright, but a plant that is NOT healthy (withered/dead) does not -
        // so the Scarecrow will correctly replant over a dead crop rather than treating it as occupied.
        private static bool HasGrowSpace(Vector3 position, float growRadius)
        {
            int count = Physics.OverlapSphereNonAlloc(position, growRadius, SpaceHits, SpaceMask);
            for (int i = 0; i < count; i++)
            {
                Plant plant = SpaceHits[i].GetComponent<Plant>();
                if (plant == null || plant.GetStatus() == Plant.Status.Healthy)
                {
                    return false;
                }
            }
            return true;
        }

        // The crop's own configured grow radius - carrots, turnips and trees differ, so a single
        // hardcoded spacing would either overcrowd one or waste half the field on another.
        private float GetCropGrowRadius(GameObject cropPrefab)
        {
            Plant plant = cropPrefab != null ? cropPrefab.GetComponent<Plant>() : null;
            return plant != null ? Mathf.Max(0.1f, plant.m_growRadius) : 1f;
        }

        // How far the crop's own colliders reach horizontally from its root. This is the half of the
        // spacing equation the old fixed margin guessed at: a neighbour blocks when its collider
        // enters this plant's grow sphere, so legal spacing = growRadius + the NEIGHBOUR's collider
        // extent. Measured from the prefab's collider shapes directly (no instantiation needed);
        // MeshColliders have no cheap prefab-space bounds, so they fall back to a conservative 0.5m.
        private static readonly Dictionary<string, float> ColliderExtentCache = new Dictionary<string, float>();

        internal static float GetColliderExtent(GameObject prefab)
        {
            if (prefab == null)
            {
                return SpacingMargin;
            }
            if (ColliderExtentCache.TryGetValue(prefab.name, out float cached))
            {
                return cached;
            }

            float extent = 0f;
            foreach (Collider collider in prefab.GetComponentsInChildren<Collider>(true))
            {
                Vector3 scale = collider.transform.lossyScale;
                float horizontalScale = Mathf.Max(Mathf.Abs(scale.x), Mathf.Abs(scale.z), 0.01f);
                float local;
                switch (collider)
                {
                    case SphereCollider sphere:
                        local = new Vector2(sphere.center.x, sphere.center.z).magnitude + sphere.radius;
                        break;
                    case CapsuleCollider capsule:
                        local = new Vector2(capsule.center.x, capsule.center.z).magnitude + capsule.radius;
                        break;
                    case BoxCollider box:
                        local = new Vector2(box.center.x, box.center.z).magnitude
                                + new Vector2(box.size.x, box.size.z).magnitude * 0.5f;
                        break;
                    default:
                        local = 0.5f;
                        break;
                }
                extent = Mathf.Max(extent, local * horizontalScale);
            }

            extent = Mathf.Clamp(extent, 0.05f, 2f);
            ColliderExtentCache[prefab.name] = extent;
            return extent;
        }

        // Grid spacing that keeps BOTH directions of the vanilla space rule satisfied: our grow
        // sphere clear of the neighbour's collider, and the neighbour's grow sphere clear of ours.
        private static float GetSpacing(float growRadius, float colliderExtent) =>
            growRadius + Mathf.Max(SpacingMargin, colliderExtent + SpacingSlack);

        // The inverse of HasGrowSpace: would a plant placed HERE push an existing healthy plant into
        // Status.NoSpace? Vanilla evaluates each plant's own grow sphere against everyone else's
        // colliders, so a spot can pass HasGrowSpace (nothing inside OUR sphere) while our collider
        // lands inside a NEIGHBOUR's sphere - the neighbour then withers and m_destroyIfCantGrow
        // deletes it. Both plants must clear each other for either to survive.
        private static bool WouldCrowdNeighbor(Vector3 position, float ourColliderExtent)
        {
            // 4m covers the largest vanilla m_growRadius (trees) with room to spare.
            int count = Physics.OverlapSphereNonAlloc(position, 4f + ourColliderExtent, SpaceHits, SpaceMask);
            for (int i = 0; i < count; i++)
            {
                Plant plant = SpaceHits[i].GetComponentInParent<Plant>();
                if (plant != null && plant.GetStatus() == Plant.Status.Healthy
                    && Vector3.Distance(position, plant.transform.position) < plant.m_growRadius + ourColliderExtent)
                {
                    return true;
                }
            }
            return false;
        }

        // THE STACKING HOLE (0.2.8). HasGrowSpace and WouldCrowdNeighbor test vanilla's
        // Plant.m_spaceMask - Default, static_solid, Default_small, piece, piece_nonsolid - and a
        // MATURE crop is not necessarily on any of those layers. A grown Jotun Puff or Magecap
        // (Pickable_Mushroom_*) carries its collider on the "item" layer (vanilla's scythe finds
        // crops through "piece, piece_nonsolid, item"), so to HasGrowSpace a cell with a fully
        // grown mushroom standing in it is EMPTY. The sapling planted there blocks the cell (it is a
        // piece) right up until it grows, at which point the cell reads empty again and gets
        // another sapling. With harvest dead (0.2.5 and earlier on 1.0 servers) or the Silos full
        // (harvest held, replant not - fixed alongside this in ReplantPass), that loop ran
        // unbounded: one Wonderland farm reached 39,354 standing mushrooms in a 40 m radius that
        // holds ~5,000 cells, and force-loading it for away tending cost ~1 GB of RSS per visit.
        //
        // So a standing crop the scan tracked is occupancy in its own right, whatever layer its
        // collider is on. The exclusion radius is the assigned crop's OWN grow radius - exactly the
        // sphere vanilla would test if the mature crop were on a blocking layer - which is always
        // smaller than the grid spacing (spacing = growRadius + margin), so a crop standing in the
        // NEXT cell over never blocks this one. Only a crop standing in (or hand-planted within a
        // grow radius of) the cell itself does.
        private static long OccupancyKey(int x, int z) => ((long)x << 32) ^ (uint)z;

        private void BuildCropOccupancy(float exclusionRadius)
        {
            _cropOccupancy.Clear();
            _occupancyBucket = Mathf.Max(0.25f, exclusionRadius);
            AddOccupancy(_trackedPickables);
            AddOccupancy(_edgePickables);
        }

        private void AddOccupancy(List<Pickable> pickables)
        {
            foreach (Pickable pickable in pickables)
            {
                if (pickable == null)
                {
                    continue;
                }
                Vector3 pos = pickable.transform.position;
                long key = OccupancyKey(Mathf.FloorToInt(pos.x / _occupancyBucket), Mathf.FloorToInt(pos.z / _occupancyBucket));
                if (!_cropOccupancy.TryGetValue(key, out List<Vector3> bucket))
                {
                    _cropOccupancy[key] = bucket = new List<Vector3>();
                }
                bucket.Add(pos);
            }
        }

        private bool IsUnderStandingCrop(Vector3 cell, float exclusionRadius)
        {
            if (_cropOccupancy.Count == 0)
            {
                return false;
            }
            float sq = exclusionRadius * exclusionRadius;
            int cx = Mathf.FloorToInt(cell.x / _occupancyBucket);
            int cz = Mathf.FloorToInt(cell.z / _occupancyBucket);
            for (int dx = -1; dx <= 1; dx++)
            {
                for (int dz = -1; dz <= 1; dz++)
                {
                    if (!_cropOccupancy.TryGetValue(OccupancyKey(cx + dx, cz + dz), out List<Vector3> bucket))
                    {
                        continue;
                    }
                    for (int i = 0; i < bucket.Count; i++)
                    {
                        // Horizontal, like every other spacing test here: the grid is flat, the
                        // ground is not.
                        float ddx = bucket[i].x - cell.x;
                        float ddz = bucket[i].z - cell.z;
                        if (ddx * ddx + ddz * ddz < sq)
                        {
                            return true;
                        }
                    }
                }
            }
            return false;
        }

        // Repairs a vanilla race that breaks terrain data in force-loaded zones, then reports
        // whether the scan area's terrain is trustworthy. TerrainComp.Awake looks up its Heightmap
        // ONCE; if the heightmap hasn't spawned yet (routine when away-tending force-loads a zone)
        // it logs "could not find hmap" and returns BEFORE Initialize() - and nothing ever retries,
        // so the compiler holds the zone's cultivation/level data unapplied for the whole visit and
        // IsCultivated() reads bare terrain. The repair is exactly what its Awake would have done
        // had the heightmap existed: find it (it does by now, or IsAreaReady would have failed),
        // initialize, load. A zone with NO compiler is genuinely untouched ground, not broken.
        private static bool RepairAndCheckTerrain(Vector3 center, float radius)
        {
            // FindObjectsOfType, NOT TerrainComp.s_instances: a compiler that hit the race isn't IN
            // s_instances - its Awake returned before the s_instances.Add line - which is exactly
            // why the first version of this repair scanned right past every broken compiler and the
            // farm kept reading 933/933 "not cultivated" on the live server.
            bool ready = true;
            foreach (TerrainComp comp in UnityEngine.Object.FindObjectsByType<TerrainComp>(FindObjectsSortMode.None))
            {
                if (comp == null
                    || Vector3.Distance(comp.transform.position, center) > radius + 64f)
                {
                    continue;
                }

                if (!comp.m_initialized)
                {
                    Heightmap hmap = Heightmap.FindHeightmap(comp.transform.position);
                    if (hmap != null)
                    {
                        RepairTerrainComp(comp, hmap);
                    }
                }

                ready &= comp.m_initialized;
            }
            return ready;
        }

        // The vanilla Awake body, re-run by hand for a compiler whose first wake returned early.
        //
        // This used to be a plain `comp.Awake()`, and that was a live-server bug: Awake is a Harmony
        // patch target, so calling it re-runs every OTHER mod's Awake prefixes and postfixes too.
        // HearthBelow's postfix registers an RPC on the compiler's ZNetView, and it already ran once
        // on the first (early-returned) wake - the second registration throws
        // "ArgumentException: An item with the same key has already been added" out of
        // ZNetView.Register, which aborted the whole Scarecrow tick (observed 2,970 times in one
        // day on the Wonderland server: a lost tick per raced compiler, per visit). Doing the
        // steps ourselves runs exactly the vanilla work, nothing anyone else hooked.
        //
        // Steps mirror TerrainComp.Awake after the null-heightmap early return, minus one: vanilla
        // now leaves any OTHER compiler already covering the zone alone until the arriving
        // compiler's own Start, where it is settled by comparing operation counts (see
        // TerrainCompDoubleGuard), not destroyed straight out of Awake. From a repair path we
        // refuse to destroy anything either way - if a healthy compiler already stands here, this
        // one is a duplicate and stays inert (it holds nothing the world needs; vanilla will
        // reconcile the pair the next time a player loads the zone, its own way).
        private static void RepairTerrainComp(TerrainComp comp, Heightmap hmap)
        {
            TerrainComp existing = TerrainComp.FindTerrainCompiler(comp.transform.position);
            if (existing != null && existing != comp)
            {
                Plugin.Log.LogWarning(
                    $"LetItGrow: a terrain compiler at {comp.transform.position} woke before its heightmap, but another compiler already covers that zone - leaving this duplicate inert rather than destroying either.");
                return;
            }

            if (comp.m_nview == null)
            {
                comp.m_nview = comp.GetComponent<ZNetView>();
            }
            comp.m_hmap = hmap;

            if (!TerrainComp.s_instances.Contains(comp))
            {
                TerrainComp.s_instances.Add(comp);
            }

            // The first wake returned before this registration, so it is normally absent - but
            // never assume: ZNetView.Register throws on a duplicate key, and that exact throw is
            // what this method exists to avoid.
            if (comp.m_nview != null
                && !comp.m_nview.m_functions.ContainsKey("ApplyOperation".GetStableHashCode()))
            {
                comp.m_nview.Register<ZPackage>("ApplyOperation", comp.RPC_ApplyOperation);
            }

            comp.Initialize();
            comp.CheckLoad();

            Plugin.Log.LogInfo(
                $"LetItGrow: repaired a terrain compiler at {comp.transform.position} that woke before its heightmap (vanilla force-load race).");
        }

        // Vanilla Plant.HaveRoof's mask - anything on these layers straight up means Status.NoSun,
        // and NoSun at grow time is another silent m_destroyIfCantGrow deletion.
        private static int _roofMask;

        private static int RoofMask
        {
            get
            {
                if (_roofMask == 0)
                {
                    _roofMask = LayerMask.GetMask("Default", "static_solid", "piece");
                }
                return _roofMask;
            }
        }

        // Loaded Scarecrows, for the Silo side of the link panel and for SiloLinks' reservation index
        // (on a client the only Scarecrows it can know about; on the server, the ones the last
        // registry scan may not have caught yet).
        public static readonly HashSet<ScarecrowController> Instances = new HashSet<ScarecrowController>();

        private void Awake()
        {
            Instances.Add(this);
        }

        private void OnDestroy()
        {
            Instances.Remove(this);
        }

        public ZDO GetZdo() => _nview != null && _nview.IsValid() ? _nview.GetZDO() : null;

        private void Start()
        {
            _nview = GetComponent<ZNetView>();
            if (_nview == null || !_nview.IsValid())
            {
                return;
            }

            float interval = ConfigManager.ScarecrowTickInterval.Value;
            InvokeRepeating(nameof(Tick), interval, interval);
        }

        private void Tick()
        {
            try
            {
                if (!ConfigManager.EnableAutomation.Value || _nview == null || !_nview.IsValid())
                {
                    return;
                }

                // SERVER-AUTHORITATIVE, the AwayFromHome model. Only the machine that IsServer()
                // runs automation - a dedicated server, or the hosting player in a local game.
                // Clients never tick; they only render the UI and send setting changes through
                // ScarecrowSettingsRpc, where the server validates them (see that class). This
                // replaced the old whoever-owns-the-ZDO-ticks scheme, which moved the automation
                // (and its physics-scan results) onto arbitrary player machines and made behavior
                // depend on who happened to be standing nearby.
                if (ZNet.instance == null || !ZNet.instance.IsServer())
                {
                    return;
                }

                if (!_nview.IsOwner())
                {
                    // The server can always claim; a persistent ZDO otherwise stays owned by
                    // whichever peer last touched it, even after they disconnect.
                    _nview.ClaimOwnership();
                    return;
                }

                if (!IsEnabled())
                {
                    // Off is idle by definition - the keeper has no reason to keep loading it.
                    RecordTickOutcome(true, "this Scarecrow is switched off");
                    return;
                }

                if (Time.time >= _rescanAt && Rescan())
                {
                    _rescanAt = Time.time + ConfigManager.ScarecrowRescanInterval.Value;
                }

                List<FarmSilo> silos = GetSilosInRange();
                int grown = GrowthPass();
                int harvested = HarvestPass(silos);
                int swept = SweepLooseDrops(silos);
                int planted = ReplantPass(silos);
                PublishSiloFull();
                FarmStatsExport.ReportFarm(this, silos, _trackedEmptySlots.Count);

                // STUCK, not merely quiet: nothing happened this tick, planting is blocked, and
                // either the harvest is held by full Silos or there is nothing in the ground at
                // all. A field of growing saplings, or bare bushes regrowing, is quiet but NOT
                // stuck - it will need harvesting soon and the keeper must keep coming. Only
                // judged once a scan has actually run on this instance: an unscanned tick has
                // empty lists for a different reason and is not a verdict either way.
                if (_hasScanned)
                {
                    bool stuck = grown == 0 && harvested == 0 && swept == 0 && planted == 0
                        && _replantNote != null
                        && (_cropsWaitingOnSilo > 0 || (_trackedPickables.Count == 0 && _trackedPlants.Count == 0));
                    RecordTickOutcome(stuck, stuck
                        ? (_cropsWaitingOnSilo > 0 ? $"harvest held ({_harvestNote}); replant blocked ({_replantNote})" : $"nothing growing; replant blocked ({_replantNote})")
                        : null);
                }
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning($"LetItGrow: Scarecrow tick failed, will retry next tick. {e}");
            }
        }

        // How far outside the drawn line a crop may stand and still be this Scarecrow's to pick. The
        // grid only ever plants strictly inside, so this is just float slack, not a reach extension.
        private const float TrackSlack = 0.1f;

        // Loose drops bounce and roll on spawn; anything that came off a box farm and rolled a little
        // past the line is still that farm's produce. Boxes only - see SweepLooseDrops.
        private const float SweepSlack = 2f;

        private bool Rescan()
        {
            FarmArea area = GetArea();
            float radius = area.OuterRadius;
            Vector3 center = transform.position;

            // During an away-tending visit the zone is force-loaded and this can run before every
            // ZDO in the area has been instantiated and the terrain ops applied - at which point
            // IsCultivated() reads the UNMODIFIED heightmap and the whole farm scans as "not
            // cultivated" (observed live: 933 of 933 cells rejected on a fully cultivated field).
            // IsAreaReady is vanilla's own "everything here is actually spawned" check; until it
            // says yes, keep the previous scan results and try again next tick.
            if (ZNetScene.instance == null || !ZNetScene.instance.IsAreaReady(center))
            {
                if (ConfigManager.DebugLogging.Value)
                {
                    Plugin.Log.LogInfo($"LetItGrow: Scarecrow at {center} deferring rescan - area still loading.");
                }
                return false;
            }

            // IsAreaReady is necessary but NOT sufficient: it proves the ZDOs spawned, not that the
            // terrain data landed on the heightmap (still observed 933/933 "not cultivated" with it
            // passing). See RepairAndCheckTerrain for the underlying vanilla race and the fix.
            if (!RepairAndCheckTerrain(center, radius))
            {
                if (ConfigManager.DebugLogging.Value)
                {
                    Plugin.Log.LogInfo($"LetItGrow: Scarecrow at {center} deferring rescan - terrain data not applied yet.");
                }
                return false;
            }

            _trackedPickables.Clear();
            _trackedPlants.Clear();
            _trackedEmptySlots.Clear();
            _seenPickables.Clear();
            _seenPlants.Clear();

            _edgePickables.Clear();

            // A CIRCLE IS SCANNED EXACTLY AS IT ALWAYS WAS: the sphere IS the area, and any crop whose
            // collider reaches into it is this farm's. Existing farms pick the same crops as in 0.2.x.
            //
            // A BOX uses the sphere only as a coarse net sized to its farthest corner (+2 m so a crop on
            // a slope, farther in 3D than on the ground, is still caught), and the area decides,
            // horizontally, from where the crop stands - otherwise the sphere's bulge past every edge
            // would be harvested. Crops in that bulge are kept as occupancy (_edgePickables).
            bool box = area.Shape != FarmShape.Circle;
            Collider[] hits = Physics.OverlapSphere(center, box ? radius + 2f : radius);
            foreach (Collider hit in hits)
            {
                Pickable pickable = hit.GetComponentInParent<Pickable>();
                if (pickable != null && _seenPickables.Add(pickable)
                    && (pickable.m_harvestable || NaturePickables.IsPlanted(pickable)))
                {
                    if (!box || area.Contains(pickable.transform.position, TrackSlack))
                    {
                        _trackedPickables.Add(pickable);
                    }
                    else
                    {
                        _edgePickables.Add(pickable);
                    }
                }

                Plant growing = hit.GetComponentInParent<Plant>();
                if (growing != null && _seenPlants.Add(growing)
                    && (!box || area.Contains(growing.transform.position, TrackSlack)))
                {
                    _trackedPlants.Add(growing);
                }
            }

            // Planted wild pickables, through the ZDO layer: the physics sweep above misses any that
            // are bare right now (vanilla hides a picked thistle's whole visual, collider included),
            // and those are exactly the ones that must stay tracked and keep their spot.
            // _plantedWild keeps EVERYTHING the sector read found (it is also the occupancy list the grid
            // below checks cells against, and a bush just outside the line still blocks a cell beside
            // it). For a circle all of it is tracked, as before; for a box only what is inside the line.
            NaturePickables.CollectPlanted(center, radius, _plantedWild);
            foreach (ZDO zdo in _plantedWild)
            {
                if (box && !area.Contains(zdo.GetPosition(), TrackSlack))
                {
                    continue;
                }
                Pickable planted = ZNetScene.instance.FindInstance(zdo)?.GetComponent<Pickable>();
                if (planted != null && _seenPickables.Add(planted))
                {
                    _trackedPickables.Add(planted);
                }
            }
            _seenPickables.Clear();
            _seenPlants.Clear();

            // Spacing is derived from the ASSIGNED crop, so the grid this builds is already the
            // layout that crop will actually tolerate rather than a fixed guess. When the seed-ratio
            // loop is active the seed-producing partner shares this grid, so the spacing takes
            // whichever of the two is bigger - a grid legal for both.
            GameObject cropPrefab = ResolveCropPrefab();
            Plant cropPlant = cropPrefab != null ? cropPrefab.GetComponent<Plant>() : null;
            float growRadius = GetCropGrowRadius(cropPrefab);
            float colliderExtent = GetColliderExtent(cropPrefab);

            CropInfo partner = GetSeedRatio() > 0
                ? CropRegistry.FindPartner(CropRegistry.FindByPiecePrefabName(GetCropPrefabName()))
                : null;
            if (partner?.PiecePrefab != null)
            {
                growRadius = Mathf.Max(growRadius, GetCropGrowRadius(partner.PiecePrefab));
                colliderExtent = Mathf.Max(colliderExtent, GetColliderExtent(partner.PiecePrefab));
            }
            float spacing = GetSpacing(growRadius, colliderExtent);

            // Standing crops as occupancy - see IsUnderStandingCrop. Built once per scan, off the
            // list the sweep above just filled.
            BuildCropOccupancy(growRadius);

            int notCultivated = 0, noHeight = 0, occupied = 0, underCrop = 0, wrongBiome = 0, roofed = 0, badClimate = 0;

            // The grid is laid out in the AREA'S OWN FRAME and turned with it, so a rotated field gets
            // rows that run along its edges instead of a world-aligned grid ragged against a tilted
            // line. A circle has yaw 0 and HalfZ == HalfX, which makes this exactly the old loop: same
            // cells, same order, so no existing farm's layout moves.
            Quaternion turn = area.Rotation;
            int stepsX = Mathf.CeilToInt(area.HalfX / spacing);
            int stepsZ = Mathf.CeilToInt(area.HalfZ / spacing);
            for (int x = -stepsX; x <= stepsX; x++)
            {
                for (int z = -stepsZ; z <= stepsZ; z++)
                {
                    Vector3 local = new Vector3(x * spacing, 0f, z * spacing);
                    if (!area.ContainsLocal(local))
                    {
                        continue;
                    }

                    Vector3 cell = center + turn * local;

                    // Per CELL, not once for the centre. Heightmap.FindHeightmap returns the zone
                    // containing that specific point, and a scan radius of up to 50m routinely spans
                    // more than one zone - asking the centre's heightmap about a point outside itself
                    // reads the wrong vertex and misreports whether the ground is cultivated.
                    Heightmap heightmap = Heightmap.FindHeightmap(cell);
                    if (heightmap == null || !heightmap.IsCultivated(cell))
                    {
                        notCultivated++;
                        continue;
                    }

                    // Cultivated ground is rarely perfectly flat across a multi-metre radius, so
                    // reusing the Scarecrow's own Y for every cell (the original bug here) floats or
                    // buries most of what gets planted. Heightmap.GetHeight is a pure data lookup
                    // (interpolated from the terrain mesh), not a physics raycast - faster than
                    // Physics.Raycast and exact for this purpose, unlike reusing a fixed Y.
                    if (!Heightmap.GetHeight(cell, out float groundY))
                    {
                        noHeight++;
                        continue;
                    }
                    cell.y = groundY;

                    // Everything Plant.UpdateHealth will judge the MATURE plant on, checked BEFORE a
                    // seed is ever spent here. m_destroyIfCantGrow crops that fail any of these are
                    // deleted at grow time with nothing dropped - placing them anyway is exactly the
                    // "seeds burned, field stayed empty" bug. Each check defers to the matching
                    // Ignore* config, because Plant_UpdateHealth_Patch overrides that status in-game.
                    if (cropPlant != null)
                    {
                        Heightmap.Biome biome = heightmap.GetBiome(cell);
                        if (!ConfigManager.IgnoreBiomeRequirement.Value && (biome & cropPlant.m_biome) == 0)
                        {
                            wrongBiome++;
                            continue;
                        }

                        bool shielded = biome == Heightmap.Biome.AshLands || biome == Heightmap.Biome.DeepNorth || biome == Heightmap.Biome.Mountain
                            ? ShieldGenerator.IsInsideShield(cell)
                            : true;
                        if (biome == Heightmap.Biome.AshLands && !cropPlant.m_tolerateHeat
                            && !ConfigManager.IgnoreHeatRequirement.Value && !shielded)
                        {
                            badClimate++;
                            continue;
                        }
                        if ((biome == Heightmap.Biome.DeepNorth || biome == Heightmap.Biome.Mountain) && !cropPlant.m_tolerateCold
                            && !ConfigManager.IgnoreColdRequirement.Value && !shielded)
                        {
                            badClimate++;
                            continue;
                        }
                    }

                    if (!ConfigManager.IgnoreSunRequirement.Value
                        && Physics.Raycast(cell, Vector3.up, 100f, RoofMask))
                    {
                        roofed++;
                        continue;
                    }

                    if (!HasGrowSpace(cell, growRadius)
                        || NaturePickables.HasPlantedWithin(_plantedWild, cell, Mathf.Max(0.5f, colliderExtent + SpacingMargin)))
                    {
                        occupied++;
                        continue;
                    }

                    if (IsUnderStandingCrop(cell, growRadius))
                    {
                        underCrop++;
                        continue;
                    }

                    _trackedEmptySlots.Add(cell);
                }
            }

            _hasScanned = true;

            if (ConfigManager.DebugLogging.Value)
            {
                Plugin.Log.LogInfo(
                    $"LetItGrow: Scarecrow at {center} rescanned - {area.Describe()} (reach {radius:0.#}m), " +
                    $"crop '{(cropPrefab != null ? cropPrefab.name : "none")}' growRadius {growRadius:0.##} + collider {colliderExtent:0.##} -> spacing {spacing:0.##}m. " +
                    $"{_trackedPickables.Count} harvestable, {_trackedEmptySlots.Count} plantable " +
                    $"(rejected: {notCultivated} not cultivated, {noHeight} no ground height, {occupied} occupied, {underCrop} under a standing crop, " +
                    $"{wrongBiome} wrong biome, {roofed} under a roof, {badClimate} too hot/cold). " +
                    $"{_plantedWild.Count} planted wild pickable(s) seen through ZDOs" +
                    (_trackedEmptySlots.Count > 0 && _trackedEmptySlots.Count <= 5
                        ? $"; plantable cells: {string.Join(" ", _trackedEmptySlots.Select(c => c.ToString("0.0")))}"
                        : "") +
                    (_plantedWild.Count > 0 && _plantedWild.Count <= 30
                        ? $"; planted at: {string.Join(" ", _plantedWild.Select(z => z.GetPosition().ToString("0.0")))}"
                        : "") + ".");
            }

            return true;
        }

        private GameObject ResolveCropPrefab()
        {
            string cropName = GetCropPrefabName();
            if (string.IsNullOrEmpty(cropName) || ZNetScene.instance == null)
            {
                return null;
            }
            return CropRegistry.FindPiecePrefab(cropName);
        }

        // Completes growth for any plant in range that is mature by the world clock. Vanilla growth
        // is opportunistic in exactly the ways an away-tended farm can't rely on: Plant.SUpdate only
        // calls Grow() on the plant's ZDO OWNER (a player-planted crop still belongs to that player's
        // machine after they log off, so it can NEVER grow during a server-side visit), throttles
        // itself to one check per 10s, and refuses to grow for the first 10s after the plant object
        // spawns - all racing a force-load dwell window of ~15s. Observed live: 8 mature-by-clock
        // barley sat as saplings through 17 keeper visits. This pass makes growth deterministic: the
        // server claims the plant, evaluates the same health check vanilla would (our Ignore*
        // condition overrides apply - they're a Harmony postfix on the very method called here), and
        // completes any overdue growth on the spot. Grown pickables are tracked immediately so the
        // SAME visit's harvest pass can act on them.
        private int GrowthPass()
        {
            int grown = 0;

            for (int i = _trackedPlants.Count - 1; i >= 0; i--)
            {
                Plant plant = _trackedPlants[i];
                if (plant == null)
                {
                    _trackedPlants.RemoveAt(i);
                    continue;
                }

                ZNetView view = plant.GetComponent<ZNetView>();
                if (view == null || !view.IsValid())
                {
                    continue;
                }

                if (plant.TimeSincePlanted() < plant.GetGrowTime())
                {
                    continue;
                }

                if (!view.IsOwner())
                {
                    // Ours by next tick; claiming and acting in one frame races the ZDO layer.
                    view.ClaimOwnership();
                    continue;
                }

                plant.UpdateHealth(plant.TimeSincePlanted());
                GameObject grownObject = plant.Grow();
                _trackedPlants.RemoveAt(i);
                if (grownObject != null)
                {
                    grown++;
                    Pickable pickable = grownObject.GetComponentInChildren<Pickable>();
                    if (pickable != null && pickable.m_harvestable)
                    {
                        _trackedPickables.Add(pickable);
                    }
                }
            }

            if (grown > 0 && ConfigManager.DebugLogging.Value)
            {
                Plugin.Log.LogInfo($"LetItGrow: Scarecrow at {transform.position} completed growth of {grown} overdue plant(s).");
            }
            return grown;
        }

        // THE FARM STOPS WHEN THE SILO IS FULL. A mature crop is only picked when the Silos in
        // range can actually take what it will drop; otherwise it is left standing, still tracked,
        // and picked on the first tick there is room again. Before this, a full Silo meant the
        // harvest pass kept picking and the sweep kept failing, so produce piled up on the ground
        // (and rolled, despawned, or got trampled) while the field replanted on top of it -
        // field-reported as "the silo is full and my crops are all over the floor". Standing crops
        // are the safest place to bank surplus: nothing decays, nothing rolls away, and the moment
        // a player empties a Silo (or adds one) the backlog harvests itself.
        //
        // Only applies when the harvest is meant to go INTO a Silo (vacuum on, at least one Silo
        // in range). Vacuum off, or no Silo at all, is the ground-drop farm the player set up on
        // purpose, and that keeps working as before.
        private int _cropsWaitingOnSilo;
        // Raw item-name tokens ("$item_carrot") of the produce being held - what ReplantPass keys
        // its own gate on - and their localized names for the log line.
        private readonly HashSet<string> _heldItemTokens = new HashSet<string>();
        private readonly HashSet<string> _heldItemNames = new HashSet<string>();

        private int HarvestPass(List<FarmSilo> silos)
        {
            int budget = ConfigManager.ScarecrowHarvestBudgetPerTick.Value;
            int harvested = 0;
            int waiting = 0;
            bool storeInSilo = ConfigManager.VacuumHarvestIntoSilo.Value && silos.Count > 0;
            BeginRoomAccounting();
            _heldItemTokens.Clear();
            _heldItemNames.Clear();

            for (int i = _trackedPickables.Count - 1; i >= 0 && harvested < budget; i--)
            {
                Pickable pickable = _trackedPickables[i];
                if (pickable == null)
                {
                    _trackedPickables.RemoveAt(i);
                    continue;
                }

                // m_picked as well as CanBePicked: vanilla's CanBePicked answers true whenever the
                // hide object is active, whatever m_picked says, and RPC_Pick then refuses a picked
                // one silently - a "harvest" that drops nothing and only inflates the counters.
                if (pickable.m_picked || !pickable.CanBePicked())
                {
                    continue;
                }

                if (storeInSilo && !ReserveSiloRoom(silos, pickable))
                {
                    // Left in the ground, still tracked: it costs no budget and is retried next tick.
                    waiting++;
                    continue;
                }

                // Routed to the pickable's OWNER rather than called directly. RPC_Pick's first line
                // is "if (!m_nview.IsOwner()) return" - the old direct call silently did NOTHING for
                // any pickable owned by another peer (with a player standing in the farm, that's
                // most of them, since ZDO ownership follows proximity), while this loop still
                // counted it as harvested. InvokeRPC works identically whoever owns it; when the
                // server itself is the owner (empty server, away-tending) it executes inline - which
                // is where Valheim 1.0's RPC_Pick dereferences Player.m_localPlayer (null headless) and
                // threw on every away-tending harvest until Patches/HeadlessPickPatches.cs guarded it.
                pickable.m_nview.InvokeRPC("RPC_Pick", 0);
                harvested++;
                _trackedPickables.RemoveAt(i);
            }

            _cropsWaitingOnSilo = waiting;
            if (waiting > 0)
            {
                string held = string.Join(", ", _heldItemNames.Select(n => $"'{n}'"));
                _harvestNote = $"the Silo(s) in range are full for {held} - {waiting} mature crop(s) left standing until a Silo has room";
                ReportHarvestHeld(held,
                    $"the Silo(s) in range are full for {held} " +
                    $"- {waiting} mature crop(s) left standing until a Silo has room (empty one or place another)");
            }
            else
            {
                _harvestNote = null;
            }

            if (harvested > 0)
            {
                FarmStatsExport.CountHarvest(this, harvested);
                Plugin.Log.LogInfo(
                    $"LetItGrow: Scarecrow at {transform.position} harvested {harvested} " +
                    $"({_trackedPickables.Count} still tracked in range" +
                    $"{(waiting > 0 ? $", {waiting} waiting on Silo space" : "")}).");
            }
            return harvested;
        }

        // Room accounting for ONE harvest pass. Judged against what is in the Silos right now (fresh
        // inventories, same discipline as every other silo read) minus what this same pass has
        // already committed - ten pickings measured against the same single free slot is exactly
        // how produce ends up on the ground. Empty slots are a shared pool across item kinds; free
        // space inside existing stacks is per item name. Opening a new slot for an item turns its
        // leftover capacity into stack room for the next pick of the same kind.
        private int _emptySlotsThisPass;
        private readonly Dictionary<string, int> _stackRoomThisPass = new Dictionary<string, int>();

        private void BeginRoomAccounting()
        {
            _emptySlotsThisPass = -1;
            _stackRoomThisPass.Clear();
        }

        private bool ReserveSiloRoom(List<FarmSilo> silos, Pickable pickable)
        {
            ItemDrop.ItemData template = pickable.m_itemPrefab != null
                ? pickable.m_itemPrefab.GetComponent<ItemDrop>()?.m_itemData
                : null;
            if (template?.m_shared == null)
            {
                // Unknown yield: never hold a crop back on a guess.
                return true;
            }

            string itemName = template.m_shared.m_name;
            int maxStack = Mathf.Max(1, template.m_shared.m_maxStackSize);
            int need = ExpectedYield(pickable);

            if (_emptySlotsThisPass < 0)
            {
                _emptySlotsThisPass = silos.Sum(s => FreshInventory(s).GetEmptySlots());
            }
            if (!_stackRoomThisPass.TryGetValue(itemName, out int stackRoom))
            {
                stackRoom = silos.Sum(s => FreshInventory(s).FindFreeStackSpace(itemName, Game.m_worldLevel));
            }

            int fromStacks = Mathf.Min(stackRoom, need);
            int remainder = need - fromStacks;
            int slotsNeeded = remainder > 0 ? Mathf.CeilToInt(remainder / (float)maxStack) : 0;
            if (slotsNeeded > _emptySlotsThisPass)
            {
                _stackRoomThisPass[itemName] = stackRoom;
                if (_heldItemTokens.Add(itemName))
                {
                    _heldItemNames.Add(Localization.instance != null ? Localization.instance.Localize(itemName) : itemName);
                }
                return false;
            }

            _emptySlotsThisPass -= slotsNeeded;
            _stackRoomThisPass[itemName] = stackRoom - fromStacks + (slotsNeeded * maxStack - remainder);
            return true;
        }

        // Mirrors the count Pickable.RPC_Pick will actually drop (world-level scaling included).
        // Extra drops from the pickable's drop table are ignored: they are rare bonus items, not
        // the crop, and a Silo short by one bonus slot is not a reason to stop the farm.
        private static int ExpectedYield(Pickable pickable)
        {
            if (pickable.m_dontScale || Game.instance == null)
            {
                return Mathf.Max(1, pickable.m_amount);
            }
            return Mathf.Max(pickable.m_minAmountScaled, Game.instance.ScaleDrops(pickable.m_itemPrefab, pickable.m_amount));
        }

        // Would ONE more harvest of this item fit in the Silos right now? Same arithmetic as
        // ReserveSiloRoom, read fresh and committing nothing - it is the replant gate's question,
        // asked before a seed is spent growing something the Silos could not take.
        private static bool HasSiloRoom(List<FarmSilo> silos, string itemName, int amount, int maxStack)
        {
            int stackRoom = silos.Sum(s => FreshInventory(s).FindFreeStackSpace(itemName, Game.m_worldLevel));
            int remainder = amount - Mathf.Min(stackRoom, amount);
            if (remainder <= 0)
            {
                return true;
            }
            int slotsNeeded = Mathf.CeilToInt(remainder / (float)Mathf.Max(1, maxStack));
            return silos.Sum(s => FreshInventory(s).GetEmptySlots()) >= slotsNeeded;
        }

        // Null when this crop's harvest can be banked, otherwise why it cannot. Two ways to be held:
        // this tick's harvest pass already left ripe ones of it standing (the Silos are full for it
        // right now - the authoritative signal), or nothing is ripe yet but one more harvest would
        // not fit anyway. An unknown yield (a tree) never holds anything back, mirroring
        // ReserveSiloRoom.
        private string DescribeHarvestHold(List<FarmSilo> silos, CropInfo crop)
        {
            if (crop?.HarvestItemName == null)
            {
                return null;
            }
            if (_heldItemTokens.Contains(crop.HarvestItemName))
            {
                return $"the Silo(s) in range are full for '{crop.HarvestDisplayName}' - mature crops are already standing in wait for space, so no more are planted";
            }
            if (!HasSiloRoom(silos, crop.HarvestItemName, crop.HarvestAmount, crop.HarvestMaxStack))
            {
                return $"the Silo(s) in range have no room for another '{crop.HarvestDisplayName}' harvest, so none is planted";
            }
            return null;
        }

        // Server-side truth about the hold, published on the ZDO only when it changes so clients'
        // hover text and the panel can show "Silo full" without the tracked-pickable list.
        private void PublishSiloFull()
        {
            bool full = _cropsWaitingOnSilo > 0;
            ZDO zdo = _nview.GetZDO();
            if ((zdo.GetInt(SiloFullKey, 0) == 1) != full)
            {
                zdo.Set(SiloFullKey, full ? 1 : 0);
            }
        }

        public bool IsSiloFull() => _nview != null && _nview.IsValid() && _nview.GetZDO().GetInt(SiloFullKey, 0) == 1;

        // Server-side only (zero on clients): mature crops left standing by the last harvest pass.
        public int CropsWaitingOnSilo => _cropsWaitingOnSilo;

        // Sweeps every loose FARM item in the whole scan radius into the silos, not just drops
        // within arm's reach of a plant the moment it was picked. The old per-pick 1.5m vacuum
        // missed anything that bounced or rolled on spawn, anything dropped while no silo could
        // take it, and every crop already lying around from before a crop switch - all reported as
        // "harvested but left on the ground". Runs every tick, so a missed item is picked up a few
        // seconds later instead of never. Only items the crop registry knows (seeds and harvests of
        // plantable crops) are touched - a player's dropped sword is not farm produce.
        private readonly HashSet<ItemDrop> _sweepSeen = new HashSet<ItemDrop>();

        private int SweepLooseDrops(List<FarmSilo> silos)
        {
            if (!ConfigManager.VacuumHarvestIntoSilo.Value || silos.Count == 0)
            {
                return 0;
            }

            _sweepSeen.Clear();
            int swept = 0;
            // Circle: the old sphere, exactly - no wider reach into a neighbour's drops. Box: a net to the
            // corner plus slack, then the outline (with the same slack) decides.
            FarmArea area = GetArea();
            bool box = area.Shape != FarmShape.Circle;
            Collider[] hits = Physics.OverlapSphere(transform.position, box ? area.OuterRadius + SweepSlack : area.OuterRadius);
            foreach (Collider hit in hits)
            {
                ItemDrop drop = hit.GetComponentInParent<ItemDrop>();
                if (drop == null || !_sweepSeen.Add(drop) || (box && !area.Contains(drop.transform.position, SweepSlack)))
                {
                    continue;
                }

                string itemName = drop.m_itemData?.m_shared?.m_name;
                if (itemName == null || !CropRegistry.IsFarmItem(itemName))
                {
                    continue;
                }

                ZNetView view = drop.GetComponent<ZNetView>();
                if (view == null || !view.IsValid())
                {
                    continue;
                }

                // The drop must be OURS before its ZDO can be destroyed network-wide. Claim and
                // act in the SAME tick: with a player standing at the farm, vanilla hands loose
                // drops back to that player's client every 2s (faster than the tick), so a
                // claim-then-wait sweep never caught an owning tick and drops piled up exactly
                // while someone watched. ClaimOwnership takes effect locally the moment it is
                // called, which is all Deposit + Destroy need.
                if (!view.IsOwner())
                {
                    view.ClaimOwnership();
                }

                if (!DepositIntoSilos(silos, drop.m_itemData))
                {
                    continue;
                }

                swept += drop.m_itemData.m_stack;
                ZNetScene.instance.Destroy(drop.gameObject);
            }

            if (swept > 0)
            {
                FarmStatsExport.CountSweep(this, swept);
                if (ConfigManager.DebugLogging.Value)
                {
                    Plugin.Log.LogInfo($"LetItGrow: Scarecrow at {transform.position} swept {swept} loose item(s) into the silo(s).");
                }
            }
            return swept;
        }

        private int ReplantPass(List<FarmSilo> silos)
        {
            string cropName = GetCropPrefabName();
            if (string.IsNullOrEmpty(cropName))
            {
                ReportReplantBlocked("no crop assigned");
                return 0;
            }

            // THE BACKSTOP behind the occupancy rule in Rescan: whatever put this many crops in
            // range - stacking through a hole the scan does not know about yet, a player's grid
            // tool, a config change - the answer is never to add more. Harvest keeps running (the
            // pass above this one is untouched), so the count can only come down.
            int trackedCap = ConfigManager.ScarecrowMaxTrackedCrops.Value;
            if (_trackedPickables.Count > trackedCap)
            {
                ReportReplantBlocked(
                    $"{_trackedPickables.Count} standing crops tracked in range is above the {trackedCap} cap ('Max Tracked Crops Per Scarecrow') - not planting more until the field is harvested or cleared",
                    key: "above the tracked-crop cap");
                return 0;
            }

            if (silos.Count == 0)
            {
                ReportReplantBlocked(DescribeNoSilo(english: true));
                return 0;
            }

            if (_trackedEmptySlots.Count == 0)
            {
                ReportReplantBlocked("no empty cultivated ground found in range");
                return 0;
            }

            GameObject cropPrefab = CropRegistry.FindPiecePrefab(cropName);
            Piece cropPiece = cropPrefab?.GetComponent<Piece>();
            if (cropPiece == null || cropPiece.m_resources == null || cropPiece.m_resources.Length == 0)
            {
                ReportReplantBlocked($"crop prefab '{cropName}' has no resolvable resources");
                return 0;
            }

            ItemDrop seedItem = cropPiece.m_resources[0].m_resItem;
            if (seedItem == null)
            {
                ReportReplantBlocked($"crop prefab '{cropName}' has no resolvable seed item");
                return 0;
            }

            // seedName (raw token, e.g. "$item_carrotseeds") is what Inventory.CountItems/RemoveItem
            // actually compare against internally - only seedDisplayName, used in log messages below,
            // gets localized. Logging the raw token directly was itself a reported issue once debug
            // logging was on to chase the "nothing got planted" bug.
            string seedName = seedItem.m_itemData.m_shared.m_name;
            string seedDisplayName = Localization.instance.Localize(seedName);
            int seedsPerPlant = Mathf.Max(1, GetSeedsPerPlant());
            int minReserve = Mathf.Max(0, GetMinReserve());

            // The seed-loop partner: the crop planted FROM the harvest to make seeds BACK (plant a
            // Carrot -> seed-carrot -> 3 Carrot seeds). With a ratio of N, one partner goes in for
            // every N regular plants, which is what closes the loop into full self-sufficiency. The
            // partner is also the fallback when seeds run dry but harvest stock is available -
            // planting for seeds then is the only move that ever refills the seed side. That is why
            // it must resolve BEFORE the "not enough seeds" early-out just below.
            int seedRatio = GetSeedRatio();
            CropInfo partner = seedRatio > 0
                ? CropRegistry.FindPartner(CropRegistry.FindByPiecePrefabName(cropName))
                : null;
            Piece partnerPiece = partner?.PiecePrefab != null ? partner.PiecePrefab.GetComponent<Piece>() : null;
            int ratioCounter = _nview.GetZDO().GetInt(RatioCounterKey, 0);

            // THE FARM ALSO STOPS PLANTING WHEN THE SILO IS FULL (0.2.8). HarvestPass has held ripe
            // crops back on full Silos since 0.1.5; this pass kept planting regardless, so a full
            // Silo meant harvest 0, plant 10, every tick, forever - the field only ever grew. Now a
            // crop whose harvest the Silos cannot take is not planted either, and the seed-loop
            // partner is judged on ITS harvest the same way. Only when the harvest is meant to go
            // into a Silo at all (vacuum on, a Silo in range) - a ground-drop farm is untouched.
            bool storeInSilo = ConfigManager.VacuumHarvestIntoSilo.Value && silos.Count > 0;
            string cropHold = storeInSilo ? DescribeHarvestHold(silos, CropRegistry.FindByPiecePrefabName(cropName)) : null;
            string partnerHold = storeInSilo && partnerPiece != null ? DescribeHarvestHold(silos, partner) : null;
            bool cropStorable = cropHold == null;
            bool partnerStorable = partnerHold == null;

            int have = CountInSilos(silos, seedName);
            bool seedsAvailable = cropStorable && have >= seedsPerPlant && have - seedsPerPlant >= minReserve;
            bool partnerAvailable = partnerStorable && partnerPiece != null
                && CountInSilos(silos, partner.SeedItemName) >= partner.SeedCost;
            if (!seedsAvailable && !partnerAvailable)
            {
                ReportReplantBlocked(!cropStorable && (partnerPiece == null || !partnerStorable)
                    ? cropHold
                    : $"not enough '{seedDisplayName}' in the Silo(s) in range (have {have}, need {seedsPerPlant} plus a {minReserve} reserve)");
                return 0;
            }

            // No Player instance needed - see PlantCrop. The farm runs with nobody logged in.

            int budget = ConfigManager.ScarecrowReplantBudgetPerTick.Value;
            float growRadius = GetCropGrowRadius(cropPrefab);
            float colliderExtent = GetColliderExtent(cropPrefab);
            float partnerGrowRadius = partnerPiece != null ? GetCropGrowRadius(partner.PiecePrefab) : growRadius;
            float partnerColliderExtent = partnerPiece != null ? GetColliderExtent(partner.PiecePrefab) : colliderExtent;
            bool checkCrowding = !ConfigManager.IgnoreSpaceRequirement.Value;
            int planted = 0, plantedPartners = 0, wentStale = 0;
            bool ranDry = false;

            bool sectioned = ConfigManager.SeedRatioSectioned.Value && partnerPiece != null;

            while (planted < budget && _trackedEmptySlots.Count > 0)
            {
                int haveNow = CountInSilos(silos, seedName);
                bool canPlantCrop = cropStorable && haveNow >= seedsPerPlant && haveNow - seedsPerPlant >= minReserve;
                bool canPlantPartner = partnerStorable && partnerPiece != null
                    && CountInSilos(silos, partner.SeedItemName) >= partner.SeedCost;
                bool plantPartner = partnerPiece != null && canPlantPartner
                    && (ratioCounter >= seedRatio || !canPlantCrop);

                if (!plantPartner && !canPlantCrop)
                {
                    // Out of stock mid-pass. Leave every remaining slot in the list untouched so the
                    // pass resumes exactly here once the Silo is restocked, instead of discarding the
                    // rest of the field and waiting on the next full rescan to rediscover it.
                    ranDry = true;
                    break;
                }

                // Sectioned layout: the ratio counter still decides HOW MANY partners go in, but the
                // section rule decides WHERE - partners always take the open spot nearest the
                // Scarecrow, crops the one farthest. Applied every pass with the same rule, the field
                // settles into a seed band around the Scarecrow and unbroken crop rows outside it,
                // whatever shape the field is, instead of the two scattered through each other.
                int slotIndex = sectioned
                    ? PickSlotIndex(nearestToScarecrow: plantPartner)
                    : _trackedEmptySlots.Count - 1;
                Vector3 slot = _trackedEmptySlots[slotIndex];

                Piece piece = plantPartner ? partnerPiece : cropPiece;
                float slotGrowRadius = plantPartner ? partnerGrowRadius : growRadius;
                float slotExtent = plantPartner ? partnerColliderExtent : colliderExtent;

                // Re-check immediately before placing rather than trusting the rescan: the list can be
                // up to a full rescan interval old, and each plant this loop just placed is itself new
                // occupancy the scan never saw. Both directions matter - our grow sphere must be clear
                // of neighbours (HasGrowSpace) AND our collider must stay out of every neighbour's
                // grow sphere (WouldCrowdNeighbor), or one side withers and self-deletes at grow time.
                if (!HasGrowSpace(slot, slotGrowRadius)
                    || (checkCrowding && WouldCrowdNeighbor(slot, slotExtent)))
                {
                    _trackedEmptySlots.RemoveAt(slotIndex);
                    wentStale++;
                    continue;
                }

                // Place FIRST, debit SECOND: if placement ever throws, the tick's catch eats the
                // exception and a debit-first order would have burned the seeds with nothing planted.
                // This order's worst case is one free plant, which is the better failure.
                PlantCrop(piece, slot);
                RemoveFromSilos(silos,
                    plantPartner ? partner.SeedItemName : seedName,
                    plantPartner ? partner.SeedCost : seedsPerPlant);
                _trackedEmptySlots.RemoveAt(slotIndex);
                planted++;
                if (plantPartner)
                {
                    plantedPartners++;
                    ratioCounter = 0;
                }
                else
                {
                    ratioCounter++;
                }

                // The piece was just instantiated; push its transform into the physics scene now so
                // the very next iteration's HasGrowSpace actually sees it. Without this the whole
                // budget can land in one spot before physics catches up at end of frame.
                Physics.SyncTransforms();
            }

            _nview.GetZDO().Set(RatioCounterKey, ratioCounter);

            if (planted > 0)
            {
                FarmStatsExport.CountPlant(this, planted, plantedPartners);
                string partnerNote = plantedPartners > 0
                    ? $" ({plantedPartners} of them '{partner.SeedDisplayName}' for the seed loop)"
                    : "";
                Plugin.Log.LogInfo(
                    $"LetItGrow: Scarecrow at {transform.position} planted {planted} '{seedDisplayName}'{partnerNote} " +
                    $"({_trackedEmptySlots.Count} plantable spots left{(wentStale > 0 ? $", {wentStale} taken since the last scan" : "")}" +
                    $"{(ranDry ? ", stopped early - the Silos ran dry" : "")}).");
                _lastReplantDiagnostic = null;
                _replantNote = null;
            }
            else if (ranDry)
            {
                ReportReplantBlocked(cropStorable
                    ? $"the Silo(s) in range ran out of '{seedDisplayName}' (reserve {minReserve} held back)"
                    : cropHold);
            }
            else if (wentStale > 0)
            {
                ReportReplantBlocked($"every remaining spot in range was taken since the last scan ({wentStale} checked)");
            }
            return planted;
        }

        // Distance to the Scarecrow is the one section axis that works on every field shape and
        // needs no stored orientation: nearest = the seed band around the post, farthest = the crop
        // rows outside it. Linear scan; the list is a few hundred entries and the budget is ~10.
        private int PickSlotIndex(bool nearestToScarecrow)
        {
            Vector3 origin = transform.position;
            int best = _trackedEmptySlots.Count - 1;
            float bestDist = nearestToScarecrow ? float.MaxValue : -1f;
            for (int i = 0; i < _trackedEmptySlots.Count; i++)
            {
                Vector3 delta = _trackedEmptySlots[i] - origin;
                delta.y = 0f;
                float dist = delta.sqrMagnitude;
                if (nearestToScarecrow ? dist < bestDist : dist > bestDist)
                {
                    bestDist = dist;
                    best = i;
                }
            }
            return best;
        }

        // Places a crop the way Player.PlacePiece does, minus the Player. For a Plant piece the
        // Player parts of PlacePiece are dead weight (crafting-station discovery, private-area
        // setup, attack animation, WearNTear - plants have none of these); what actually matters is
        // Instantiate + SetCreator + the place effect, and none of that needs a player instance.
        // This is what lets the farm replant on a COMPLETELY EMPTY server - the earlier version
        // borrowed the first connected player's instance and paused when there wasn't one, which
        // made "log in occasionally" a hidden requirement of an otherwise autonomous farm. The
        // creator recorded is the Scarecrow's own builder, so ward/permission logic and the
        // settings RPC's creator check treat automated plants exactly like ones they placed by hand.
        private void PlantCrop(Piece piece, Vector3 position)
        {
            if (NaturePickables.IsNaturePiece(piece.gameObject))
            {
                // A wild pickable: the vanilla object goes in, stamped as planted. No Piece, no creator.
                GameObject wild = NaturePickables.Place(piece.gameObject, position, Quaternion.identity);
                if (ConfigManager.DebugLogging.Value)
                {
                    Plugin.Log.LogInfo(
                        $"LetItGrow: Scarecrow at {transform.position} planted wild '{piece.name}' at {position:0.0}" +
                        $"{(wild != null ? $" -> object at {wild.transform.position:0.0}" : " (FAILED)")}.");
                }
                return;
            }

            GameObject placed = UnityEngine.Object.Instantiate(piece.gameObject, position, Quaternion.identity);
            Piece placedPiece = placed.GetComponent<Piece>();
            if (placedPiece != null)
            {
                // Valheim 1.0: SetCreator(long, PlatformUserID) - the platform id is what vanilla writes as
                // s_creatorIndex (an index into ZNet.World.m_playerHistory). Carry the Scarecrow's own
                // builder through, exactly as its creator id is carried; None when it is not on record.
                ZDO scarecrow = _nview.GetZDO();
                placedPiece.SetCreator(scarecrow.GetLong(ZDOVars.s_creator, 0L), CreatorPlatformUserID(scarecrow));
            }
            piece.m_placeEffect.Create(position, Quaternion.identity, placed.transform);
        }

        // The PlatformUserID vanilla recorded for whoever built this Scarecrow (Piece.SetCreator writes
        // it as an index into the world's player history), so an automated plant carries the same
        // creator identity a hand-placed one would. PlatformUserID.None when there is no record - that
        // is what a fresh Piece holds anyway (index -1).
        private static PlatformUserID CreatorPlatformUserID(ZDO scarecrow)
        {
            try
            {
                int index = scarecrow.GetInt(ZDOVars.s_creatorIndex, -1);
                List<ZNet.CrossNetworkUserInfo> history = ZNet.World?.m_playerHistory;
                if (history != null && index >= 0 && index < history.Count) return history[index].m_id;
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning($"LetItGrow: could not resolve a Scarecrow builder's platform id (non-fatal, planting without one). {ex.Message}");
            }
            return PlatformUserID.None;
        }

        // Rate-limited diagnostic: logs the moment the blocking reason CHANGES, then at most once a
        // minute while the same reason persists - the previous silent no-op made "nothing happened"
        // indistinguishable from "working as configured but out of seeds" from the log alone.
        private string _lastReplantDiagnostic;
        private float _lastReplantDiagnosticAt;
        private string _lastHarvestDiagnostic;
        private float _lastHarvestDiagnosticAt;

        // The CURRENT state, unthrottled, for the keeper's idle test and the telemetry export:
        // null while the last pass planted / picked freely, otherwise why it did not.
        private string _replantNote;
        private string _harvestNote;

        public string ReplantNote => _replantNote;
        public string HarvestNote => _harvestNote;
        public int StandingCropCount => _trackedPickables.Count;
        public int GrowingPlantCount => _trackedPlants.Count;

        // ---------------------------------------------------------------- VISIT OUTCOMES
        // What the ticks during one keeper visit amounted to, keyed by the Scarecrow's ZDOID so
        // it survives the instance being destroyed when the anchor lets go. The keeper opens a
        // visit before anchoring and closes it after the dwell; a Scarecrow that ticks with no
        // visit open (a listen server's host standing at it) records nothing.
        private sealed class VisitOutcome
        {
            public int Ticks;
            public int StuckTicks;
            public string LastStuckReason;
        }

        private static readonly Dictionary<ZDOID, VisitOutcome> Outcomes = new Dictionary<ZDOID, VisitOutcome>();

        public static void BeginVisit(ZDOID id) => Outcomes[id] = new VisitOutcome();

        public static bool EndVisit(ZDOID id, out int ticks, out int stuckTicks, out string reason)
        {
            ticks = 0;
            stuckTicks = 0;
            reason = null;
            if (!Outcomes.TryGetValue(id, out VisitOutcome outcome))
            {
                return false;
            }
            Outcomes.Remove(id);
            ticks = outcome.Ticks;
            stuckTicks = outcome.StuckTicks;
            reason = outcome.LastStuckReason;
            return true;
        }

        private void RecordTickOutcome(bool stuck, string reason)
        {
            if (_nview == null || !_nview.IsValid() || !Outcomes.TryGetValue(_nview.GetZDO().m_uid, out VisitOutcome outcome))
            {
                return;
            }
            outcome.Ticks++;
            if (stuck)
            {
                outcome.StuckTicks++;
                outcome.LastStuckReason = reason;
            }
        }

        // `key` when the reason carries a number that moves tick to tick - the log line is throttled
        // on the key, so a changing count does not re-fire it every time.
        private void ReportReplantBlocked(string reason, string key = null)
        {
            _replantNote = reason;
            ReportThrottled(ref _lastReplantDiagnostic, ref _lastReplantDiagnosticAt, "not replanting", key ?? reason, reason);
        }

        // Keyed on WHICH produce is held, not the waiting count - the count grows as the field
        // matures and would otherwise re-fire the line every time one more crop ripened.
        private void ReportHarvestHeld(string key, string reason) =>
            ReportThrottled(ref _lastHarvestDiagnostic, ref _lastHarvestDiagnosticAt, "not harvesting", key, reason);

        private void ReportThrottled(ref string last, ref float lastAt, string verb, string key, string reason)
        {
            if (key == last && Time.time - lastAt < 60f)
            {
                return;
            }
            last = key;
            lastAt = Time.time;
            Plugin.Log.LogInfo($"LetItGrow: Scarecrow at {transform.position} {verb} - {reason}.");
        }

        // Every Farm Silo within range, nearest first. This REPLACED the explicit ZDOID link on
        // purpose, for three reported reasons at once: the link was forgotten on relog (the old
        // "self-heal" cleared the stored ZDOID whenever the silo's instance hadn't spawned yet, which
        // is exactly the state during zone load - a race that wiped valid links), only one silo could
        // ever be used, and linking was a manual step that had to be redone. Proximity has none of
        // those failure modes: nothing is stored, so nothing can go stale.
        // THE SILOS THIS SCARECROW USES - every seed drawn, every harvest stored, the panel's counts
        // and the hover text all go through here. See SiloLinks for the rule: with links, only linked
        // Silos; without, every Silo in range that no Scarecrow has reserved by linking it. Either way
        // only Silos inside this Scarecrow's own Silo Range, nearest first.
        public List<FarmSilo> GetSilosInRange()
        {
            List<FarmSilo> result = GetSiloCandidates();
            List<SiloLink> links = GetSiloLinks();
            if (links.Count > 0)
            {
                result.RemoveAll(silo => SiloLinks.IndexOf(links, silo) < 0);
            }
            else
            {
                result.RemoveAll(SiloLinks.IsReserved);
            }
            return result;
        }

        /// <summary>Every Silo inside this Scarecrow's Silo Range, linked or not, nearest first.</summary>
        public List<FarmSilo> GetSiloCandidates(float? rangeOverride = null)
        {
            List<FarmSilo> result = new List<FarmSilo>();
            Vector3 center = transform.position;
            float range = rangeOverride ?? GetSiloRange();
            float sqrRange = range * range;

            foreach (FarmSilo silo in FarmSilo.Instances)
            {
                if (silo != null && silo.Container?.GetInventory() != null
                    && (silo.transform.position - center).sqrMagnitude <= sqrRange)
                {
                    result.Add(silo);
                }
            }

            result.Sort((a, b) =>
                (a.transform.position - center).sqrMagnitude
                    .CompareTo((b.transform.position - center).sqrMagnitude));
            return result;
        }

        public List<SiloLink> GetSiloLinks() => SiloLinks.For(GetZdo());

        public float GetSiloRange() => SiloLinks.RangeFor(GetZdo());

        /// <summary>Why GetSilosInRange came back empty, in words a player can act on.</summary>
        /// <param name="english">English for the log (9L: logs stay English); the player's language otherwise.</param>
        public string DescribeNoSilo(bool english = false)
        {
            string range = GetSiloRange().ToString("0");
            if (GetSiloLinks().Count > 0)
            {
                return LigText.Pick(english, "lig_nosilo_linked", range);
            }
            return GetSiloCandidates().Count > 0
                ? LigText.Pick(english, "lig_nosilo_reserved", range)
                : LigText.Pick(english, "lig_nosilo_none", range);
        }

        // Draws vanilla's workbench beam to every Silo this Scarecrow uses. Called each frame by
        // whatever wants the links visible (hover, the panels); the beams lapse on their own.
        public void PulseLinkBeams(List<FarmSilo> silosInUse = null)
        {
            foreach (FarmSilo silo in silosInUse ?? GetSilosInRange())
            {
                LinkBeams.Pulse(this, silo);
            }
        }

        // THE LOSS GUARD (0.1.1). A Container's Inventory object is a CACHE of the ZDO's "items"
        // payload - vanilla only reloads it on specific paths (open handshake, owner update tick),
        // NOT on GetInventory(). Reading the cache is merely stale; claiming ownership and WRITING
        // through a stale cache is destructive: our save overwrites the ZDO with pre-deposit
        // contents, erasing whatever a player just put in (field report: 70 Barley deposited, gone
        // by the next automation write). Every silo read or write in this file goes through here
        // first: reload iff the ZDO's data revision moved, which is exactly vanilla's own
        // CheckForChanges gate and costs nothing when nothing changed.
        private static Inventory FreshInventory(FarmSilo silo)
        {
            Container container = silo.Container;
            ZNetView view = container.m_nview;
            if (view != null && view.IsValid()
                && container.m_lastRevision != view.GetZDO().DataRevision)
            {
                container.Load();
            }
            return container.GetInventory();
        }

        public static int CountInSilos(List<FarmSilo> silos, string itemName) =>
            silos.Sum(s => FreshInventory(s).CountItems(itemName));

        private static void RemoveFromSilos(List<FarmSilo> silos, string itemName, int amount)
        {
            foreach (FarmSilo silo in silos)
            {
                Inventory inventory = FreshInventory(silo);
                int take = Mathf.Min(amount, inventory.CountItems(itemName));
                if (take > 0)
                {
                    // Same write discipline as DepositIntoSilos, for the same reason: only the
                    // ZDO owner's saves replicate. The old code removed items without claiming,
                    // so a debit made while a player's client owned the silo lived only in server
                    // RAM - the seeds came back on the next reload while the plants stayed. A
                    // browsed silo is skipped (never yank a chest out from under a player);
                    // the next silo in range covers the debit instead.
                    ZNetView view = silo.Container.m_nview;
                    if (view == null || !view.IsValid()
                        || view.GetZDO().GetInt(ZDOVars.s_inUse) == 1)
                    {
                        continue;
                    }
                    if (!view.IsOwner())
                    {
                        view.ClaimOwnership();
                    }
                    inventory.RemoveItem(itemName, take);
                    amount -= take;
                }
                if (amount <= 0)
                {
                    return;
                }
            }
        }

        // Whole-stack deposit into the first silo that can take it. CanAddItem is STACK-AWARE - the
        // old vacuum gated on HaveEmptySlot(), which refused a deposit into a silo whose only free
        // capacity was room left on an existing stack. That was one of the two reasons harvested
        // crops stayed on the ground.
        //
        // Ownership is taken AT WRITE TIME: Container only replicates inventory changes made by
        // the ZDO's owner, and with a player standing at the farm vanilla hands the silo to that
        // player's client every 2s (the silo is deliberately NOT pinned server-side - pinning it
        // broke vanilla's chest-open handshake, which transfers ownership to the opener). A silo a
        // player is actually browsing (the ZDO's InUse flag, readable without ownership) is left
        // alone - claiming it mid-browse would silently orphan their edits - and retried next tick.
        private static bool DepositIntoSilos(List<FarmSilo> silos, ItemDrop.ItemData item)
        {
            foreach (FarmSilo silo in silos)
            {
                // FreshInventory before CanAddItem: capacity must be judged against what is
                // actually in the chest, and the claim-and-write below must build on the latest
                // persisted state - writing through a stale cache erases other people's deposits.
                Inventory inventory = FreshInventory(silo);
                if (!inventory.CanAddItem(item, item.m_stack))
                {
                    continue;
                }

                ZNetView view = silo.Container.m_nview;
                if (view == null || !view.IsValid() || view.GetZDO().GetInt(ZDOVars.s_inUse) == 1)
                {
                    continue;
                }
                if (!view.IsOwner())
                {
                    view.ClaimOwnership();
                }

                if (inventory.AddItem(item))
                {
                    TidySilo(inventory);
                    return true;
                }
            }
            return false;
        }

        // Keeps each silo readable at a glance: seed items fill row-major from the TOP-LEFT, produce
        // fills backwards from the BOTTOM-RIGHT, so the two categories grow toward each other from
        // opposite ends instead of interleaving in pickup order. "Seed" is judged off the raw name
        // token ("$item_carrotseeds" etc.); crops that ARE their own seed (Barley, Flax) read as
        // produce, which is where a player looks for them anyway. Index ranges are disjoint whenever
        // the items fit the grid at all, so the two regions can never collide.
        public static void TidySilo(Inventory inventory)
        {
            List<ItemDrop.ItemData> items = inventory.GetAllItems();
            int width = inventory.GetWidth();
            int height = inventory.GetHeight();
            if (items.Count > width * height)
            {
                return;
            }

            int front = 0;
            int back = width * height - 1;
            foreach (ItemDrop.ItemData item in items
                .OrderBy(i => i.m_shared.m_name).ThenByDescending(i => i.m_stack))
            {
                bool isSeed = item.m_shared.m_name.IndexOf("seed", StringComparison.OrdinalIgnoreCase) >= 0;
                int slot = isSeed ? front++ : back--;
                item.m_gridPos = new Vector2i(slot % width, slot / width);
            }
            inventory.Changed();
        }

        public string GetCropPrefabName() => _nview.GetZDO().GetString(CropKey, "");
        public void SetCropPrefabName(string prefabName) => _nview.GetZDO().Set(CropKey, prefabName ?? "");

        public int GetSeedsPerPlant() => _nview.GetZDO().GetInt(SeedsPerPlantKey, 1);
        public void SetSeedsPerPlant(int value) => _nview.GetZDO().Set(SeedsPerPlantKey, Mathf.Max(1, value));

        public int GetMinReserve() => _nview.GetZDO().GetInt(MinReserveKey, 0);
        public void SetMinReserve(int value) => _nview.GetZDO().Set(MinReserveKey, Mathf.Max(0, value));

        // 1 seed-producing partner plant per N regular plants; 0 turns the loop off. The UI computes
        // and suggests the break-even N for the assigned crop.
        public int GetSeedRatio() => _nview.GetZDO().GetInt(SeedRatioKey, 0);
        public void SetSeedRatio(int value) => _nview.GetZDO().Set(SeedRatioKey, Mathf.Clamp(value, 0, 20));

        public bool IsEnabled() => _nview.GetZDO().GetBool(EnabledKey, true);
        public void SetEnabled(bool value) => _nview.GetZDO().Set(EnabledKey, value);

        // The farm's footprint, re-clamped against the server's CURRENT cap on every read, the way the
        // radius always was - a server that lowers Max Scan Radius shrinks every existing farm with it.
        public FarmArea GetArea() => AreaFromZdo(_nview.GetZDO(), transform.position);

        // Shared with FarmStatsExport, which reads Scarecrows the keeper evaluated but that are not
        // instantiated, straight off their ZDO.
        public static FarmArea AreaFromZdo(ZDO zdo, Vector3 centre)
        {
            FarmShape shape = (FarmShape)zdo.GetInt(ShapeKey, (int)FarmShape.Circle);
            float halfX = zdo.GetFloat(RadiusKey, ConfigManager.DefaultScanRadius.Value);
            // A Scarecrow switched to Rectangle that never had its length set reads as a square of its
            // own width, not as a 0 m strip.
            float halfZ = zdo.GetFloat(HalfZKey, halfX);
            float yaw = zdo.GetFloat(YawKey, 0f);
            FarmArea.Clamp(ref shape, ref halfX, ref halfZ, ref yaw, ConfigManager.MaxScanRadius.Value);
            return new FarmArea(shape, centre, halfX, halfZ, yaw);
        }

        /// <summary>Distance to the area's farthest point - the export's radius_meters.</summary>
        public float GetReach() => GetArea().OuterRadius;

        public bool Interact(Humanoid user, bool hold, bool alt)
        {
            if (hold || alt)
            {
                return false;
            }
            ScarecrowUI.Open(this);
            return true;
        }

        public bool UseItem(Humanoid user, ItemDrop.ItemData item) => false;

        public string GetHoverText()
        {
            List<FarmSilo> inUse = GetSilosInRange();
            int siloCount = inUse.Count;
            string kind = GetSiloLinks().Count > 0 ? "lig_hover_linked" : "lig_hover_silo";
            string status = siloCount == 0
                ? $" ({DescribeNoSilo()})"
                : IsSiloFull()
                    ? $" ({LigText.Count(kind + "_full", siloCount)})"
                    : $" ({LigText.Count(kind + "_use", siloCount)})";
            PulseLinkBeams(inUse);
            return $"{LigText.L("lig_piece_scarecrow")}{status}\n{LigText.L("lig_hover_farming", GetArea().DescribeLocal())}" +
                   $"\n[<color=yellow><b>E</b></color>] {LigText.L("lig_hover_configure")}";
        }

        public string GetHoverName() => LigText.L("lig_piece_scarecrow");

        // Valheim 1.0 added this to Hoverable: extra reach added to Player.m_maxInteractDistance for
        // this object's hover/interact raycast. 0 is what every stock piece returns and is the
        // pre-1.0 behaviour exactly.
        public float GetHoverOffset() => 0f;
    }
}
