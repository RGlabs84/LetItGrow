using System;
using System.Collections.Generic;
using UnityEngine;

namespace LetItGrow.Farming
{
    // Server-authoritative Scarecrow configuration, the AwayFromHome SiteRegistry pattern. The UI
    // (any client) never writes the Scarecrow's ZDO directly - a non-owner ZDO write doesn't
    // replicate, and with the server owning every Scarecrow (see ScarecrowController.Tick) it would
    // be silently overwritten anyway. Instead the client sends the full desired settings block as a
    // routed RPC; THE SERVER is where the rules bind: it re-validates the sender (the piece's
    // creator, or an admin - the client-side check is a courtesy that a patched client can skip),
    // re-clamps every field against ITS OWN synced config, writes as owner so the change
    // replicates, and replies with a toast. Sent as one full-state block rather than per-field
    // deltas so a lost packet can never leave the ZDO half-updated.
    //
    // WIRE FORMAT CHANGED IN 0.3.0 (the area: shape, half-width, half-length, yaw replace the lone
    // radius), and that is why 0.3.0 raises MinimumRequiredVersion to 0.3.0. ZPackage fields are read
    // positionally, so an old client's block would be mis-read by a new server - every field after the
    // radius shifted - and a new client's block would be mis-read by an old one. ServerSync keeps the two
    // apart rather than this file guessing which layout arrived.
    public static class ScarecrowSettingsRpc
    {
        private const string ConfigureRpc = "LIG_ScarecrowConfigure";
        private const string ReplyRpc = "LIG_ScarecrowReply";
        private const string LinkRpc = "LIG_SiloLink";

        public static void OnZNetStart()
        {
            if (ZRoutedRpc.instance == null)
            {
                return;
            }
            ZRoutedRpc.instance.Register<ZPackage>(ConfigureRpc, RPC_Configure);
            ZRoutedRpc.instance.Register<bool, string>(ReplyRpc, RPC_Reply);
            ZRoutedRpc.instance.Register<ZPackage>(LinkRpc, RPC_Link);
        }

        // ---- client side ----

        public static void Request(ScarecrowController target, string crop, bool enabled,
            FarmShape shape, float halfX, float halfZ, float yaw, float siloRange, int seedsPerPlant, int minReserve, int seedRatio)
        {
            ZNetView view = target != null ? target.GetComponent<ZNetView>() : null;
            if (view == null || !view.IsValid() || ZRoutedRpc.instance == null)
            {
                return;
            }

            ZPackage package = new ZPackage();
            package.Write(view.GetZDO().m_uid);
            package.Write(crop ?? "");
            package.Write(enabled);
            package.Write((int)shape);
            package.Write(halfX);
            package.Write(halfZ);
            package.Write(yaw);
            package.Write(siloRange);
            package.Write(seedsPerPlant);
            package.Write(minReserve);
            package.Write(seedRatio);

            // The parameterless-target overload routes to the server; on a hosting client or in
            // singleplayer the server is this machine and the handler runs inline.
            try
            {
                ZRoutedRpc.instance.InvokeRoutedRPC(ConfigureRpc, package);
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError($"LetItGrow: sending a Scarecrow settings change failed (non-fatal). {ex}");
            }
        }

        // ---- server side ----

