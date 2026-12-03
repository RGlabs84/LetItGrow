using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UnityEngine;

namespace LetItGrow.Farming
{
    // THE CLEANUP PATH (0.2.8). The occupancy rule and the replant gate stop a field from stacking
    // any further; they do nothing about a field that already has. One Wonderland farm reached
    // 39,354 standing mushrooms before 0.2.8 (see ScarecrowController's stacking note), and that
    // field still costs ~1 GB of server memory every time anything loads it - which is exactly why
    // the keeper's object cap now refuses to. So the cleanup cannot depend on the zone being
    // loaded, and it is not: it works from the server's ZDO table (positions and prefab hashes are
    // on the ZDO), keeps one crop per spot, and destroys the rest through ZDOMan without ever
    // instantiating a single mushroom. Batched, because 39,000 destroys in one frame would hitch.
    //
    //   letitgrow count <radius> [keep]   - dry run: what a purge with these arguments would remove
    //   letitgrow purge <radius> [keep]   - remove it. Drops nothing, refunds nothing.
    //
    // Run from the console (F5) or chat (/letitgrow ...) while STANDING AT THE FARM - the player's
    // position is the centre. Admin only: the client check is a courtesy, the server re-checks the
    // sender against its adminlist exactly as ScarecrowSettingsRpc does. On a listen server or in
    // singleplayer the host is the server and it runs inline. It NEVER runs on its own: no config
    // toggle, no automatic trigger - a destroy that cannot be undone is a decision a person makes.
    //
    // What counts as "a crop" here is a prefab hash, because that is all a ZDO offers: anything a
    // plantable crop grows INTO that can be picked (Pickable_Carrot, Pickable_Mushroom_JotunPuffs,
    // ...) plus any wild pickable stamped as planted. Wild Jotun Puffs share the grown prefab's
    // hash, so keep >= 1 is what protects a wild patch near the farm: a lone mushroom is never
    // "stacked" and never touched. keep 0 is allowed - it clears every crop pickable in the radius
    // - and is meant to be used only after 'count' has shown exactly what that is.
    [HarmonyPatch]
    public static class CropPurge
    {
        private const string PurgeRpc = "LIG_CropPurge";
        private const float DefaultRadius = 20f;
        private const float MaxRadius = 64f;
        private const int DefaultKeep = 1;
        private const int MaxKeep = 10;
        private const int BatchPerFrame = 500;
        // Stacked crops sit on the same grid cell to the millimetre; half a metre is generous and
        // still finer than any crop's spacing, so two legitimately planted neighbours never share a
        // bucket.
        private const float BucketSize = 0.5f;

        private static bool _running;

        public static void OnZNetStart()
        {
            ZRoutedRpc.instance?.Register<ZPackage>(PurgeRpc, RPC_Purge);
        }

        // ---- the console command (whichever machine the admin is on) ----

        [HarmonyPatch(typeof(Terminal), "InitTerminal")]
        [HarmonyPostfix]
        public static void Terminal_InitTerminal_Postfix()
        {
            try
            {
                new Terminal.ConsoleCommand("letitgrow",
                    "letitgrow pickables - lists the plantable wild pickables, the ones other mods add, and why any is skipped. letitgrow stumps - (server/host) how many felled stumps are waiting to regrow. letitgrow count <radius> [keep] | letitgrow purge <radius> [keep] - admin only. Counts / removes STACKED crop pickables around you (mature crops planted on top of each other), keeping <keep> per spot (default 1). Purge destroys without drops and never runs on its own.",
                    Run, optionsFetcher: () => new List<string> { "pickables", "stumps", "count", "purge" });
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError($"LetItGrow: registering the 'letitgrow' console command failed (non-fatal). {ex}");
            }
        }

