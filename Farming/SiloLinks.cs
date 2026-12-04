using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;

namespace LetItGrow.Farming
{
    // SCARECROW <-> SILO LINKS (0.3.0).
    //
    // THE RULE. A Scarecrow with no links works exactly as before 0.3.0: it uses every Silo within its
    // Silo Range - except Silos some Scarecrow has LINKED, which are reserved for the Scarecrow(s) that
    // linked them. A Scarecrow WITH links uses only its linked Silos (still only those inside its Silo
    // Range). Links are many-to-many: one Scarecrow may link several Silos, one Silo may serve several
    // Scarecrows.
    //
    // WHY A LINK IS A POSITION, NOT AN ID. Valheim renumbers every ZDO on world load
    // (ZDO.Load: m_uid.SetID(++ZDOID.m_loadID)), so a stored ZDOID points at a random object after the
    // next restart. A stamped random id would survive, but stamping it means WRITING the Silo's ZDO, and
    // a Silo is a Container: its owner is whoever has it open, and taking ownership mid-use is exactly
    // the write-through-a-stale-cache loss the Scarecrow's deposit path guards against (see THE LOSS GUARD
    // in ScarecrowController). A placed Silo never moves, so its position IS a stable identity, and using
    // it means the Silo's ZDO is never touched. Rebuilding a Silo on the same spot re-attaches its links,
    // which is what a player would expect.
    //
    // WHY LINKS LIVE ONLY ON THE SCARECROW. The Scarecrow's ZDO is server-owned already (it ticks there),
    // so the server writes it freely. And keeping one side of the relation means it cannot drift: a
    // Scarecrow hammered down takes its links with it, so no Silo is left "reserved" for something that no
    // longer exists. A Silo hammered down leaves a dangling position on the Scarecrow, which matches
    // nothing, is listed in the link panel as missing, and can be unlinked there.
    //
    // A LINK ALSO REMEMBERS WHO BUILT THE SILO, and matches only a Silo by that same builder. Position
    // alone would let a dangling link CAPTURE a Silo someone else later builds on the same snap point -
    // reserving it for a Scarecrow its new owner never agreed to, which is exactly what the "rights over
    // both pieces" rule for linking exists to prevent. Rebuilding your OWN Silo on the spot still
    // re-attaches. (Reviewer catch, 0.3.0.)
    //
    // A RESERVATION COUNTS ONLY WHILE THE LINKING SCARECROW CAN STILL REACH THE SILO. If its owner
    // lowers its Silo Range, or the server lowers Max Silo Range, below the distance, the link is
    // dormant: that Scarecrow cannot use the Silo, so it must not stop everyone else using it either -
    // otherwise one cap change could quietly stall every farm around a Silo.
    public readonly struct SiloLink
    {
        public readonly Vector3 Pos;
        /// <summary>The Silo builder's player id (its ZDO's s_creator) at link time.</summary>
        public readonly long Creator;

        public SiloLink(Vector3 pos, long creator)
        {
            Pos = pos;
            Creator = creator;
        }

        public bool Is(Vector3 siloPos, long siloCreator) => SiloLinks.Matches(Pos, siloPos) && Creator == siloCreator;
    }

    public static class SiloLinks
    {
        public const string LinksKey = "lig_silos";
        public const string SiloRangeKey = "lig_siloRange";

        /// <summary>The most Silos one Scarecrow may link.</summary>
        public const int MaxLinksPerScarecrow = 16;

        /// <summary>How close a Silo must stand to a stored link position to be that link.</summary>
        private const float MatchTolerance = 0.25f;

        // ---- the stored list: "x,y,z,creator;...", invariant culture, centimetre precision ----

