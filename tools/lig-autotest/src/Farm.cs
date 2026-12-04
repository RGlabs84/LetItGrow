// Phase S: a small farm in front of the player for phases L and U - a Scarecrow and a Farm Silo the player built, the Silo
// stocked with seeds so the crop list has rows. Also the Esc injector: a real Esc keypress for exactly one frame, seen by
// Let It Grow's Plugin.Update AND vanilla's Menu.Update alike (rule 8b is about the two reading the same key).
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using LetItGrow;
using LetItGrow.Farming;
using UnityEngine;

namespace LigClientTest
{
    public partial class AutoTest
    {
        internal static GameObject ScarecrowGo, SiloGo;
        internal static ScarecrowController Scarecrow;
        internal static FarmSilo Silo;

        IEnumerator PhaseS()
        {
            Player me = Player.m_localPlayer;
            Vector3 fwd = me.transform.forward; fwd.y = 0f; fwd.Normalize();
            Vector3 right = Vector3.Cross(Vector3.up, fwd);
            ScarecrowGo = Build(FarmPrefabManager.ScarecrowPrefabName, OnGround(me.transform.position + fwd * 4f), Quaternion.LookRotation(-fwd));
            SiloGo = Build(FarmPrefabManager.FarmSiloPrefabName, OnGround(me.transform.position + fwd * 4f + right * 3f), Quaternion.LookRotation(-fwd));
            yield return Sec(2f);
            Scarecrow = ScarecrowGo != null ? ScarecrowGo.GetComponent<ScarecrowController>() : null;
            Silo = SiloGo != null ? SiloGo.GetComponent<FarmSilo>() : null;
            int stocked = 0;
            if (Silo != null && Silo.Container != null)
            {
                foreach (var (item, n) in new[] { ("CarrotSeeds", 20), ("TurnipSeeds", 20), ("Carrot", 10), ("BarleySeeds", 10) })
                {
                    GameObject prefab = ObjectDB.instance.GetItemPrefab(item);
                    if (prefab == null) continue;
                    ItemDrop.ItemData data = prefab.GetComponent<ItemDrop>().m_itemData.Clone();
                    data.m_stack = n;
                    data.m_dropPrefab = prefab;
                    if (Silo.Container.GetInventory().AddItem(data)) stocked++;
                }
            }
            yield return Sec(1f);
            Face(ScarecrowGo != null ? ScarecrowGo.transform.position - me.transform.position : fwd);
            me.m_lookPitch = 15f;
            int inRange = Scarecrow != null ? Scarecrow.GetSilosInRange().Count : -1;
            Check(Scarecrow != null && Silo != null && stocked >= 2 && inRange >= 1, "S1 a Scarecrow and a stocked Farm Silo stand in front of the player",
                $"Scarecrow {(Scarecrow != null)}, Silo {(Silo != null)}, {stocked} kinds of item stocked, Silos in the Scarecrow's range {inRange}");
        }

        static GameObject Build(string prefabName, Vector3 at, Quaternion rot)
        {
            GameObject prefab = ZNetScene.instance.GetPrefab(prefabName);
            if (prefab == null) { Log($"prefab {prefabName} not found"); return null; }
            GameObject go = UnityEngine.Object.Instantiate(prefab, at, rot);
            ZNetView nv = go.GetComponent<ZNetView>();
            Player me = Player.m_localPlayer;
            if (nv != null && nv.GetZDO() != null)
            {
                nv.GetZDO().Set(ZDOVars.s_creator, me.GetPlayerID());
                nv.GetZDO().Set(ZDOVars.s_creatorName, me.GetPlayerName());
            }
            go.GetComponent<Piece>()?.SetCreator(me.GetPlayerID());
            return go;
        }

        // ------------------------------------------------------------------------------------------ Esc for one frame
        internal static int FakeEscFrame = -1;
        static bool escPatched;

        /// <summary>Every reader of a key press the game and LIG use: ZInput.GetKeyDown(KeyCode, ...) and Input.GetKeyDown(KeyCode).</summary>
        internal static string PatchEsc(Harmony h)
        {
            if (escPatched) return "already";
            escPatched = true;
            var targets = new List<MethodBase>();
            targets.AddRange(typeof(ZInput).GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)
                .Where(m => m.Name == "GetKeyDown" && m.ReturnType == typeof(bool) && m.GetParameters().Length >= 1 && m.GetParameters()[0].ParameterType == typeof(KeyCode)));
            MethodInfo unity = typeof(Input).GetMethod("GetKeyDown", new[] { typeof(KeyCode) });
            if (unity != null) targets.Add(unity);
            var post = new HarmonyMethod(typeof(AutoTest).GetMethod(nameof(EscPostfix), BindingFlags.NonPublic | BindingFlags.Static));
            var done = new List<string>();
            foreach (MethodBase m in targets)
            {
                try { h.Patch(m, postfix: post); done.Add($"{m.DeclaringType.Name}.{m.Name}({string.Join(",", m.GetParameters().Select(p => p.ParameterType.Name))})"); }
                catch (Exception e) { done.Add($"{m.Name} NOT patched: {e.Message}"); }
            }
            return string.Join("; ", done);
        }

        static void EscPostfix(object[] __args, ref bool __result)
        {
            if (FakeEscFrame == Time.frameCount && __args != null && __args.Length > 0 && __args[0] is KeyCode k && k == KeyCode.Escape) __result = true;
        }

        /// <summary>Esc is "pressed" during the next frame only; returns after a few frames so both readers have run.</summary>
        static IEnumerator PressEsc()
        {
            FakeEscFrame = Time.frameCount + 1;
            yield return null;
            yield return null;
            yield return null;
            yield return null;
        }
    }
}