        private static void Run(Terminal.ConsoleEventArgs args)
        {
            Terminal terminal = args.Context;
            void Say(string text) => terminal?.AddString("LetItGrow: " + text);

            string sub = args.Length > 1 ? args[1].ToLowerInvariant() : "";
            if (sub == "pickables")
            {
                // Read-only, so no admin check: it only describes this game's own loaded prefabs.
                foreach (string line in NaturePickables.DescribePickables())
                {
                    Say(line);
                }
                return;
            }
            if (sub == "stumps")
            {
                // Read-only. The list lives on the server; a client only has its own (empty) copy.
                Say(ZNet.instance != null && ZNet.instance.IsServer()
                    ? StumpRegrow.Describe()
                    : "the stump list is kept on the server - run this on the server or host.");
                return;
            }
            if (sub != "count" && sub != "purge")
            {
                Say("usage: letitgrow pickables  |  letitgrow count <radius> [keep]  |  letitgrow purge <radius> [keep]  (stand at the farm; radius in metres, keep = crops left per spot, default 1)");
                return;
            }
            bool dryRun = sub == "count";

            if (ZNet.instance == null || ZRoutedRpc.instance == null || Player.m_localPlayer == null)
            {
                Say("join a world and stand at the farm first.");
                return;
            }
            if (!ZNet.instance.LocalPlayerIsAdminOrHost())
            {
                Say("admins only.");
                return;
            }

            float radius = Mathf.Clamp(args.TryParameterFloat(2, DefaultRadius), 1f, MaxRadius);
            int keep = Mathf.Clamp(args.TryParameterInt(3, DefaultKeep), 0, MaxKeep);
            Vector3 pos = Player.m_localPlayer.transform.position;

            try
            {
                if (ZNet.instance.IsServer())
                {
                    Start(ZDOMan.GetSessionID(), pos, radius, keep, dryRun);
                }
                else
                {
                    ZPackage package = new ZPackage();
                    package.Write(pos);
                    package.Write(radius);
                    package.Write(keep);
                    package.Write(dryRun);
                    ZRoutedRpc.instance.InvokeRoutedRPC(PurgeRpc, package);
                }
                Say(dryRun
                    ? $"counting crop pickables within {radius:0} m (spots holding more than {keep})..."
                    : $"purging stacked crop pickables within {radius:0} m, keeping {keep} per spot...");
            }
            catch (Exception ex)
            {
                Say($"could not send the request ({ex.Message}).");
                Plugin.Log.LogError($"LetItGrow: 'letitgrow {sub}' failed (non-fatal). {ex}");
            }
        }

        // ---- server side ----

        private static void RPC_Purge(long sender, ZPackage package)
        {
            if (ZNet.instance == null || !ZNet.instance.IsServer())
            {
                return;
            }
            try
            {
                Vector3 pos = package.ReadVector3();
                float radius = Mathf.Clamp(package.ReadSingle(), 1f, MaxRadius);
                int keep = Mathf.Clamp(package.ReadInt(), 0, MaxKeep);
                bool dryRun = package.ReadBool();

                if (!ScarecrowSettingsRpc.IsAuthorizedAdmin(sender))
                {
                    Plugin.Log.LogWarning($"LetItGrow: refused a crop purge request from a non-admin (peer {sender}).");
                    ScarecrowSettingsRpc.Reply(sender, false, "letitgrow purge: admins only.");
                    return;
                }
                Start(sender, pos, radius, keep, dryRun);
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError($"LetItGrow: {nameof(RPC_Purge)} failed (non-fatal). {ex}");
                ScarecrowSettingsRpc.Reply(sender, false, "Server error running the crop purge.");
            }
        }

        private static void Start(long requester, Vector3 pos, float radius, int keep, bool dryRun)
        {
            if (_running)
            {
                ScarecrowSettingsRpc.Reply(requester, false, "A crop purge is already running - wait for it to finish.");
                return;
            }
            if (Plugin.Instance == null || ZDOMan.instance == null || ZoneSystem.instance == null)
            {
                ScarecrowSettingsRpc.Reply(requester, false, "The world is not ready for a crop purge.");
                return;
            }
            Plugin.Instance.StartCoroutine(RunPurge(requester, pos, radius, keep, dryRun));
        }

        private static long BucketKey(Vector3 p) =>
            ((long)Mathf.FloorToInt(p.x / BucketSize) << 32) ^ (uint)Mathf.FloorToInt(p.z / BucketSize);

