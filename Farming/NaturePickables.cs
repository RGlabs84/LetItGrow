using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UnityEngine;

namespace LetItGrow.Farming
{
    // WILD PICKABLES AS CROPS - BY PLACING THE VANILLA OBJECT. Berry bushes, mushrooms, thistle,
    // dandelions, fiddleheads: anything the world grows back on its own gets a Cultivator entry that
    // costs its own item (1 Raspberries -> a raspberry bush). What lands in the world is the VANILLA
    // prefab, exactly as the world generator would have put it there - no new prefab, no hash any
    // peer could fail to resolve, nothing on the wire an older client does not already understand.
    //
    // The Cultivator entry is a menu-only piece: a clone of the vanilla prefab carrying a Piece (icon,
    // cost, placement rules) and a NaturePiece marker naming its donor. It is never placed. Every
    // placement path - player, grid, Scarecrow - is intercepted and swaps in the donor, then stamps
    // the fresh ZDO with PlantedKey. That one flag is what makes a planted pickable a CROP: the
    // Scarecrow tracks it (wild ones stay untouched), the regrow multiplier applies to it on every
    // Awake, and the hover shows its regrow timer.
    //
    // ONE-TIME PLANTS THAT STAY (0.4.0). Magecap and Jotun Puffs have no regrow time in the game's
    // data and no hidden part, so vanilla DESTROYS them when picked. One the player grew from a
    // sapling (Plant.Grow) gets the same PlantedKey, and every copy then gives that INSTANCE a regrow
    // time and its `visual` child as the part to hide - in a prefix on Pickable.Awake, because vanilla
    // destroys a picked one-shot inside Awake itself. Wild ones are never flagged, so never changed.
    //
    // PLANTED BY ANOTHER MOD (0.4.0). A listed wild plant with a creator on record was placed by a
    // player (another mod's cultivator entry gave the vanilla prefab a Piece); the world generator
    // records none. It counts as planted - see IsPlanted(ZDO).
    //
    // Lesson that shaped this (0.2.0 first testbed run): the first cut registered the clones as real
    // prefabs, the server's ZNetScene could not see the client's hash for them, and it destroyed all
    // ten planted thistles as "invalid prefab" the moment their zone loaded. Vanilla objects cannot
    // fail that way.
    public static class NaturePickables
    {
        public const string PiecePrefix = "LetItGrow_Wild_";
        public const string PlantedKey = "lig_wildPlanted";

        // Every vanilla pickable that regrows AND is a plant. Magecap and Jotun Puffs are absent on
        // purpose: they have vanilla Cultivator saplings, and what those grow into is handled by the
        // Regrow In Place List. The ore, stone, flint, branch and treasure pickables are absent too; an
        // admin can still add anything by name - the code does not care what it is, only that it
        // regrows.
        public const string DefaultList =
            "RaspberryBush, BlueberryBush, CloudberryBush, LingonberryBush, " +
            "Pickable_Mushroom, Pickable_Mushroom_yellow, Pickable_Mushroom_blue, Pickable_SmokePuff, " +
            "Pickable_Thistle, Pickable_Dandelion, Pickable_Fiddlehead";

        // The default of 0.2.0 - 0.3.0. A saved list still equal to it was never customised.
        private const string DefaultListBefore040 =
            "RaspberryBush, BlueberryBush, CloudberryBush, " +
            "Pickable_Mushroom, Pickable_Mushroom_yellow, Pickable_Mushroom_blue, Pickable_SmokePuff, " +
            "Pickable_Thistle, Pickable_Dandelion, Pickable_Fiddlehead";

        public const string DefaultRegrowInPlace = "Pickable_Mushroom_Magecap, Pickable_Mushroom_JotunPuffs";

        // donor prefab name -> the menu piece built for it.
        private static readonly Dictionary<string, GameObject> MenuPieces = new Dictionary<string, GameObject>();
        private static readonly HashSet<string> Reported = new HashSet<string>();
        private static bool _hooksWired;

        public static IEnumerable<GameObject> Pieces => MenuPieces.Values.Where(p => p != null);

        public static bool IsNaturePiece(GameObject prefab) =>
            prefab != null && prefab.GetComponent<NaturePiece>() != null;

        public static GameObject FindPiece(string name) =>
            string.IsNullOrEmpty(name) ? null : MenuPieces.Values.FirstOrDefault(p => p != null && p.name == name);

        // Planted: flagged by this mod, or a listed wild plant a player placed some other way (a
        // creator is on record). Read from the ZDO alone, so every peer answers the same and nothing
        // has to be written.
        public static bool IsPlanted(ZDO zdo) =>
            zdo != null
            && (zdo.GetBool(PlantedKey)
                || (zdo.GetLong(ZDOVars.s_creator, 0L) != 0L && IsOnNatureList(zdo.GetPrefab())));

        public static bool IsPlanted(Pickable pickable) =>
            pickable != null && pickable.m_nview != null && pickable.m_nview.IsValid()
            && IsPlanted(pickable.m_nview.GetZDO());

        // Planted AND ours to take out. One that still carries a Piece (another mod is active) is
        // removed by the ordinary piece path, with that mod's own refund.
        public static bool IsRemovableByUs(Pickable pickable) =>
            IsPlanted(pickable) && pickable.GetComponent<Piece>() == null;

        // Prefab hashes of a comma-separated config list, rebuilt only when the string changes.
        private sealed class HashList
        {
            private string _raw;
            private HashSet<int> _hashes = new HashSet<int>();

            public bool Contains(string raw, int prefabHash)
            {
                if (!ReferenceEquals(raw, _raw))
                {
                    _raw = raw;
                    _hashes = new HashSet<int>(ParseList(raw).Select(name => name.GetStableHashCode()));
                }
                return _hashes.Contains(prefabHash);
            }
        }

        private static readonly HashList NatureHashes = new HashList();
        private static readonly HashList RegrowHashes = new HashList();

        private static bool IsOnNatureList(int prefabHash) =>
            ConfigManager.NaturePickablesEnabled.Value
            && (NatureHashes.Contains(ConfigManager.NaturePickableList.Value, prefabHash) || AutoHashes.Contains(prefabHash))
            && !ExcludeHashes.Contains(ConfigManager.NaturePickableExcludeList.Value, prefabHash);

