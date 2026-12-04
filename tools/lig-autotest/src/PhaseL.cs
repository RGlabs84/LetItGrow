// L: 9L (libs-Tools/IMPLEMENTATIONS/9L-LOCALIZATION.md), Let It Grow 0.5.1 in every shipped language, in the live game.
// Adapted from AwayFromHome's tools/afh-autotest/src/PhaseL.cs. The expected text is read from the repo's
// Translations/<Language>/letitgrow.json (LIG_AUTOTEST_TRANSLATIONS), so a wrong word in a file is the file's fault and a
// wrong word on screen is the code's. The language is switched the way the game's settings do it (Localization.SetLanguage)
// and put back at the end; the runner restores HKCU\Software\IronGate after the run.
//   L1 all ten languages loaded with every key; L2 a player's override folder adds a language; L3 a broken file is a warning
//   L4.<lang> every token, the real Scarecrow's and Silo's names and hover text, the farm's shape, the server's replies
//      translated on arrival, no "[token]" anywhere; L6.<lang> screenshots of the Scarecrow panel with the crop list, and
//      the Silo link window, in German / French / Russian / Chinese / Japanese / Korean (looked at by a person)
//   L5 the known-piece migration: knowing "Scarecrow" (0.5.0) means no second "New piece" popup; never known = exactly one
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using LetItGrow;
using LetItGrow.Farming;
using LetItGrow.UI;
using UnityEngine;

namespace LigClientTest
{
    public partial class AutoTest
    {
        static readonly string[] Langs9L = { "English", "German", "French", "Spanish", "Portuguese_Brazilian", "Russian", "Polish", "Chinese", "Korean", "Japanese" };
        static readonly HashSet<string> ShotLangs = new HashSet<string>(Langs9L);   // every language: the long ones (Russian, German, Polish) clip first
        static bool MissingToken(string s) => System.Text.RegularExpressions.Regex.IsMatch(s ?? "", @"\[[A-Za-z0-9_]+\]");