        private static void RPC_Configure(long sender, ZPackage package)
        {
            if (ZNet.instance == null || !ZNet.instance.IsServer())
            {
                return;
            }

            try
            {
                ZDOID id = package.ReadZDOID();
                string crop = package.ReadString();
                bool enabled = package.ReadBool();
                FarmShape shape = (FarmShape)package.ReadInt();
                float halfX = package.ReadSingle();
                float halfZ = package.ReadSingle();
                float yaw = package.ReadSingle();
                float siloRange = package.ReadSingle();
                int seedsPerPlant = package.ReadInt();
                int minReserve = package.ReadInt();
                int seedRatio = package.ReadInt();

                ZDO zdo = ZDOMan.instance?.GetZDO(id);
                if (zdo == null)
                {
                    Reply(sender, false, "That Scarecrow no longer exists.");
                    return;
                }

                if (!IsAuthorizedAdmin(sender) && !IsSenderTheCreator(sender, zdo))
                {
                    Reply(sender, false, "That Scarecrow is not yours to configure.");
                    return;
                }

                // Every field re-derived against the SERVER's config, never trusted. An empty crop
                // means "none"; a non-empty one must resolve to something that actually grows.
                if (!string.IsNullOrEmpty(crop))
                {
                    GameObject prefab = CropRegistry.FindPiecePrefab(crop);
                    if (prefab == null || (prefab.GetComponent<Plant>() == null && !NaturePickables.IsNaturePiece(prefab)))
                    {
                        Reply(sender, false, "That crop is not plantable on this server.");
                        return;
                    }
                }

                // Shape, size and rotation clamped together: the cap bounds the area's farthest point,
                // so a box's two sides limit each other and cannot be clamped one at a time.
                FarmArea.Clamp(ref shape, ref halfX, ref halfZ, ref yaw, ConfigManager.MaxScanRadius.Value);
                // Negative = "not changed by this request": only the Silo Range stepper sends a value.
                // Writing the current effective range on every save would pin a pre-0.3.0 Scarecrow to
                // today's 'Silo Link Range', so a later server change would no longer reach it.
                bool writeSiloRange = siloRange >= 0f;
                if (writeSiloRange) siloRange = SiloLinks.ClampRange(siloRange);
                seedsPerPlant = Mathf.Clamp(seedsPerPlant, 1, 20);
                minReserve = Mathf.Clamp(minReserve, 0, 200);
                seedRatio = Mathf.Clamp(seedRatio, 0, 20);

                zdo.SetOwner(ZDOMan.GetSessionID()); // write from the owner so the change replicates
                zdo.Set("lig_crop", crop);
                zdo.Set("lig_enabled", enabled);
                zdo.Set(ScarecrowController.ShapeKey, (int)shape);
                zdo.Set(ScarecrowController.RadiusKey, halfX);
                zdo.Set(ScarecrowController.HalfZKey, halfZ);
                zdo.Set(ScarecrowController.YawKey, yaw);
                if (writeSiloRange) zdo.Set(SiloLinks.SiloRangeKey, siloRange);
                zdo.Set("lig_seedsPerPlant", seedsPerPlant);
                zdo.Set("lig_minReserve", minReserve);
                zdo.Set("lig_seedRatio", seedRatio);

                FarmArea saved = new FarmArea(shape, zdo.GetPosition(), halfX, halfZ, yaw);
                Reply(sender, true, $"Scarecrow settings saved - farming a {saved.Describe()}.");
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError($"LetItGrow: {nameof(RPC_Configure)} failed (non-fatal). {ex}");
                Reply(sender, false, "Server error saving Scarecrow settings.");
            }
        }

        // ---- links (0.3.0) ----
        //
        // One message for every link change, from either panel:
        //   link=true            link this Scarecrow to this Silo
        //   link=false           unlink this Scarecrow from the Silo at this position (the Silo may be gone)
        //   clearAll + Scarecrow unlink every Silo from this Scarecrow
        //   clearAll + no Scarecrow  unlink this Silo from every Scarecrow that linked it
        // The Silo travels as BOTH its ZDOID (valid this session, so the server can check what it is and
        // who built it) and its position (the stored link, which still names a Silo that has been torn
        // down). See SiloLinks for why links are positions.
        //
        // WHO MAY: linking reserves a Silo, so it needs a say over BOTH pieces - their builder, or an
        // admin. Unlinking only gives something back, so a say over EITHER piece is enough: a Silo's
        // builder can always free their Silo from someone else's Scarecrow, and a Scarecrow's builder can
        // always drop a Silo.
        public static void RequestLink(ScarecrowController scarecrow, FarmSilo silo, Vector3 siloPos, bool link, bool clearAll = false)
        {
            if (ZRoutedRpc.instance == null)
            {
                return;
            }

            ZDO scarecrowZdo = scarecrow != null ? scarecrow.GetZdo() : null;
            ZNetView siloView = silo != null ? silo.GetComponent<ZNetView>() : null;
            ZPackage package = new ZPackage();
            package.Write(scarecrowZdo != null ? scarecrowZdo.m_uid : ZDOID.None);
            package.Write(siloView != null && siloView.IsValid() ? siloView.GetZDO().m_uid : ZDOID.None);
            package.Write(siloPos);
            package.Write(link);
            package.Write(clearAll);
            try
            {
                ZRoutedRpc.instance.InvokeRoutedRPC(LinkRpc, package);
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError($"LetItGrow: sending a Silo link change failed (non-fatal). {ex}");
            }
        }

