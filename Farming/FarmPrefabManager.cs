using System;
using System.Linq;
using HarmonyLib;
using UnityEngine;

namespace LetItGrow.Farming
{
    // Registered WITHOUT Jotunn - matching AwayFromHome's KeeperStone.cs (the working precedent this
    // was ported from), which already solved the three traps this path has:
    //
    //   1. ZNetScene.m_prefabs is read EXACTLY ONCE, inside ZNetScene.Awake, to build m_namedPrefabs.
    //      Appending to m_prefabs afterwards registers nothing - m_namedPrefabs must be written directly.
    //   2. Object.Instantiate at runtime produces a LIVE object: ZNetView.Awake reaches CreateNewZDO and
    //      spawns a real networked entity at world origin. The only safe clone is one instantiated
    //      DIRECTLY INTO an already-inactive parent.
    //   3. m_namedPrefabs.Add throws on a duplicate hash, and an exception inside ZNetScene.Awake also
    //      skips the ZDOMan.m_onZDODestroyed hookup and the "SpawnObject" RPC registration - a bricked
    //      scene, not a missing piece. Collisions are checked, never risked.
    //
    // MUST RUN ON THE SERVER TOO. If a dedicated server cannot resolve a prefab hash,
    // ZNetScene.CreateObjectsSorted does not skip the object - it calls ZDOMan.DestroyZDO and the ZDO is
    // gone permanently. A client-only install would silently eat players' Scarecrows and Silos.
    public static class FarmPrefabManager
    {
        public const string ScarecrowPrefabName = "LetItGrow_Scarecrow";
        public const string FarmSiloPrefabName = "LetItGrow_FarmSilo";
        private const string HolderName = "LetItGrow_PrefabContainer";

        private static GameObject _holder;
        private static GameObject _siloClone;
        private static GameObject _scarecrowClone;
        private static int _siloHash;
        private static int _scarecrowHash;
        private static bool _visualOffsetHooksWired;

        private static bool IsAlive(UnityEngine.Object o) => !ReferenceEquals(o, null) && o != null;

        // Inactive BEFORE anything is parented to it: a child parented to an active object runs its
        // Awake immediately, and deactivating afterwards is far too late.
        internal static GameObject Holder
        {
            get
            {
                if (IsAlive(_holder))
                {
                    return _holder;
                }
                _holder = new GameObject(HolderName);
                _holder.SetActive(false);
                UnityEngine.Object.DontDestroyOnLoad(_holder);
                return _holder;
            }
        }

        private static bool ObjectDbReady() =>
            // Probing a known vanilla item, not a null check: ObjectDB.Awake fires FIRST for the
            // main-menu DB, whose m_items is empty. Latching on that gives an ObjectDB with no items.
            ObjectDB.instance != null && ObjectDB.instance.GetItemPrefab("Wood") != null;

        // Re-entrant and idempotent by design. ObjectDB.Awake and ZNetScene.Awake have no guaranteed
        // order, so every hook calls this and it works out for itself what is possible yet.
        public static void TryRegister()
        {
            try
            {
                if (ZNetScene.instance == null || !ObjectDbReady())
                {
                    return;
                }

                FarmAssetBundle.Load();

                if (EnsureSiloClone())
                {
                    Register(_siloClone, _siloHash, FarmSiloPrefabName);
                    AddToHammer(_siloClone, "Farm Silo");
                }

                if (EnsureScarecrowClone())
                {
                    Register(_scarecrowClone, _scarecrowHash, ScarecrowPrefabName);
                    AddToHammer(_scarecrowClone, "Scarecrow");
                }

                // Wild pickables as Cultivator pieces - same holder, same registration rules.
                NaturePickables.TryRegister(Holder);

                WireVisualOffsetHooks();
            }
            catch (Exception e)
            {
                Plugin.Log.LogError($"LetItGrow: registering pieces failed (the mod keeps working, pieces may be missing). {e}");
            }
        }