        // ── MODDED PICKABLES (0.4.1) ───────────────────────────────────────────────────────────────
        // Up to 0.4.0 only names on the Nature Pickable List were plantable, and the list is vanilla's
        // names, so another mod's bushes never showed up. Two things fix it:
        //   * VANILLA vs MODDED. ZNetScene.m_prefabs holds exactly the scene's own (vanilla) prefabs when
        //     ZNetScene.Awake STARTS - mods append theirs in Awake postfixes (Jotunn) or later. A
        //     Priority.First prefix snapshots those names; anything registered beyond them is a mod's.
        //   * LATE REGISTRATION. A mod can add its prefabs after our own ZNetScene.Awake postfix ran.
        //     Game.Start runs after every Awake in the scene, so a second register pass there sees them
        //     (FarmPrefabHooks.Game_Start_Postfix). Missing-prefab warnings wait for that pass too.
        // Every machine works the list out from its own loaded mods - a server and its players run the
        // same modpack, so they agree on what counts as planted.
        private static readonly HashSet<string> VanillaPrefabNames = new HashSet<string>();
        private static readonly HashSet<int> AutoHashes = new HashSet<int>();
        private static readonly List<string> AutoNames = new List<string>();
        private static readonly HashList ExcludeHashes = new HashList();
        private static bool _worldReady;

        public static void SnapshotVanillaPrefabs(ZNetScene scene)
        {
            if (VanillaPrefabNames.Count > 0 || scene?.m_prefabs == null)
            {
                return;
            }
            foreach (GameObject prefab in scene.m_prefabs)
            {
                if (prefab != null)
                {
                    VanillaPrefabNames.Add(prefab.name);
                }
            }
        }

        public static void OnWorldReady()
        {
            _worldReady = true;
        }

        private static readonly string[] PlantWords =
        {
            "bush", "berry", "berries", "shrub", "herb", "flower", "mushroom", "shroom", "plant", "fern",
            "fruit", "bloom", "blossom", "vine", "weed", "thistle", "root", "leaf", "petal", "grass", "reed",
            "nettle", "clover", "moss", "seed",
        };

        // Why a modded pickable is NOT taken (null = it is taken). Shared with the console listing.
        private static string ModdedRefusal(GameObject prefab)
        {
            Pickable pickable = prefab.GetComponent<Pickable>();
            ItemDrop item = pickable?.m_itemPrefab != null ? pickable.m_itemPrefab.GetComponent<ItemDrop>() : null;
            if (pickable == null) return "no Pickable";
            if (item?.m_itemData?.m_shared == null) return "no item to drop";
            if (pickable.m_respawnTimeMinutes <= 0f) return "does not regrow";
            if (prefab.GetComponent<Plant>() != null) return "already a growing plant";
            if (prefab.GetComponent<Piece>() != null) return "already buildable by another mod";
            if (ExcludeHashes.Contains(ConfigManager.NaturePickableExcludeList.Value, prefab.name.GetStableHashCode())) return "on the Exclude List";

            // Plants only: a modded ore or stone node that regrows must never become a field of free ore.
            if (item.m_itemData.m_shared.m_itemType == ItemDrop.ItemData.ItemType.Consumable) return null;
            string text = (prefab.name + " " + item.name + " " + item.m_itemData.m_shared.m_name).ToLowerInvariant();
            return PlantWords.Any(w => text.Contains(w)) ? null : "does not look like a plant (add it to the Nature Pickable List by name to farm it anyway)";
        }

        // SERVER AUTHORITY (0.4.1). A joining client builds its Cultivator entries at Game.Start, BEFORE
        // ServerSync delivers the server's values (the connection completes after the scene's Starts).
        // So a client whose own cfg says "on" would keep modded entries a server set "off", and one
        // excluded by the server. Both settings re-run the register (WireHooks), and this pass takes
        // every entry the effective settings no longer allow back out of the Cultivator.
        private static void PruneDisallowed()
        {
            if (!ConfigManager.PlantModdedPickables.Value)
            {
                AutoNames.Clear();
                AutoHashes.Clear();
            }
            else
            {
                AutoNames.RemoveAll(n => ExcludeHashes.Contains(ConfigManager.NaturePickableExcludeList.Value, n.GetStableHashCode()));
                AutoHashes.RemoveWhere(h => ExcludeHashes.Contains(ConfigManager.NaturePickableExcludeList.Value, h));
            }

            HashSet<string> allowed = new HashSet<string>(ParseList(ConfigManager.NaturePickableList.Value).Concat(AutoNames));
            GameObject cultivator = ObjectDB.instance?.GetItemPrefab("Cultivator");
            PieceTable table = cultivator?.GetComponent<ItemDrop>()?.m_itemData?.m_shared?.m_buildPieces;
            bool removed = false;
            foreach (KeyValuePair<string, GameObject> entry in MenuPieces)
            {
                bool keep = ConfigManager.NaturePickablesEnabled.Value && allowed.Contains(entry.Key)
                    && !ExcludeHashes.Contains(ConfigManager.NaturePickableExcludeList.Value, entry.Key.GetStableHashCode());
                if (!keep && entry.Value != null && table?.m_pieces != null && table.m_pieces.Remove(entry.Value))
                {
                    removed = true;
                    Plugin.Log.LogInfo($"LetItGrow: '{entry.Key}' taken out of the Cultivator - the server's settings do not allow it.");
                }
            }
            if (removed)
            {
                CropRegistry.Invalidate();
            }
        }

        private static void FindModdedPickables()
        {
            if (!ConfigManager.PlantModdedPickables.Value || VanillaPrefabNames.Count == 0 || ZNetScene.instance?.m_namedPrefabs == null)
            {
                return;
            }
            HashSet<string> listed = new HashSet<string>(ParseList(ConfigManager.NaturePickableList.Value));
            foreach (GameObject prefab in ZNetScene.instance.m_namedPrefabs.Values)
            {
                if (prefab == null || VanillaPrefabNames.Contains(prefab.name) || listed.Contains(prefab.name)
                    || prefab.name.StartsWith(PiecePrefix) || AutoNames.Contains(prefab.name)
                    || prefab.GetComponent<Pickable>() == null)
                {
                    continue;
                }
                if (ModdedRefusal(prefab) == null)
                {
                    AutoNames.Add(prefab.name);
                    AutoHashes.Add(prefab.name.GetStableHashCode());
                }
            }
        }

