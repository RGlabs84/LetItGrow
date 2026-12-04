using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using BepInEx;
using HarmonyLib;

namespace LetItGrow
{
    // 0.5.1 "9L" (libs-Tools/IMPLEMENTATIONS/9L-LOCALIZATION.md; no-Jotunn shape copied from Njord 2.1.2's
    // Core/NjordLocalization.cs): every string a player sees is a "lig_" token in the player's game language.
    //
    // Let It Grow has no Jotunn, so it does what Jotunn does by hand: a Localization.SetupLanguage postfix writes LIG's
    // words into Valheim's own dictionary, English first and the language on top, so a key a language lacks stays English.
    //
    // Where a word comes from (later wins, key by key):
    //   1. English, compiled in below: always there, so a token can never show as "[lig_...]".
    //   2. Translations/<Language>/letitgrow.json, embedded in the DLL (the English file is the source for translators).
    //   3. BepInEx/config/LetItGrow/Translations/<Language>/*.json on the player's machine: fix a word or add a language
    //      with no rebuild. A broken file is a warning and is skipped; unknown keys are ignored.
    // Config names and descriptions, console commands, the farming export and the log stay English (9L trap 6).
    // The server's answers to a settings change travel as English text ("lig_wire_" keys) and are turned back into the
    // player's language on receipt (9L trap 2), so 0.5.0 and 0.5.1 players and servers mix freely.
    public static class LigText
    {
        // The English source. Translations/English/letitgrow.json must say exactly the same (tools/check_translations.py).
        public static readonly Dictionary<string, string> English = new Dictionary<string, string>
        {
            // pieces (m_name / m_description tokens since 0.5.1; the old English names are migrated, see LigKnownPieces)
            { "lig_piece_scarecrow", "Scarecrow" },
            { "lig_piece_scarecrow_desc", "Auto-harvests and auto-replants crops within its scan radius. Interact to configure." },
            { "lig_piece_silo", "Farm Silo" },
            { "lig_piece_silo_desc", "Stores seeds for Scarecrows to plant, and crops for them to deposit." },
            { "lig_piece_wild_desc", "Planted from the wild - the real thing, exactly as it grows in the world. Regrows on its own; a Scarecrow harvests it every time it does." },

            // hover text
            { "lig_hover_configure", "Configure" },
            { "lig_hover_farming", "Farming a $1" },
            { "lig_hover_silo_use_one", "$1 silo in use" },
            { "lig_hover_silo_use_many", "$1 silos in use" },
            { "lig_hover_linked_use_one", "$1 linked silo in use" },
            { "lig_hover_linked_use_many", "$1 linked silos in use" },
            { "lig_hover_silo_full_one", "$1 silo - <color=orange>FULL, harvest paused</color>" },
            { "lig_hover_silo_full_many", "$1 silos - <color=orange>FULL, harvest paused</color>" },
            { "lig_hover_linked_full_one", "$1 linked silo - <color=orange>FULL, harvest paused</color>" },
            { "lig_hover_linked_full_many", "$1 linked silos - <color=orange>FULL, harvest paused</color>" },
            { "lig_silo_shared", "Shared with nearby Scarecrows" },
            { "lig_silo_reserved_one", "Reserved for $1 linked Scarecrow" },
            { "lig_silo_reserved_many", "Reserved for $1 linked Scarecrows" },
            { "lig_silo_links", "Scarecrow links" },
            { "lig_plant_ready", "Ready to harvest" },
            { "lig_plant_ready_in", "Ready in $1" },
            { "lig_wild_regrowing", "Regrowing..." },
            { "lig_wild_regrows_in", "Regrows in $1" },
            { "lig_time_hm", "$1h $2m" },
            { "lig_time_ms", "$1m $2s" },

            // the farm's shape, in one short phrase (also inside the server's "settings saved" answer)
            { "lig_area_circle", "$1m circle" },
            { "lig_area_square", "$1m square" },
            { "lig_area_square_turned", "$1m square, turned $2°" },
            { "lig_area_rectangle", "$1 x $2m rectangle" },
            { "lig_area_rectangle_turned", "$1 x $2m rectangle, turned $3°" },

            // why a Scarecrow has no Silo
            { "lig_nosilo_linked", "none of its linked Silos is within its $1m Silo Range" },
            { "lig_nosilo_reserved", "every Farm Silo within $1m is linked to another Scarecrow" },
            { "lig_nosilo_none", "no Farm Silo within $1m" },

            // a crop's seed-to-harvest ratio
            { "lig_ratio_tree", "grows into a tree - the Scarecrow cannot harvest it" },
            { "lig_ratio_regrows", "$1 seed, then regrows in place" },
            { "lig_ratio_self", "$1 seed -> $2 back, self-sustaining" },
            { "lig_ratio_restock", "$1 seed -> $2 $3, needs restocking" },

            // shared window words
            { "lig_ui_close", "Close" },
            { "lig_ui_cancel", "Cancel" },

            // the Scarecrow panel
            { "lig_sc_title", "SCARECROW" },
            { "lig_sc_silos_none", "Farm Silos: none ($1)" },
            { "lig_sc_silos_linked", "Farm Silos: $1 linked" },
            { "lig_sc_silos_in_range", "Farm Silos: $1 in range" },
            { "lig_sc_silos_linked_tip", "This Scarecrow uses ONLY its linked Silos (the beams show which). Seeds are drawn from and harvests stored in the nearest one with room. Use 'Link Silos' to change them." },
            { "lig_sc_silos_auto_tip", "Automatic: every Farm Silo within $1m is used, except Silos another Scarecrow has linked (those are reserved for it). Seeds are drawn from and harvests stored in the nearest one with room. Link specific Silos to choose exactly which ones." },
            { "lig_sc_silo_range", "Silo Range: $1m" },
            { "lig_sc_silo_range_tip", "How far away a Silo can be for this Scarecrow to use or link it, in meters. Capped by the server's Max Silo Range." },
            { "lig_sc_link_silos", "Link Silos" },
            { "lig_sc_link_silos_tip", "Choose exactly which Silos this Scarecrow uses. A linked Silo is reserved: only the Scarecrows linked to it use it." },
            { "lig_sc_full", "<color=orange>Silos full - harvest paused.</color> Mature crops stay in the ground until there is room." },
            { "lig_sc_full_tip", "The farm never drops produce on the floor: when no Silo in range can take a crop's yield, that crop is left standing and picked the moment a Silo has space. Empty a Silo or place another one nearby to resume." },
            { "lig_sc_crop", "Crop: $1" },
            { "lig_sc_crop_stock", "Crop: $1  ($2 in Silos)" },
            { "lig_sc_crop_none", "Crop: none" },
            { "lig_sc_crop_tip", "What this Scarecrow replants. Stock the matching seed in the linked Silo - the picker names the exact item to stock." },
            { "lig_sc_regrows_tip", "Once grown it stays in the ground and regrows after each harvest. Seeds are only spent on empty spots." },
            { "lig_sc_self_tip", "This crop harvests back into the same item it costs to plant, so the Silo refills itself - stock it once and leave it." },
            { "lig_sc_restock_tip", "This crop does NOT harvest back into its own seed, so the Silo will run down and need restocking by hand." },
            { "lig_sc_assign", "Assign Crop" },
            { "lig_sc_assign_tip", "Pick which crop to replant. Lists every plantable crop with its seed-to-harvest ratio; self-sustaining ones are listed first." },
            { "lig_sc_enabled", "Enabled" },
            { "lig_sc_enabled_tip", "Turns this one Scarecrow's automation on or off, without affecting any other. Applied by the server - only the Scarecrow's builder or an admin may change settings." },
            { "lig_sc_seeds_per_plant", "Seeds/Plant" },
            { "lig_sc_seeds_per_plant_tip", "How many seeds to take from the Silos per plant. Leave at 1 unless you want planting to cost extra." },
            { "lig_sc_min_reserve", "Min Reserve" },
            { "lig_sc_min_reserve_tip", "Seeds the Scarecrow will never spend, so a stock you're saving isn't planted away. 0 means it may use everything." },
            { "lig_sc_seed_loop", "Seed loop: 1 $1 -> $2 $3" },
            { "lig_sc_seed_loop_tip", "Some of the harvest can be replanted to grow new seeds, closing the loop. At a ratio of $1 or less the farm fully sustains itself." },
            { "lig_sc_seed_ratio", "Seed Ratio" },
            { "lig_sc_seed_ratio_off", "Seed Ratio (off)" },
            { "lig_sc_seed_ratio_tip", "Plants 1 seed-making '$1' for every N '$2'. $3 or less keeps the Silos' seeds from ever running out; 0 disables the loop. When seeds DO run out and the loop is on, harvest stock is replanted for seeds automatically." },
            { "lig_sc_close_tip", "Closes this panel. Esc or Tab closes it too. Drag the panel by any empty part to move it; it opens there next time." },
            { "lig_sc_circle", "Circle" },
            { "lig_sc_square", "Square" },
            { "lig_sc_rectangle", "Rectangle" },
            { "lig_sc_shape_tip", "The outline the Scarecrow farms inside, centred on itself. The green line on the ground shows it while this panel is open. Switching shape keeps the size as close as the server's cap allows." },
            { "lig_sc_radius", "Radius" },
            { "lig_sc_radius_tip", "How far out from the Scarecrow to harvest and replant, in meters. Only cultivated ground inside this circle is used." },
            { "lig_sc_side", "Side" },
            { "lig_sc_side_tip", "Width of the square field in meters, centred on the Scarecrow. Only cultivated ground inside the square is used." },
            { "lig_sc_width", "Width" },
            { "lig_sc_width_tip", "Width of the field in meters, side to side, centred on the Scarecrow. Width and length share one cap: the farther corner may be at most the server's Max Scan Radius from the Scarecrow." },
            { "lig_sc_length", "Length" },
            { "lig_sc_length_tip", "Length of the field in meters, front to back, centred on the Scarecrow. Width and length share one cap: the farther corner may be at most the server's Max Scan Radius from the Scarecrow." },
            { "lig_sc_rotation", "Rotation" },
            { "lig_sc_rotation_tip", "Turns the field around the Scarecrow, in 5 degree steps, so it can line up with your fences. The planting rows turn with it." },
            { "lig_sc_reaches", "Reaches $1m at its farthest (server cap $2m)" },
            { "lig_sc_reaches_tip", "Distance from the Scarecrow to the farthest point of the field - a circle's edge or a box's corner. The server's Max Scan Radius caps this, not the side length, so a square tops out at about 1.41x the cap across." },
            { "lig_sc_pick_row", "$1  [$2 in Silos]  ($3)" },
            { "lig_sc_pick_title", "Pick a crop  -  only seeds stocked in a Silo are shown" },
            { "lig_sc_pick_no_silo", "No Silo to draw from - $1" },
            { "lig_sc_pick_nothing", "Nothing plantable stocked - put seeds in a Silo in range first" },
            { "lig_sc_set_regrows", "Crop set: $1. Each one stays and regrows - stock the Silo to fill the field." },
            { "lig_sc_set_self", "Crop set: $1. Self-sustaining - stock the Silo once to start it off." },
            { "lig_sc_set_restock", "Crop set: $1. Stock '$1' in the Silo; it harvests into $2, so it will need restocking." },
            { "lig_sc_nothing_pickable", "nothing pickable" },

            // the Silo link panel
            { "lig_sl_title_links", "LINKED SILOS" },
            { "lig_sl_title_silo", "FARM SILO" },
            { "lig_sl_head_linked", "Linked: this Scarecrow uses ONLY the Silos marked Linked." },
            { "lig_sl_head_auto", "Automatic: this Scarecrow uses every Silo in range that no Scarecrow has linked. Link one to choose exactly which." },
            { "lig_sl_head_shared", "Shared: any nearby Scarecrow without links uses this Silo. Link it to reserve it." },
            { "lig_sl_head_reserved_one", "Reserved: only the $1 linked Scarecrow uses this Silo." },
            { "lig_sl_head_reserved_many", "Reserved: only the $1 linked Scarecrows use this Silo." },
            { "lig_sl_link", "Link" },
            { "lig_sl_unlink", "Unlink" },
            { "lig_sl_silo_row", "Silo $1  ·  $2" },
            { "lig_sl_scarecrow_row", "Scarecrow $1  ·  $2" },
            { "lig_sl_mark_linked", "linked" },
            { "lig_sl_mark_reserved", "reserved by another" },
            { "lig_sl_mark_missing", "missing or out of range" },
            { "lig_sl_mark_beyond", "beyond its $1m range" },
            { "lig_sl_no_crop", "no crop" },
            { "lig_sl_tip_linked", "Linked to this Scarecrow. Unlink to stop using it." },
            { "lig_sl_tip_reserved", "Another Scarecrow has linked this Silo. Linking it here too shares it between them." },
            { "lig_sl_tip_free", "Not linked. Link it to reserve it for this Scarecrow." },
            { "lig_sl_tip_missing", "This link points at a Silo that is gone, was rebuilt by someone else, or is beyond the Silo Range. Unlink it, or raise the range." },
            { "lig_sl_tip_sc_linked", "This Scarecrow is linked to this Silo. Unlink to free the Silo from it (if it was that Scarecrow's last link, it goes back to using every unreserved Silo in range)." },
            { "lig_sl_tip_sc_link", "Link to reserve this Silo for that Scarecrow." },
            { "lig_sl_tip_sc_beyond", "This Silo is outside that Scarecrow's $1m Silo Range. Raise its range in its own panel first." },
            { "lig_sl_none_sc", "No Farm Silo within this Scarecrow's $1m Silo Range. Raise the range or build a Silo closer." },
            { "lig_sl_none_silo", "No Scarecrow within $1m of this Silo is loaded." },
            { "lig_sl_unlink_all", "Unlink all" },
            { "lig_sl_unlink_all_tip_sc", "Drops every link on this Scarecrow; it goes back to using every unreserved Silo in range." },
            { "lig_sl_unlink_all_tip_silo", "Frees this Silo from every Scarecrow that linked it; it goes back to being shared." },
            { "lig_sl_close_tip", "Closes this panel. Esc or Tab closes it too." },
            { "lig_sl_empty", "empty" },
            { "lig_sl_items_one", "$1 item" },
            { "lig_sl_items_many", "$1 items" },
            { "lig_where_here", "right here" },
            { "lig_where", "$1m $2" },
            { "lig_dir_n", "N" },
            { "lig_dir_ne", "NE" },
            { "lig_dir_e", "E" },
            { "lig_dir_se", "SE" },
            { "lig_dir_s", "S" },
            { "lig_dir_sw", "SW" },
            { "lig_dir_w", "W" },
            { "lig_dir_nw", "NW" },

            // the picker list
            { "lig_pick_nothing", "(nothing found)" },
            { "lig_pick_more", "$1 to choose from - scroll for more" },

            // the Cultivator's grid mode
            { "lig_grid_on", "Grid placement: ON" },
            { "lig_grid_off", "Grid placement: OFF" },
            { "lig_grid_size", "Grid: $1x$2 @ $3m" },
            { "lig_grid_source_title", "Seed source" },
            { "lig_grid_player_inventory", "Player Inventory" },
            { "lig_grid_source_player", "Seed source: player inventory" },
            { "lig_grid_source", "Seed source: $1" },
            { "lig_grid_no_piece", "Grid placement: no plantable piece selected" },
            { "lig_grid_chest_busy", "Grid placement: seed chest is in use - try again" },
            { "lig_grid_planted", "Planted $1/$2" },
            { "lig_grid_blocked", " - $1 blocked" },
            { "lig_grid_no_seeds", " - $1 out of seeds" },
            { "lig_grid_capped", " - $1 skipped (grid cap)" },

            // the server's answers to a settings change: sent as this English text, matched back on receipt
            { "lig_wire_gone", "That Scarecrow no longer exists." },
            { "lig_wire_not_yours", "That Scarecrow is not yours to configure." },
            { "lig_wire_crop_bad", "That crop is not plantable on this server." },
            { "lig_wire_saved", "Scarecrow settings saved - farming a $1." },
            { "lig_wire_error", "Server error saving Scarecrow settings." },
            { "lig_wire_silo_gone", "That Silo no longer exists." },
            { "lig_wire_unlinked_some", "Unlinked $1 Scarecrow(s); $2 belong to someone else and were left linked." },
            { "lig_wire_silo_not_linked", "That Silo was not linked to any Scarecrow." },
            { "lig_wire_silo_unlinked_from", "Silo unlinked from $1 Scarecrow(s) - it is shared again." },
            { "lig_wire_cleared", "All Silo links cleared - the Scarecrow uses unreserved Silos in range again." },
            { "lig_wire_neither", "Neither that Scarecrow nor that Silo is yours to unlink." },
            { "lig_wire_not_linked", "Those two were not linked." },
            { "lig_wire_unlinked_last", "Silo unlinked. That was its last link, so the Scarecrow is back to using every unreserved Silo in range." },
            { "lig_wire_unlinked", "Silo unlinked." },
            { "lig_wire_link_needs", "Linking needs both the Scarecrow and the Silo to be yours (or an admin)." },
            { "lig_wire_too_far", "That Silo is $1m away - beyond this Scarecrow's $2m Silo Range. Raise the range first." },
            { "lig_wire_already", "Already linked." },
            { "lig_wire_max", "A Scarecrow can link at most $1 Silos." },
            { "lig_wire_linked_first", "Silo linked. This Scarecrow now uses only its linked Silos, and the Silo is reserved for it." },
            { "lig_wire_linked_n", "Silo linked ($1 linked)." },
            { "lig_wire_link_error", "Server error changing a Silo link." },
        };