        // Lets the manual visual-offset config (section 11) apply live to the shared piece template
        // the moment it's changed, instead of only taking effect after a full relog - the offset is a
        // best-effort correction being actively tuned by eye in-game, and a full rebuild/reconnect
        // cycle per attempt would make that far too slow to be useful.
        private static void WireVisualOffsetHooks()
        {
            if (_visualOffsetHooksWired)
            {
                return;
            }
            _visualOffsetHooksWired = true;

            ConfigManager.ScarecrowVisualYOffset.SourceConfig.SettingChanged +=
                (_, __) => FarmAssetBundle.ReapplyOffset(_scarecrowClone, "scarecrow");
            ConfigManager.FarmSiloVisualYOffset.SourceConfig.SettingChanged +=
                (_, __) => FarmAssetBundle.ReapplyOffset(_siloClone, "farm_silo");
        }

        private static Piece.Requirement Req(string item, int amount)
        {
            GameObject prefab = ObjectDB.instance.GetItemPrefab(item);
            if (!IsAlive(prefab))
            {
                Plugin.Log.LogWarning($"LetItGrow: build material '{item}' not found in ObjectDB - dropping it from a piece's cost.");
                return null;
            }
            return new Piece.Requirement { m_resItem = prefab.GetComponent<ItemDrop>(), m_amount = amount, m_recover = true };
        }

        private static bool EnsureSiloClone()
        {
            if (IsAlive(_siloClone))
            {
                return true;
            }

            GameObject donor = ZNetScene.instance.GetPrefab("piece_chest_wood");
            if (!IsAlive(donor))
            {
                Plugin.Log.LogError("LetItGrow: donor 'piece_chest_wood' not found - cannot build the Farm Silo.");
                return false;
            }

            // Instantiate straight into the inactive holder so nothing wakes up. Rename immediately:
            // Unity appends "(Clone)", and the prefab hash is taken from the GameObject's name.
            _siloClone = UnityEngine.Object.Instantiate(donor, Holder.transform, false);
            _siloClone.name = FarmSiloPrefabName;
            _siloHash = FarmSiloPrefabName.GetStableHashCode();

            Piece piece = _siloClone.GetComponent<Piece>();
            piece.m_name = "$lig_piece_silo";            // 9L token since 0.5.1 (old name migrated: LigKnownPieces)
            piece.m_description = "$lig_piece_silo_desc";
            // CRAFTING TAB (0.3.0), with the Scarecrow - the two are one machine and belong side by side.
            // Valheim 1.0's build menu has two views and each reads a different field: the category
            // tabs read m_category, the "by usage" view reads the m_usage tag bits. A clone inherits
            // its donor's of both (piece_chest_wood: "Storage" usage), so both are set, or the Silo
            // shows up in one place in one view and somewhere else in the other.
            piece.m_category = Piece.PieceCategory.Crafting;
            piece.m_usage = Piece.UsageTagFlags.Crafting;
            piece.m_resources = new[] { Req("Wood", 10), Req("BronzeNails", 5) }.Where(r => r != null).ToArray();

            Sprite siloIcon = PieceIcons.Load("letitgrow_farmsilo_icon");
            if (siloIcon != null)
            {
                piece.m_icon = siloIcon;
            }

            // Container.Awake only ever runs once, gated on the ZNetView waking - since the holder (and
            // therefore this clone) stays inactive until a real placement, every field tweak below lands
            // before Awake ever fires.
            Container container = _siloClone.GetComponent<Container>();
            if (container != null)
            {
                container.m_width = ConfigManager.FarmSiloColumns.Value;
                container.m_height = ConfigManager.FarmSiloRows.Value;
                container.m_privacy = Container.PrivacySetting.Public;
            }

            _siloClone.AddComponent<FarmSilo>();
            FarmAssetBundle.TryDressMesh(_siloClone, "farm_silo");
            return true;
        }