        public static List<SiloLink> Parse(string stored)
        {
            var result = new List<SiloLink>();
            if (string.IsNullOrEmpty(stored))
            {
                return result;
            }
            foreach (string entry in stored.Split(';'))
            {
                string[] parts = entry.Split(',');
                long creator = 0L;
                if (parts.Length >= 3
                    && float.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out float x)
                    && float.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out float y)
                    && float.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out float z)
                    && (parts.Length < 4 || long.TryParse(parts[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out creator)))
                {
                    result.Add(new SiloLink(new Vector3(x, y, z), creator));
                }
            }
            return result;
        }

        public static string Format(List<SiloLink> links)
        {
            var sb = new StringBuilder();
            foreach (SiloLink link in links)
            {
                Vector3 p = link.Pos;
                if (sb.Length > 0) sb.Append(';');
                sb.Append(p.x.ToString("0.##", CultureInfo.InvariantCulture)).Append(',')
                  .Append(p.y.ToString("0.##", CultureInfo.InvariantCulture)).Append(',')
                  .Append(p.z.ToString("0.##", CultureInfo.InvariantCulture)).Append(',')
                  .Append(link.Creator.ToString(CultureInfo.InvariantCulture));
            }
            return sb.ToString();
        }

        public static bool Matches(Vector3 link, Vector3 siloPos) => (link - siloPos).sqrMagnitude <= MatchTolerance * MatchTolerance;

        /// <summary>The link that names this exact Silo (its position AND its builder), or -1.</summary>
        public static int IndexOf(List<SiloLink> links, Vector3 siloPos, long siloCreator)
        {
            for (int i = 0; i < links.Count; i++)
            {
                if (links[i].Is(siloPos, siloCreator)) return i;
            }
            return -1;
        }

        public static int IndexOf(List<SiloLink> links, FarmSilo silo) => IndexOf(links, silo.transform.position, silo.Creator);

        public static long CreatorOf(ZDO silo) => silo != null ? silo.GetLong(ZDOVars.s_creator, 0L) : 0L;

        /// <summary>A Scarecrow ZDO's links, parsed. Cached per stored string, since hover text asks every frame.</summary>
        public static List<SiloLink> For(ZDO scarecrow)
        {
            if (scarecrow == null) return Empty;
            string stored = scarecrow.GetString(LinksKey, "");
            if (stored.Length == 0) return Empty;
            if (ParseCache.TryGetValue(stored, out List<SiloLink> cached)) return cached;
            if (ParseCache.Count > 512) ParseCache.Clear();
            return ParseCache[stored] = Parse(stored);
        }

        private static readonly List<SiloLink> Empty = new List<SiloLink>();
        private static readonly Dictionary<string, List<SiloLink>> ParseCache = new Dictionary<string, List<SiloLink>>();

        /// <summary>A Scarecrow's own Silo Range, clamped to the server's current cap on every read.</summary>
        public static float RangeFor(ZDO scarecrow)
        {
            float stored = scarecrow != null ? scarecrow.GetFloat(SiloRangeKey, ConfigManager.SiloLinkRange.Value) : ConfigManager.SiloLinkRange.Value;
            return ClampRange(stored);
        }

        public static float ClampRange(float range)
        {
            if (float.IsNaN(range) || float.IsInfinity(range)) range = ConfigManager.SiloLinkRange.Value;
            return Mathf.Clamp(range, MinRange, MaxRange);
        }

        public const float MinRange = 2f;
        public static float MaxRange => Mathf.Max(MinRange, ConfigManager.MaxSiloRange.Value);

        // ---- reservations: which Silo positions some Scarecrow has linked ----
        //
        // Rebuilt at most every couple of seconds, or at once after a link changes. On the SERVER it reads
        // every Scarecrow ZDO in the world (ScarecrowRegistry) plus any loaded instance the last registry
        // scan has not caught yet, so a reservation holds whether or not the reserving Scarecrow is
        // loaded. On a CLIENT only loaded Scarecrows are known - which only ever feeds the panels and hover
        // text there; the decision that moves items is made on the server.

        private struct Reservation
        {
            public SiloLink Link;
            public ZDOID Scarecrow;
        }

        private static readonly List<Reservation> Reservations = new List<Reservation>();
        private static float _builtAt = -999f;
        private const float RebuildSeconds = 2f;

        public static void Invalidate() => _builtAt = -999f;

        private static void EnsureBuilt()
        {
            if (Time.time - _builtAt < RebuildSeconds) return;
            _builtAt = Time.time;
            Reservations.Clear();

            var seen = new HashSet<ZDOID>();
            try
            {
                if (ZNet.instance != null && ZNet.instance.IsServer() && ZDOMan.instance != null)
                {
                    foreach (ScarecrowSite site in ScarecrowRegistry.GetAllKnownSites())
                    {
                        AddFrom(ZDOMan.instance.GetZDO(site.Id), seen);
                    }
                }
                foreach (ScarecrowController scarecrow in ScarecrowController.Instances)
                {
                    if (scarecrow != null) AddFrom(scarecrow.GetZdo(), seen);
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning($"LetItGrow: rebuilding Silo reservations failed (non-fatal, treated as none). {ex}");
            }
        }

        private static void AddFrom(ZDO zdo, HashSet<ZDOID> seen)
        {
            if (zdo == null || !zdo.IsValid() || !seen.Add(zdo.m_uid)) return;
            Vector3 from = zdo.GetPosition();
            float range = RangeFor(zdo);
            foreach (SiloLink link in For(zdo))
            {
                // Dormant while out of that Scarecrow's reach - see the header.
                if (Vector3.Distance(from, link.Pos) > range) continue;
                Reservations.Add(new Reservation { Link = link, Scarecrow = zdo.m_uid });
            }
        }

        /// <summary>Is this Silo linked to any Scarecrow at all? A reserved Silo serves only its linked Scarecrows.</summary>
        public static bool IsReserved(Vector3 siloPos, long siloCreator)
        {
            EnsureBuilt();
            foreach (Reservation r in Reservations)
            {
                if (r.Link.Is(siloPos, siloCreator)) return true;
            }
            return false;
        }

        public static bool IsReserved(FarmSilo silo) => IsReserved(silo.transform.position, silo.Creator);

        /// <summary>The Scarecrows (by ZDOID, this session) holding a live reservation on this Silo.</summary>
        public static void LinkedScarecrows(Vector3 siloPos, long siloCreator, List<ZDOID> into)
        {
            into.Clear();
            EnsureBuilt();
            foreach (Reservation r in Reservations)
            {
                if (r.Link.Is(siloPos, siloCreator) && !into.Contains(r.Scarecrow)) into.Add(r.Scarecrow);
            }
        }

        // ---- wording ----

        /// <summary>"12m NE" - how players tell two Silos apart in a list.</summary>
        public static string Where(Vector3 from, Vector3 to)
        {
            Vector3 d = to - from;
            d.y = 0f;
            float distance = d.magnitude;
            if (distance < 0.75f) return LigText.L("lig_where_here");
            // Valheim's +Z is north, +X east.
            float bearing = Mathf.Repeat(Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg, 360f);
            string[] points = { "lig_dir_n", "lig_dir_ne", "lig_dir_e", "lig_dir_se", "lig_dir_s", "lig_dir_sw", "lig_dir_w", "lig_dir_nw" };
            return LigText.L("lig_where", distance.ToString("0"), LigText.L(points[Mathf.RoundToInt(bearing / 45f) % 8]));
        }
    }
}
