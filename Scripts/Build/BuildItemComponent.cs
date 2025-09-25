using UnityEngine;

namespace HouseBuildingSimulator
{
    /// <summary>
    /// Optional MonoBehaviour you can add to prefabs to provide metadata directly on the prefab.
    /// The importer will read these fields (if present) and prefer them over auto-detected values.
    /// This helps modders: they can drop a prefab with this component inside a folder and include metadata.
    /// </summary>
    public class BuildItemComponent : MonoBehaviour
    {
        [Tooltip("Optional display name for the item (overrides prefab name).")]
        public string displayName;

        [Tooltip("Optional prefab key (stable id).")]
        public string prefabKey;

        [Tooltip("Optional footprint width in cells.")]
        public int footprintWidth = 1;

        [Tooltip("Optional footprint height in cells.")]
        public int footprintHeight = 1;

        [Tooltip("Optional anchor within footprint (0,0 = bottom-left).")]
        public Vector2Int anchor = Vector2Int.zero;

        [Tooltip("Optional local position offset applied after snapping.")]
        public Vector3 localOffset = Vector3.zero;

        [Tooltip("Optional suggested layer.")]
        public GridManager.GridLayer suggestedLayer = GridManager.GridLayer.Furniture;
    }
}
