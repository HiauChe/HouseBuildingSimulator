// Assets/Scripts/GridManager.cs
using System;
using System.Collections.Generic;
using UnityEngine;

namespace HouseBuildingSimulator
{
    /// <summary>
    /// GridManager provides a logical rectangular grid for placement of buildables with multi-layer support.
    /// It also offers an in-game grid visualization (mesh-based) so you can see the grid in Game view.
    /// 
    /// Key features:
    /// - world <-> cell conversions
    /// - bounded or unbounded grid (when unbounded you can set a render area)
    /// - multi-layer occupancy map (GridLayer)
    /// - footprint-aware placement (boolean 2D arrays)
    /// - rotation-aware footprint checks (0/90/180/270)
    /// - claiming / releasing cells per layer
    /// - TryPlaceAndSnap helper that moves GameObject to snapped world position
    /// - optional runtime visual mesh for grid lines visible in Game view
    /// </summary>
    [DisallowMultipleComponent]
    public class GridManager : MonoBehaviour, IGameModule
    {
        #region Inspector

        [Header("Grid Settings")]
        [Tooltip("Size of a single cell in world units.")]
        public float cellSize = 1f;

        [Tooltip("World position corresponding to grid cell (0,0).")]
        public Vector3 origin = Vector3.zero;

        [Tooltip("If true - grid is clamped to bounds [0..width-1],[0..height-1].")]
        public bool useBounds = false;

        [Tooltip("Width (cells) when useBounds is true.")]
        public int width = 50;

        [Tooltip("Height (cells) when useBounds is true.")]
        public int height = 50;

        [Header("Layers")]
        [Tooltip("Default layer used when none specified.")]
        public GridLayer defaultLayer = GridLayer.Furniture;

        [Header("Runtime Grid Visualization")]
        [Tooltip("Show grid in Game view at runtime.")]
        public bool showGridInGame = true;

        [Tooltip("If useBounds == false, this width will control how many cells are rendered for the grid visualization.")]
        public int renderWidth = 30;

        [Tooltip("If useBounds == false, this height will control how many cells are rendered for the grid visualization.")]
        public int renderHeight = 20;

        [Tooltip("Material used to render the grid lines. If null, a simple Unlit/Color material will be created.")]
        public Material gridMaterial;

        [Tooltip("Color of the grid lines.")]
        public Color gridColor = new Color(0.1f, 0.6f, 0.9f, 1f);

        #endregion

        #region Types

        /// <summary>
        /// Logical layers for the grid. Extend if needed.
        /// </summary>
        public enum GridLayer
        {
            Ground = 0,     // floors, ground objects
            Structure = 1,  // walls, permanent structures
            Furniture = 2,  // furniture / decor
            Roof = 3        // roof/ceiling
        }

        /// <summary>
        /// Rotation enum used for placement: 0 / 90 / 180 / 270 degrees clockwise.
        /// </summary>
        public enum Rotation
        {
            R0 = 0,
            R90 = 90,
            R180 = 180,
            R270 = 270
        }

        /// <summary>
        /// PlacedObject represents an object that has claimed cells on a given layer.
        /// </summary>
        public class PlacedObject
        {
            public GameObject occupant;
            public List<Vector2Int> occupiedCells = new List<Vector2Int>();
            public string prefabKey;
            public Rotation rotation;
            public GridLayer layer;
        }

        #endregion

        #region Events

        /// <summary>
        /// Raised when grid occupancy changes (placement/removal). Argument = the PlacedObject involved (null if whole grid cleared).
        /// </summary>
        public event Action<PlacedObject> OnGridChanged;

        #endregion

        // occupancy: maps cell -> (map layer->PlacedObject)
        private Dictionary<Vector2Int, Dictionary<GridLayer, PlacedObject>> occupancy = new Dictionary<Vector2Int, Dictionary<GridLayer, PlacedObject>>();

        // set of all placed objects (for iteration & release)
        private HashSet<PlacedObject> placedObjects = new HashSet<PlacedObject>();

        // runtime visualization objects
        private GameObject gridVisualRoot;
        private MeshFilter gridMeshFilter;
        private MeshRenderer gridMeshRenderer;
        private bool runtimeGridVisible = false; // current runtime state

        #region Unity lifecycle

        private void Awake()
        {
            EnsureMaterial();
            runtimeGridVisible = showGridInGame;
            if (runtimeGridVisible)
                CreateOrUpdateGridVisual();
        }