        IEnumerator PhaseL()
        {
            Player me = Player.m_localPlayer;
            Localization loc = Localization.instance;
            string original = loc.GetSelectedLanguage();
            if (Scarecrow == null || Silo == null) { Result("SKIP", "L: 9L on a real farm", "no farm (phase S failed)"); yield break; }

            string dir = Environment.GetEnvironmentVariable("LIG_AUTOTEST_TRANSLATIONS");
            var expect = new Dictionary<string, Dictionary<string, string>>();
            foreach (string lang in Langs9L)
            {
                string f = dir != null ? Path.Combine(Path.Combine(dir, lang), "letitgrow.json") : null;
                if (f != null && File.Exists(f)) expect[lang] = LigFlatJson.Parse(File.ReadAllText(f));
            }
            Check(expect.Count == Langs9L.Length, "L0 expected words read", $"{expect.Count} of {Langs9L.Length} language files from {dir ?? "(LIG_AUTOTEST_TRANSLATIONS not set)"}");
            if (expect.Count == 0) yield break;

            var loaded = LigLocalization.Loaded;
            int all = LigText.English.Count;
            Check(Langs9L.All(l => loaded.TryGetValue(l, out int n) && n == all), "L1 all ten languages loaded, every key",
                string.Join(", ", loaded.Select(kv => $"{kv.Key} {kv.Value}")) + $" (of {all})");
            Check(loaded.TryGetValue("Swedish", out int sw) && sw == 1, "L2 a player's override folder adds a language",
                $"Swedish: {(loaded.ContainsKey("Swedish") ? sw.ToString() : "not loaded")} key(s), want 1 (the unknown key in the same file is ignored)");
            string bep = "";
            try
            {
                using (var fs = new FileStream(Path.Combine(BepInEx.Paths.BepInExRootPath, "LogOutput.log"), FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                using (var r = new StreamReader(fs)) bep = r.ReadToEnd();
            }
            catch (Exception e) { Log("LogOutput.log not read: " + e.Message); }
            bool warned = bep.Split('\n').Any(l => l.Contains("broken.json skipped") && l.Contains("[Warning"));
            Check(warned && !bep.Split('\n').Any(l => l.Contains("broken.json") && (l.Contains("[Error") || l.Contains("[Fatal"))),
                "L3 a broken translation file is skipped with a warning, never an error", warned ? "warning logged" : "no 'broken.json skipped' warning in LogOutput.log");

            Piece scPiece = ScarecrowGo.GetComponent<Piece>(), siloPiece = SiloGo.GetComponent<Piece>();
            Container siloBox = Silo.Container;
            try
            {
                foreach (string lang in Langs9L)
                {
                    loc.SetLanguage(lang);
                    yield return null;
                    yield return Sec(0.3f);
                    Dictionary<string, string> want = expect.TryGetValue(lang, out var w) ? w : new Dictionary<string, string>();
                    string W(string key, params string[] words)
                    {
                        string v = want.TryGetValue(key, out string t) && !string.IsNullOrEmpty(t) ? t : LigText.English[key];
                        for (int i = words.Length - 1; i >= 0; i--) v = v.Replace("$" + (i + 1), words[i]);
                        return v;
                    }
                    var bad = new List<string>();
                    int n = 0;
                    foreach (string key in LigText.English.Keys)
                    {
                        n++;
                        string got = loc.Localize("$" + key);
                        if (got != W(key)) bad.Add($"{key}='{got}' want '{W(key)}'");
                    }
                    n++; string sname = loc.Localize(scPiece.m_name);
                    if (sname != W("lig_piece_scarecrow")) bad.Add($"Scarecrow piece name '{sname}'");
                    n++; string sdesc = loc.Localize(scPiece.m_description);
                    if (sdesc != W("lig_piece_scarecrow_desc")) bad.Add($"Scarecrow description '{sdesc}'");
                    n++; string fname = loc.Localize(siloPiece.m_name);
                    if (fname != W("lig_piece_silo")) bad.Add($"Silo piece name '{fname}'");
                    n++; string hname = Scarecrow.GetHoverName();
                    if (hname != W("lig_piece_scarecrow")) bad.Add($"hover name '{hname}'");
                    string area = Scarecrow.GetArea().DescribeLocal();
                    n++; string htext = loc.Localize(Scarecrow.GetHoverText());
                    if (MissingToken(htext) || htext.Contains("$lig") || !htext.Contains(W("lig_hover_configure")) || !htext.Contains(W("lig_hover_farming", area)))
                        bad.Add($"Scarecrow hover '{htext.Replace("\n", " | ")}'");
                    n++; string stext = loc.Localize(siloBox.GetHoverText());
                    if (MissingToken(stext) || stext.Contains("$lig") || !stext.Contains(W("lig_silo_links")))
                        bad.Add($"Silo hover '{stext.Replace("\n", " | ")}'");
                    n++; string r1 = LigText.FromWire("Silo unlinked.");
                    if (r1 != W("lig_wire_unlinked")) bad.Add($"reply unlinked '{r1}'");
                    n++; string r2 = LigText.FromWire("That Silo is 31m away - beyond this Scarecrow's 30m Silo Range. Raise the range first.");
                    if (r2 != W("lig_wire_too_far", "31", "30")) bad.Add($"reply too far '{r2}'");
                    n++; string r3 = LigText.FromWire("Scarecrow settings saved - farming a 20 x 12m rectangle, turned 45°.");
                    if (r3 != W("lig_wire_saved", W("lig_area_rectangle_turned", "20", "12", "45"))) bad.Add($"reply saved '{r3}'");
                    n++; string r4 = LigText.FromWire("A line a newer server sends.");
                    if (r4 != "A line a newer server sends.") bad.Add($"unknown reply changed: '{r4}'");
                    Check(bad.Count == 0, $"L4.{lang} every word as its file says, on a real Scarecrow and Silo, and the server's replies",
                        bad.Count == 0 ? $"{n} of {n}" : $"{bad.Count} of {n} wrong: " + string.Join("; ", bad.Take(5)));

                    if (ShotLangs.Contains(lang))
                    {
                        ScarecrowUI.Open(Scarecrow);
                        yield return Sec(0.4f);
                        GuiQueue.Defer(ScarecrowUI.OpenCropPicker);
                        yield return Sec(0.8f);
                        yield return Shot($"L-panel-list-{lang}");
                        InventoryPickerGUI.Close();
                        Rect at = ScarecrowUI._windowRect;
                        GuiQueue.Defer(() => SiloLinkUI.OpenForScarecrow(Scarecrow, at));
                        yield return Sec(0.8f);
                        yield return Shot($"L-panel-links-{lang}");
                        ScarecrowUI.Close();
                        yield return Sec(0.3f);
                        SiloLinkUI.OpenForSilo(Silo);
                        yield return Sec(0.6f);
                        yield return Shot($"L-silo-{lang}");
                        SiloLinkUI.Close();
                        yield return Sec(0.3f);
                        Result("INFO", $"L6.{lang} screenshots", $"img/L-panel-list-{lang}.png, img/L-panel-links-{lang}.png, img/L-silo-{lang}.png: look at them (glyphs drawn, nothing clipped)");
                    }
                }

                // L5: the known-piece migration (9L trap 1), with a negative control
                loc.SetLanguage("English");
                yield return null;
                if (MessageHud.instance != null)
                {
                    var known = me.m_knownRecipes;
                    known.Remove(scPiece.m_name);
                    known.Add("Scarecrow");                                    // what a 0.5.0 player knew it as
                    int q0 = MessageHud.instance.m_unlockMsgQueue.Count;
                    me.AddKnownPiece(scPiece);
                    int q1 = MessageHud.instance.m_unlockMsgQueue.Count;
                    Check(q1 == q0 && known.Contains(scPiece.m_name), "L5a a player who knew 'Scarecrow' gets no second New piece popup",
                        $"popups +{q1 - q0}, knows the token {known.Contains(scPiece.m_name)}");
                    known.Remove(scPiece.m_name);
                    known.Remove("Scarecrow");
                    me.AddKnownPiece(scPiece);
                    int q2 = MessageHud.instance.m_unlockMsgQueue.Count;
                    Check(q2 == q1 + 1, "L5b control: a player who never knew it gets exactly one popup", $"popups +{q2 - q1}");
                }
                else Result("SKIP", "L5 known-piece migration", "no MessageHud");
            }
            finally
            {
                loc.SetLanguage(original);
                ScarecrowUI.Close();
                SiloLinkUI.Close();
                InventoryPickerGUI.Close();
            }
        }
    }
}
