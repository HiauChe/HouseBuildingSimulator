using UnityEngine;

namespace HouseBuildingSimulator
{
    /// <summary>
    /// Simple runtime controller that toggles GridManager visibility.
    /// Useful for quick testing or binding to UI.
    /// - Press the configured key (default 'G') to toggle the grid.
    /// - Or call ToggleFromUI() from a UI Button.
    /// </summary>
    public class GridVisibilityController : MonoBehaviour
    {
        [Tooltip("Reference to GridManager in the scene.")]
        public GridManager gridManager;

        [Tooltip("Key used to toggle the grid visibility.")]
        public KeyCode toggleKey = KeyCode.G;

        [Tooltip("If true, allows toggling with keyboard.")]
        public bool allowKeyToggle = true;

        void Start()
        {
            if (gridManager == null)
                Debug.LogWarning("[GridVisibilityController] GridManager not assigned.");
        }

        void Update()
        {
            if (!allowKeyToggle || gridManager == null) return;
            if (Input.GetKeyDown(toggleKey))
                gridManager.ToggleGrid();
        }

        /// <summary>
        /// Public method for UI button binding.
        /// Example: Button.onClick -> GridVisibilityController.ToggleFromUI
        /// </summary>
        public void ToggleFromUI()
        {
            if (gridManager == null) return;
            gridManager.ToggleGrid();
        }

        public void ShowFromUI()
        {
            if (gridManager == null) return;
            gridManager.ShowGrid();
        }

        public void HideFromUI()
        {
            if (gridManager == null) return;
            gridManager.HideGrid();
        }
    }
}