        private void OnValidate()
        {
#if UNITY_EDITOR
            // if (!Application.isPlaying)
            // {
            //     if (showGridInGame)
            //         CreateOrUpdateGridVisual();
            //     else
            //         DestroyGridVisual();
            // }
            // // keep values sane in editor
            // cellSize = Mathf.Max(0.01f, cellSize);
            // width = Mathf.Max(1, width);
            // height = Mathf.Max(1, height);
            // renderWidth = Mathf.Max(1, renderWidth);
            // renderHeight = Mathf.Max(1, renderHeight);
            // if (Application.isPlaying && showGridInGame)
            //     CreateOrUpdateGridVisual();
#endif
        }

        private void OnDestroy()
        {
            if (gridVisualRoot != null)
                Destroy(gridVisualRoot);
        }

        #endregion

        // IGameModule:
        public void Init(GameManager manager)
        {
            // cache reference to services if needed
            manager.RegisterService<GridManager>(this);
            // any startup logic that requires other systems available
        }

        public void Tick(float deltaTime)
        {
            // per-frame things (if any)
        }

        public void Shutdown()
        {
            // cleanup if needed
        }

        #region Public API

        /// <summary>
        /// Convert world position to a grid cell coordinate.
        /// Uses floor so negative coords behave sensibly.
        /// </summary>
        public Vector2Int WorldToCell(Vector3 worldPos)
        {
            Vector3 local = worldPos - origin;
            int cx = Mathf.FloorToInt(local.x / cellSize);
            int cy = Mathf.FloorToInt(local.z / cellSize);
            return new Vector2Int(cx, cy);
        }

        /// <summary>
        /// Convert cell coordinate to world-space center of that cell.
        /// </summary>
        public Vector3 CellToWorld(Vector2Int cell)
        {
            float wx = cell.x * cellSize + cellSize * 0.5f + origin.x;
            float wz = cell.y * cellSize + cellSize * 0.5f + origin.z;
            return new Vector3(wx, origin.y, wz);
        }

        /// <summary>
        /// Checks whether footprint can be placed at startCell on given layer.
        /// If checkAllLayers==true then any occupancy on any layer blocks placement.
        /// </summary>
        public bool IsAreaFree(Vector2Int startCell, bool[,] footprint, Rotation rotation, GridLayer layer, bool checkAllLayers = false)
        {
            foreach (var cell in FootprintUtilities.CalculateOccupiedCells(startCell, footprint, rotation))
            {
                if (useBounds)
                {
                    if (cell.x < 0 || cell.y < 0 || cell.x >= width || cell.y >= height)
                        return false;
                }

                if (occupancy.TryGetValue(cell, out var layerMap))
                {
                    if (checkAllLayers)
                    {
                        if (layerMap.Count > 0) return false;
                    }
                    else
                    {
                        if (layerMap.ContainsKey(layer)) return false;
                    }
                }
            }
            return true;
        }

        /// <summary>
        /// Claim area for occupant on a specific layer. Returns PlacedObject or null if area not free.
        /// </summary>
        public PlacedObject ClaimArea(GameObject occupant, Vector2Int startCell, bool[,] footprint, Rotation rotation, GridLayer layer, string prefabKey = null)
        {
            if (occupant == null) throw new ArgumentNullException(nameof(occupant));
            if (!IsAreaFree(startCell, footprint, rotation, layer, false)) return null;

            var placed = new PlacedObject
            {
                occupant = occupant,
                rotation = rotation,
                prefabKey = prefabKey,
                layer = layer
            };

            foreach (var c in FootprintUtilities.CalculateOccupiedCells(startCell, footprint, rotation))
            {
                if (!occupancy.TryGetValue(c, out var layerMap))
                {
                    layerMap = new Dictionary<GridLayer, PlacedObject>();
                    occupancy[c] = layerMap;
                }

                layerMap[layer] = placed;
                placed.occupiedCells.Add(c);
            }

            placedObjects.Add(placed);
            OnGridChanged?.Invoke(placed);
            return placed;
        }

        /// <summary>
        /// Tries to claim and snap the occupant on specified layer. Moves occupant.transform to the anchor cell center and rotates to match rotation.
        /// Returns PlacedObject or null.
        /// </summary>
        public PlacedObject TryPlaceAndSnap(GameObject occupant, Vector2Int startCell, bool[,] footprint, Rotation rotation, GridLayer layer, Vector2Int? anchor = null, Vector3 localOffset = default(Vector3), string prefabKey = null)
        {
            var placed = ClaimArea(occupant, startCell, footprint, rotation, layer, prefabKey);
            if (placed == null) return null;

            Vector2Int actualAnchor = anchor ?? Vector2Int.zero;
            Vector2Int anchorCell = FootprintUtilities.GetRotatedAnchorCell(startCell, footprint, rotation, actualAnchor);
            Vector3 world = CellToWorld(anchorCell) + localOffset;
            occupant.transform.position = world;
            occupant.transform.rotation = Quaternion.Euler(0f, (float)rotation, 0f);
            return placed;
        }