        private static Dictionary<string, string> _current = English;

        /// <summary>The language LIG's words are in now (the last Localization.SetupLanguage).</summary>
        public static string Language { get; private set; } = "English";

        internal static void SetCurrent(string language, Dictionary<string, string> words)
        {
            Language = language ?? "English";
            _current = words ?? English;
        }

        /// <summary>A LIG word in the player's language, $1.. replaced by <paramref name="words"/>. Never throws; an unknown
        /// key comes back as itself.</summary>
        public static string L(string key, params object[] words)
        {
            string text;
            if (key == null) return string.Empty;
            if (!_current.TryGetValue(key, out text) && !English.TryGetValue(key, out text))
                text = key;
            return Insert(text, words);
        }

        /// <summary>The English line, for the log, the farming export and text that travels to other machines.</summary>
        public static string En(string key, params object[] words) =>
            Insert(English.TryGetValue(key, out string text) ? text : key, words);

        /// <summary>One of two keys by count: "_one" for exactly 1, else "_many" (each language words both as it can).</summary>
        public static string Count(string stem, int n, params object[] words)
        {
            var all = new object[(words?.Length ?? 0) + 1];
            all[0] = n;
            if (words != null) Array.Copy(words, 0, all, 1, words.Length);
            return L(stem + (n == 1 ? "_one" : "_many"), all);
        }

