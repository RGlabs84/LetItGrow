using System;
using HarmonyLib;
using LetItGrow.Farming;
using UnityEngine;

namespace LetItGrow.Patches
{
    // Answers "why did my silo explode?" from the log instead of a guess. WearNTear.Destroy is the
    // single funnel every piece death goes through - creature hits, player hits, structural collapse,
    // hammer removal, scripted removal - and vanilla says nothing when it fires. This prefix logs one
    // line per LetItGrow piece (Farm Silo, Scarecrow) on whichever machine runs the destroy (always
    // the piece's owner: the server during away-tending, the nearby player's client otherwise), with
    // the two things that tell the causes apart: the hit data (attacker + damage, or none at all)
    // and the structural-support reading (below minimum = collapse). Warning level so it stands out
    // in a busy server log.
    [HarmonyPatch(typeof(WearNTear), "Destroy", typeof(HitData), typeof(bool))]
    public static class PieceDestroyDiagnostics
    {
        private static readonly int SiloHash = FarmPrefabManager.FarmSiloPrefabName.GetStableHashCode();
        private static readonly int ScarecrowHash = FarmPrefabManager.ScarecrowPrefabName.GetStableHashCode();

        [HarmonyPrefix]
        public static void Prefix(WearNTear __instance, HitData hitData, bool blockDrop)
        {
            try
            {
                ZNetView view = __instance != null ? __instance.m_nview : null;
                ZDO zdo = view != null && view.IsValid() ? view.GetZDO() : null;
                if (zdo == null) return;

                int prefab = zdo.GetPrefab();
                string what;
                if (prefab == SiloHash) what = "Farm Silo";
                else if (prefab == ScarecrowHash) what = "Scarecrow";
                else return;

                Vector3 pos = __instance.transform.position;
                float health = zdo.GetFloat(ZDOVars.s_health, __instance.m_health);
                float support = __instance.GetSupport();
                float minSupport = __instance.GetMinSupport();
                bool supported = support >= minSupport;
                bool heightmapPresent = Heightmap.FindHeightmap(pos) != null;
                bool terrainRebuilding = Heightmap.HaveQueuedRebuild(pos, 64f);
                string side = ZNet.instance != null && ZNet.instance.IsServer() ? "server" : "client";

                string cause;
                if (hitData == null)
                {
                    cause = supported
                        ? "no hit data and support was fine - a removal (hammer, or a mod/script calling Remove)"
                        : "no hit data and support BELOW minimum - structural collapse (ground missing or not yet built under it)";
                }
                else
                {
                    Character attacker = hitData.GetAttacker();
                    string who = attacker != null
                        ? $"{attacker.m_name} ({Utils.GetPrefabName(attacker.gameObject)})"
                        : (hitData.m_attacker == ZDOID.None ? "no attacker" : $"attacker ZDO {hitData.m_attacker} (not instantiated here)");
                    cause = $"hit for {hitData.GetTotalDamage():0} ({hitData.m_hitType}) by {who}";
                }

                Plugin.Log.LogWarning(
                    $"LetItGrow: {what} at {pos} destroyed on the {side} - {cause}. " +
                    $"health {health:0.#}/{__instance.m_health:0}, support {support:0.#} (min {minSupport:0.#}), " +
                    $"heightmap {(heightmapPresent ? "present" : "MISSING")}{(terrainRebuilding ? ", terrain mid-rebuild" : "")}, " +
                    $"owner {zdo.GetOwner()}{(view.IsOwner() ? " (this machine)" : "")}, drops {(blockDrop ? "blocked" : "allowed")}.");
            }
            catch (Exception ex)
            {
                // A diagnostic must never be the thing that breaks a destroy.
                Plugin.Log.LogError($"LetItGrow: piece-destroy diagnostic failed (non-fatal). {ex}");
            }
        }
    }
}
