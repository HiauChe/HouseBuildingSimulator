using UnityEngine;

namespace HouseBuildingSimulator
{
    // Example usage snippet (attach to some manager)
    public class BuildExample : MonoBehaviour
    {
        public GridManager grid;
        public BuildItemData item; // assign via inspector

        void Update()
        {
            if (Input.GetMouseButtonDown(0))
            {
                Ray r = Camera.main.ScreenPointToRay(Input.mousePosition);
                if (Physics.Raycast(r, out RaycastHit hit))
                {
                    Vector2Int cell = grid.WorldToCell(hit.point);
                    GameObject inst = Instantiate(item.prefab);
                    var placed = grid.TryPlaceAndSnap(inst, cell, item.GetFootprintRect(), GridManager.Rotation.R0, item.layer, item.anchor, item.localOffset, item.prefabKey);
                    if (placed == null)
                    {
                        Destroy(inst);
                        Debug.Log("Can't place: area occupied or out of bounds");
                    }
                }
            }
        }
    }
}