        private static IEnumerator RunPurge(long requester, Vector3 pos, float radius, int keep, bool dryRun)
        {
            _running = true;
            try
            {
                // 1. Every crop pickable in the disc, off the ZDO table. The ring covers any zone
                //    the disc can touch.
                List<ZDO> sector = new List<ZDO>();
                Dictionary<long, List<ZDOID>> spots = new Dictionary<long, List<ZDOID>>();
                Dictionary<int, int> byPrefab = new Dictionary<int, int>();
                int candidates = 0;
                try
                {
                    int ring = Mathf.CeilToInt(radius / 64f) + 1;
                    ZoneCompat.FindSector(ZoneSystem.GetZone(pos), ring, 0, sector);
                    float sq = radius * radius;
                    foreach (ZDO zdo in sector)
                    {
                        if (zdo == null || !zdo.IsValid())
                        {
                            continue;
                        }
                        int prefab = zdo.GetPrefab();
                        if (!NaturePickables.IsPlanted(zdo) && !CropRegistry.IsGrownCropPickable(prefab))
                        {
                            continue;
                        }
                        Vector3 p = zdo.GetPosition();
                        float dx = p.x - pos.x, dz = p.z - pos.z;
                        if (dx * dx + dz * dz > sq)
                        {
                            continue;
                        }
                        candidates++;
                        long key = BucketKey(p);
                        if (!spots.TryGetValue(key, out List<ZDOID> spot))
                        {
                            spots[key] = spot = new List<ZDOID>();
                        }
                        spot.Add(zdo.m_uid);
                    }
                }
                catch (Exception ex)
                {
                    Plugin.Log.LogError($"LetItGrow: scanning for stacked crops failed (nothing destroyed). {ex}");
                    ScarecrowSettingsRpc.Reply(requester, false, "Crop purge: the scan failed, nothing was destroyed (see the server log).");
                    yield break;
                }

                // 2. Everything beyond `keep` on any one spot is stacked. Recorded by ZDOID, never
                //    by reference: a ZDO destroyed by anything else mid-purge (a player picking it,
                //    say) goes back to ZDOMan's pool and its object can be handed to a brand new
                //    ZDO before this loop reaches it - the id is the only thing safe to hold.
                List<ZDOID> doomed = new List<ZDOID>();
                int stackedSpots = 0;
                foreach (List<ZDOID> spot in spots.Values)
                {
                    if (spot.Count <= keep)
                    {
                        continue;
                    }
                    stackedSpots++;
                    for (int i = keep; i < spot.Count; i++)
                    {
                        doomed.Add(spot[i]);
                    }
                }

                string where = $"within {radius:0} m of ({pos.x:0}, {pos.z:0})";
                if (dryRun)
                {
                    foreach (ZDOID id in doomed)
                    {
                        ZDO zdo = ZDOMan.instance.GetZDO(id);
                        if (zdo != null)
                        {
                            byPrefab.TryGetValue(zdo.GetPrefab(), out int n);
                            byPrefab[zdo.GetPrefab()] = n + 1;
                        }
                    }
                    string summary = $"{candidates} crop pickable(s) {where} on {spots.Count} spot(s); {doomed.Count} of them stacked beyond {keep} per spot on {stackedSpots} spot(s){Breakdown(byPrefab)}. 'letitgrow purge {radius:0} {keep}' would remove those {doomed.Count}.";
                    Plugin.Log.LogInfo($"LetItGrow: crop count - {summary}");
                    ScarecrowSettingsRpc.Reply(requester, true, $"Crop count: {summary}");
                    yield break;
                }

                if (doomed.Count == 0)
                {
                    Plugin.Log.LogInfo($"LetItGrow: crop purge - nothing stacked beyond {keep} per spot {where} ({candidates} crop pickable(s) on {spots.Count} spot(s)); nothing destroyed.");
                    ScarecrowSettingsRpc.Reply(requester, true, $"Crop purge: nothing stacked beyond {keep} per spot {where} - nothing destroyed.");
                    yield break;
                }

                // 3. Destroy, in batches, as the owner - ZDOMan.DestroyZDO is a no-op for anyone
                //    else. The destroy is routed to every peer, so a client standing at the farm
                //    sees the stack vanish; nothing drops, because nothing is picked.
                Plugin.Log.LogWarning($"LetItGrow: crop purge STARTED by peer {requester} - removing {doomed.Count} stacked crop pickable(s) on {stackedSpots} spot(s) {where}, keeping {keep} per spot, {BatchPerFrame} per frame.");
                long me = ZDOMan.GetSessionID();
                int destroyed = 0, gone = 0;
                for (int i = 0; i < doomed.Count; i++)
                {
                    ZDO zdo = ZDOMan.instance.GetZDO(doomed[i]);
                    if (zdo == null || !zdo.IsValid())
                    {
                        gone++;
                        continue;
                    }
                    byPrefab.TryGetValue(zdo.GetPrefab(), out int n);
                    byPrefab[zdo.GetPrefab()] = n + 1;
                    zdo.SetOwner(me);
                    ZDOMan.instance.DestroyZDO(zdo);
                    destroyed++;
                    if (destroyed % BatchPerFrame == 0)
                    {
                        Plugin.Log.LogInfo($"LetItGrow: crop purge - {destroyed}/{doomed.Count} destroyed...");
                        yield return null;
                    }
                }

                string done = $"removed {destroyed} stacked crop pickable(s) on {stackedSpots} spot(s) {where}, kept {keep} per spot{Breakdown(byPrefab)}{(gone > 0 ? $"; {gone} were already gone" : "")}.";
                Plugin.Log.LogWarning($"LetItGrow: crop purge FINISHED - {done}");
                ScarecrowSettingsRpc.Reply(requester, true, $"Crop purge: {done}");
            }
            finally
            {
                _running = false;
            }
        }

        private static string Breakdown(Dictionary<int, int> byPrefab)
        {
            if (byPrefab.Count == 0)
            {
                return "";
            }
            return " (" + string.Join(", ", byPrefab
                .OrderByDescending(kv => kv.Value)
                .Select(kv => $"{ZNetScene.instance?.GetPrefab(kv.Key)?.name ?? kv.Key.ToString()} x{kv.Value}")) + ")";
        }
    }
}
