using System;
using System.Collections.Generic;
using UnityEngine;

namespace LetItGrow.Farming
{
    // Adapted from AwayFromHome/OwnershipClaim.cs. Objects instantiated in an anchored zone are
    // UNOWNED - vanilla assigns simulation ownership by peer proximity, and no peer is near a farm the
    // keeper is holding - so the Scarecrow, its linked Farm Silo and any nearby crop Pickables all need
    // ownership claimed before anything on them actually runs or persists correctly. Claims only the
    // unowned/abandoned - a live player's ZDO is never touched, wherever they are on the map.
    public static class OwnershipClaim
    {
        private static readonly List<ZDO> Scratch = new List<ZDO>();
        private static readonly int TerrainCompilerPrefab = "_TerrainCompiler".GetStableHashCode();

        // Valheim never releases ownership of a persistent ZDO when its owner disconnects, so "claim
        // only the unowned" is too strict on its own - a Scarecrow last touched by a player who has
        // since logged off would otherwise read as "owned by someone else" forever. Staleness is
        // checked against the current peer list, the same test ZDOMan.IsPeerConnected makes for
        // non-persistent ZDOs (which persistent ones are deliberately exempt from).
        private static bool IsAbandoned(long owner, long myId)
        {
            if (owner == 0L || owner == myId) return true;
            if (ZNet.instance == null) return false; // no way to tell - assume it is someone's

            List<ZNetPeer> peers = ZNet.instance.GetPeers();
            if (peers == null) return false;

            for (int i = 0; i < peers.Count; i++)
            {
                if (peers[i] != null && peers[i].m_uid == owner) return false;
            }

            return true;
        }

        // NEVER creatures. Owning a Character makes this machine simulate it: MonsterAI runs on the
        // owner, and nothing in that AI checks ZNetScene.OutsideActiveArea (only WearNTear,
        // SpawnArea and StaticPhysics do). So a claimed greydwarf at a farm nobody is standing at
        // would hunt, path and swing at the farm's pieces for the length of every keeper visit -
        // and a Farm Silo is a 100-health wood chest. This mod's job at a site is the Scarecrow,
        // the silo, the crops and the loose drops (all of which need ownership to grow, persist or
        // be swept); creatures it leaves exactly as vanilla leaves them where no player is: frozen.
        // Tamed livestock included - that is AwayFromHome's department, and its own claim pass
        // covers any Keeper Stone site that overlaps a farm.
        private static readonly Dictionary<int, bool> CreatureByPrefab = new Dictionary<int, bool>();

        private static bool IsCreature(int prefabHash)
        {
            if (CreatureByPrefab.TryGetValue(prefabHash, out bool creature)) return creature;

            creature = false;
            if (ZNetScene.instance != null)
            {
                GameObject prefab = ZNetScene.instance.GetPrefab(prefabHash);
                creature = prefab != null && prefab.GetComponent<Character>() != null;
            }
            CreatureByPrefab[prefabHash] = creature;
            return creature;
        }

        // Hard rule, not a tuning choice: an owned Rigidbody on terrain that has not finished building
        // falls through the world, and ZSyncTransform writes the owner's transform into the ZDO every
        // frame - it saves itself falling. Never call this before the site has settled.
        public static int ClaimPass(Vector3 pos, int ring)
        {
            if (ZDOMan.instance == null || ZoneSystem.instance == null) return 0;
            try
            {
                Scratch.Clear();
                ZoneCompat.FindSector(ZoneSystem.GetZone(pos), ring, 0, Scratch);
                long myId = ZDOMan.GetSessionID();
                int claimed = 0;

                foreach (ZDO zdo in Scratch)
                {
                    if (zdo == null || !zdo.Persistent) continue;
                    if (zdo.HasOwner() && !IsAbandoned(zdo.GetOwner(), myId)) continue;
                    if (IsCreature(zdo.GetPrefab())) continue;
                    // Never own a zone's terrain record. Nothing a Scarecrow does needs to WRITE
                    // terrain (reading it - CheckLoad, IsCultivated - needs no owner), and an
                    // owned compiler is the one thing that turns vanilla's "found another terrain
                    // compiler, removing it" from a harmless GameObject swap into ZDOMan.DestroyZDO
                    // on the zone's only terrain data. See ZoneAnchor for the day that happened.
                    if (zdo.GetPrefab() == TerrainCompilerPrefab) continue;
                    zdo.SetOwner(myId);
                    claimed++;
                }

                return claimed;
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError($"LetItGrow: claiming ownership at a held Scarecrow site failed (non-fatal). {ex}");
                return 0;
            }
        }
    }
}