        /// <summary>English or the player's language, for text built in one place and shown in two (hover vs log).</summary>
        public static string Pick(bool english, string key, params object[] words) => english ? En(key, words) : L(key, words);

        /// <summary>"1h 5m" / "3m 20s" in the player's language.</summary>
        public static string Duration(double seconds)
        {
            TimeSpan t = TimeSpan.FromSeconds(Math.Max(0.0, seconds));
            return t.TotalHours >= 1.0 ? L("lig_time_hm", (int)t.TotalHours, t.Minutes) : L("lig_time_ms", t.Minutes, t.Seconds);
        }

        private static string Insert(string text, object[] words)
        {
            if (words == null) return text;
            // Highest first, so "$1" never eats the start of "$10".
            for (int i = words.Length - 1; i >= 0; i--)
                text = text.Replace("$" + (i + 1), Word(words[i]));
            return text;
        }

        private static string Word(object w)
        {
            if (w == null) return string.Empty;
            if (w is IFormattable f) return f.ToString(null, CultureInfo.InvariantCulture);
            return w.ToString();
        }

        // ─────────────────────────────────────────────────────────────
        // TEXT FROM THE SERVER (9L trap 2)
        // ─────────────────────────────────────────────────────────────

        // The server answers a settings change with an English sentence (a 0.5.0 client reads it as it is). The receiver
        // turns a sentence it recognises back into its own language, and the words inside it too (the farm's shape in
        // "settings saved - farming a 20m square"); anything else shows as sent.
        private static List<(string key, Regex match)> _wire, _area;

