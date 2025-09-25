// Assets/Scripts/BuildItemData.cs
using UnityEngine;

namespace HouseBuildingSimulator
{
    /// <summary>
    /// ScriptableObject that describes a placeable item.
    /// Contains user-facing metadata (displayName, icon, description, category),
    /// and placement metadata (footprint, anchor, layer, prefab reference).
    /// </summary>
    [CreateAssetMenu(fileName = "BuildItemData", menuName = "HouseBuilding/BuildItemData", order = 100)]
    public class BuildItemData : ScriptableObject
    {
        [Header("Identity / UI")]
        [Tooltip("User visible name of the item.")]
        public string displayName;

        [Tooltip("Optional short description shown in UI.")]
        [TextArea(2, 6)]
        public string description;

        [Tooltip("Small icon used in build palette UI.")]
        public Sprite icon;

        // categoryPath is a simple string filled by importer from folder structure (e.g. "Furniture/Tables")
        [Tooltip("Category path derived from folder structure (e.g. 'Furniture/Tables').")]
        public string categoryPath;

        [Tooltip("Free-form tags for search/filter (e.g. 'wood,round').")]
        public string[] tags;

        [Tooltip("Optional author or source (useful for mods).")]
        public string author;

        [Header("Prefab & Identifier")]
        [Tooltip("Reference to the prefab spawned when placing.")]
        public GameObject prefab;

        [Tooltip("Optional stable identifier for this item (useful when saving/loading or loading from mods).")]
        public string prefabKey;

        // [Header("Placement")]
        [Tooltip("Rectangular footprint width (cells). For complex shapes extend this to serialize a boolean matrix.")]
        public int footprintWidth = 1;

        [Tooltip("Rectangular footprint height (cells).")]
        public int footprintHeight = 1;

        [Tooltip("Local anchor cell within footprint (0-based, bottom-left).")]
        public Vector2Int anchor = Vector2Int.zero;

        [Tooltip("Layer on which this item is placed.")]
        public GridManager.GridLayer layer = GridManager.GridLayer.Furniture;

        [Tooltip("Optional local offset in world units applied after snapping to cell.")]
        public Vector3 localOffset = Vector3.zero;

        [Header("Gameplay / Misc")]
        [Tooltip("Optional cost / value of the item.")]
        public int cost = 0;

        [Tooltip("Whether the item is hidden in catalog by default (useful for debug/test items).")]
        public bool hidden = false;

        /// <summary>
        /// Returns a simple rectangular boolean footprint.
        /// For non-rectangular footprints, extend this SO to store a serialized bool[,] or an array of rows.
        /// </summary>
        public bool[,] GetFootprintRect()
        {
            return FootprintUtilities.RectFootprint(Mathf.Max(1, footprintWidth), Mathf.Max(1, footprintHeight));
        }
    }
}
