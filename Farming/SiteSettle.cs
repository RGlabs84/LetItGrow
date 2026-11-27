using System;
using System.Collections.Generic;
using UnityEngine;

namespace LetItGrow.Farming
{
    // Simplified settle check, adapted from AwayFromHome/SiteCensus.cs's hard-won correctness rules
    // but scoped down to a single Scarecrow's small site rather than an arbitrary player-built pen:
    // full-ring zone-loaded (not vanilla's IsAreaReady, which is centre-only and vacuously true over a
    // sector missing things), the Scarecrow's own instance actually built, and terrain not mid-rebuild.
    // No piece-count "mark" history is needed here - a Scarecrow's presence either is or isn't there,
    // unlike a fence pen a player might have partially torn down since the last visit.
    public static class SiteSettle
    {
        private static readonly List<ZDO> Scratch = new List<ZDO>();

        public readonly struct Result
        {
            public readonly bool Valid;
            public readonly bool ZonesLoaded;
            public readonly bool ScarecrowBuilt;
            public readonly int Total;

            public Result(bool valid, bool zonesLoaded, bool scarecrowBuilt, int total)
            {
                Valid = valid;
                ZonesLoaded = zonesLoaded;
                ScarecrowBuilt = scarecrowBuilt;
                Total = total;
            }

            public bool Ready => Valid && ZonesLoaded && ScarecrowBuilt;
        }

        // How many objects an anchor at pos would feed to ZNetScene: every ZDO in the square ring,
        // straight off the server's own table. A count, nothing instantiated - this is what the
        // keeper's object cap is judged on BEFORE a zone is force-loaded. -1 when it cannot be taken.
        public static int CountRingObjects(Vector3 pos, int ring)
        {
            if (ZDOMan.instance == null || ZoneSystem.instance == null)
            {
                return -1;
            }
            try
            {
                Scratch.Clear();
                ZoneCompat.FindSector(ZoneSystem.GetZone(pos), ring, 0, Scratch);
                int count = Scratch.Count;
                Scratch.Clear();
                return count;
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError($"LetItGrow: counting the objects at a Scarecrow site failed (non-fatal, treated as unknown). {ex}");
                return -1;
            }
        }

        public static Result Take(Vector3 pos, int ring, ZDOID scarecrowId)
        {
            if (ZDOMan.instance == null || ZoneSystem.instance == null || ZNetScene.instance == null)
            {
                return new Result(false, false, false, 0);
            }

            try
            {
                Vector2s centre = ZoneSystem.GetZone(pos);

                // EVERY zone in the ring, not just the centre one vanilla's own IsAreaReady checks.
                bool zonesLoaded = true;
                for (int y = centre.y - ring; y <= centre.y + ring && zonesLoaded; y++)
                {
                    for (int x = centre.x - ring; x <= centre.x + ring; x++)
                    {
                        if (ZoneSystem.instance.IsZoneLoaded(new Vector2s(x, y))) continue;
                        zonesLoaded = false;
                        break;
                    }
                }

                ZDO scarecrowZdo = ZDOMan.instance.GetZDO(scarecrowId);
                bool built = scarecrowZdo != null && ZNetScene.instance.FindInstance(scarecrowZdo) != null;

                bool heightmapSettled = !Heightmap.HaveQueuedRebuild(pos, (ring + 0.5f) * 64f);

                Scratch.Clear();
                ZoneCompat.FindSector(centre, ring, 0, Scratch);

                return new Result(true, zonesLoaded && heightmapSettled, built, Scratch.Count);
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError($"LetItGrow: checking whether a Scarecrow site had settled failed (non-fatal, treated as not-ready). {ex}");
                return new Result(false, false, false, 0);
            }
        }
    }
}