        public static string FromWire(string text) => Match(text, "lig_wire_");

        private static string Match(string text, string prefix)
        {
            if (string.IsNullOrEmpty(text))
                return text;

            try
            {
                if (_wire == null)
                {
                    _wire = Patterns("lig_wire_");
                    _area = Patterns("lig_area_");
                }

                foreach (var (key, match) in prefix == "lig_wire_" ? _wire : _area)
                {
                    Match m = match.Match(text);
                    if (!m.Success) continue;
                    var words = new List<object>();
                    for (int i = 1; i <= 9 && m.Groups["w" + i].Success; i++)
                    {
                        string w = m.Groups["w" + i].Value;
                        // a whole sentence may carry the farm's shape: that phrase is turned too
                        words.Add(prefix == "lig_wire_" ? Match(w, "lig_area_") : w);
                    }
                    return L(key, words.ToArray());
                }
            }
            catch (Exception e)
            {
                Plugin.Log?.LogWarning($"LetItGrow: a message from the server was shown as sent ({e.Message}).");
            }

            return text;
        }

        private static List<(string, Regex)> Patterns(string prefix)
        {
            var list = new List<(string, Regex)>();
            foreach (var kv in English)
            {
                if (!kv.Key.StartsWith(prefix, StringComparison.Ordinal))
                    continue;
                string pattern = "^" + Regex.Escape(kv.Value) + "$";
                for (int i = 1; i <= 9; i++)
                    pattern = pattern.Replace(Regex.Escape("$" + i), "(?<w" + i + ">.+?)");
                list.Add((kv.Key, new Regex(pattern, RegexOptions.CultureInvariant)));
            }
            return list;
        }
    }

