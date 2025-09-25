using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

#if UNITY_EDITOR
using UnityEditor;
#endif

namespace HouseBuildingSimulator
{
    /// <summary>
    /// Central catalog of BuildItemData assets.
    /// Provides runtime API and category-tree building for UI.
    /// </summary>
    [CreateAssetMenu(fileName = "BuildCatalog", menuName = "HouseBuilding/BuildCatalog", order = 120)]
    public class BuildCatalog : ScriptableObject
    {
        [Header("Catalog")]
        [Tooltip("Master list of build items. You can populate manually or use RefreshFromFolders in Editor.")]
        public List<BuildItemData> items = new List<BuildItemData>();

        [Header("Editor refresh settings (Editor-only)")]
        [Tooltip("Folders to scan when refreshing the catalog in editor (e.g. Assets/BuildItems).")]
        public List<string> editorScanFolders = new List<string> { "Assets/BuildItems" };

        [Tooltip("When enabled, RefreshFromFolders will attempt to update missing entries automatically (Editor only).")]
        public bool editorAutoAddNew = true;

        #region Runtime API

        /// <summary>
        /// Return all items in the catalog (non-null).
        /// </summary>
        public IEnumerable<BuildItemData> GetAllItems()
        {
            return items.Where(i => i != null);
        }