        private static void RPC_Link(long sender, ZPackage package)
        {
            if (ZNet.instance == null || !ZNet.instance.IsServer())
            {
                return;
            }

            try
            {
                ZDOID scarecrowId = package.ReadZDOID();
                ZDOID siloId = package.ReadZDOID();
                Vector3 siloPos = package.ReadVector3();
                bool link = package.ReadBool();
                bool clearAll = package.ReadBool();

                ZDO scarecrow = scarecrowId.IsNone() ? null : ZDOMan.instance?.GetZDO(scarecrowId);
                ZDO silo = siloId.IsNone() ? null : ZDOMan.instance?.GetZDO(siloId);
                if (scarecrow != null && scarecrow.GetPrefab() != FarmPrefabManager.ScarecrowPrefabName.GetStableHashCode()) scarecrow = null;
                if (silo != null && silo.GetPrefab() != FarmPrefabManager.FarmSiloPrefabName.GetStableHashCode()) silo = null;
                if (silo != null) siloPos = silo.GetPosition();   // the server's word for where it stands, not the client's
                bool admin = IsAuthorizedAdmin(sender);

                if (clearAll && scarecrow == null)
                {
                    // Free this Silo from every Scarecrow that linked it.
                    if (silo == null)
                    {
                        Reply(sender, false, "That Silo no longer exists.");
                        return;
                    }
                    var linked = new List<ZDOID>();
                    SiloLinks.Invalidate();
                    SiloLinks.LinkedScarecrows(siloPos, SiloLinks.CreatorOf(silo), linked);
                    bool siloRights = admin || IsSenderTheCreator(sender, silo);
                    int freed = 0, refused = 0;
                    foreach (ZDOID id in linked)
                    {
                        ZDO other = ZDOMan.instance.GetZDO(id);
                        if (other == null) continue;
                        if (!siloRights && !IsSenderTheCreator(sender, other)) { refused++; continue; }
                        if (RemoveLink(other, siloPos)) freed++;
                    }
                    SiloLinks.Invalidate();
                    Reply(sender, freed > 0 || refused == 0,
                        refused > 0 ? $"Unlinked {freed} Scarecrow(s); {refused} belong to someone else and were left linked."
                        : freed == 0 ? "That Silo was not linked to any Scarecrow." : $"Silo unlinked from {freed} Scarecrow(s) - it is shared again.");
                    return;
                }

                if (scarecrow == null)
                {
                    Reply(sender, false, "That Scarecrow no longer exists.");
                    return;
                }
                bool scarecrowRights = admin || IsSenderTheCreator(sender, scarecrow);

                if (clearAll)
                {
                    if (!scarecrowRights)
                    {
                        Reply(sender, false, "That Scarecrow is not yours to configure.");
                        return;
                    }
                    scarecrow.SetOwner(ZDOMan.GetSessionID());
                    scarecrow.Set(SiloLinks.LinksKey, "");
                    SiloLinks.Invalidate();
                    Reply(sender, true, "All Silo links cleared - the Scarecrow uses unreserved Silos in range again.");
                    return;
                }

                if (!link)
                {
                    bool siloRights = silo != null && IsSenderTheCreator(sender, silo);
                    if (!scarecrowRights && !siloRights)
                    {
                        Reply(sender, false, "Neither that Scarecrow nor that Silo is yours to unlink.");
                        return;
                    }
                    bool removed = RemoveLink(scarecrow, siloPos);
                    SiloLinks.Invalidate();
                    Reply(sender, true, !removed ? "Those two were not linked."
                        : SiloLinks.For(scarecrow).Count == 0
                            ? "Silo unlinked. That was its last link, so the Scarecrow is back to using every unreserved Silo in range."
                            : "Silo unlinked.");
                    return;
                }

                // Linking.
                if (silo == null)
                {
                    Reply(sender, false, "That Silo no longer exists.");
                    return;
                }
                if (!admin && !(IsSenderTheCreator(sender, scarecrow) && IsSenderTheCreator(sender, silo)))
                {
                    Reply(sender, false, "Linking needs both the Scarecrow and the Silo to be yours (or an admin).");
                    return;
                }
                float range = SiloLinks.RangeFor(scarecrow);
                float distance = Vector3.Distance(scarecrow.GetPosition(), siloPos);
                if (distance > range)
                {
                    Reply(sender, false, $"That Silo is {distance:0}m away - beyond this Scarecrow's {range:0}m Silo Range. Raise the range first.");
                    return;
                }
                long siloCreator = SiloLinks.CreatorOf(silo);
                List<SiloLink> links = new List<SiloLink>(SiloLinks.For(scarecrow));
                if (SiloLinks.IndexOf(links, siloPos, siloCreator) >= 0)
                {
                    Reply(sender, true, "Already linked.");
                    return;
                }
                if (links.Count >= SiloLinks.MaxLinksPerScarecrow)
                {
                    Reply(sender, false, $"A Scarecrow can link at most {SiloLinks.MaxLinksPerScarecrow} Silos.");
                    return;
                }
                links.RemoveAll(l => SiloLinks.Matches(l.Pos, siloPos));   // a stale link to a previous Silo on this spot
                links.Add(new SiloLink(siloPos, siloCreator));
                scarecrow.SetOwner(ZDOMan.GetSessionID()); // write from the owner so the change replicates
                scarecrow.Set(SiloLinks.LinksKey, SiloLinks.Format(links));
                ScarecrowRegistry.Track(scarecrow.m_uid, scarecrow.GetPosition());
                SiloLinks.Invalidate();
                Reply(sender, true, links.Count == 1
                    ? "Silo linked. This Scarecrow now uses only its linked Silos, and the Silo is reserved for it."
                    : $"Silo linked ({links.Count} linked).");
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError($"LetItGrow: {nameof(RPC_Link)} failed (non-fatal). {ex}");
                Reply(sender, false, "Server error changing a Silo link.");
            }
        }