    public static class LigLocalization
    {
        public const string ResourcePrefix = "LetItGrow.Translations.";
        public const string TemplateFile = "TEMPLATE-English.json";
        public static string OverrideDir => Path.Combine(Paths.ConfigPath, "LetItGrow", "Translations");

        /// <summary>Every language LIG knows and its words: English, the built-in nine, and the player's overrides.</summary>
        public static readonly Dictionary<string, Dictionary<string, string>> Languages =
            new Dictionary<string, Dictionary<string, string>>();

        /// <summary>Languages and token counts loaded, for the log and the test driver.</summary>
        public static readonly Dictionary<string, int> Loaded = new Dictionary<string, int>();

        private static readonly AccessTools.FieldRef<Localization, Dictionary<string, string>> Translations =
            AccessTools.FieldRefAccess<Localization, Dictionary<string, string>>("m_translations");

        private static bool _setUp;

        /// <summary>From Plugin.Awake: reads the built-in and the override files once. Harmless on a headless server.</summary>
        public static void Setup()
        {
            if (_setUp)
                return;
            _setUp = true;

            Languages.Clear();
            Languages["English"] = new Dictionary<string, string>(LigText.English);

            try { LoadEmbedded(); }
            catch (Exception e) { Plugin.Log?.LogWarning($"LetItGrow: built-in translations not loaded, English stays ({e.Message})."); }

            try { LoadOverrides(); }
            catch (Exception e) { Plugin.Log?.LogWarning($"LetItGrow: translation overrides not loaded ({e.Message})."); }

            Loaded.Clear();
            var parts = new List<string>();
            foreach (var kv in Languages)
            {
                Loaded[kv.Key] = kv.Value.Count;
                parts.Add($"{kv.Key} {kv.Value.Count}");
            }
            Plugin.Log?.LogInfo($"LetItGrow: Localization: {Loaded.Count} languages ({string.Join(", ", parts)}) of {LigText.English.Count} tokens.");

            WriteTemplate();
        }