        /// <summary>
        /// Release a placed object and free its occupied cells.
        /// </summary>
        public bool ReleaseArea(PlacedObject placed)
        {
            if (placed == null) return false;
            if (!placedObjects.Contains(placed)) return false;

            foreach (var c in placed.occupiedCells)
            {
                if (occupancy.TryGetValue(c, out var layerMap))
                {
                    if (layerMap.ContainsKey(placed.layer))
                        layerMap.Remove(placed.layer);
                    if (layerMap.Count == 0)
                        occupancy.Remove(c);
                }
            }

            placedObjects.Remove(placed);
            OnGridChanged?.Invoke(placed);
            return true;
        }

        /// <summary>
        /// Release by occupant GameObject reference.
        /// </summary>
        public bool ReleaseArea(GameObject occupant)
        {
            if (occupant == null) return false;
            PlacedObject found = null;
            foreach (var p in placedObjects)
                if (p.occupant == occupant) { found = p; break; }
            if (found != null) return ReleaseArea(found);
            return false;
        }

        /// <summary>
        /// Returns occupant PlacedObject for cell and layer (if present) or null.
        /// If layer == null (overload), returns first occupant on any layer.
        /// </summary>
        public PlacedObject GetOccupantAt(Vector2Int cell, GridLayer? layer = null)
        {
            if (!occupancy.TryGetValue(cell, out var layerMap)) return null;
            if (layer.HasValue)
            {
                layerMap.TryGetValue(layer.Value, out PlacedObject p);
                return p;
            }
            // return first occupant on any layer
            foreach (var kv in layerMap) return kv.Value;
            return null;
        }

        /// <summary>
        /// Returns snapshot of all placed objects.
        /// </summary>
        public IEnumerable<PlacedObject> GetAllPlacedObjects()
        {
            return placedObjects;
        }

        /// <summary>
        /// Clears occupancy (does not destroy gameObjects).
        /// </summary>
        public void ClearGrid()
        {
            occupancy.Clear();
            placedObjects.Clear();
            OnGridChanged?.Invoke(null);
        }


        // --- Replace/CreateOrUpdateGridVisual/EnsureMaterial usage with togglable versions ---
        // Call this to show grid visual at runtime (creates if needed)
        public void ShowGrid()
        {
            if (runtimeGridVisible) return;
            EnsureMaterial();
            CreateOrUpdateGridVisual(); // this method existed previously; it will create gridVisualRoot if null
            if (gridMeshRenderer != null)
            {
                gridMeshRenderer.enabled = true;
            }
            runtimeGridVisible = true;
        }

        // Call this to hide grid visual at runtime (disables/destroys visual)
        public void HideGrid()
        {
            if (!runtimeGridVisible) return;
            if (gridMeshRenderer != null)
            {
                gridMeshRenderer.enabled = false;
            }
            // Optionally destroy the visual root to free memory:
            // DestroyGridVisual();
            runtimeGridVisible = false;
        }

        // Toggle visibility
        public void ToggleGrid()
        {
            if (runtimeGridVisible) HideGrid();
            else ShowGrid();
        }

        // Query current runtime state
        public bool IsGridVisible()
        {
            return runtimeGridVisible;
        }

        // Optional: fully destroy the visual GameObject (useful if you want to free mesh/material)
        public void DestroyGridVisual()
        {
            if (gridVisualRoot != null)
            {
                if (Application.isPlaying) Destroy(gridVisualRoot);
                else DestroyImmediate(gridVisualRoot);
                gridVisualRoot = null;
                gridMeshFilter = null;
                gridMeshRenderer = null;
            }
        }


        #endregion

        #region Grid visual (Game view)

        private void EnsureMaterial()
        {
            if (gridMaterial == null)
            {
                Shader s = Shader.Find("Unlit/Color");
                if (s != null)
                {
                    gridMaterial = new Material(s);
                    gridMaterial.hideFlags = HideFlags.DontSave;
                }
            }

            if (gridMaterial != null)
            {
                gridMaterial.SetColor("_Color", gridColor);
            }
        }

        private void CreateOrUpdateGridVisual()
        {
            if (!showGridInGame) return;

            if (gridVisualRoot == null)
            {
                gridVisualRoot = new GameObject("GridVisual");
                gridVisualRoot.hideFlags = HideFlags.DontSave;
                gridVisualRoot.transform.SetParent(this.transform, false);

                var mf = gridVisualRoot.AddComponent<MeshFilter>();
                var mr = gridVisualRoot.AddComponent<MeshRenderer>();
                gridMeshFilter = mf;
                gridMeshRenderer = mr;
            }

            // Build mesh for grid lines
            Mesh m = BuildGridLineMesh();
            gridMeshFilter.sharedMesh = m;
            gridMeshRenderer.sharedMaterial = gridMaterial;
            gridMeshRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            gridMeshRenderer.receiveShadows = false;
            gridVisualRoot.transform.position = Vector3.zero;
        }