        private static bool EnsureScarecrowClone()
        {
            if (IsAlive(_scarecrowClone))
            {
                return true;
            }

            GameObject donor = ZNetScene.instance.GetPrefab("wood_pole2");
            if (!IsAlive(donor))
            {
                Plugin.Log.LogError("LetItGrow: donor 'wood_pole2' not found - cannot build the Scarecrow.");
                return false;
            }

            _scarecrowClone = UnityEngine.Object.Instantiate(donor, Holder.transform, false);
            _scarecrowClone.name = ScarecrowPrefabName;
            _scarecrowHash = ScarecrowPrefabName.GetStableHashCode();

            Piece piece = _scarecrowClone.GetComponent<Piece>();
            piece.m_name = "$lig_piece_scarecrow";       // 9L token since 0.5.1 (old name migrated: LigKnownPieces)
            piece.m_description = "$lig_piece_scarecrow_desc";
            // Crafting tab in both build-menu views - see the Silo above for why both fields are set
            // (wood_pole2's inherited usage is "Building").
            piece.m_category = Piece.PieceCategory.Crafting;
            piece.m_usage = Piece.UsageTagFlags.Crafting;
            piece.m_resources = new[] { Req("Wood", 10), Req("LeatherScraps", 5) }.Where(r => r != null).ToArray();

            Sprite scarecrowIcon = PieceIcons.Load("letitgrow_scarecrow_icon");
            if (scarecrowIcon != null)
            {
                piece.m_icon = scarecrowIcon;
            }

            _scarecrowClone.AddComponent<ScarecrowController>();
            FarmAssetBundle.TryDressMesh(_scarecrowClone, "scarecrow");
            return true;
        }

        internal static void Register(GameObject clone, int hash, string prefabName)
        {
            ZNetScene zs = ZNetScene.instance;
            if (zs == null || zs.m_namedPrefabs == null)
            {
                return;
            }

            if (zs.m_namedPrefabs.TryGetValue(hash, out GameObject existing))
            {
                if (IsAlive(existing) && existing != clone)
                {
                    Plugin.Log.LogError($"LetItGrow: prefab hash collision on '{prefabName}' - another mod or vanilla object owns it. Refusing to overwrite.");
                }
                return; // already ours: a re-entrant pass, nothing to do
            }

            zs.m_namedPrefabs[hash] = clone;
            if (!zs.m_prefabs.Contains(clone))
            {
                zs.m_prefabs.Add(clone);
            }
            Plugin.Log.LogInfo($"LetItGrow: registered '{prefabName}' (hash {hash}) in ZNetScene.");
        }

        private static void AddToHammer(GameObject clone, string displayName)
        {
            GameObject hammer = ObjectDB.instance.GetItemPrefab("Hammer");
            if (!IsAlive(hammer))
            {
                return;
            }
            ItemDrop drop = hammer.GetComponent<ItemDrop>();
            PieceTable table = drop?.m_itemData?.m_shared?.m_buildPieces;
            if (table == null || table.m_pieces.Contains(clone))
            {
                return;
            }

            table.m_pieces.Add(clone);
            Plugin.Log.LogInfo($"LetItGrow: added '{displayName}' to the hammer's build table.");
        }
    }

    // ObjectDB.Awake fires for the main-menu DB first (empty m_items), so nothing may latch "done" on
    // it. CopyOtherDB is the joining-client path and re-runs the registers, so it has to re-assert too.
    [HarmonyPatch]
    public static class FarmPrefabRegistrationPatch
    {
        [HarmonyPatch(typeof(ObjectDB), "Awake")]
        [HarmonyPostfix]
        public static void ObjectDB_Awake_Postfix() => FarmPrefabManager.TryRegister();

        [HarmonyPatch(typeof(ObjectDB), nameof(ObjectDB.CopyOtherDB))]
        [HarmonyPostfix]
        public static void ObjectDB_CopyOtherDB_Postfix() => FarmPrefabManager.TryRegister();

        [HarmonyPatch(typeof(ZNetScene), "Awake")]
        [HarmonyPostfix]
        public static void ZNetScene_Awake_Postfix() => FarmPrefabManager.TryRegister();

        // 0.4.1: what ZNetScene holds before any mod's Awake hook adds to it is vanilla (NaturePickables).
        [HarmonyPatch(typeof(ZNetScene), "Awake")]
        [HarmonyPrefix]
        [HarmonyPriority(Priority.First)]
        public static void ZNetScene_Awake_Prefix(ZNetScene __instance) => NaturePickables.SnapshotVanillaPrefabs(__instance);

        // 0.4.1: Game.Start runs after every Awake in the scene, so prefabs a mod registered after our
        // ZNetScene.Awake postfix are there now. One more idempotent pass picks them up.
        [HarmonyPatch(typeof(Game), "Start")]
        [HarmonyPostfix]
        public static void Game_Start_Postfix()
        {
            NaturePickables.OnWorldReady();
            FarmPrefabManager.TryRegister();
        }
    }
}