        /// <summary>The words for <paramref name="language"/>: English under the language.</summary>
        public static Dictionary<string, string> WordsFor(string language)
        {
            var words = new Dictionary<string, string>(LigText.English);
            if (!string.IsNullOrEmpty(language) && Languages.TryGetValue(language, out var lang))
                foreach (var kv in lang)
                    words[kv.Key] = kv.Value;    // for "English" this is an English override file, if any
            return words;
        }

        /// <summary>From the Localization.SetupLanguage postfix: puts LIG's words for <paramref name="language"/> into
        /// Valheim's dictionary and empties its cache.</summary>
        public static void Apply(Localization loc, string language)
        {
            if (!_setUp)
                Setup();

            if (string.IsNullOrEmpty(language))
                language = LigText.Language;

            Dictionary<string, string> words = WordsFor(language);
            LigText.SetCurrent(language, words);

            if (loc == null)
                return;

            try
            {
                Dictionary<string, string> map = Translations(loc);
                foreach (var kv in words)
                    map[kv.Key] = kv.Value;

                // Localize keeps an LRU cache of what it has already translated.
                object cache = AccessTools.Field(typeof(Localization), "m_cache")?.GetValue(loc);
                cache?.GetType().GetMethod("EvictAll")?.Invoke(cache, null);
            }
            catch (Exception e)
            {
                Plugin.Log?.LogWarning($"LetItGrow: could not add LIG's words to the game's dictionary ({e.Message}).");
            }
        }