        private static bool RemoveLink(ZDO scarecrow, Vector3 siloPos)
        {
            // By position alone: removing is always safe, and it is how a link to a torn-down Silo is cleared.
            List<SiloLink> links = new List<SiloLink>(SiloLinks.For(scarecrow));
            int removed = links.RemoveAll(l => SiloLinks.Matches(l.Pos, siloPos));
            if (removed == 0)
            {
                return false;
            }
            scarecrow.SetOwner(ZDOMan.GetSessionID());
            scarecrow.Set(SiloLinks.LinksKey, SiloLinks.Format(links));
            return true;
        }

        // The piece's creator is a per-CHARACTER id (Piece.SetCreator wrote it at placement);
        // resolved through the sender's peer the same way AwayFromHome does.
        private static bool IsSenderTheCreator(long sender, ZDO scarecrow)
        {
            long creator = scarecrow.GetLong(ZDOVars.s_creator, 0L);
            if (creator == 0L)
            {
                return false;
            }

            if (IsSelf(sender))
            {
                return Player.m_localPlayer != null && Player.m_localPlayer.GetPlayerID() == creator;
            }

            ZNetPeer peer = ZNet.instance.GetPeer(sender);
            if (peer == null || peer.m_characterID.IsNone())
            {
                return false;
            }

            ZDO character = ZDOMan.instance?.GetZDO(peer.m_characterID);
            return character != null && character.IsValid()
                && character.GetLong(ZDOVars.s_playerID, 0L) == creator;
        }

        private static bool IsSelf(long sender) => sender == ZDOMan.GetSessionID();

        // Shared with CropPurge: the same adminlist check gates the purge command.
        internal static bool IsAuthorizedAdmin(long sender)
        {
            // The host machine has full authority over its own save regardless of the adminlist.
            if (IsSelf(sender))
            {
                return true;
            }

            ZNetPeer peer = ZNet.instance.GetPeer(sender);
            string host = peer?.m_socket?.GetHostName() ?? "";
            return !string.IsNullOrEmpty(host) && ZNet.instance.IsAdmin(host);
        }

        internal static void Reply(long sender, bool ok, string message)
        {
            try
            {
                ZRoutedRpc.instance?.InvokeRoutedRPC(sender, ReplyRpc, ok, message);
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError($"LetItGrow: sending a Scarecrow settings reply failed (non-fatal). {ex}");
            }
        }

        private static void RPC_Reply(long sender, bool ok, string message)
        {
            // Only the server may put words in this mod's mouth on a player's screen.
            if (!IsFromServer(sender))
            {
                return;
            }
            MessageHud.instance?.ShowMessage(MessageHud.MessageType.Center, message ?? "");
        }

        private static bool IsFromServer(long sender)
        {
            if (ZNet.instance == null)
            {
                return false;
            }
            if (ZNet.instance.IsServer())
            {
                return IsSelf(sender);
            }
            ZNetPeer server = ZNet.instance.GetServerPeer();
            return server != null && sender == server.m_uid;
        }
    }
}
