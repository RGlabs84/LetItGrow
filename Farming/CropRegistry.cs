using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace LetItGrow.Farming
{
    // What one plantable crop costs to plant and what it gives back, resolved once from the prefabs
    // themselves. The seed:harvest ratio is the whole answer to "will this farm keep itself running",
    // so it's computed here rather than left for the player to work out by watching a Silo drain.
    public sealed class CropInfo
    {
        public GameObject PiecePrefab;

        // Raw name token (e.g. "$item_carrot"). This is what Inventory.CountItems/RemoveItem match on
        // internally - never show it to a player, always show the Display variant.
        public string SeedItemName;
        public string SeedDisplayName;
        public int SeedCost;

        // Null when the grown plant has nothing pickable - a tree, which the Scarecrow cannot harvest.
        public string HarvestItemName;
        public string HarvestDisplayName;
        public int HarvestAmount;
        // The harvest item's stack size - what a Silo slot holds of it. The replant gate needs it to
        // judge whether one more harvest would fit before a seed is spent growing it.
        public int HarvestMaxStack = 1;

        // Prefab hash of what the sapling grows into, to ask the Regrow In Place List - live, because
        // the server's list arrives after this registry may already be built.
        public int GrownHash;
        public bool RegrowsInPlace => GrownHash != 0 && NaturePickables.IsOnRegrowList(GrownHash);

        public bool IsHarvestable => HarvestItemName != null;

        // The only configuration that runs forever untouched: what it drops IS what it costs, and it
        // drops at least as much as it took.
        public bool SelfSustaining => IsHarvestable && HarvestItemName == SeedItemName && HarvestAmount >= SeedCost;

        // In the player's language (the panel and the picker); RatioTextEn for the log (9L, 0.5.1).
        public string RatioText => Ratio(false);

        public string RatioTextEn => Ratio(true);

        private string Ratio(bool english) =>
            !IsHarvestable
                ? LigText.Pick(english, "lig_ratio_tree")
                : RegrowsInPlace
                    ? LigText.Pick(english, "lig_ratio_regrows", SeedCost)
                : SelfSustaining
                    ? LigText.Pick(english, "lig_ratio_self", SeedCost, HarvestAmount)
                    : LigText.Pick(english, "lig_ratio_restock", SeedCost, HarvestAmount, HarvestDisplayName);

        // Sort key: the crops that run unattended first, then merely harvestable, then trees.
        public int Rank => SelfSustaining ? 0 : IsHarvestable ? 1 : 2;
    }

    // Reverse lookup from a seed item's name token to the plantable crop it produces.
    //
    // PRIMARY SOURCE IS THE Plant COMPONENT, NOT A PIECE TABLE. The first version of this built
    // exclusively from the Cultivator's own PieceTable, which came back empty in-game and took the
    // whole crop picker down with it. A piece table is the wrong authority for this question anyway:
    // the Scarecrow can only tend things that actually GROW, which is precisely "has a Plant
    // component" - readable straight off ZNetScene's prefab list, with no dependency on any tool's
    // table being populated or on the crop being reachable from a Cultivator at all. The piece table
    // is still consulted afterwards as a secondary source, so a modded crop lacking a Plant component
    // still shows up.
    public static class CropRegistry
    {
        private static Dictionary<string, CropInfo> _crops;

        public static IReadOnlyDictionary<string, CropInfo> Crops
        {
            get
            {
                // Deliberately NOT cached-if-empty. Both sources depend on ZNetScene/ObjectDB being
                // populated, and an early call yields an empty-but-non-null dictionary. Latching that
                // would blank the crop picker for the rest of the session with no way to recover
                // short of a relog - a failure this class has already had once.
                if (_crops == null || _crops.Count == 0)
                {
                    Build();
                }
                return _crops;
            }
        }

        public static GameObject ResolvePieceForSeed(string seedItemName) =>
            Crops.TryGetValue(seedItemName, out CropInfo info) ? info.PiecePrefab : null;

        // A crop's piece prefab by stored name: a vanilla (or modded) sapling from ZNetScene, or one of
        // the menu-only wild-pickable pieces, which are never registered there.
        public static GameObject FindPiecePrefab(string prefabName)
        {
            if (string.IsNullOrEmpty(prefabName))
            {
                return null;
            }
            GameObject prefab = ZNetScene.instance != null ? ZNetScene.instance.GetPrefab(prefabName) : null;
            return prefab != null ? prefab : NaturePickables.FindPiece(prefabName);
        }

        public static CropInfo FindByPiecePrefabName(string prefabName) =>
            Crops.Values.FirstOrDefault(c => c.PiecePrefab != null && c.PiecePrefab.name == prefabName);

        // The other half of a crop's seed loop: the crop PLANTED FROM this one's harvest that
        // HARVESTS BACK INTO this one's seed. Vanilla's carrot family is the canonical case -
        // sapling_carrot (costs Carrot seeds, yields Carrot) pairs with sapling_seedcarrot (costs
        // Carrot, yields 3 Carrot seeds). Crops without such a counterpart (barley, flax - which are
        // their own seed) return null; they self-sustain without any ratio.
        public static CropInfo FindPartner(CropInfo crop) =>
            crop == null || !crop.IsHarvestable || crop.SelfSustaining
                ? null
                : Crops.Values.FirstOrDefault(c => c != crop
                    && c.SeedItemName == crop.HarvestItemName
                    && c.HarvestItemName == crop.SeedItemName);

        // The largest sustainable "1 partner per N plants" ratio: N regular plants consume
        // N * SeedCost seeds per cycle, one partner plant gives HarvestAmount back, so break-even is
        // the floor of their quotient. For carrots: 3 seeds back / 1 seed per plant = 1 per 3.
        public static int BreakEvenRatio(CropInfo crop, CropInfo partner) =>
            crop == null || partner == null
                ? 0
                : Mathf.Max(1, partner.HarvestAmount / Mathf.Max(1, crop.SeedCost));

        // Forces the next access to rescan, so a crop added by a late-loading mod isn't permanently
        // missing from a list built before it registered.
        public static void Invalidate()
        {
            _crops = null;
            _farmItems = null;
            _grownPickableHashes = null;
        }

        // Prefab hashes of every object a plantable crop GROWS INTO that can be picked - Pickable_Carrot,
        // Pickable_Barley, Pickable_Mushroom_JotunPuffs and so on - plus the wild pickables made
        // plantable (the vanilla bush/mushroom prefab itself). This is what "a standing crop" means at
        // the ZDO level, where there is no component to ask: the purge command works from the server's
        // ZDO table without loading the zone, so it can only recognise a crop by its prefab hash.
        private static HashSet<int> _grownPickableHashes;

        public static bool IsGrownCropPickable(int prefabHash)
        {
            if (_grownPickableHashes == null || _grownPickableHashes.Count == 0)
            {
                _grownPickableHashes = new HashSet<int>();
                foreach (CropInfo crop in Crops.Values)
                {
                    if (crop.PiecePrefab == null)
                    {
                        continue;
                    }
                    Plant plant = crop.PiecePrefab.GetComponent<Plant>();
                    if (plant?.m_grownPrefabs != null)
                    {
                        foreach (GameObject grown in plant.m_grownPrefabs)
                        {
                            if (grown != null && grown.GetComponentInChildren<Pickable>(true) != null)
                            {
                                _grownPickableHashes.Add(grown.name.GetStableHashCode());
                            }
                        }
                    }
                    else
                    {
                        NaturePiece nature = crop.PiecePrefab.GetComponent<NaturePiece>();
                        if (nature != null && !string.IsNullOrEmpty(nature.DonorName))
                        {
                            _grownPickableHashes.Add(nature.DonorName.GetStableHashCode());
                        }
                    }
                }
            }
            return _grownPickableHashes.Contains(prefabHash);
        }

        // Every item name a farm deals in - seeds and harvests of plantable crops. This is the
        // Scarecrow's sweep filter: a loose Carrot in the field is farm produce to collect, a
        // player's dropped sword is not.
        private static HashSet<string> _farmItems;

        public static bool IsFarmItem(string itemName)
        {
            if (_farmItems == null || _farmItems.Count == 0)
            {
                _farmItems = new HashSet<string>();
                foreach (CropInfo crop in Crops.Values)
                {
                    _farmItems.Add(crop.SeedItemName);
                    if (crop.HarvestItemName != null)
                    {
                        _farmItems.Add(crop.HarvestItemName);
                    }
                }
            }
            return _farmItems.Contains(itemName);
        }

        private static void Build()
        {
            _crops = new Dictionary<string, CropInfo>();

            int fromPlants = AddFromPlantPrefabs();
            int fromWild = AddFromNaturePieces();
            int fromTable = AddFromCultivatorTable();

            if (_crops.Count == 0)
            {
                Plugin.Log.LogWarning(
                    "LetItGrow: found NO plantable crops. The crop picker will be empty. " +
                    $"(ZNetScene.instance={(ZNetScene.instance != null ? "ok" : "NULL")}, " +
                    $"ObjectDB.instance={(ObjectDB.instance != null ? "ok" : "NULL")}) " +
                    "This will retry the next time the picker is opened.");
            }
            else if (ConfigManager.DebugLogging.Value)
            {
                Plugin.Log.LogInfo(
                    $"LetItGrow: crop registry built - {_crops.Count} crops " +
                    $"({fromPlants} from Plant prefabs, {fromWild} planted wild pickables, {fromTable} added from the Cultivator table). " +
                    string.Join(" | ", _crops.Values
                        .OrderBy(c => c.Rank).ThenBy(c => c.SeedDisplayName)
                        .Select(c => $"{c.PiecePrefab.name}: {c.SeedDisplayName} ({c.RatioTextEn})")));
            }
        }

        // Every prefab carrying BOTH a Plant (it grows) and a Piece with a build cost (its first
        // resource is the seed consumed). Exactly the set the Scarecrow can meaningfully replant.
        private static int AddFromPlantPrefabs()
        {
            if (ZNetScene.instance?.m_prefabs == null)
            {
                return 0;
            }

            int added = 0;
            foreach (GameObject prefab in ZNetScene.instance.m_prefabs)
            {
                if (prefab != null && prefab.GetComponent<Plant>() != null && TryAdd(prefab))
                {
                    added++;
                }
            }
            return added;
        }

        // Wild pickables made plantable by NaturePickables: no Plant component (they regrow in place
        // instead of growing into something), so the Plant scan cannot see them. Their harvest is
        // their own Pickable - one item in, the same item back, self-sustaining by construction.
        private static int AddFromNaturePieces()
        {
            int added = 0;
            foreach (GameObject prefab in NaturePickables.Pieces)
            {
                if (TryAdd(prefab))
                {
                    added++;
                }
            }
            return added;
        }

        // Secondary: anything the Cultivator can place that the Plant scan didn't already cover. Still
        // gated on Plant (or being one of our wild pickables), because that table also holds terrain
        // ops (cultivate, raise, path) which have build costs but are not crops.
        private static int AddFromCultivatorTable()
        {
            GameObject cultivator = ObjectDB.instance?.GetItemPrefab("Cultivator");
            PieceTable table = cultivator?.GetComponent<ItemDrop>()?.m_itemData?.m_shared?.m_buildPieces;
            if (table?.m_pieces == null)
            {
                return 0;
            }

            int added = 0;
            foreach (GameObject prefab in table.m_pieces)
            {
                if (prefab != null
                    && (prefab.GetComponent<Plant>() != null || NaturePickables.IsNaturePiece(prefab))
                    && TryAdd(prefab))
                {
                    added++;
                }
            }
            return added;
        }

        private static bool TryAdd(GameObject prefab)
        {
            Piece piece = prefab.GetComponent<Piece>();
            if (piece?.m_resources == null || piece.m_resources.Length == 0)
            {
                return false;
            }

            Piece.Requirement requirement = piece.m_resources[0];
            string seedName = requirement.m_resItem?.m_itemData?.m_shared?.m_name;
            if (string.IsNullOrEmpty(seedName) || _crops.ContainsKey(seedName))
            {
                return false;
            }

            CropInfo info = new CropInfo
            {
                PiecePrefab = prefab,
                SeedItemName = seedName,
                SeedDisplayName = Localize(seedName),
                SeedCost = Mathf.Max(1, requirement.m_amount),
            };

            Plant plant = prefab.GetComponent<Plant>();
            if (plant != null)
            {
                ResolveHarvest(plant, info);
            }
            else
            {
                ResolveOwnPickable(prefab, info);
            }
            _crops[seedName] = info;
            return true;
        }

        // Walks the crop forward to what it actually becomes: Plant.m_grownPrefabs -> the grown
        // object's Pickable -> the item it yields and how many. A grown prefab with no Pickable is a
        // tree (chopped, not picked), which the Scarecrow's harvest pass cannot act on at all.
        private static void ResolveHarvest(Plant plant, CropInfo info)
        {
            if (plant?.m_grownPrefabs == null)
            {
                return;
            }

            foreach (GameObject grown in plant.m_grownPrefabs)
            {
                Pickable pickable = grown != null ? grown.GetComponentInChildren<Pickable>(true) : null;
                string itemName = pickable?.m_itemPrefab?.GetComponent<ItemDrop>()?.m_itemData?.m_shared?.m_name;
                if (string.IsNullOrEmpty(itemName))
                {
                    continue;
                }

                info.HarvestItemName = itemName;
                info.HarvestDisplayName = Localize(itemName);
                info.HarvestAmount = Mathf.Max(1, pickable.m_amount);
                info.HarvestMaxStack = Mathf.Max(1, pickable.m_itemPrefab.GetComponent<ItemDrop>().m_itemData.m_shared.m_maxStackSize);
                info.GrownHash = pickable.m_respawnTimeMinutes <= 0f ? grown.name.GetStableHashCode() : 0;
                return;
            }
        }

        // A planted wild pickable IS its own harvest: nothing grows into anything, the same object
        // is picked again every time it regrows.
        private static void ResolveOwnPickable(GameObject prefab, CropInfo info)
        {
            Pickable pickable = prefab.GetComponentInChildren<Pickable>(true);
            string itemName = pickable?.m_itemPrefab?.GetComponent<ItemDrop>()?.m_itemData?.m_shared?.m_name;
            if (string.IsNullOrEmpty(itemName))
            {
                return;
            }
            info.HarvestItemName = itemName;
            info.HarvestDisplayName = Localize(itemName);
            info.HarvestAmount = Mathf.Max(1, pickable.m_amount);
            info.HarvestMaxStack = Mathf.Max(1, pickable.m_itemPrefab.GetComponent<ItemDrop>().m_itemData.m_shared.m_maxStackSize);
        }

        private static string Localize(string token) =>
            Localization.instance != null ? Localization.instance.Localize(token) : token;
    }
}
