using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace LetItGrow.Farming
{
    // The rotation: visits each known Scarecrow in turn, force-loads its zone, claims ownership of it
    // (and its linked Silo, and any nearby crops), holds it long enough for the Scarecrow's own
    // InvokeRepeating Tick() to fire at least once, then releases and moves to the next. Adapted from
    // AwayFromHome/KeeperManager.cs, trimmed for this mod's much smaller "site": no livestock pinning,
    // no per-player caps, and no production-catchup - ScarecrowController.Tick runs on Unity's real
    // frame time via InvokeRepeating, not Valheim's freezable world clock, so it needs somewhere to
    // run and long enough to do it, never a catch-up credit (see AwayFromHome/ProductionCatchUp.cs's
    // own header for why that distinction matters - it's specifically for clock-keyed systems like
    // Smelter, which this isn't). Also no SectorSubscription: ONLY THE SERVER ever runs this loop, and
    // the server already holds every ZDO in the world regardless of which zones are instantiated.
    public static class ScarecrowKeeper
    {
        private const int SettledPolls = 6;
        private const float PollInterval = 0.25f;

        private static Coroutine _routine;
        private static volatile bool _wantRunning;

        // Per-site memory for the two guards below, keyed by the Scarecrow's ZDOID (stable across
        // the instance being destroyed and re-created every visit). Cleared with the world.
        private static readonly Dictionary<ZDOID, int> IdleSkipLaps = new Dictionary<ZDOID, int>();
        private static readonly Dictionary<ZDOID, float> CapWarnedAt = new Dictionary<ZDOID, float>();
        private const float CapWarningInterval = 600f;

        public static void Start()
        {
            if (_routine != null) return;
            _wantRunning = true;
            _routine = Plugin.Instance.StartCoroutine(Loop());
            Plugin.Log.LogInfo("LetItGrow: Scarecrow away-tending keeper started.");
        }

        // StopCoroutine does not dispose the iterator's `finally` - it only unschedules it - so
        // teardown is an explicit, idempotent call here rather than left to a `finally` a stop request
        // might never actually reach.
        public static void Stop()
        {
            _wantRunning = false;
            if (_routine != null && Plugin.Instance != null)
            {
                Plugin.Instance.StopCoroutine(_routine);
            }
            _routine = null;
            ZoneAnchor.Clear();
            IdleSkipLaps.Clear();
            CapWarnedAt.Clear();
            Plugin.Log.LogInfo("LetItGrow: Scarecrow away-tending keeper stopped.");
        }

        private static bool Enabled() => ConfigManager.EnableAutomation.Value && ConfigManager.AwayTendingEnabled.Value;

        private static IEnumerator Loop()
        {
            while (_wantRunning)
            {
                if (!Enabled() || ZNet.instance == null)
                {
                    yield return new WaitForSeconds(2f);
                    continue;
                }

                // ONLY THE SERVER TENDS. A dedicated server already holds every ZDO in the world; a
                // listen-server host is "the server" too. Clients stand down here - a Scarecrow near a
                // connected client already ticks on its own via the normal loaded-zone path, and
                // having both a client and the server rotate through far sites is an ownership
                // tug-of-war for no extra reach (AwayFromHome's own v1.0.0 test found exactly this).
                if (!ZNet.instance.IsServer())
                {
                    ZoneAnchor.Clear();
                    yield return new WaitForSeconds(5f);
                    continue;
                }

                IReadOnlyList<ScarecrowSite> sites = ScarecrowRegistry.GetAllKnownSites();
                if (sites.Count == 0)
                {
                    yield return new WaitForSeconds(5f);
                    continue;
                }

                float lapStarted = Time.realtimeSinceStartup;

                // Snapshotted: holds one site across many yield returns while a rescan can replace the
                // registry's live list at any time.
                foreach (ScarecrowSite site in new List<ScarecrowSite>(sites))
                {
                    if (!_wantRunning || !Enabled()) break;
                    yield return HoldSite(site);
                }

                float lapTook = Time.realtimeSinceStartup - lapStarted;
                float rest = ConfigManager.AwayTendingMinimumCycleSeconds.Value - lapTook;
                if (rest > 0f)
                {
                    float wakeAt = Time.realtimeSinceStartup + rest;
                    while (Time.realtimeSinceStartup < wakeAt && _wantRunning && Enabled())
                    {
                        yield return new WaitForSeconds(1f);
                    }
                }
            }
            _routine = null;
        }

        // Not an iterator - a plain method, so it is free to try/catch around calls an iterator's own
        // try/finally cannot guard directly. Fails safe: any exception here reads as "not ready yet".
        private static bool IsSiteReady(Vector3 pos, ZDOID id, int lastTotal, out SiteSettle.Result result)
        {
            try
            {
                result = SiteSettle.Take(pos, ZoneAnchor.Ring, id);
                return result.Ready && result.Total > 0 && result.Total == lastTotal;
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError($"LetItGrow: checking Scarecrow site readiness failed (non-fatal, treated as not-ready). {ex}");
                result = default;
                return false;
            }
        }

        // ---------------------------------------------------------------- GUARD 1: IDLE SITES
        // A farm the last visit found stuck - every tick of it did nothing, could plant nothing,
        // and either had its harvest held by full Silos or nothing in the ground at all - is
        // skipped for the next K laps. Force-loading a site that has nothing to do is the one
        // cost away tending can drop entirely. A player arriving at the farm ends the skip: they
        // are the intervention the farm was waiting for (emptying a Silo, adding seeds, flipping
        // the switch), and the parking logic below wants the farm ticking while they watch.
        private static bool SkippedAsIdle(ScarecrowSite site)
        {
            if (!IdleSkipLaps.TryGetValue(site.Id, out int laps) || laps <= 0) return false;

            if (AnyPeerNear(site.Pos, AttendedHoldRange))
            {
                IdleSkipLaps.Remove(site.Id);
                Plugin.Log.LogInfo($"LetItGrow: a player is at the idle Scarecrow at {site.Pos} - ending its skip early and tending it this lap.");
                return false;
            }

            IdleSkipLaps[site.Id] = laps - 1;
            if (ConfigManager.DebugLogging.Value)
            {
                Plugin.Log.LogInfo($"LetItGrow: skipping the idle Scarecrow at {site.Pos} this lap ({laps - 1} more lap(s) to go).");
            }
            FarmStatsExport.ReportSite(site.Id, site.Pos, $"skipped this lap - idle, {laps - 1} skip lap(s) left",
                SiteSettle.CountRingObjects(site.Pos, ZoneAnchor.Ring), laps - 1);
            return true;
        }

        // ---------------------------------------------------------------- GUARD 2: OBJECT CAP
        // THE HARD GUARD, and the one that makes the 0.2.7 leak impossible to re-create however a
        // field got big. Force-loading a site instantiates EVERY object in its ring and destroys
        // them all again when the visit ends, and Unity does not hand all of that memory back
        // (the per-instantiation retention is still unpinned - libs-Tools/IMPLEMENTATIONS/
        // ZoneAnchor.md, 2026-09-05 addendum). With ~9 visits an hour per site, the lever is the
        // volume of churn: one farm at 39,354 stacked mushrooms cost the Wonderland server ~1 GB
        // of RSS per visit and an OOM kill a night with nobody online. So the ring's objects are
        // COUNTED before anything is loaded - straight off the ZDO table, no instantiation - and a
        // site over the cap is refused. It stays in the rotation and is re-counted every lap, so
        // it resumes the moment the field is cleared or the cap raised.
        private static bool UnderObjectCap(ScarecrowSite site, out int objects)
        {
            objects = SiteSettle.CountRingObjects(site.Pos, ZoneAnchor.Ring);
            int cap = ConfigManager.AwayTendingMaxObjectsPerSite.Value;
            if (objects <= cap) // -1 (could not count) tends as before rather than refusing blind
            {
                CapWarnedAt.Remove(site.Id);
                return true;
            }

            float now = Time.realtimeSinceStartup;
            if (!CapWarnedAt.TryGetValue(site.Id, out float warnedAt) || now - warnedAt >= CapWarningInterval)
            {
                CapWarnedAt[site.Id] = now;
                float lapSeconds = Mathf.Max(ConfigManager.AwayTendingMinimumCycleSeconds.Value, 60f);
                Plugin.Log.LogWarning(
                    $"LetItGrow: NOT tending the Scarecrow at {site.Pos} headless - its zones hold {objects} objects (cap {cap}, 'Max Objects Per Site'). " +
                    $"Tending it would instantiate all of them ~{Mathf.RoundToInt(3600f / lapSeconds)}x/hour and the server cannot afford that. " +
                    "Harvest or clear the field ('letitgrow count' then 'letitgrow purge' as an admin standing at it) or raise the cap; it is re-checked every lap. Reported at most every 10 minutes.");
            }
            FarmStatsExport.ReportSite(site.Id, site.Pos, $"REFUSED - {objects} objects in its zones, above the {cap} cap", objects, 0);
            return false;
        }

        // The visit's verdict for GUARD 1, taken after the anchor is released: every tick stuck
        // and at least one tick seen means the farm has nothing to do until someone intervenes.
        private static void CloseVisit(ScarecrowSite site, string note, int objects)
        {
            int skipLaps = ConfigManager.AwayTendingIdleSkipLaps.Value;
            int lapsLeft = 0;
            if (ScarecrowController.EndVisit(site.Id, out int ticks, out int stuckTicks, out string reason)
                && ticks > 0 && stuckTicks == ticks && skipLaps > 0)
            {
                IdleSkipLaps[site.Id] = skipLaps;
                lapsLeft = skipLaps;
                note = $"idle - {reason}; skipping the next {skipLaps} lap(s)";
                Plugin.Log.LogInfo($"LetItGrow: the Scarecrow at {site.Pos} had nothing to do this visit ({reason}) - skipping it for the next {skipLaps} lap(s); a player at the farm ends the skip early.");
            }
            FarmStatsExport.ReportSite(site.Id, site.Pos, note, objects, lapsLeft);
        }

        private static IEnumerator HoldSite(ScarecrowSite site)
        {
            if (SkippedAsIdle(site)) yield break;
            if (!UnderObjectCap(site, out int objects)) yield break;

            ScarecrowController.BeginVisit(site.Id);

            // The seal: refused (and logged) when AwayFromHome's keeper already holds this ground.
            if (!ZoneAnchor.Set(site.Pos))
            {
                ScarecrowController.EndVisit(site.Id, out _, out _, out _);
                FarmStatsExport.ReportSite(site.Id, site.Pos, "yielded to AwayFromHome's keeper this lap", objects, 0);
                yield break;
            }

            string visitNote = "visited";
            try
            {
                float deadline = Time.realtimeSinceStartup + ConfigManager.AwayTendingSettleTimeoutSeconds.Value;
                int settledStreak = 0;
                int lastTotal = -1;

                while (Time.realtimeSinceStartup < deadline)
                {
                    if (ZNet.instance == null || ZoneSystem.instance == null || ZDOMan.instance == null || ZNetScene.instance == null)
                    {
                        yield return null;
                        continue;
                    }

                    ZoneAnchor.PokeZones();

                    bool ready = IsSiteReady(site.Pos, site.Id, lastTotal, out SiteSettle.Result result);
                    lastTotal = result.Total;
                    settledStreak = ready ? settledStreak + 1 : 0;
                    if (settledStreak >= SettledPolls) break;

                    yield return new WaitForSeconds(PollInterval);
                }

                if (settledStreak < SettledPolls)
                {
                    // A site skipped every rotation is a real fault worth seeing - always logged, not
                    // only under verbose debug logging.
                    Plugin.Log.LogWarning($"LetItGrow: a Scarecrow at {site.Pos} did not settle within {ConfigManager.AwayTendingSettleTimeoutSeconds.Value:0}s; skipping this pass, will retry next rotation.");
                    visitNote = "did not settle in time - skipped this lap";
                    yield break; // finally below still clears the anchor
                }

                // BEFORE the dwell, and only once - the site has just settled, so nothing here has had
                // a chance to fall through unbuilt terrain yet.
                OwnershipClaim.ClaimPass(site.Pos, ZoneAnchor.Ring);

                // Hold long enough for the Scarecrow's own InvokeRepeating Tick() to fire at least
                // once. The keeper never calls harvest/replant logic directly - ScarecrowController
                // already self-claims (ClaimIfOwnerDisconnected treats an unowned ZDO the same as an
                // abandoned one) and runs its own pass the moment it ticks; this just gives it
                // somewhere to run and long enough to do it.
                float dwell = Mathf.Max(ConfigManager.AwayTendingDwellSeconds.Value, ConfigManager.ScarecrowTickInterval.Value + 2f);
                float holdDeadline = Time.realtimeSinceStartup + dwell;
                while (Time.realtimeSinceStartup < holdDeadline)
                {
                    ZoneAnchor.PokeZones();
                    yield return null;
                }

                // PARK while a player is standing at this farm. The old assumption ("a Scarecrow
                // near a connected client ticks on its own via the normal loaded-zone path") is
                // only true on a listen server: a DEDICATED server never instantiates the world
                // around its peers - the nearby client simulates the zone, and that client stands
                // down by design. So without this hold, a watched farm ran only during these brief
                // rotation visits (~15s out of every ~2min - observed live as "the field never
                // fills up and drops pile up while I stand here"). Capped per stay so a multi-farm
                // rotation still gets around; a farm with a player at it re-parks on the next lap
                // within seconds.
                float parkDeadline = Time.realtimeSinceStartup + ConfigManager.AwayTendingMinimumCycleSeconds.Value;
                bool parked = false;
                while (_wantRunning && Enabled() && Time.realtimeSinceStartup < parkDeadline
                       && AnyPeerNear(site.Pos, AttendedHoldRange))
                {
                    if (!parked)
                    {
                        parked = true;
                        if (ConfigManager.DebugLogging.Value)
                        {
                            Plugin.Log.LogInfo($"LetItGrow: keeper parking at Scarecrow {site.Pos} - a player is at the farm.");
                        }
                    }
                    ZoneAnchor.PokeZones();
                    yield return null;
                }
            }
            finally
            {
                ZoneAnchor.Clear();
                CloseVisit(site, visitNote, objects);
            }
        }

        // "At the farm" reach for parking: beyond any Scarecrow radius (capped well below this)
        // and roughly a zone across, so automation visibly runs for anyone close enough to watch
        // the field, without parking for someone merely passing within view distance.
        private const float AttendedHoldRange = 64f;

        private static bool AnyPeerNear(Vector3 pos, float range)
        {
            try
            {
                List<ZNetPeer> peers = ZNet.instance.GetPeers();
                for (int i = 0; i < peers.Count; i++)
                {
                    ZNetPeer peer = peers[i];
                    if (peer != null && peer.IsReady() && Vector3.Distance(peer.GetRefPos(), pos) <= range)
                    {
                        return true;
                    }
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError($"LetItGrow: peer-proximity check failed (non-fatal, treated as nobody near). {ex}");
            }
            return false;
        }
    }
}