        // 'letitgrow pickables': every non-vanilla pickable in the game and what this mod made of it,
        // plus the listed names, so an admin can see why a bush is (not) in the Cultivator.
        public static List<string> DescribePickables()
        {
            List<string> lines = new List<string>();
            if (ZNetScene.instance?.m_namedPrefabs == null)
            {
                lines.Add("no world loaded.");
                return lines;
            }
            HashSet<string> listed = new HashSet<string>(ParseList(ConfigManager.NaturePickableList.Value));
            foreach (string name in listed.OrderBy(n => n))
            {
                lines.Add($"  [list]   {name}: {(MenuPieces.TryGetValue(name, out GameObject p) && p != null ? "plantable" : "NOT plantable - see the log")}");
            }
            int modded = 0;
            foreach (GameObject prefab in ZNetScene.instance.m_namedPrefabs.Values
                         .Where(p => p != null && p.GetComponent<Pickable>() != null && !VanillaPrefabNames.Contains(p.name)
                                     && !listed.Contains(p.name) && !p.name.StartsWith(PiecePrefix))
                         .OrderBy(p => p.name))
            {
                modded++;
                string refusal = ModdedRefusal(prefab);
                lines.Add(refusal == null
                    ? $"  [modded] {prefab.name}: {(MenuPieces.TryGetValue(prefab.name, out GameObject p) && p != null ? "plantable" : ConfigManager.PlantModdedPickables.Value ? "plantable after the next world load" : "would be plantable - Plant Modded Pickables is off")}"
                    : $"  [modded] {prefab.name}: skipped - {refusal}");
            }
            lines.Insert(0, $"{listed.Count} listed, {modded} modded pickable(s) found" +
                (VanillaPrefabNames.Count == 0 ? " (vanilla snapshot missing - modded detection is off this session)" : "") + ":");
            return lines;
        }

        public static bool IsOnRegrowList(int prefabHash) =>
            RegrowHashes.Contains(ConfigManager.RegrowInPlaceList.Value, prefabHash);

        // Run once, on the first start over a config written before 0.4.0 (ConfigManager decides).
        public static void UpgradeSavedList()
        {
            BepInEx.Configuration.ConfigEntry<string> entry = ConfigManager.NaturePickableList.SourceConfig;
            if (new HashSet<string>(ParseList(entry.Value)).SetEquals(ParseList(DefaultListBefore040)))
            {
                entry.Value = DefaultList;
                Plugin.Log.LogInfo("LetItGrow: the saved Nature Pickable List was the old default - upgraded, LingonberryBush is now plantable.");
            }
        }

