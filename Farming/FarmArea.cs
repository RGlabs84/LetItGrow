using System.Collections.Generic;
using UnityEngine;

namespace LetItGrow.Farming
{
    /// <summary>Which outline a Scarecrow farms inside.</summary>
    /// <remarks>
    /// PERSISTED on the Scarecrow's ZDO (lig_shape), so the numbers are save format: append, never
    /// renumber. Circle is 0 so that every Scarecrow placed before shapes existed - no lig_shape key at
    /// all - reads back as the circle it has always been.
    /// </remarks>
    public enum FarmShape
    {
        Circle = 0,
        Square = 1,
        Rectangle = 2
    }

    // ONE PIECE OF GEOMETRY, READ BY EVERYTHING THAT CARES WHERE THE FARM IS. Ported from
    // AwayFromHome/PenArea.cs, for the same reason it exists there: before shapes there was one radius
    // and every consumer did its own distance test (the crop sweep, the planting grid, the loose-drop
    // vacuum, the ground ring). That is survivable for a distance comparison and not for a rotated box -
    // a rectangle whose planting grid turns one way and whose drawn outline turns the other is a farm
    // that visibly disagrees with itself. Containment, the grid frame and the outline all come from this
    // struct, through one Quaternion, and cannot drift apart.
    //
    // HALF-EXTENTS INSIDE, FULL WIDTHS IN THE PANEL. Everything the Scarecrow does is measured out from
    // the Scarecrow, so half-extents keep a circle's radius and a box's reach comparable against one
    // server cap. Players think "a 20 m field", so ScarecrowUI shows full widths and halves them on the
    // way in. Nothing below the panel ever sees a full width.
    //
    // THE CAP BOUNDS THE FARTHEST POINT, NOT THE HALF-EXTENT - deliberately unlike AwayFromHome, whose
    // pen corner may sit ~1.41x its cap out. Max Scan Radius has always been "how far from the Scarecrow
    // anything it touches can be", and three things lean on that: NaturePickables.CollectPlanted reads
    // ring 1 around the Scarecrow's zone (64 m of guaranteed cover), the keeper's force-loaded ring is
    // sized against it, and the object-count gate that closed the 39k-mushroom OOM was reasoned against
    // it. A 50 m-half square would put its corners 70.7 m out, past all three. So a box is clamped until
    // its corner sits inside the cap, and every one of those assumptions stays true without being touched.
    public readonly struct FarmArea
    {
        /// <summary>Smallest circle radius. A circle has always floored at 1 m.</summary>
        public const float MinRadius = 1f;

        /// <summary>Smallest box half-extent - a 1 m wide strip.</summary>
        public const float MinHalfExtent = 0.5f;

        public readonly FarmShape Shape;
        public readonly Vector3 Centre;

        /// <summary>Half the area's extent along its own X axis (its width). For a circle this IS the radius.</summary>
        public readonly float HalfX;

        /// <summary>Half the area's extent along its own Z axis (its length). Equal to HalfX for a circle or square.</summary>
        public readonly float HalfZ;

        /// <summary>Rotation about Y, in degrees. Always 0 for a circle.</summary>
        public readonly float Yaw;

        public FarmArea(FarmShape shape, Vector3 centre, float halfX, float halfZ, float yaw)
        {
            Shape = shape;
            Centre = centre;
            // A circle and a square are one number; carrying a second that must stay equal to the first is
            // an invariant waiting for a partial write to break it, so it is collapsed here instead.
            HalfX = Mathf.Max(0f, halfX);
            HalfZ = shape == FarmShape.Rectangle ? Mathf.Max(0f, halfZ) : HalfX;
            Yaw = shape == FarmShape.Circle ? 0f : yaw;
        }

        /// <summary>
        /// Clamps a requested area to what the server allows, in place. Used by the settings RPC on the
        /// way IN and by ScarecrowController on the way OUT (so a server that lowers its cap shrinks every
        /// existing farm on read, the way the radius always did).
        /// </summary>
        public static void Clamp(ref FarmShape shape, ref float halfX, ref float halfZ, ref float yaw, float maxReach)
        {
            if (shape != FarmShape.Square && shape != FarmShape.Rectangle)
            {
                shape = FarmShape.Circle;
            }
            maxReach = Mathf.Max(MinRadius, maxReach);
            // Mathf.Clamp and Repeat pass NaN straight through; a NaN width would make Contains false for
            // every point and the outline vanish. Treat it as "smallest" / "unturned".
            if (float.IsNaN(halfX) || float.IsInfinity(halfX)) halfX = MinRadius;
            if (float.IsNaN(halfZ) || float.IsInfinity(halfZ)) halfZ = halfX;
            if (float.IsNaN(yaw) || float.IsInfinity(yaw)) yaw = 0f;

            switch (shape)
            {
                case FarmShape.Circle:
                    halfX = Mathf.Clamp(halfX, MinRadius, maxReach);
                    halfZ = halfX;
                    yaw = 0f;
                    break;

                case FarmShape.Square:
                    // Corner = halfX * sqrt(2).
                    halfX = Mathf.Clamp(halfX, MinHalfExtent, maxReach / Mathf.Sqrt(2f));
                    halfZ = halfX;
                    yaw = Mathf.Repeat(yaw, 90f);     // a square turned 90 deg is the same square
                    break;

                default:
                    halfX = Mathf.Clamp(halfX, MinHalfExtent, maxReach);
                    halfZ = Mathf.Clamp(halfZ, MinHalfExtent, maxReach);
                    float corner = Mathf.Sqrt(halfX * halfX + halfZ * halfZ);
                    if (corner > maxReach)
                    {
                        // Shrink both in proportion, so the field keeps the shape the player asked for and
                        // only its size gives. Then re-floor and re-fit the width against the length, so a
                        // strip pinned at the floor still lands its corner on the cap rather than past it.
                        float scale = maxReach / corner;
                        halfX = Mathf.Max(MinHalfExtent, halfX * scale);
                        halfZ = Mathf.Max(MinHalfExtent, halfZ * scale);
                        halfX = Mathf.Max(MinHalfExtent, Mathf.Min(halfX, Mathf.Sqrt(Mathf.Max(0f, maxReach * maxReach - halfZ * halfZ))));
                    }
                    yaw = Mathf.Repeat(yaw, 180f);    // a rectangle turned 180 deg is the same rectangle
                    break;
            }
        }

        /// <summary>The largest half-extent one side of a rectangle may have, given the other side.</summary>
        public static float MaxHalfFor(float otherHalf, float maxReach) =>
            Mathf.Sqrt(Mathf.Max(0f, maxReach * maxReach - otherHalf * otherHalf));

        public Quaternion Rotation => Quaternion.Euler(0f, Yaw, 0f);

        /// <summary>
        /// Distance from the Scarecrow to the farthest point of the area - the circle's radius or the box's
        /// corner. Sized physics sweeps and sector reads use this; it is never more than Max Scan Radius.
        /// </summary>
        public float OuterRadius => Shape == FarmShape.Circle ? HalfX : Mathf.Sqrt(HalfX * HalfX + HalfZ * HalfZ);

        /// <summary>Is this world point inside the area, horizontally, allowing <paramref name="margin"/> metres outside the line?</summary>
        public bool Contains(Vector3 point, float margin = 0f)
        {
            Vector3 d = point - Centre;
            d.y = 0f;
            if (Shape == FarmShape.Circle)
            {
                float r = HalfX + margin;
                return d.sqrMagnitude <= r * r;
            }
            return ContainsLocal(Quaternion.Euler(0f, -Yaw, 0f) * d, margin);
        }

        /// <summary>Containment for a point already in the area's own frame (offset from the centre, un-rotated).</summary>
        public bool ContainsLocal(Vector3 local, float margin = 0f)
        {
            if (Shape == FarmShape.Circle)
            {
                // NO epsilon for a circle: this is the 0.2.x grid test exactly (cell kept when
                // sqrMagnitude <= r*r), so an existing farm gets the same cells, not a few extra ones
                // that land a float hair outside the line.
                float r = HalfX + margin;
                return local.x * local.x + local.z * local.z <= r * r;
            }
            // Boxes are new, so they get a tiny epsilon: cells sit at exact multiples of the spacing,
            // and one landing precisely on an edge must not flicker in and out on float rounding.
            const float Epsilon = 0.0001f;
            return Mathf.Abs(local.x) <= HalfX + margin + Epsilon && Mathf.Abs(local.z) <= HalfZ + margin + Epsilon;
        }

        /// <summary>
        /// Fills <paramref name="into"/> with the outline in world space (Y = the centre's), ready for a
        /// looping LineRenderer. A box gets its four corners EXACTLY plus intermediate points along each
        /// edge, spaced by length, so the line can drape over uneven ground without the corners being
        /// shaved off - which is what sampling a box at evenly spaced parameters would do.
        /// </summary>
        public void Outline(List<Vector3> into, int segments)
        {
            into.Clear();
            segments = Mathf.Max(8, segments);

            if (Shape == FarmShape.Circle)
            {
                for (int i = 0; i < segments; i++)
                {
                    float a = Mathf.PI * 2f / segments * i;
                    into.Add(Centre + new Vector3(Mathf.Cos(a) * HalfX, 0f, Mathf.Sin(a) * HalfX));
                }
                return;
            }

            Quaternion turn = Rotation;
            Vector3[] corners =
            {
                new Vector3(-HalfX, 0f, HalfZ),
                new Vector3(HalfX, 0f, HalfZ),
                new Vector3(HalfX, 0f, -HalfZ),
                new Vector3(-HalfX, 0f, -HalfZ),
            };
            float perimeter = 4f * (HalfX + HalfZ);
            for (int c = 0; c < 4; c++)
            {
                Vector3 from = corners[c];
                Vector3 to = corners[(c + 1) % 4];
                float edge = Vector3.Distance(from, to);
                int steps = Mathf.Max(1, Mathf.RoundToInt(segments * edge / Mathf.Max(0.01f, perimeter)));
                for (int s = 0; s < steps; s++)      // corner included, next corner left to the next edge
                {
                    into.Add(Centre + turn * Vector3.Lerp(from, to, (float)s / steps));
                }
            }
        }

        /// <summary>
        /// The area in one short phrase for the panel, hover text and the farming export. Quoted in FULL
        /// widths - see the note at the top of this file about which unit the player thinks in.
        /// </summary>
        public string Describe() => Describe(english: true);

        /// <summary>The same phrase in the player's language (hover text, the panel). 9L, 0.5.1.</summary>
        public string DescribeLocal() => Describe(english: false);

        // English for the farming export, the log and the server's "settings saved" answer (matched back on receipt).
        private string Describe(bool english)
        {
            string w = (HalfX * 2f).ToString("0.#"), l = (HalfZ * 2f).ToString("0.#"), yaw = Yaw.ToString("0");
            bool turned = Yaw > 0.05f;
            switch (Shape)
            {
                case FarmShape.Square: return turned ? LigText.Pick(english, "lig_area_square_turned", w, yaw) : LigText.Pick(english, "lig_area_square", w);
                case FarmShape.Rectangle: return turned ? LigText.Pick(english, "lig_area_rectangle_turned", w, l, yaw) : LigText.Pick(english, "lig_area_rectangle", w, l);
                default: return LigText.Pick(english, "lig_area_circle", HalfX.ToString("0.#"));
            }
        }

        /// <summary>Lower-case shape name for the farming export's area_shape field.</summary>
        public string ShapeName => Shape == FarmShape.Square ? "square" : Shape == FarmShape.Rectangle ? "rectangle" : "circle";
    }
}