        private Mesh BuildGridLineMesh()
        {
            int w = useBounds ? width : renderWidth;
            int h = useBounds ? height : renderHeight;

            // We'll build lines for the rectangle [0..w] x [0..h] in cell coordinates, then transform by origin & cellSize.
            int vertsX = w + 1;
            int vertsY = h + 1;
            Vector3[] vertices = new Vector3[vertsX * vertsY];

            for (int y = 0; y < vertsY; y++)
            {
                for (int x = 0; x < vertsX; x++)
                {
                    float wx = (x * cellSize) + origin.x;
                    float wz = (y * cellSize) + origin.z;
                    vertices[y * vertsX + x] = new Vector3(wx, origin.y + 0.01f, wz); // small offset in Y so grid is slightly above the plane
                }
            }

            List<int> indices = new List<int>();

            // horizontal lines
            for (int y = 0; y < vertsY; y++)
            {
                for (int x = 0; x < vertsX - 1; x++)
                {
                    int a = y * vertsX + x;
                    int b = y * vertsX + (x + 1);
                    indices.Add(a);
                    indices.Add(b);
                }
            }

            // vertical lines
            for (int x = 0; x < vertsX; x++)
            {
                for (int y = 0; y < vertsY - 1; y++)
                {
                    int a = y * vertsX + x;
                    int b = (y + 1) * vertsX + x;
                    indices.Add(a);
                    indices.Add(b);
                }
            }

            Mesh mesh = new Mesh();
            mesh.name = "GridLinesMesh";
            mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            mesh.vertices = vertices;
            mesh.SetIndices(indices.ToArray(), MeshTopology.Lines, 0);
            mesh.RecalculateBounds();
            return mesh;
        }

        #endregion
    }

    /// <summary>
    /// FootprintUtilities contains helpers for interpreting boolean footprints and handling rotations.
    /// footprint is a 2D boolean array indexed as [x, y] where x in [0..w-1], y in [0..h-1].
    /// The "startCell" is mapped to footprint cell (0,0) bottom-left. Rotation is applied clockwise.
    /// </summary>
    public static class FootprintUtilities
    {
        public static IEnumerable<Vector2Int> CalculateOccupiedCells(Vector2Int startCell, bool[,] footprint, GridManager.Rotation rotation)
        {
            int w = footprint.GetLength(0);
            int h = footprint.GetLength(1);

            for (int fx = 0; fx < w; fx++)
            {
                for (int fy = 0; fy < h; fy++)
                {
                    if (!footprint[fx, fy]) continue;
                    Vector2Int local = new Vector2Int(fx, fy);
                    Vector2Int rotatedLocal = RotateLocalCell(local, w, h, rotation);
                    Vector2Int worldCell = new Vector2Int(startCell.x + rotatedLocal.x, startCell.y + rotatedLocal.y);
                    yield return worldCell;
                }
            }
        }

        public static Vector2Int GetRotatedAnchorCell(Vector2Int startCell, bool[,] footprint, GridManager.Rotation rotation, Vector2Int anchor)
        {
            int w = footprint.GetLength(0);
            int h = footprint.GetLength(1);
            Vector2Int rotatedAnchor = RotateLocalCell(anchor, w, h, rotation);
            return new Vector2Int(startCell.x + rotatedAnchor.x, startCell.y + rotatedAnchor.y);
        }

        private static Vector2Int RotateLocalCell(Vector2Int cell, int width, int height, GridManager.Rotation rotation)
        {
            switch (rotation)
            {
                case GridManager.Rotation.R0:
                    return new Vector2Int(cell.x, cell.y);
                case GridManager.Rotation.R90:
                    return new Vector2Int((height - 1) - cell.y, cell.x);
                case GridManager.Rotation.R180:
                    return new Vector2Int((width - 1) - cell.x, (height - 1) - cell.y);
                case GridManager.Rotation.R270:
                    return new Vector2Int(cell.y, (width - 1) - cell.x);
                default:
                    return new Vector2Int(cell.x, cell.y);
            }
        }

        public static bool[,] RectFootprint(int w, int h)
        {
            bool[,] f = new bool[w, h];
            for (int x = 0; x < w; x++)
                for (int y = 0; y < h; y++)
                    f[x, y] = true;
            return f;
        }
    }
}
