using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;

namespace LetItGrow.Patches
{
    // HEADLESS HARVEST. Valheim 1.0 gave Pickable.RPC_Pick's pick effect the local player's ZDOID
    // (vanilla Pickable.RPC_Pick:
    //     m_pickEffector.Create(basePos, Quaternion.identity, null, 1f, -1, Player.m_localPlayer.GetZDOID());
    // pre-1.0 the call had no player argument at all). That argument does nothing but scope controller
    // rumble to one player - and Player.m_localPlayer is null on a dedicated server, so the FIRST line
    // of a server-executed RPC_Pick throws, before Drop and before RPC_SetPicked. A player picking never
    // sees it (the RPC runs where the player is). A Scarecrow harvesting a pickable the SERVER owns -
    // every pickable nobody is standing near, which is the whole away-tending case - hit it on every
    // tick: Wonderland on 0.2.3 logged 3,778 failed harvest ticks and zero harvests in one session.
    //
    // A transpiler rather than a prefix that mirrors the body, so vanilla's own code - and every other
    // mod's prefix, postfix and transpiler on RPC_Pick (the live server has 90+ mods and something
    // already rewrites it) - keeps running unchanged. Only the two instructions
    //     ldsfld  Player.m_localPlayer
    //     call    Character.GetZDOID()
    // become one call to LocalPlayerZdoidOrNone(), which answers ZDOID.None when there is no local
    // player. On a client the result is byte-for-byte what vanilla computed.
    //
    // Fail-safe, and safe to ship twice: if the pair is not there - AwayFromHome carries this same
    // file and got to the method first, or a future vanilla changed the line - the IL is returned
    // untouched and one debug line says so. Drop-in for any project: only Plugin.Log and the
    // ConfigManager.DebugLogging gate on the success line are ours.
    [HarmonyPatch(typeof(Pickable), "RPC_Pick")]
    public static class Pickable_RPC_Pick_HeadlessPatch
    {
        public static ZDOID LocalPlayerZdoidOrNone()
        {
            Player local = Player.m_localPlayer;
            return local != null ? local.GetZDOID() : ZDOID.None;
        }

        [HarmonyTranspiler]
        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            List<CodeInstruction> code = instructions.ToList();
            FieldInfo localPlayer = AccessTools.Field(typeof(Player), nameof(Player.m_localPlayer));
            MethodInfo getZdoid = AccessTools.Method(typeof(Character), nameof(Character.GetZDOID));
            MethodInfo safe = AccessTools.Method(typeof(Pickable_RPC_Pick_HeadlessPatch), nameof(LocalPlayerZdoidOrNone));

            if (localPlayer == null || getZdoid == null || safe == null)
            {
                Plugin.Log.LogWarning("LetItGrow: Pickable.RPC_Pick headless guard could not bind Player.m_localPlayer / Character.GetZDOID - RPC_Pick left untouched.");
                return code;
            }

            int swapped = 0;
            for (int i = 0; i + 1 < code.Count; i++)
            {
                if (!code[i].LoadsField(localPlayer) || !code[i + 1].Calls(getZdoid))
                {
                    continue;
                }

                // The ldsfld may be a branch target or an exception-block boundary; the call that
                // follows it cannot be either in compiler output, but its markers are carried over too.
                CodeInstruction replacement = new CodeInstruction(OpCodes.Call, safe);
                replacement.labels.AddRange(code[i].labels);
                replacement.labels.AddRange(code[i + 1].labels);
                replacement.blocks.AddRange(code[i].blocks);
                replacement.blocks.AddRange(code[i + 1].blocks);
                code[i] = replacement;
                code.RemoveAt(i + 1);
                swapped++;
            }

            if (swapped == 0)
            {
                Plugin.Log.LogDebug("LetItGrow: Pickable.RPC_Pick has no 'Player.m_localPlayer.GetZDOID()' pair to guard - already headless-safe on this build (or another copy of this patch got there first). Left untouched.");
            }
            else if (ConfigManager.DebugLogging.Value)
            {
                Plugin.Log.LogInfo($"LetItGrow: Pickable.RPC_Pick headless guard in place ({swapped} site(s)).");
            }
            return code;
        }
    }
}