        private static void LoadEmbedded()
        {
            Assembly asm = typeof(LigLocalization).Assembly;
            foreach (string name in asm.GetManifestResourceNames())
            {
                if (!name.StartsWith(ResourcePrefix, StringComparison.Ordinal) || !name.EndsWith(".json", StringComparison.Ordinal))
                    continue;
                string lang = name.Substring(ResourcePrefix.Length, name.Length - ResourcePrefix.Length - ".json".Length);
                try
                {
                    using (Stream s = asm.GetManifestResourceStream(name))
                    using (var r = new StreamReader(s, Encoding.UTF8))
                        Merge(lang, r.ReadToEnd(), "built-in " + lang);
                }
                catch (Exception e)
                {
                    Plugin.Log?.LogWarning($"LetItGrow: built-in {lang} translation skipped ({e.Message}).");
                }
            }
        }

        private static void LoadOverrides()
        {
            string root = OverrideDir;
            if (!Directory.Exists(root))
                return;

            foreach (string dir in Directory.GetDirectories(root))
            {
                string lang = Path.GetFileName(dir);
                foreach (string file in Directory.GetFiles(dir, "*.json"))
                {
                    try
                    {
                        Merge(lang, File.ReadAllText(file, Encoding.UTF8), file);
                        Plugin.Log?.LogInfo($"LetItGrow: translation override loaded: {lang}/{Path.GetFileName(file)}");
                    }
                    catch (Exception e)
                    {
                        Plugin.Log?.LogWarning($"LetItGrow: translation override {file} skipped: {e.Message}");
                    }
                }
            }
        }

        private static void Merge(string lang, string json, string source)
        {
            if (string.IsNullOrEmpty(lang) || !char.IsUpper(lang[0]))
            {
                Plugin.Log?.LogWarning($"LetItGrow: {source}: '{lang}' is not a Valheim language name (e.g. German, Portuguese_Brazilian); skipped.");
                return;
            }

            Dictionary<string, string> parsed = LigFlatJson.Parse(json);
            if (!Languages.TryGetValue(lang, out var words))
                Languages[lang] = words = new Dictionary<string, string>();

            int unknown = 0;
            foreach (var kv in parsed)
            {
                string key = kv.Key.TrimStart('$');
                if (string.IsNullOrEmpty(kv.Value)) continue;            // empty = "not translated yet": English shows
                if (!LigText.English.ContainsKey(key)) { unknown++; continue; }
                words[key] = kv.Value;
            }
            if (unknown > 0)
                Plugin.Log?.LogWarning($"LetItGrow: {source}: {unknown} unknown key(s) ignored.");
        }

        // The current English source next to the overrides, for anyone writing a translation. It sits at the folder's top
        // level, where nothing is loaded from, and is rewritten only when the English changed.
        private static void WriteTemplate()
        {
            try
            {
                string text = LigFlatJson.Write(LigText.English);
                string path = Path.Combine(OverrideDir, TemplateFile);
                if (File.Exists(path) && File.ReadAllText(path, Encoding.UTF8) == text)
                    return;
                Directory.CreateDirectory(OverrideDir);
                File.WriteAllText(path, text, new UTF8Encoding(false));
            }
            catch (Exception e)
            {
                Plugin.Log?.LogWarning($"LetItGrow: translation template not written (non-fatal): {e.Message}");
            }
        }
    }

    // Every language Valheim sets up gets LIG's words: English first, the language on top (the Jotunn behaviour, by hand).
    [HarmonyPatch(typeof(Localization), nameof(Localization.SetupLanguage))]
    public static class Localization_SetupLanguage_Patch
    {
        [HarmonyPostfix]
        public static void Postfix(Localization __instance, string language)
        {
            try { LigLocalization.Apply(__instance, language); }
            catch (Exception e) { Plugin.Log?.LogWarning($"LetItGrow: words not added for {language} ({e.Message})."); }
        }
    }

    // 9L trap 1: a piece's m_name is a save key. Player.m_knownRecipes holds the names of the pieces a character has
    // unlocked, and 0.5.1 renamed "Scarecrow" and "Farm Silo" to tokens. Without this, every character that knew them
    // would get the "new piece" popup again; the new name is added quietly when the old one is known.
    [HarmonyPatch(typeof(Player), "AddKnownPiece")]
    public static class LigKnownPieces
    {
        private static readonly Dictionary<string, string> Legacy = new Dictionary<string, string>
        {
            { "$lig_piece_scarecrow", "Scarecrow" },
            { "$lig_piece_silo", "Farm Silo" },
        };

