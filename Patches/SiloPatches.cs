using System.Collections.Generic;
using HarmonyLib;
using LetItGrow.Farming;
using LetItGrow.UI;
using UnityEngine;

namespace LetItGrow.Patches
{
    // The Silo end of a link. A Farm Silo IS a vanilla Container, so these sit on Container and act only
    // when the container is a Silo:
    //   * Shift+E opens the link panel instead of the chest. Vanilla's Container.Interact ignores `alt`
    //     entirely (Shift+E opens the chest exactly like E), so nothing vanilla is taken away - E still
    //     opens it.
    //   * The hover text says whether the Silo is shared or reserved, offers the key, and - like vanilla
    //     hovering a workbench extension - draws the beam to each Scarecrow it serves.
    public static class SiloPatches
    {
        private static readonly List<ZDOID> Linked = new List<ZDOID>();

        [HarmonyPatch(typeof(Container), nameof(Container.Interact))]
        public static class Container_Interact_Patch
        {
            [HarmonyPrefix]
            public static bool Prefix(Container __instance, bool hold, bool alt, ref bool __result)
            {
                if (hold || !alt) return true;
                FarmSilo silo = __instance.GetComponent<FarmSilo>();
                if (silo == null) return true;

                SiloLinkUI.OpenForSilo(silo);
                __result = true;
                return false;
            }
        }

        [HarmonyPatch(typeof(Container), nameof(Container.GetHoverText))]
        public static class Container_GetHoverText_Patch
        {
            [HarmonyPostfix]
            public static void Postfix(Container __instance, ref string __result)
            {
                FarmSilo silo = __instance.GetComponent<FarmSilo>();
                if (silo == null) return;

                Vector3 pos = silo.transform.position;
                SiloLinks.LinkedScarecrows(pos, silo.Creator, Linked);
                string status = Linked.Count == 0
                    ? "Shared with nearby Scarecrows"
                    : $"Reserved for {Linked.Count} linked Scarecrow{(Linked.Count == 1 ? "" : "s")}";
                __result += $"\n{status}\n[<color=yellow><b>{Localization.instance.Localize("$KEY_AltPlace")} + {Localization.instance.Localize("$KEY_Use")}</b></color>] Scarecrow links";

                // Beams to every loaded Scarecrow this Silo actually serves (linked or automatic). Asked
                // every 8th frame, not every frame: each answer is a Silo search per nearby Scarecrow,
                // and a beam lasts 0.3 s, so the line never flickers.
                if (Time.frameCount % 8 != 0) return;
                foreach (ScarecrowController scarecrow in ScarecrowController.Instances)
                {
                    if (scarecrow == null || (scarecrow.transform.position - pos).sqrMagnitude > SiloLinks.MaxRange * SiloLinks.MaxRange) continue;
                    if (scarecrow.GetSilosInRange().Contains(silo)) LinkBeams.Pulse(scarecrow, silo);
                }
            }
        }
    }
}
