using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace LetItGrow.Farming
{
    // Mechanisms 1-2 of the zone anchor (see libs-Tools/IMPLEMENTATIONS/ZoneAnchor.md), adapted from
    // AwayFromHome/ZoneAnchor.cs: keeps a patch of world loaded and its objects instantiated with no
    // player standing in it, so ScarecrowKeeper can visit a farm nobody is near. Only one site is ever
    // anchored at a time - ScarecrowKeeper rotates through its list rather than holding several (one
    // ring-1 anchor already costs roughly one extra player's worth of streaming).
    [HarmonyPatch]
    public static class ZoneAnchor
    {
        public static int Ring => Mathf.Clamp(ConfigManager.AwayTendingRing.Value, 1, 2);

        private static bool _active;
        private static Vector3 _position;

        public static bool IsActive => _active;
        public static Vector3 Position => _position;

        // False, and nothing anchored, when the other mod's keeper already holds overlapping ground:
        // the caller skips this round. See THE SEAL below.
        public static bool Set(Vector3 position)
        {
            if (HeldByOtherMod(position, Ring, out string holder))
            {
                Plugin.Log.LogInfo($"LetItGrow: {holder} is already there - skipping this Scarecrow visit at {position} this round.");
                return false;
            }
            _position = position;
            _active = true;
            return true;
        }

        // ---------------------------------------------------------------- THE SEAL
        // Two keepers never hold the same ground. LetItGrow and AwayFromHome each anchor one site at a
        // time; if the other mod's anchor is active on a ring that overlaps the one we are about to
        // hold, this visit is skipped ("already there? skipping this round") and the rotation moves
        // on. Everything downstream (the de-duplicated CreateObjects feed, unowned compilers, the
        // Awake guard) is defence in depth behind this: with the seal, the two anchors are never even
        // in the same zone, so there is nothing for the rest to catch.
        //
        // Reflection, not a reference: neither mod depends on the other, either can be absent. The
        // other anchor's public statics (IsActive, Position, Ring) are the contract; if they cannot
        // be found the seal logs once and stands down - the four guards behind it still hold.
        private const string OtherAnchorType = "AwayFromHome.ZoneAnchor";
        private const string OtherModName = "AwayFromHome";
        private static bool _otherLookedUp;
        private static PropertyInfo _otherIsActive;
        private static PropertyInfo _otherPosition;
        private static PropertyInfo _otherRing;

        public static bool HeldByOtherMod(Vector3 pos, int ring, out string holder)
        {
            holder = null;
            try
            {
                if (!_otherLookedUp)
                {
                    _otherLookedUp = true;
                    Type other = AccessTools.TypeByName(OtherAnchorType);
                    if (other != null)
                    {
                        const BindingFlags Flags = BindingFlags.Public | BindingFlags.Static;
                        _otherIsActive = other.GetProperty("IsActive", Flags);
                        _otherPosition = other.GetProperty("Position", Flags);
                        _otherRing = other.GetProperty("Ring", Flags);
                        if (_otherIsActive == null || _otherPosition == null)
                        {
                            Plugin.Log.LogWarning($"LetItGrow: {OtherModName} is installed but its zone anchor no longer exposes IsActive/Position - the two keepers cannot see each other's ground. The other guards still hold; update both mods together.");
                        }
                        else
                        {
                            Plugin.Log.LogInfo($"LetItGrow: {OtherModName} is installed - the two keepers will never hold overlapping ground at the same time.");
                        }
                    }
                }
                if (_otherIsActive == null || _otherPosition == null) return false;
                if (!(bool)_otherIsActive.GetValue(null)) return false;

                Vector3 otherPos = (Vector3)_otherPosition.GetValue(null);
                int otherRing = _otherRing != null ? (int)_otherRing.GetValue(null) : 2;
                Vector2s mine = ZoneSystem.GetZone(pos);
                Vector2s theirs = ZoneSystem.GetZone(otherPos);
                int reach = ring + otherRing;
                if (Mathf.Abs(mine.x - theirs.x) <= reach && Mathf.Abs(mine.y - theirs.y) <= reach)
                {
                    holder = $"{OtherModName} (its site at {otherPos}, ring {otherRing})";
                    return true;
                }
                return false;
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError($"LetItGrow: checking whether {OtherModName} holds this ground failed (non-fatal, treated as free). {ex}");
                return false;
            }
        }

        // Cleanup is free: dropping the flag means the very next ZNetScene tick stops appending these
        // sectors, RemoveObjects sweeps the instances through the ordinary vanilla path, and the zones
        // TTL out ~4s later through ZoneSystem.UpdateTTL. Nothing to undo.
        public static void Clear()
        {
            _active = false;
        }

        // Called every ~0.25s while a site is loading/held. At most one NEW zone is built per call -
        // SpawnZone is synchronous, so the ring is spread across ticks. Pokes to zones that already
        // exist are a dictionary lookup and a TTL reset.
        public static void PokeZones()
        {
            if (!_active || ZoneSystem.instance == null) return;
            try
            {
                int ring = Ring;
                Vector2s center = ZoneSystem.GetZone(_position);
                for (int y = center.y - ring; y <= center.y + ring; y++)
                {
                    for (int x = center.x - ring; x <= center.x + ring; x++)
                    {
                        Vector2s candidate = new Vector2s(x, y);

                        // Never force first-time generation of a zone nobody has ever visited.
                        // PokeLocalZone only takes the terrain-generating path (SpawnMode.Full) for a
                        // zone that has NEVER been generated before; that path places Locations, and
                        // Location.SpawnLocation unconditionally drains the GLOBAL
                        // SnapToGround.m_allSnappers list at the end - which can mis-snap an unrelated
                        // trader (Haldor/Hildir/BogWitch) anywhere in the loaded world if it happens to
                        // be mid-instantiation at that exact moment (cross-session report from
                        // tortalportal-30, 2026-08-26, root-caused via the decompiled ZoneSystem
                        // source). An already-generated zone takes SpawnMode.Client instead, which
                        // never reaches PlaceLocations at all - so skipping ungenerated zones costs
                        // nothing for this anchor's actual job (re-loading a Scarecrow's own,
                        // necessarily-already-visited patch of ground) while fully eliminating this
                        // mod's own contribution to that race.
                        if (!ZoneSystem.instance.IsZoneGenerated(candidate)) continue;

                        if (ZoneSystem.instance.PokeLocalZone(candidate)) return;
                    }
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError($"LetItGrow: poking zones for the active Scarecrow visit failed (non-fatal). {ex}");
                _active = false;
            }
        }

        // Appends the anchored sector's ZDOs into the SAME list ZNetScene is about to both instantiate
        // from and sweep everything-not-in-it away with - one append does both jobs.
        [HarmonyPatch(typeof(ZNetScene), nameof(ZNetScene.CreateObjects))]
        [HarmonyPrefix]
        public static void ZNetScene_CreateObjects_Prefix(List<ZDO> currentNearObjects)
        {
            if (!_active) return;
            try
            {
                if (ZDOMan.instance == null || ZoneSystem.instance == null || ZNet.instance == null) return;

                Vector2s anchorZone = ZoneSystem.GetZone(_position);
                Vector2s refZone = ZoneSystem.GetZone(ZNet.instance.GetReferencePosition());
                // ActiveArea is the live near simulation distance (the removed m_activeArea): default 2 on
                // 1.0 and player-raisable, so this back-off grows with the setting. A square bound on
                // purpose - vanilla's own sweep may be a disc inside it, and backing off early only
                // means the dedupe below has nothing to do.
                int overlap = ZoneCompat.ActiveArea + Ring;
                if (Mathf.Abs(anchorZone.x - refZone.x) <= overlap &&
                    Mathf.Abs(anchorZone.y - refZone.y) <= overlap)
                {
                    // Already inside the reference position's own simulated area - vanilla is already
                    // carrying these sectors, appending would double-list the same ZDOs.
                    return;
                }

                // ZONE BY ZONE, AND ONLY ZONES WHOSE TERRAIN ALREADY EXISTS. This used to hand
                // ZNetScene the whole ring (plus a distant band) in one call, the moment the anchor
                // went active - while PokeZones builds the ring's terrain at most one zone per
                // 0.25s tick. So for a couple of seconds every visit, every object in the ring
                // was instantiated over NO ground: TerrainComp woke before its Heightmap and went
                // inert for the whole visit ("could not find hmap" - AwayFromHome counted 1.4
                // MILLION suppressed follow-up null-derefs in one day on the Wonderland server),
                // HearthBelow's voxel loader waited for a heightmap that never came and gave up,
                // and RepairAndCheckTerrain had to patch compilers back up on every single visit.
                // Vanilla never produces this ordering around a player (the zone spawns first,
                // then its ZDOs stream in); gating on the zone's terrain existing restores that
                // order here. Gating on IsZoneLoaded does NOT - see HasTerrain below for why.
                // A zone PokeZones will never build (ungenerated, by design) simply contributes
                // nothing, which is strictly better than a zone full of floating objects.
                //
                // No distant band any more: it was instantiating far rocks and trees as full
                // near-objects, in zones with no terrain, for nothing this anchor's job needs.
                // NEVER LIST A ZDO THAT IS ALREADY IN THE LIST. This is the terrain-wipe bug of
                // 2026-09-04 on the Wonderland server, and it is worth spelling out because the
                // failure is silent and permanent.
                //
                // ZNetScene.CreateObjectsSorted copies every not-yet-Created ZDO out of this list
                // and instantiates each entry WITHOUT re-checking Created between entries. A ZDO
                // that appears twice is therefore instantiated twice - two GameObjects sharing one
                // ZDO. For most prefabs that is a leaked, double-ticking ghost. For the zone's
                // TerrainComp it is fatal: duplicates sharing one ZDO tie on operation count, and
                // vanilla's tie-break keeps the later arrival, so the first-registered copy is the
                // one destroyed (at the second copy's Start, see TerrainCompDoubleGuard) - and
                // because OwnershipClaim had made this server the ZDO's owner, DESTROYS THE ZDO.
                // That ZDO is the zone's only terrain record: every levelled floor, raised path and
                // cultivated bed in 64x64 m, gone, and the pieces standing on that ground collapse
                // when the owner next logs in. Three zones went that way in one tick at 02:34 on 04
                // Sep.
                //
                // How a ZDO got listed twice: a Scarecrow farm and an AwayFromHome Keeper Stone in
                // the same zone. Both mods anchor their site through a prefix on this very method,
                // both append that zone's objects, and neither knew about the other. So: append
                // only what is not already there (whoever put it there), and the Priority.Last
                // prefix below sweeps the list once more after every other mod has had its say.
                Seen.Clear();
                for (int i = 0; i < currentNearObjects.Count; i++)
                {
                    if (currentNearObjects[i] != null) Seen.Add(currentNearObjects[i]);
                }
                for (int y = anchorZone.y - Ring; y <= anchorZone.y + Ring; y++)
                {
                    for (int x = anchorZone.x - Ring; x <= anchorZone.x + Ring; x++)
                    {
                        Vector2s zone = new Vector2s(x, y);
                        if (!HasTerrain(zone)) continue;
                        // ring 0 + distant 0 = exactly this one sector's objects.
                        Scratch.Clear();
                        ZoneCompat.FindSector(zone, 0, 0, Scratch);
                        for (int i = 0; i < Scratch.Count; i++)
                        {
                            ZDO zdo = Scratch[i];
                            if (zdo != null && Seen.Add(zdo)) currentNearObjects.Add(zdo);
                        }
                    }
                }
                Scratch.Clear();
                Seen.Clear();
            }
            catch (Exception ex)
            {
                _active = false;
                Plugin.Log.LogError($"LetItGrow: feeding anchored objects to ZNetScene failed (non-fatal). {ex}");
            }
        }

        // TERRAIN EXISTS - deliberately NOT ZoneSystem.IsZoneLoaded, and the difference took the
        // Wonderland server down three times (OOM-killed 31 Aug, 1 Sep, 5 Sep 2026).
        //
        // IsZoneLoaded(zone) is `m_zones.ContainsKey(zone) && !m_loadingObjectsInZones.ContainsKey(zone)`.
        // The second clause is vanilla's "something in this zone is still streaming its assets in":
        // DungeonGenerator.LoadRoomPrefabsAsync and LocationProxy.SpawnLocation both call
        // ZoneSystem.SetLoadingInZone(zdo) the moment they are instantiated, and clear it only when
        // their rooms/location prefab have finished loading - or in OnDestroy. Around a player this
        // is harmless: vanilla keeps listing the zone's ZDOs and merely defers the lower-priority
        // ones through IsZoneReadyForType until the dungeon is up. Gating OUR feed on it was fatal:
        //
        //   tick N   : zone has terrain, IsZoneLoaded true  -> we list its ZDOs -> CreateObjectsSorted
        //              instantiates the crypt's DungeonGenerator -> Awake -> SetLoadingInZone
        //   tick N+1 : IsZoneLoaded false                    -> we skip the zone -> RemoveObjects
        //              destroys EVERY instance in it, the generator included -> OnDestroy ->
        //              UnsetLoadingInZone
        //   tick N+2 : IsZoneLoaded true again               -> back to tick N
        //
        // So any ring containing a dungeon or a delayed-spawn location re-instantiated and re-destroyed
        // the whole zone every other tick for the entire visit. The live server logged 19,682
        // "Loading dungeon" against 315 "Spawning dungeon" in one 24-hour session (12,000-17,500 a day
        // from 2 Sep, ~600 a day before this gate existed), and its memory climbed ~1 GB/hour from
        // boot to the 30 GB OOM kill with zero players online. Full write-up:
        // libs-Tools/IMPLEMENTATIONS/ZoneAnchor.md, addendum 2026-09-05.
        //
        // What the gate was FOR still holds: it exists so no object is instantiated over ground that
        // does not exist yet (the TerrainComp-with-no-heightmap race). "The zone's root has been
        // spawned" is exactly that condition and nothing more - m_zones gains the key only after
        // SpawnZone succeeded, which requires HeightmapBuilder.IsTerrainReady. Objects whose zone is
        // mid-stream stay listed, exactly as they do around a player, and vanilla's own
        // IsZoneReadyForType ordering takes it from there.
        public static bool HasTerrain(Vector2s zone)
        {
            return ZoneSystem.instance.m_zones.ContainsKey(zone);
        }

        private static readonly List<ZDO> Scratch = new List<ZDO>();
        private static readonly HashSet<ZDO> Seen = new HashSet<ZDO>();
        private static int _dedupedTotal;
        private static float _lastDedupeReportAt = float.NegativeInfinity;

        // The last prefix to run on CreateObjects (Priority.Last), after ours and after any other
        // mod's: if anything at all listed a ZDO twice, collapse it to once before vanilla
        // instantiates. Only while a site is anchored - a client never anchors and never pays for
        // this, and a server with nothing anchored is not in the situation this guards against.
        [HarmonyPatch(typeof(ZNetScene), nameof(ZNetScene.CreateObjects))]
        [HarmonyPrefix]
        [HarmonyPriority(Priority.Last)]
        public static void ZNetScene_CreateObjects_DedupePrefix(List<ZDO> currentNearObjects)
        {
            if (!_active || currentNearObjects == null) return;
            try
            {
                Seen.Clear();
                int write = 0;
                for (int read = 0; read < currentNearObjects.Count; read++)
                {
                    ZDO zdo = currentNearObjects[read];
                    if (zdo == null || !Seen.Add(zdo)) continue;
                    currentNearObjects[write++] = zdo;
                }
                int removed = currentNearObjects.Count - write;
                if (removed > 0)
                {
                    currentNearObjects.RemoveRange(write, removed);
                    _dedupedTotal += removed;
                    if (Time.realtimeSinceStartup - _lastDedupeReportAt > 300f)
                    {
                        _lastDedupeReportAt = Time.realtimeSinceStartup;
                        Plugin.Log.LogWarning(
                            $"LetItGrow: {_dedupedTotal} duplicate ZDO listing(s) removed before ZNetScene could instantiate them twice (another mod is anchoring the same zone as a Scarecrow visit - harmless now, would have wiped terrain before 0.1.3). Reported at most every 5 minutes.");
                    }
                }
                Seen.Clear();
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError($"LetItGrow: de-duplicating ZNetScene's object list failed (non-fatal). {ex}");
            }
        }
    }
}