        [HarmonyPrefix]
        public static bool Prefix(Player __instance, Piece piece)
        {
            if (piece == null || __instance.m_knownRecipes == null || !Legacy.TryGetValue(piece.m_name ?? "", out string old))
                return true;
            if (__instance.m_knownRecipes.Contains(piece.m_name) || !__instance.m_knownRecipes.Contains(old))
                return true;
            __instance.m_knownRecipes.Add(piece.m_name);
            return false;
        }
    }

    /// <summary>
    /// A JSON object of string values, nothing more: what a translation file is. Copied from Njord 2.1.2's FlatJson
    /// (LIG carries no JSON library). Anything else (a nested object, a number, a trailing comma) is an error, and the
    /// file is skipped with a warning.
    /// </summary>
    public static class LigFlatJson
    {
        public static Dictionary<string, string> Parse(string json)
        {
            var result = new Dictionary<string, string>();
            int i = 0;
            if (json == null) throw new FormatException("empty file");
            if (json.Length > 0 && json[0] == '﻿') i++;   // a BOM is tolerated here; check_translations refuses it in the repo

            Skip(json, ref i);
            Expect(json, ref i, '{');
            Skip(json, ref i);
            if (Peek(json, i) == '}') { i++; return End(json, i, result); }

            while (true)
            {
                Skip(json, ref i);
                string key = ReadString(json, ref i);
                Skip(json, ref i);
                Expect(json, ref i, ':');
                Skip(json, ref i);
                string value = ReadString(json, ref i);
                result[key] = value;
                Skip(json, ref i);
                char c = Peek(json, i);
                if (c == ',') { i++; continue; }
                if (c == '}') { i++; return End(json, i, result); }
                throw new FormatException($"',' or '}}' expected at character {i}");
            }
        }

        private static Dictionary<string, string> End(string json, int i, Dictionary<string, string> result)
        {
            Skip(json, ref i);
            if (i < json.Length) throw new FormatException($"text after the closing '}}' at character {i}");
            return result;
        }

        private static char Peek(string s, int i) => i < s.Length ? s[i] : '\0';

        private static void Skip(string s, ref int i)
        {
            while (i < s.Length && char.IsWhiteSpace(s[i])) i++;
        }

        private static void Expect(string s, ref int i, char c)
        {
            if (Peek(s, i) != c) throw new FormatException($"'{c}' expected at character {i}");
            i++;
        }

        private static string ReadString(string s, ref int i)
        {
            Expect(s, ref i, '"');
            var sb = new StringBuilder();
            while (true)
            {
                if (i >= s.Length) throw new FormatException("a string never ends");
                char c = s[i++];
                if (c == '"') return sb.ToString();
                if (c != '\\') { sb.Append(c); continue; }
                if (i >= s.Length) throw new FormatException("a string never ends");
                char e = s[i++];
                switch (e)
                {
                    case '"': sb.Append('"'); break;
                    case '\\': sb.Append('\\'); break;
                    case '/': sb.Append('/'); break;
                    case 'b': sb.Append('\b'); break;
                    case 'f': sb.Append('\f'); break;
                    case 'n': sb.Append('\n'); break;
                    case 'r': sb.Append('\r'); break;
                    case 't': sb.Append('\t'); break;
                    case 'u':
                        if (i + 4 > s.Length) throw new FormatException("a \\u escape is cut short");
                        sb.Append((char)int.Parse(s.Substring(i, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture));
                        i += 4;
                        break;
                    default: throw new FormatException($"unknown escape \\{e} at character {i - 1}");
                }
            }
        }

        public static string Write(Dictionary<string, string> words)
        {
            var sb = new StringBuilder("{\n");
            int n = 0;
            foreach (var kv in words)
            {
                sb.Append("  ").Append(Quote(kv.Key)).Append(": ").Append(Quote(kv.Value));
                sb.Append(++n < words.Count ? ",\n" : "\n");
            }
            return sb.Append("}\n").ToString();
        }

        private static string Quote(string s)
        {
            var sb = new StringBuilder("\"");
            foreach (char c in s)
            {
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default: sb.Append(c); break;
                }
            }
            return sb.Append('"').ToString();
        }
    }
}
