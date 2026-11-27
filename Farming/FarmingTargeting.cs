using System.Collections.Generic;
using UnityEngine;

namespace LetItGrow.Farming
{
    // High-tolerance targeting for small plants and pickables. Vanilla's 0-radius raycast from the
    // third-person camera frequently hits the player character model or clips the terrain collider
    // right next to small mushrooms and 50%-scale bare sprouts. FarmingTargeting runs a 35cm
    // SphereCast sweep along the camera look direction, accompanied by an OverlapSphere ground-proximity
    // check around terrain hits, scoring candidates by distance to the crosshair ray so the player
    // never has to pixel-hunt.
    public static class FarmingTargeting
    {
        private static int _targetingMask;
        public static int TargetingMask
        {
            get
            {
                if (_targetingMask == 0)
                {
                    _targetingMask = LayerMask.GetMask(
                        "Default",
                        "static_solid",
                        "Default_small",
                        "piece",
                        "piece_nonsolid",
                        "item",
                        "terrain"
                    );
                }
                return _targetingMask;
            }
        }

        public static bool IsRemovableCrop(Piece piece)
        {
            if (piece == null)
            {
                return false;
            }

            // Has a Plant component (carrots, turnips, onions, barley, flax, tree saplings)
            if (piece.GetComponent<Plant>() != null)
            {
                return true;
            }

            // Is a menu-only nature piece
            if (NaturePickables.IsNaturePiece(piece.gameObject))
            {
                return true;
            }

            // Listed in CropRegistry
            if (CropRegistry.FindByPiecePrefabName(piece.name) != null)
            {
                return true;
            }

            return false;
        }

        public static bool FindRemovalTarget(
            Player player,
            bool cultivatorMode,
            out Pickable targetPickable,
            out Piece targetPiece)
        {
            targetPickable = null;
            targetPiece = null;

            if (player == null || GameCamera.instance == null || player.m_eye == null)
            {
                return false;
            }

            Vector3 camPos = GameCamera.instance.transform.position;
            Vector3 camDir = GameCamera.instance.transform.forward;
            Vector3 eyePos = player.m_eye.position;
            float maxPlaceDist = player.m_maxPlaceDistance;

            GameObject bestGo = null;
            Pickable bestPickable = null;
            Piece bestPiece = null;
            float bestScore = float.MaxValue;

            void ConsiderCandidate(GameObject go, Pickable p, Piece pc, Vector3 targetPos)
            {
                if (go == null)
                {
                    return;
                }

                // Check reach from player eyes (with slight slack for bounding boxes)
                float distToPlayer = Vector3.Distance(targetPos, eyePos);
                if (distToPlayer > maxPlaceDist + 0.6f)
                {
                    return;
                }

                // Perpendicular distance to the camera look ray
                Vector3 toTarget = targetPos - camPos;
                float proj = Vector3.Dot(toTarget, camDir);
                if (proj <= 0f)
                {
                    return; // Behind camera
                }

                Vector3 closestPointOnRay = camPos + camDir * proj;
                float perpDist = Vector3.Distance(targetPos, closestPointOnRay);

                // Max perpendicular tolerance (within ~0.85m of the look ray)
                if (perpDist > 0.85f)
                {
                    return;
                }

                // Score: prioritize alignment with reticle, secondarily distance to player
                float score = perpDist + (distToPlayer * 0.05f);
                if (score < bestScore)
                {
                    bestScore = score;
                    bestGo = go;
                    bestPickable = p;
                    bestPiece = pc;
                }
            }

            // PASS 1: 35cm SphereCast along the look ray up to reach limit
            RaycastHit[] hits = Physics.SphereCastAll(camPos, 0.35f, camDir, 50f, TargetingMask);
            for (int i = 0; i < hits.Length; i++)
            {
                RaycastHit hit = hits[i];
                Collider col = hit.collider;
                if (col == null)
                {
                    continue;
                }

                // Never target the player character
                if ((col.attachedRigidbody != null && col.attachedRigidbody.gameObject == player.gameObject)
                    || col.transform.root == player.transform.root)
                {
                    continue;
                }

                Pickable p = col.GetComponentInParent<Pickable>();
                if (p != null && NaturePickables.IsRemovableByUs(p))
                {
                    ConsiderCandidate(p.gameObject, p, null, p.transform.position);
                    continue;
                }

                if (cultivatorMode)
                {
                    Piece pc = col.GetComponentInParent<Piece>();
                    if (pc != null && IsRemovableCrop(pc))
                    {
                        ConsiderCandidate(pc.gameObject, null, pc, pc.transform.position);
                        continue;
                    }
                }
            }

            // PASS 2: Ground proximity check around the terrain intersection point
            if (Physics.Raycast(camPos, camDir, out RaycastHit terrainHit, 50f, TargetingMask))
            {
                if (terrainHit.collider != null
                    && terrainHit.collider.GetComponentInParent<Heightmap>() != null
                    && Vector3.Distance(terrainHit.point, eyePos) <= maxPlaceDist + 0.6f)
                {
                    Collider[] nearby = Physics.OverlapSphere(terrainHit.point, 0.75f, TargetingMask);
                    for (int i = 0; i < nearby.Length; i++)
                    {
                        Collider col = nearby[i];
                        if (col == null)
                        {
                            continue;
                        }

                        if ((col.attachedRigidbody != null && col.attachedRigidbody.gameObject == player.gameObject)
                            || col.transform.root == player.transform.root)
                        {
                            continue;
                        }

                        Pickable p = col.GetComponentInParent<Pickable>();
                        if (p != null && NaturePickables.IsRemovableByUs(p))
                        {
                            ConsiderCandidate(p.gameObject, p, null, p.transform.position);
                            continue;
                        }

                        if (cultivatorMode)
                        {
                            Piece pc = col.GetComponentInParent<Piece>();
                            if (pc != null && IsRemovableCrop(pc))
                            {
                                ConsiderCandidate(pc.gameObject, null, pc, pc.transform.position);
                                continue;
                            }
                        }
                    }
                }
            }

            if (bestGo != null)
            {
                targetPickable = bestPickable;
                targetPiece = bestPiece;
                return true;
            }

            return false;
        }
    }
}