        /// <summary>
        /// Returns all items whose categoryPath exactly matches the provided path.
        /// </summary>
        public IEnumerable<BuildItemData> GetItemsInCategoryPath(string categoryPath)
        {
            if (string.IsNullOrEmpty(categoryPath))
                return GetAllItems().Where(i => string.IsNullOrEmpty(i.categoryPath));
            return GetAllItems().Where(i => string.Equals(i.categoryPath, categoryPath, StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>
        /// Search by name or tags (case-insensitive).
        /// </summary>
        public IEnumerable<BuildItemData> Search(string query)
        {
            if (string.IsNullOrWhiteSpace(query)) return GetAllItems();
            string q = query.ToLowerInvariant();
            return GetAllItems().Where(i =>
                (!string.IsNullOrEmpty(i.displayName) && i.displayName.ToLowerInvariant().Contains(q)) ||
                (i.tags != null && i.tags.Any(t => !string.IsNullOrEmpty(t) && t.ToLowerInvariant().Contains(q))) ||
                (!string.IsNullOrEmpty(i.prefabKey) && i.prefabKey.ToLowerInvariant().Contains(q))
            );
        }

        /// <summary>
        /// Find by prefabKey (useful for loading saved games).
        /// </summary>
        public BuildItemData FindByKey(string prefabKey)
        {
            if (string.IsNullOrEmpty(prefabKey)) return null;
            return GetAllItems().FirstOrDefault(i => string.Equals(i.prefabKey, prefabKey, StringComparison.Ordinal));
        }

        #endregion

        #region Category tree API

        /// <summary>
        /// Category node for building a category tree used by UI.
        /// name: local name (single segment)
        /// fullPath: full path like "Furniture/Tables"
        /// items: list of BuildItemData belonging exactly to this category path
        /// children: nested subcategories
        /// </summary>
        public class CategoryNode
        {
            public string name;
            public string fullPath;
            public List<BuildItemData> items = new List<BuildItemData>();
            public List<CategoryNode> children = new List<CategoryNode>();
        }

        /// <summary>
        /// Build a tree of categories from current catalog items.
        /// Root nodes correspond to top-level folders (first segment of categoryPath).
        /// Items with empty categoryPath are placed under a "Uncategorized" root node.
        /// </summary>
        public List<CategoryNode> GetCategoryTree(string uncategorizedLabel = "Uncategorized")
        {
            var allItems = GetAllItems().ToList();

            // group items by categoryPath (null/empty => uncategorized)
            var map = new Dictionary<string, List<BuildItemData>>(StringComparer.OrdinalIgnoreCase);
            foreach (var it in allItems)
            {
                string cat = string.IsNullOrEmpty(it.categoryPath) ? uncategorizedLabel : it.categoryPath;
                if (!map.TryGetValue(cat, out var list))
                {
                    list = new List<BuildItemData>();
                    map[cat] = list;
                }
                list.Add(it);
            }

            // Build a tree where each categoryPath is split by '/'
            var rootDict = new Dictionary<string, CategoryNode>(StringComparer.OrdinalIgnoreCase);

            foreach (var kv in map)
            {
                string fullCat = kv.Key;
                string[] segments = fullCat.Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries);
                // build segments progressively
                string accum = "";
                CategoryNode parent = null;
                for (int i = 0; i < segments.Length; i++)
                {
                    accum = (i == 0) ? segments[i] : (accum + "/" + segments[i]);
                    if (!rootDict.TryGetValue(accum, out var node))
                    {
                        node = new CategoryNode { name = segments[i], fullPath = accum };
                        rootDict[accum] = node;
                    }
                    if (parent != null)
                    {
                        // ensure parent has child reference
                        if (!parent.children.Any(c => string.Equals(c.fullPath, node.fullPath, StringComparison.OrdinalIgnoreCase)))
                            parent.children.Add(node);
                    }
                    parent = node;
                }

                // attach items to the leaf node
                if (parent != null)
                {
                    parent.items.AddRange(kv.Value);
                }
            }

            // collect top-level nodes (those without a parent: segments count == 1 OR parent missing)
            // Find nodes whose fullPath has only one segment and are present
            var topLevel = new List<CategoryNode>();
            foreach (var node in rootDict.Values)
            {
                if (!node.fullPath.Contains("/"))
                {
                    topLevel.Add(node);
                }
            }

            // Sort top-level and children alphabetically for convenience
            topLevel = topLevel.OrderBy(n => n.name).ToList();
            SortChildrenRecursively(topLevel);
            return topLevel;
        }

        private void SortChildrenRecursively(List<CategoryNode> nodes)
        {
            foreach (var n in nodes)
            {
                n.children = n.children.OrderBy(c => c.name).ToList();
                n.items = n.items.OrderBy(i => i.displayName).ToList();
                if (n.children.Count > 0)
                    SortChildrenRecursively(n.children);
            }
        }

        /// <summary>
        /// Helper: get flat list of category paths existing in the catalog.
        /// </summary>
        public IEnumerable<string> GetAllCategoryPaths()
        {
            return GetAllItems().Select(i => string.IsNullOrEmpty(i.categoryPath) ? "Uncategorized" : i.categoryPath).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(s => s);
        }

        #endregion

#if UNITY_EDITOR
        #region Editor helpers
        /// <summary>
        /// Refresh the catalog by scanning configured editorScanFolders for BuildItemData assets.
        /// Adds new items, removes missing/null entries if requested.
        /// This method only runs in the Editor (uses AssetDatabase).
        /// </summary>
        public void RefreshFromFolders(bool addNew = true, bool removeMissing = true)
        {
            if (editorScanFolders == null || editorScanFolders.Count == 0)
            {
                Debug.LogWarning("[BuildCatalog] No editorScanFolders configured.");
                return;
            }

            HashSet<BuildItemData> found = new HashSet<BuildItemData>();
            foreach (var folder in editorScanFolders)
            {
                if (string.IsNullOrEmpty(folder)) continue;
                if (!AssetDatabase.IsValidFolder(folder))
                {
                    Debug.LogWarning($"[BuildCatalog] Scan folder does not exist: {folder}");
                    continue;
                }

                string[] guids = AssetDatabase.FindAssets("t:BuildItemData", new[] { folder });
                foreach (var g in guids)
                {
                    string path = AssetDatabase.GUIDToAssetPath(g);
                    var data = AssetDatabase.LoadAssetAtPath<BuildItemData>(path);
                    if (data != null) found.Add(data);
                }
            }

            int added = 0, removed = 0;
            if (addNew)
            {
                foreach (var f in found)
                {
                    if (!items.Contains(f))
                    {
                        items.Add(f);
                        added++;
                    }
                }
            }

            if (removeMissing)
            {
                for (int i = items.Count - 1; i >= 0; i--)
                {
                    var it = items[i];
                    if (it == null || !found.Contains(it))
                    {
                        items.RemoveAt(i);
                        removed++;
                    }
                }
            }

            EditorUtility.SetDirty(this);
            AssetDatabase.SaveAssets();
            Debug.Log($"[BuildCatalog] Refresh complete. Found={found.Count}, Added={added}, Removed={removed}");
        }
        #endregion
#endif

        #region Validation

        private void OnValidate()
        {
            if (items == null) items = new List<BuildItemData>();
            for (int i = items.Count - 1; i >= 0; i--)
                if (items[i] == null) items.RemoveAt(i);
        }

        #endregion
    }
}
