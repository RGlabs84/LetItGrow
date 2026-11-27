using System.Collections.Generic;
using UnityEngine;

namespace LetItGrow.Farming
{
    // Marker on the cloned Farm Silo piece. Keeps a live-instance registry so the Scarecrow's
    // silo lookup and the grid tool's "nearby seed sources" list don't need a fresh
    // Physics.OverlapSphere every frame - same idea as vanilla's own BaseAI.BaseAIInstances list.
    //
    // Also OWNS the silo's inventory size now. Size used to be baked into the piece template at
    // registration time, which read each machine's LOCAL config value - a client whose file
    // lagged the server's rendered a smaller grid over the same chest data, and everything the
    // server had tidied into the far slots (produce goes bottom-right) existed but was invisible:
    // field-reported as "crops are disappearing, the silo won't get bigger even after rebuilding
    // it". Start() re-applies the SYNCED value per placed silo after every Awake has run, and
    // ConfigManager re-applies live to all instances when the synced value changes (including the
    // moment a joining client receives the server's config).
    public class FarmSilo : MonoBehaviour
    {
        public static readonly HashSet<FarmSilo> Instances = new HashSet<FarmSilo>();

        public Container Container { get; private set; }

        private Piece _piece;

        /// <summary>Who built this Silo (the s_creator player id) - half of a Silo link's identity, see SiloLinks.</summary>
        public long Creator => _piece != null ? _piece.GetCreator() : 0L;

        private void Awake()
        {
            Container = GetComponent<Container>();
            _piece = GetComponent<Piece>();
            Instances.Add(this);
        }

        private void Start()
        {
            ApplyConfiguredSize();
        }

        private void OnDestroy()
        {
            Instances.Remove(this);
        }

        public static void ReapplyAll()
        {
            foreach (FarmSilo silo in Instances)
            {
                if (silo != null)
                {
                    silo.ApplyConfiguredSize();
                }
            }
        }

        private void ApplyConfiguredSize()
        {
            if (Container == null)
            {
                return;
            }

            int width = Mathf.Clamp(ConfigManager.FarmSiloColumns.Value, 1, 8);
            int height = Mathf.Clamp(ConfigManager.FarmSiloRows.Value, 1, 8);

            // Same loss guard as the Scarecrow's silo paths: the Inventory is a cache of the
            // ZDO, and Changed() below saves it back when we own the chest - so reload first if
            // the persisted data moved, or a resize can write pre-deposit contents over the ZDO.
            ZNetView view = Container.m_nview;
            if (view != null && view.IsValid()
                && Container.m_lastRevision != view.GetZDO().DataRevision)
            {
                Container.Load();
            }

            Inventory inventory = Container.GetInventory();
            if (inventory != null)
            {
                // Never shrink below an occupied slot - a config reduced mid-save would strand
                // items beyond the visible grid, which is exactly the bug this method removes.
                foreach (ItemDrop.ItemData item in inventory.GetAllItems())
                {
                    width = Mathf.Max(width, item.m_gridPos.x + 1);
                    height = Mathf.Max(height, item.m_gridPos.y + 1);
                }
            }

            Container.m_width = width;
            Container.m_height = height;
            if (inventory != null && (inventory.m_width != width || inventory.m_height != height))
            {
                inventory.m_width = width;
                inventory.m_height = height;
                inventory.Changed();
            }
        }
    }
}
