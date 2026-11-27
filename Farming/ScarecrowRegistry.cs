using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace LetItGrow.Farming
{
    public readonly struct ScarecrowSite
    {
        public readonly ZDOID Id;
        public readonly Vector3 Pos;

        public ScarecrowSite(ZDOID id, Vector3 pos)
        {
            Id = id;
            Pos = pos;
        }
    }

    // Server-only world-wide discovery of every placed Scarecrow, loaded or not - ZDOMan holds the
    // full ZDO table regardless of which zones are currently instantiated, so this is how
    // ScarecrowKeeper finds farms nobody is standing at. Adapted from AwayFromHome/SiteRegistry.cs,
    // trimmed: no client sync, no admin RPCs - only the server ever runs the keeper rotation (see
    // ScarecrowKeeper.Loop), so nothing else needs to know the full site list.
    public static class ScarecrowRegistry
    {
        private static readonly List<ScarecrowSite> Sites = new List<ScarecrowSite>();
        private static readonly List<ZDO> Scratch = new List<ZDO>();
        private static bool _scanning;
        // Scarecrows added by Track, re-merged after every scan: Track can land while a scan is mid-way,
        // after that scan has already passed the Scarecrow's sector, and the scan's Sites.Clear() would
        // then drop it until the next pass.
        private static readonly Dictionary<ZDOID, Vector3> Tracked = new Dictionary<ZDOID, Vector3>();

        public static IReadOnlyList<ScarecrowSite> GetAllKnownSites() => Sites;

        /// <summary>
        /// Adds a Scarecrow the periodic scan has not reached yet - one placed since the last pass and
        /// linked to a Silo right away. Without this its reservation would vanish from SiloLinks the moment
        /// it unloaded, until the next scan found it.
        /// </summary>
        public static void Track(ZDOID id, Vector3 pos)
        {
            Tracked[id] = pos;
            for (int i = 0; i < Sites.Count; i++)
            {
                if (Sites[i].Id == id) return;
            }
            Sites.Add(new ScarecrowSite(id, pos));
        }

        public static IEnumerator ScanLoop()
        {
            while (true)
            {
                if (ZNet.instance == null || !ZNet.instance.IsServer() || ZDOMan.instance == null)
                {
                    yield return new WaitForSeconds(5f);
                    continue;
                }

                yield return Rescan();
                yield return new WaitForSeconds(Mathf.Max(10f, ConfigManager.AwayTendingScanIntervalSeconds.Value));
            }
        }

        // GetAllZDOsWithPrefabIterative returns TRUE when finished and budgets only a few hundred
        // sectors per call, so it must be pumped across frames rather than spun in a tight loop.
        private static IEnumerator Rescan()
        {
            if (_scanning) yield break;
            _scanning = true;

            Scratch.Clear();
            int index = 0;
            bool done = false;
            int guard = 0;

            while (!done)
            {
                try
                {
                    done = ZDOMan.instance.GetAllZDOsWithPrefabIterative(FarmPrefabManager.ScarecrowPrefabName, Scratch, ref index);
                }
                catch (Exception ex)
                {
                    Plugin.Log.LogError($"LetItGrow: scanning for Scarecrows failed (non-fatal, keeping the previous list). {ex}");
                    _scanning = false;
                    yield break;
                }

                if (++guard > 10000)
                {
                    Plugin.Log.LogError("LetItGrow: Scarecrow scan did not terminate - abandoning this pass.");
                    _scanning = false;
                    yield break;
                }
                if (!done) yield return null;
            }

            Sites.Clear();
            var found = new HashSet<ZDOID>();
            foreach (ZDO z in Scratch)
            {
                if (z != null && found.Add(z.m_uid)) Sites.Add(new ScarecrowSite(z.m_uid, z.GetPosition()));
            }
            var gone = new List<ZDOID>();
            foreach (KeyValuePair<ZDOID, Vector3> pair in Tracked)
            {
                if (found.Contains(pair.Key)) gone.Add(pair.Key);                  // the scan has it now
                else if (ZDOMan.instance.GetZDO(pair.Key) == null) gone.Add(pair.Key);   // torn down
                else Sites.Add(new ScarecrowSite(pair.Key, pair.Value));
            }
            foreach (ZDOID id in gone) Tracked.Remove(id);

            _scanning = false;
        }
    }
}