        public static IEnumerable<string> ParseList(string raw) =>
            (raw ?? "").Split(new[] { ',', ';', '\n' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(s => s.Trim()).Where(s => s.Length > 0).Distinct();

        // Re-entrant and idempotent, called from every FarmPrefabManager.TryRegister pass and again
        // when the synced list arrives from the server. Menu pieces only - nothing is registered in
        // ZNetScene, because nothing here ever becomes a world object under its own name.
        public static void TryRegister(GameObject holder)
        {
            if (ZNetScene.instance == null)
            {
                return;
            }
            ReportGrownPlants();
            PruneDisallowed();
            WireHooks();
            if (!ConfigManager.NaturePickablesEnabled.Value)
            {
                return;
            }

            FindModdedPickables();

            int added = 0;
            foreach (string donorName in ParseList(ConfigManager.NaturePickableList.Value).Concat(AutoNames).Distinct()
                         .Where(n => !ExcludeHashes.Contains(ConfigManager.NaturePickableExcludeList.Value, n.GetStableHashCode())))
            {
                if (!MenuPieces.TryGetValue(donorName, out GameObject piece) || piece == null)
                {
                    piece = BuildMenuPiece(holder, donorName);
                    if (piece == null)
                    {
                        continue;
                    }
                    MenuPieces[donorName] = piece;
                    added++;
                }
                AddToCultivator(piece);
            }

            if (added > 0)
            {
                CropRegistry.Invalidate();
                Plugin.Log.LogInfo($"LetItGrow: {added} wild pickable(s) are plantable with the Cultivator - {string.Join(", ", MenuPieces.Keys)}.");
                if (AutoNames.Count > 0)
                {
                    Plugin.Log.LogInfo($"LetItGrow: from other mods ({AutoNames.Count}): {string.Join(", ", AutoNames)}. 'letitgrow pickables' in the console lists them.");
                }
            }

            WireHooks();
        }

        private static void ReportOnce(string key, string message)
        {
            if (Reported.Add(key))
            {
                Plugin.Log.LogWarning($"LetItGrow: nature pickable {message}");
            }
        }

        private static GameObject BuildMenuPiece(GameObject holder, string donorName)
        {
            GameObject donor = ZNetScene.instance.GetPrefab(donorName);
            if (donor == null)
            {
                // Before Game.Start a mod may simply not have registered it yet - say so only after.
                if (!_worldReady)
                {
                    return null;
                }
                ReportOnce(donorName, $"'{donorName}' is not a prefab in this game - skipped. Check the Nature Pickable List spelling.");
                return null;
            }

            Pickable donorPickable = donor.GetComponent<Pickable>();
            ItemDrop item = donorPickable?.m_itemPrefab?.GetComponent<ItemDrop>();
            if (donorPickable == null || item?.m_itemData?.m_shared == null)
            {
                ReportOnce(donorName, $"'{donorName}' has no Pickable with an item - skipped.");
                return null;
            }
            if (donorPickable.m_respawnTimeMinutes <= 0f)
            {
                ReportOnce(donorName, $"'{donorName}' does not regrow (a one-shot pickable) - skipped; only regrowing pickables can be farmed.");
                return null;
            }
            if (donor.GetComponent<Plant>() != null)
            {
                ReportOnce(donorName, $"'{donorName}' is already a growing plant - skipped.");
                return null;
            }
            if (donor.GetComponent<Piece>() != null)
            {
                ReportOnce(donorName, $"'{donorName}' was already made buildable by another mod - its entry is used instead of a second one (what you plant with it still counts as planted).");
                return null;
            }

            // Straight into the inactive holder so nothing wakes; renamed so the ghost, the crop
            // picker and the Scarecrow's stored crop name all agree on one identity.
            GameObject piece = UnityEngine.Object.Instantiate(donor, holder.transform, false);
            piece.name = PiecePrefix + donorName;

            Piece pieceComponent = piece.AddComponent<Piece>();
            // The item's own token ("$item_raspberries"): the build menu localizes it, so the piece
            // reads "Raspberries" in every language and matches the seed picker's wording.
            pieceComponent.m_name = item.m_itemData.m_shared.m_name;
            pieceComponent.m_description =
                "Planted from the wild - the real thing, exactly as it grows in the world. Regrows on its own; " +
                "a Scarecrow harvests it every time it does.";
            pieceComponent.m_icon = item.m_itemData.GetIcon();
            pieceComponent.m_category = Piece.PieceCategory.Misc;
            pieceComponent.m_resources = new[]
            {
                new Piece.Requirement { m_resItem = item, m_amount = Cost(), m_recover = false },
            };
            CopyPlacementRules(pieceComponent);

            NaturePiece marker = piece.AddComponent<NaturePiece>();
            marker.DonorName = donorName;
            return piece;
        }

        // The ghost behaves like a vanilla sapling (rules copied off sapling_carrot when present, so a
        // game update to those rules carries over), plus ground-only and cultivated ground per config.
        private static void CopyPlacementRules(Piece piece)
        {
            Piece donor = ZNetScene.instance.GetPrefab("sapling_carrot")?.GetComponent<Piece>();
            if (donor != null)
            {
                piece.m_clipGround = donor.m_clipGround;
                piece.m_noInWater = donor.m_noInWater;
                piece.m_notOnWood = donor.m_notOnWood;
                piece.m_notOnTiltingSurface = donor.m_notOnTiltingSurface;
                piece.m_allowedInDungeons = donor.m_allowedInDungeons;
                piece.m_placeEffect = donor.m_placeEffect;
            }
            else
            {
                piece.m_clipGround = true;
                piece.m_noInWater = true;
            }

            piece.m_groundOnly = true;
            piece.m_cultivatedGroundOnly = ConfigManager.NaturePickableCultivatedOnly.Value;
            piece.m_canRotate = true;
            piece.m_randomInitBuildRotation = true;
        }

        private static int Cost() => Mathf.Clamp(ConfigManager.NaturePickableCost.Value, 1, 10);

        private static void AddToCultivator(GameObject piece)
        {
            GameObject cultivator = ObjectDB.instance?.GetItemPrefab("Cultivator");
            PieceTable table = cultivator?.GetComponent<ItemDrop>()?.m_itemData?.m_shared?.m_buildPieces;
            if (table?.m_pieces == null || table.m_pieces.Contains(piece))
            {
                return;
            }
            table.m_pieces.Add(piece);
        }

        // THE PLACEMENT. Instantiates the vanilla donor where the menu piece was aimed, stamps the
        // fresh ZDO as planted (the placer owns it - this is the frame it was created), applies the
        // regrow multiplier and, if configured, starts it bare. Returns null only when the donor
        // prefab has vanished, which the register pass would already have refused.
        public static GameObject Place(GameObject menuPiece, Vector3 pos, Quaternion rot)
        {
            NaturePiece marker = menuPiece != null ? menuPiece.GetComponent<NaturePiece>() : null;
            GameObject donor = marker != null && ZNetScene.instance != null ? ZNetScene.instance.GetPrefab(marker.DonorName) : null;
            if (donor == null)
            {
                Plugin.Log.LogWarning($"LetItGrow: cannot plant '{(menuPiece != null ? menuPiece.name : "null")}' - its vanilla prefab is missing.");
                return null;
            }

            GameObject placed = UnityEngine.Object.Instantiate(donor, pos, rot);
            ZNetView view = placed.GetComponent<ZNetView>();
            if (view != null && view.IsValid())
            {
                view.GetZDO().Set(PlantedKey, true);
                Pickable pickable = placed.GetComponent<Pickable>();
                if (pickable != null)
                {
                    ApplyRegrow(pickable);
                    if (ConfigManager.NaturePickableStartPicked.Value && pickable.m_respawnTimeMinutes > 0f)
                    {
                        // Hides the produce and writes s_picked + s_pickedTime = now; the pickable's
                        // own UpdateRespawn brings it back on schedule.
                        pickable.SetPicked(true);
                    }
                }
            }

            Piece piece = menuPiece.GetComponent<Piece>();
            piece?.m_placeEffect?.Create(pos, rot, placed.transform);
            return placed;
        }

        // THE PART THAT HIDES on a one-time pickable: the `visual` child (Magecap and Jotun Puffs keep
        // mesh, colliders, light and particles under it), or the first child with something to draw.
        // Never the root: switching that off would stop the pickable's own clock.
        private static GameObject FindVisual(Transform root)
        {
            Transform named = root.Find("visual");
            if (named != null)
            {
                return named.gameObject;
            }
            foreach (Transform child in root)
            {
                if (child.GetComponentInChildren<Renderer>(true) != null)
                {
                    return child.gameObject;
                }
            }
            return null;
        }

        private static float RegrowInPlaceMinutes() =>
            Mathf.Max(0.5f, ConfigManager.RegrowInPlaceMinutes.Value
                / Mathf.Max(0.1f, ConfigManager.GrowthSpeedMultiplier.Value));

        // Gives a ONE-TIME pickable instance what vanilla needs to keep it: a regrow time and a part to
        // hide. Prefabs that regrow on their own are left alone. The prefab is never changed.
        private static bool MakeRegrowing(Pickable pickable, ZDO zdo)
        {
            Pickable template = ZNetScene.instance?.GetPrefab(zdo.GetPrefab())?.GetComponent<Pickable>();
            if (template == null || template.m_respawnTimeMinutes > 0f)
            {
                return false;
            }
            if (pickable.m_hideWhenPicked == null)
            {
                GameObject visual = FindVisual(pickable.transform);
                if (visual == null)
                {
                    ReportOnce(template.name, $"'{template.name}' has no separate model to hide - it cannot regrow in place and stays one-time.");
                    return false;
                }
                pickable.m_hideWhenPicked = visual;
            }
            pickable.m_respawnTimeMinutes = RegrowInPlaceMinutes();
            return true;
        }

        public static void RestoreRegrowing(Pickable pickable)
        {
            ZNetView view = pickable != null ? pickable.GetComponent<ZNetView>() : null;
            ZDO zdo = view != null ? view.GetZDO() : null;
            if (zdo != null && zdo.GetBool(PlantedKey))
            {
                MakeRegrowing(pickable, zdo);
            }
        }

        // A sapling finished growing (on the peer that owns it, so the new object is ours too). The
        // pickable's Awake already ran, as a one-shot: flag it, convert it and start its clock.
        public static void OnGrown(GameObject grown)
        {
            Pickable pickable = grown != null ? grown.GetComponent<Pickable>() : null;
            ZNetView view = grown != null ? grown.GetComponent<ZNetView>() : null;
            if (pickable == null || view == null || !view.IsValid())
            {
                return;
            }
            ZDO zdo = view.GetZDO();
            if (!IsOnRegrowList(zdo.GetPrefab()) || !MakeRegrowing(pickable, zdo))
            {
                return;
            }
            zdo.Set(PlantedKey, true);
            if (!pickable.IsInvoking("UpdateRespawn"))
            {
                pickable.InvokeRepeating("UpdateRespawn", UnityEngine.Random.Range(1f, 5f), 60f);
            }
            if (ConfigManager.DebugLogging.Value)
            {
                Plugin.Log.LogInfo($"LetItGrow: '{Utils.GetPrefabName(grown)}' grew at {grown.transform.position:0.0} and will regrow in place.");
            }
        }

        // One line (again only if the list changes) saying what every sapling's harvest does when picked,
        // so "it only gave once" can be answered from the log.
        private static string _reportedGrownFor;

        private static void ReportGrownPlants()
        {
            string list = ConfigManager.RegrowInPlaceList.Value;
            if (_reportedGrownFor == list || ZNetScene.instance.m_prefabs == null)
            {
                return;
            }

            SortedSet<string> regrow = new SortedSet<string>();
            SortedSet<string> once = new SortedSet<string>();
            foreach (GameObject prefab in ZNetScene.instance.m_prefabs)
            {
                Plant plant = prefab != null ? prefab.GetComponent<Plant>() : null;
                if (plant?.m_grownPrefabs == null)
                {
                    continue;
                }
                foreach (GameObject grown in plant.m_grownPrefabs)
                {
                    Pickable pickable = grown != null ? grown.GetComponent<Pickable>() : null;
                    if (pickable == null)
                    {
                        continue;
                    }
                    bool stays = pickable.m_respawnTimeMinutes > 0f || IsOnRegrowList(grown.name.GetStableHashCode());
                    (stays ? regrow : once).Add(grown.name);
                }
            }
            if (regrow.Count + once.Count == 0)
            {
                return;
            }
            _reportedGrownFor = list;
            Plugin.Log.LogInfo($"LetItGrow: grown from a sapling, these regrow in place: {string.Join(", ", regrow)}; these are gone once picked: {string.Join(", ", once)}.");
        }

        // Regrow time of a PLANTED pickable: the vanilla prefab's minutes divided by the one Growth
        // Speed Multiplier every crop and sapling already answers to - one dial for the whole farm.
        // Written to the instance's own field (never the prefab's, so wild ones keep vanilla pace).
        // Re-applied on every Awake through the patch below, so zone reloads and other peers agree.
        private static readonly Dictionary<int, float> VanillaMinutesByHash = new Dictionary<int, float>();

        public static void ApplyRegrow(Pickable pickable)
        {
            ZDO zdo = pickable?.m_nview != null && pickable.m_nview.IsValid() ? pickable.m_nview.GetZDO() : null;
            if (zdo == null)
            {
                return;
            }

            int hash = zdo.GetPrefab();
            if (!VanillaMinutesByHash.TryGetValue(hash, out float vanilla))
            {
                Pickable template = ZNetScene.instance?.GetPrefab(hash)?.GetComponent<Pickable>();
                vanilla = template != null ? template.m_respawnTimeMinutes : pickable.m_respawnTimeMinutes;
                VanillaMinutesByHash[hash] = vanilla;
            }
            if (vanilla <= 0f)
            {
                return;
            }

            float multiplier = Mathf.Max(0.1f, ConfigManager.GrowthSpeedMultiplier.Value);
            pickable.m_respawnTimeMinutes = Mathf.Max(0.5f, vanilla / multiplier);
        }

        public static double RegrowSeconds(Pickable pickable) => pickable.m_respawnTimeMinutes * 60.0;

        // THE REMOVAL. A planted pickable is the vanilla object and carries no Piece, so vanilla's
        // remove click walks straight past it - a planted mushroom in the wrong spot could only be picked,
        // and a bare sprout not even that. This is the vanilla RemovePiece flow for a Piece-less object:
        // same no-build and ward checks, planting cost dropped back at its feet, remove effect, swing,
        // stamina/durability drain, and ZNetScene.Destroy on a claimed ZDO. Wild pickables (no planted flag)
        // are never touched.
        public static bool Remove(Player player, Pickable pickable)
        {
            if (player == null || pickable == null)
            {
                return false;
            }

            ItemDrop.ItemData rightItem = player.GetRightItem();
            if (rightItem != null && !player.HaveStamina(rightItem.m_shared.m_attack.m_attackStamina))
            {
                Hud.instance?.StaminaBarEmptyFlash();
                return false;
            }

            Vector3 pos = pickable.transform.position;
            if (Location.IsInsideNoBuildLocation(pos))
            {
                player.Message(MessageHud.MessageType.Center, "$msg_nobuildzone");
                return false;
            }
            if (!PrivateArea.CheckAccess(pos))
            {
                player.Message(MessageHud.MessageType.Center, "$msg_privatezone");
                return false;
            }

            ZNetView view = pickable.m_nview;
            if (view == null || !view.IsValid())
            {
                return false;
            }
            view.ClaimOwnership();

            // A wild-entry plant cost Planting Cost; one grown from a sapling cost its one seed.
            bool fromMenu = MenuPieces.ContainsKey(Utils.GetPrefabName(pickable.gameObject));
            DropRefund(pickable.m_itemPrefab, fromMenu ? Cost() : 1, pos);

            player.m_removeEffects.Create(pos, Quaternion.identity);
            ZNetScene.instance.Destroy(pickable.gameObject);

            player.UseStamina(player.GetBuildStamina());
            if (rightItem != null)
            {
                player.FaceLookDirection();
                player.m_zanim.SetTrigger(rightItem.m_shared.m_attack.m_attackAnimation);
                if (rightItem.m_shared.m_useDurability)
                {
                    rightItem.m_durability -= player.GetPlaceDurability(rightItem) * Game.m_durabilityRate;
                }
            }
            player.AddNoise(50f);
            player.m_lastToolUseTime = Time.time;

            if (ConfigManager.DebugLogging.Value)
            {
                Plugin.Log.LogInfo($"LetItGrow: removed planted '{pickable.name}' at {pos:0.0} with the remove action.");
            }
            return true;
        }

        // Removal of planted crop pieces (carrots, turnips, onions, barley, flax, tree saplings)
        // using the Cultivator. Runs vanilla piece removal checks and recovers the seed resources.
        public static bool RemoveCropPiece(Player player, Piece piece)
        {
            if (player == null || piece == null)
            {
                return false;
            }

            ItemDrop.ItemData rightItem = player.GetRightItem();
            if (rightItem != null && !player.HaveStamina(rightItem.m_shared.m_attack.m_attackStamina))
            {
                Hud.instance?.StaminaBarEmptyFlash();
                return false;
            }

            Vector3 pos = piece.transform.position;
            if (Location.IsInsideNoBuildLocation(pos))
            {
                player.Message(MessageHud.MessageType.Center, "$msg_nobuildzone");
                return false;
            }
            if (!PrivateArea.CheckAccess(pos))
            {
                player.Message(MessageHud.MessageType.Center, "$msg_privatezone");
                return false;
            }
            // Not piece.m_canBeRemoved: every vanilla sapling in the Cultivator's table ships with it
            // false (registry dump, _CultivatorPieceTable/*: "m_canBeRemoved": "false") - it is how
            // vanilla keeps the Hammer off planted crops, and letting the Cultivator past it IS this
            // feature. 0.2.4/0.2.5 honoured it and so refused every crop with "$msg_cantremovenow".
            // CanBeRemoved() (a container with items inside, a ship) still has the final word.
            if (!piece.CanBeRemoved())
            {
                player.Message(MessageHud.MessageType.Center, "$msg_cantremovenow");
                return false;
            }

            ZNetView view = piece.GetComponent<ZNetView>();
            if (view == null || !view.IsValid())
            {
                return false;
            }

            piece.GetComponent<IRemoved>()?.OnRemoved();
            WearNTear wnt = piece.GetComponent<WearNTear>();
            if (wnt != null)
            {
                wnt.Remove();
            }
            else
            {
                view.ClaimOwnership();
                RefundResources(piece, pos);
                player.m_removeEffects.Create(pos, Quaternion.identity);
                ZNetScene.instance.Destroy(piece.gameObject);
            }

            player.UseStamina(player.GetBuildStamina());
            if (rightItem != null)
            {
                player.FaceLookDirection();
                player.m_zanim.SetTrigger(rightItem.m_shared.m_attack.m_attackAnimation);
                if (rightItem.m_shared.m_useDurability)
                {
                    rightItem.m_durability -= player.GetPlaceDurability(rightItem) * Game.m_durabilityRate;
                }
            }
            player.AddNoise(50f);
            player.m_lastToolUseTime = Time.time;

            if (ConfigManager.DebugLogging.Value)
            {
                Plugin.Log.LogInfo($"LetItGrow: removed crop piece '{piece.name}' at {pos:0.0} with Cultivator.");
            }
            return true;
        }

        // THE REFUND. ItemDrop.DropItem instantiates item.m_dropPrefab, and that field is only ever
        // assigned on a LIVE ItemDrop in ItemDrop.Awake - the ItemData sitting on a prefab asset
        // carries null there, so handing DropItem the prefab's own m_itemData throws "The Object you
        // want to instantiate is null" (0.2.5 testbed: one throw per remove click, zero removals,
        // because the throw lands after ClaimOwnership and before Destroy). Vanilla's own way around
        // it is Piece.DropResources: Clone() the prefab's ItemData, point m_dropPrefab at the prefab,
        // then DropItem - one stack per m_maxStackSize. Same here.
        private static void DropRefund(GameObject itemPrefab, int amount, Vector3 pos)
        {
            ItemDrop item = itemPrefab != null ? itemPrefab.GetComponent<ItemDrop>() : null;
            if (item == null || item.m_itemData == null || item.m_itemData.m_shared == null || amount <= 0)
            {
                return;
            }

            int remaining = amount;
            int stacks = 0;
            while (remaining > 0)
            {
                ItemDrop.ItemData data = item.m_itemData.Clone();
                data.m_dropPrefab = itemPrefab;
                data.m_stack = Mathf.Clamp(remaining, 1, Mathf.Max(1, data.m_shared.m_maxStackSize));
                remaining -= data.m_stack;

                // Vanilla's DropItem keeps data.m_stack when amount is 0; the small per-stack offset
                // keeps a multi-stack refund from spawning every stack inside the same collider.
                Vector3 at = pos + Vector3.up * (0.5f + 0.25f * stacks);
                ItemDrop.DropItem(data, 0, at, Quaternion.identity);
                stacks++;
            }
        }

        // The crop-piece refund. Every sapling's seed Requirement ships with m_recover=false (registry
        // dump, _CultivatorPieceTable/*: "m_resources[0].m_recover": "false"), and Piece.DropResources
        // (137076) skips exactly those - so the vanilla call refunded nothing even once the removal ran.
        // Drop what the piece charged instead: m_amount of each resource, honouring vanilla's free-build
        // key (137067: nothing was paid, nothing comes back). A planted crop is always player-placed, so
        // DropResources' "not placed by a player -> a third" rule does not apply.
        private static void RefundResources(Piece piece, Vector3 pos)
        {
            if (piece.m_resources == null || piece.m_resources.Length == 0)
            {
                return;
            }
            if (ZoneSystem.instance != null && ZoneSystem.instance.GetGlobalKey(piece.FreeBuildKey()))
            {
                return;
            }

            foreach (Piece.Requirement requirement in piece.m_resources)
            {
                if (requirement == null || requirement.m_resItem == null || requirement.m_amount <= 0)
                {
                    continue;
                }

                GameObject itemPrefab = ObjectDB.instance != null
                    ? ObjectDB.instance.GetItemPrefab(Utils.GetPrefabName(requirement.m_resItem.name))
                    : null;
                DropRefund(itemPrefab != null ? itemPrefab : requirement.m_resItem.gameObject, requirement.m_amount, pos);
            }
        }


        // THE SPROUT. Vanilla hides m_hideWhenPicked while a pickable regrows. For a bush that is just
        // the berries - the bush stays, with its collider. For a thistle, a mushroom, a dandelion or a
        // fiddlehead the hidden object IS the whole plant, collider included: bare means invisible and
        // unhoverable, which reads as "it never planted". A PLANTED one of those shows a SEPARATE
        // shrunken copy of that visual while bare, so the player sees a seedling, can hover its regrow
        // timer, and the Scarecrow's physics sweep still finds it. Wild ones are untouched.
        //
        // It has to be a copy, never the hide object itself: vanilla's CanBePicked() reads "the hide
        // object is active" as "the produce is showing" and answers true regardless of m_picked. The
        // first cut re-enabled the original and every bare sprout became pickable - the Scarecrow
        // "harvested" ten phantom thistles a tick (RPC_Pick itself refuses a picked one, so nothing
        // dropped, but the counters and the log lied). The copy carries no meaning to vanilla.
        private const string SproutName = "LetItGrow_Sprout";
        private static readonly Dictionary<int, bool> WholeVisualByHash = new Dictionary<int, bool>();

        private static bool HidesWholeVisual(Pickable pickable, ZDO zdo)
        {
            int hash = zdo.GetPrefab();
            if (WholeVisualByHash.TryGetValue(hash, out bool whole))
            {
                return whole;
            }

            GameObject prefab = ZNetScene.instance?.GetPrefab(hash);
            Pickable template = prefab != null ? prefab.GetComponent<Pickable>() : null;
            whole = false;
            // A one-time prefab has no hidden part of its own: it is the one MakeRegrowing picks.
            GameObject hidden = template == null ? null
                : template.m_hideWhenPicked != null ? template.m_hideWhenPicked
                : template.m_respawnTimeMinutes <= 0f ? FindVisual(prefab.transform)
                : null;
            if (hidden != null)
            {
                Transform hide = hidden.transform;
                whole = true;
                foreach (Collider collider in prefab.GetComponentsInChildren<Collider>(true))
                {
                    if (!collider.transform.IsChildOf(hide))
                    {
                        whole = false;
                        break;
                    }
                }
            }
            WholeVisualByHash[hash] = whole;
            return whole;
        }

        public static void ApplySprout(Pickable pickable, bool bare)
        {
            ZDO zdo = pickable?.m_nview != null && pickable.m_nview.IsValid() ? pickable.m_nview.GetZDO() : null;
            GameObject hide = pickable != null ? pickable.m_hideWhenPicked : null;
            if (zdo == null || hide == null || !IsPlanted(zdo) || !HidesWholeVisual(pickable, zdo))
            {
                return;
            }

            Transform parent = hide.transform.parent != null ? hide.transform.parent : pickable.transform;
            Transform existing = parent.Find(SproutName);
            GameObject sprout = existing != null ? existing.gameObject : null;

            if (!bare)
            {
                if (sprout != null)
                {
                    sprout.SetActive(false);
                }
                return;
            }

            if (sprout == null)
            {
                // A renderer-and-collider copy of the hidden visual, built inactive (the original is
                // inactive right now, so the clone starts that way) and stripped of every behaviour
                // before it is ever switched on.
                sprout = UnityEngine.Object.Instantiate(hide, parent, false);
                sprout.name = SproutName;
                foreach (MonoBehaviour behaviour in sprout.GetComponentsInChildren<MonoBehaviour>(true))
                {
                    UnityEngine.Object.DestroyImmediate(behaviour);
                }
                float factor = Mathf.Clamp(ConfigManager.NaturePickableSproutScale.Value, 0.1f, 1f);
                sprout.transform.localScale = hide.transform.localScale * factor;
            }
            sprout.SetActive(true);
        }

        // Planted pickables near a point, found through the ZDO layer rather than physics: a bare
        // thistle or mushroom has NO collider (vanilla hides its whole visual while it regrows), so a
        // physics sweep would call its spot empty and something would be planted on top of it.
        private static readonly List<ZDO> SectorScratch = new List<ZDO>();

        public static void CollectPlanted(Vector3 center, float radius, List<ZDO> into)
        {
            into.Clear();
            if (ZDOMan.instance == null)
            {
                return;
            }

            SectorScratch.Clear();
            // Ring 1 around the centre zone covers any radius up to a zone width (64 m).
            ZoneCompat.FindSector(ZoneSystem.GetZone(center), 1, 0, SectorScratch);
            // HORIZONTAL distance, with slack: the cell grid is flat and the ground is not. A thistle
            // 4.7 m out and 1.8 m downhill is 5.1 m away in 3D, fell outside a 5 m radius, and its
            // cell read as free on every visit - the Scarecrow stacked a new thistle on it each time.
            float reach = radius + 2f;
            float sqReach = reach * reach;
            foreach (ZDO zdo in SectorScratch)
            {
                if (!IsPlanted(zdo))
                {
                    continue;
                }
                Vector3 delta = zdo.GetPosition() - center;
                delta.y = 0f;
                if (delta.sqrMagnitude <= sqReach)
                {
                    into.Add(zdo);
                }
            }
        }

        public static bool HasPlantedWithin(List<ZDO> planted, Vector3 pos, float distance)
        {
            float sq = distance * distance;
            foreach (ZDO zdo in planted)
            {
                Vector3 delta = zdo.GetPosition() - pos;
                delta.y = 0f;
                if (delta.sqrMagnitude < sq)
                {
                    return true;
                }
            }
            return false;
        }

        // Live config: cost and ground rule land on the menu pieces at once; a list change re-runs
        // the register so names that arrived with the server's config get their menu entry. The
        // growth multiplier needs no hook - it is read at every Awake and every placement.
        private static void WireHooks()
        {
            if (_hooksWired)
            {
                return;
            }
            _hooksWired = true;

            ConfigManager.NaturePickableList.SourceConfig.SettingChanged += (_, __) => FarmPrefabManager.TryRegister();
            ConfigManager.NaturePickablesEnabled.SourceConfig.SettingChanged += (_, __) => FarmPrefabManager.TryRegister();
            ConfigManager.PlantModdedPickables.SourceConfig.SettingChanged += (_, __) => FarmPrefabManager.TryRegister();
            ConfigManager.NaturePickableExcludeList.SourceConfig.SettingChanged += (_, __) => FarmPrefabManager.TryRegister();
            ConfigManager.NaturePickableCost.SourceConfig.SettingChanged += (_, __) => ReapplyAll();
            ConfigManager.NaturePickableCultivatedOnly.SourceConfig.SettingChanged += (_, __) => ReapplyAll();
        }

        public static void ReapplyAll()
        {
            foreach (GameObject piece in Pieces)
            {
                Piece component = piece.GetComponent<Piece>();
                if (component == null)
                {
                    continue;
                }
                if (component.m_resources != null && component.m_resources.Length > 0)
                {
                    component.m_resources[0].m_amount = Cost();
                }
                component.m_cultivatedGroundOnly = ConfigManager.NaturePickableCultivatedOnly.Value;
            }
            CropRegistry.Invalidate();
        }
    }

    // Marker on a menu piece: which vanilla prefab it stands for.
    public class NaturePiece : MonoBehaviour
    {
        public string DonorName;
    }

    // Every player placement (single or grid - both end in PlacePiece) of a menu piece becomes a
    // placement of its vanilla donor. The prefix keeps vanilla's side effects that still apply (the
    // swing, random next rotation, noise) and skips the rest - there is no Piece on the placed object
    // to give a creator to, and the place effect is played by Place itself.
    [HarmonyPatch(typeof(Player), nameof(Player.PlacePiece))]
    public static class Player_PlacePiece_WildPatch
    {
        [HarmonyPrefix]
        public static bool Prefix(Player __instance, Piece piece, Vector3 pos, Quaternion rot, bool doAttack)
        {
            if (piece == null || !NaturePickables.IsNaturePiece(piece.gameObject))
            {
                return true;
            }

            NaturePickables.Place(piece.gameObject, pos, rot);

            if (doAttack)
            {
                ItemDrop.ItemData rightItem = __instance.GetRightItem();
                if (rightItem != null)
                {
                    __instance.FaceLookDirection();
                    __instance.m_zanim.SetTrigger(rightItem.m_shared.m_attack.m_attackAnimation);
                }
            }
            if (piece.m_randomInitBuildRotation)
            {
                __instance.m_placeRotation = UnityEngine.Random.Range(0, 16);
            }
            __instance.AddNoise(50f);
            return false;
        }
    }

    // The remove click on a planted pickable when holding the Hammer. If FarmingTargeting finds a
    // planted pickable near the crosshair, we remove it safely here. Returning false with __result = false
    // ensures vanilla's UpdatePlacementGhost does not execute rightItem.m_shared.m_destroyEffect.Create
    // on a null hoveringPiece (avoiding NullReferenceException).
    [HarmonyPatch(typeof(Player), "RemovePiece")]
    public static class Player_RemovePiece_WildPatch
    {
        [HarmonyPrefix]
        public static bool Prefix(Player __instance, ref bool __result)
        {
            if (__instance != Player.m_localPlayer || GameCamera.instance == null || __instance.m_eye == null)
            {
                return true;
            }

            if (__instance.m_hovering != null)
            {
                Pickable hPickable = __instance.m_hovering.GetComponentInParent<Pickable>();
                if (hPickable != null && NaturePickables.IsRemovableByUs(hPickable))
                {
                    NaturePickables.Remove(__instance, hPickable);
                    __result = false;
                    return false;
                }
            }

            if (FarmingTargeting.FindRemovalTarget(__instance, cultivatorMode: false, out Pickable pickable, out Piece _))
            {
                if (pickable != null && NaturePickables.IsRemovableByUs(pickable))
                {
                    NaturePickables.Remove(__instance, pickable);
                    __result = false;
                    return false;
                }
            }

            return true;
        }
    }

    // A planted pickable regrows at the configured pace on every peer and after every zone reload,
    // and shows its sprout if it woke up bare. The prefix must come first: vanilla's Awake destroys a
    // picked pickable that has no regrow time and nothing to hide.
    [HarmonyPatch(typeof(Pickable), "Awake")]
    public static class Pickable_Awake_WildPatch
    {
        [HarmonyPrefix]
        public static void Prefix(Pickable __instance) => NaturePickables.RestoreRegrowing(__instance);

        [HarmonyPostfix]
        public static void Postfix(Pickable __instance)
        {
            if (NaturePickables.IsPlanted(__instance))
            {
                NaturePickables.ApplyRegrow(__instance);
                NaturePickables.ApplySprout(__instance, __instance.m_picked);
            }
        }
    }

    [HarmonyPatch(typeof(Plant), nameof(Plant.Grow))]
    public static class Plant_Grow_RegrowPatch
    {
        [HarmonyPostfix]
        public static void Postfix(GameObject __result) => NaturePickables.OnGrown(__result);
    }

    // The safety net: a planted pickable must never be the one vanilla destroys on picking.
    [HarmonyPatch(typeof(Pickable), nameof(Pickable.SetPicked))]
    public static class Pickable_SetPicked_LostPatch
    {
        [HarmonyPrefix]
        public static void Prefix(Pickable __instance, bool picked)
        {
            if (picked && __instance.m_respawnTimeMinutes <= 0f && __instance.m_hideWhenPicked == null
                && NaturePickables.IsPlanted(__instance) && __instance.m_nview.IsOwner())
            {
                Plugin.Log.LogWarning($"LetItGrow: planted '{Utils.GetPrefabName(__instance.gameObject)}' at {__instance.transform.position:0.0} is about to be destroyed by picking - it has no regrow time.");
            }
        }
    }

    // Every pick / regrow on every peer goes through SetPicked (locally via RPC_SetPicked, on the
    // owner directly). The argument is used, not the ZDO: on a non-owner the ZDO may lag the RPC.
    [HarmonyPatch(typeof(Pickable), nameof(Pickable.SetPicked))]
    public static class Pickable_SetPicked_WildPatch
    {
        [HarmonyPostfix]
        public static void Postfix(Pickable __instance, bool picked)
        {
            if (NaturePickables.IsPlanted(__instance))
            {
                NaturePickables.ApplySprout(__instance, picked);
            }
        }
    }

    // Vanilla shows NOTHING on a picked pickable. For a planted one that is the whole "is it working"
    // question, so the hover reads "Raspberries - Regrows in 41m", driven by the same Hover Grow-Timer
    // switch as the crop timer. Reachable on a bare bush (the body keeps its collider) and on a bare
    // sprout (see ApplySprout). When holding a tool in place mode, appends the remove prompt.
    [HarmonyPatch(typeof(Pickable), nameof(Pickable.GetHoverText))]
    public static class Pickable_GetHoverText_WildPatch
    {
        [HarmonyPostfix]
        public static void Postfix(Pickable __instance, ref string __result)
        {
            if (!ConfigManager.ShowGrowTimer.Value || ZNet.instance == null || !NaturePickables.IsPlanted(__instance))
            {
                return;
            }

            Player local = Player.m_localPlayer;
            bool inPlace = local != null && local.InPlaceMode();

            ZDO zdo = __instance.m_nview != null && __instance.m_nview.IsValid() ? __instance.m_nview.GetZDO() : null;
            if (zdo == null)
            {
                return;
            }

            string name = Localization.instance.Localize(__instance.GetHoverName());

            string removePrompt = Localization.instance != null
                ? Localization.instance.Localize("\n[<color=yellow><b>$KEY_Remove</b></color>] $hud_remove")
                : "\n[<color=yellow><b>MMB</b></color>] Remove";

            if (!__instance.m_picked)
            {
                if (inPlace)
                {
                    __result = $"{name}{removePrompt}";
                }
                return; // produce showing: vanilla's "[E] pick up" line is the right one when not in place mode
            }

            long pickedTicks = zdo.GetLong(ZDOVars.s_pickedTime, 0L);
            double total = NaturePickables.RegrowSeconds(__instance);
            double remaining = pickedTicks > 1
                ? total - (ZNet.instance.GetTime() - new DateTime(pickedTicks)).TotalSeconds
                : total;

            string timer = remaining <= 0.0
                ? $"{name}\nRegrowing..."
                : $"{name}\nRegrows in {Format(remaining)}";

            __result = inPlace
                ? $"{timer}{removePrompt}"
                : timer;
        }

        private static string Format(double seconds)
        {
            TimeSpan t = TimeSpan.FromSeconds(seconds);
            return t.TotalHours >= 1.0 ? $"{(int)t.TotalHours}h {t.Minutes}m" : $"{t.Minutes}m {t.Seconds}s";
        }
    }
}
