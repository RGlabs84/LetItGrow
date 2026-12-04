using System;
using System.Collections.Generic;

namespace LetItGrow.UI
{
    // Menus schema v2 rules 10b and 11 (libs-Tools/IMPLEMENTATIONS/MENUS-SCHEMA-V2.md), 0.5.1.
    //
    // A GUI.Window callback runs AFTER the OnGUI that called GUI.Window has returned. An action a button asks for that
    // opens or closes a window (Close, Assign Crop, Link Silos, a picked row, Cancel) is therefore queued from inside the
    // callback and run at the START of the next OnGUI pass, before any window is drawn, on whatever event that pass is.
    // Never Repaint-only: Unity sends a Layout before every event, so the first pass after a click is a Layout, and a
    // Repaint-only run would change the window list between that Layout and its Repaint.
    public static class GuiQueue
    {
        private static readonly List<Action> Pending = new List<Action>();

        public static void Defer(Action action)
        {
            if (action != null) Pending.Add(action);
        }

        /// <summary>From Plugin.OnGUI, first thing, every event.</summary>
        public static void RunPending()
        {
            if (Pending.Count == 0) return;
            Action[] run = Pending.ToArray();
            Pending.Clear();
            foreach (Action a in run)
            {
                try { a(); }
                catch (Exception e) { Plugin.Log.LogWarning($"LetItGrow: a panel action failed (non-fatal): {e.Message}"); }
            }
        }

        public static void Clear() => Pending.Clear();
    }
}
