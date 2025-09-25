#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace HouseBuildingSimulator
{
    /// <summary>
    /// Build Item Importer EditorWindow (with reliable icon generation).
    /// - Uses an async-safe queue that retries AssetPreview.GetAssetPreview until preview is ready or timeout.
    /// - When ready, saves PNG, imports as Sprite, assigns to BuildItemData.
    /// - Keeps window settings in EditorPrefs.
    /// </summary>
    public class BuildItemImporterWindow : EditorWindow
    {
        // EditorPref keys
        private const string PrefKey_PrefabRoot = "HBS_Importer_PrefabRoot";
        private const string PrefKey_OutputFolder = "HBS_Importer_OutputFolder";
        private const string PrefKey_IconsFolder = "HBS_Importer_IconsFolder";
        private const string PrefKey_Recurse = "HBS_Importer_Recurse";
        private const string PrefKey_AutoFill = "HBS_Importer_AutoFill";
        private const string PrefKey_Overwrite = "HBS_Importer_Overwrite";
        private const string PrefKey_Incremental = "HBS_Importer_Incremental";
        private const string PrefKey_RegenerateIconsOnlyIfMissing = "HBS_Importer_RegenerateIconsOnlyIfMissing";

        // fields
        private string prefabRoot;
        private string outputFolder;
        private string iconsFolder = "Assets/BuildItemIcons";
        private bool recurse = true;
        private bool autoFillFootprint = true;
        private bool overwriteExisting = true;
        private bool incrementalMode = true;
        private bool regenerateIconsOnlyIfMissing = true;
        private string keyPrefix = "";
        private GridManager.GridLayer defaultLayer = GridManager.GridLayer.Furniture;
        private bool dryRun = false;

        // cache
        private const string CACHE_FILENAME = "BuildItemImporterCache.json";
        private Dictionary<string, long> importCache = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);

        // Icon generation queue
        private class IconRequest
        {
            public string prefabPath;    // e.g. "Assets/Prefabs/Furniture/Table.prefab"
            public string assetPath;     // where the BuildItemData asset is (so we can set icon)
            public string iconAssetPath; // path where PNG should be saved
            public double startTime;     // EditorApplication.timeSinceStartup when queued
            public double timeoutSeconds = 6.0; // how long to wait for preview before fallback
        }
        private List<IconRequest> pendingIconRequests = new List<IconRequest>();
        private bool iconProcessorRegistered = false;

        [MenuItem("Window/HouseBuilding/Build Item Importer")]
        public static void ShowWindow()
        {
            var w = GetWindow<BuildItemImporterWindow>("Build Item Importer");
            w.minSize = new Vector2(560, 360);
        }

        private void OnEnable()
        {
            prefabRoot = EditorPrefs.GetString(PrefKey_PrefabRoot, "Assets/Prefabs");
            outputFolder = EditorPrefs.GetString(PrefKey_OutputFolder, "Assets/BuildItems");
            iconsFolder = EditorPrefs.GetString(PrefKey_IconsFolder, "Assets/BuildItemIcons");
            recurse = EditorPrefs.GetBool(PrefKey_Recurse, true);
            autoFillFootprint = EditorPrefs.GetBool(PrefKey_AutoFill, true);
            overwriteExisting = EditorPrefs.GetBool(PrefKey_Overwrite, true);
            incrementalMode = EditorPrefs.GetBool(PrefKey_Incremental, true);
            regenerateIconsOnlyIfMissing = EditorPrefs.GetBool(PrefKey_RegenerateIconsOnlyIfMissing, true);

            LoadCache();
        }

        private void OnDisable()
        {
            EditorPrefs.SetString(PrefKey_PrefabRoot, prefabRoot ?? "Assets/Prefabs");
            EditorPrefs.SetString(PrefKey_OutputFolder, outputFolder ?? "Assets/BuildItems");
            EditorPrefs.SetString(PrefKey_IconsFolder, iconsFolder ?? "Assets/BuildItemIcons");
            EditorPrefs.SetBool(PrefKey_Recurse, recurse);
            EditorPrefs.SetBool(PrefKey_AutoFill, autoFillFootprint);
            EditorPrefs.SetBool(PrefKey_Overwrite, overwriteExisting);
            EditorPrefs.SetBool(PrefKey_Incremental, incrementalMode);
            EditorPrefs.SetBool(PrefKey_RegenerateIconsOnlyIfMissing, regenerateIconsOnlyIfMissing);

            SaveCache();
            UnregisterIconProcessor();
        }

        private void OnGUI()
        {
            EditorGUILayout.LabelField("Build Item Importer", EditorStyles.boldLabel);
            EditorGUILayout.Space();

            EditorGUILayout.BeginHorizontal();
            prefabRoot = EditorGUILayout.TextField(new GUIContent("Prefab Root (folder)", "Root folder to scan prefabs from, e.g. Assets/Prefabs"), prefabRoot);
            if (GUILayout.Button("Select", GUILayout.Width(60)))
            {
                string s = EditorUtility.OpenFolderPanel("Select Prefab Root (inside Assets)", Application.dataPath, "");
                if (!string.IsNullOrEmpty(s))
                {
                    if (s.StartsWith(Application.dataPath))
                        prefabRoot = "Assets" + s.Substring(Application.dataPath.Length);
                    else
                        EditorUtility.DisplayDialog("Invalid folder", "Please select a folder inside this Unity project (under Assets).", "OK");
                }
            }
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.BeginHorizontal();
            outputFolder = EditorGUILayout.TextField(new GUIContent("Output Folder", "Where to create BuildItemData assets"), outputFolder);
            if (GUILayout.Button("Select", GUILayout.Width(60)))
            {
                string s = EditorUtility.OpenFolderPanel("Select Output Folder (inside Assets)", Application.dataPath, "");
                if (!string.IsNullOrEmpty(s))
                {
                    if (s.StartsWith(Application.dataPath))
                        outputFolder = "Assets" + s.Substring(Application.dataPath.Length);
                    else
                        EditorUtility.DisplayDialog("Invalid folder", "Please select a folder inside this Unity project (under Assets).", "OK");
                }
            }
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.BeginHorizontal();
            iconsFolder = EditorGUILayout.TextField(new GUIContent("Icons Folder", "Where to store generated icon PNGs (will be imported as Sprite)"), iconsFolder);
            if (GUILayout.Button("Select", GUILayout.Width(60)))
            {
                string s = EditorUtility.OpenFolderPanel("Select Icons Folder (inside Assets)", Application.dataPath, "");
                if (!string.IsNullOrEmpty(s))
                {
                    if (s.StartsWith(Application.dataPath))
                        iconsFolder = "Assets" + s.Substring(Application.dataPath.Length);
                    else
                        EditorUtility.DisplayDialog("Invalid folder", "Please select a folder inside this Unity project (under Assets).", "OK");
                }
            }
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.Space();
            EditorGUILayout.BeginVertical("box");
            EditorGUILayout.LabelField("Import Options", EditorStyles.boldLabel);
            recurse = EditorGUILayout.Toggle(new GUIContent("Recurse subfolders", "Scan subfolders recursively"), recurse);
            autoFillFootprint = EditorGUILayout.Toggle(new GUIContent("Auto-fill footprint", "Auto-detect footprint from prefab bounds"), autoFillFootprint);
            overwriteExisting = EditorGUILayout.Toggle(new GUIContent("Overwrite existing SO", "Update existing BuildItemData if found"), overwriteExisting);
            incrementalMode = EditorGUILayout.Toggle(new GUIContent("Incremental mode", "Process only new/modified prefabs (uses cache)"), incrementalMode);
            regenerateIconsOnlyIfMissing = EditorGUILayout.Toggle(new GUIContent("Regenerate icons only if missing", "Don't overwrite existing icon PNGs"), regenerateIconsOnlyIfMissing);
            dryRun = EditorGUILayout.Toggle(new GUIContent("Dry run (no asset changes)", "List what would be created/updated without writing assets"), dryRun);
            EditorGUILayout.EndVertical();

            EditorGUILayout.Space();
            keyPrefix = EditorGUILayout.TextField(new GUIContent("Prefab Key Prefix", "Optional prefix for generated prefab keys"), keyPrefix);
            defaultLayer = (GridManager.GridLayer)EditorGUILayout.EnumPopup(new GUIContent("Default Layer", "Layer to assign if prefab doesn't specify"), defaultLayer);

            EditorGUILayout.Space();
            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button("Scan & List Prefabs"))
            {
                ListPrefabs();
            }
            if (GUILayout.Button("Import (Create/Update BuildItemData)"))
            {
                ImportAll();
            }
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.Space();
            EditorGUILayout.HelpBox("Workflow: drop prefabs into Prefab Root folder (e.g. Assets/Prefabs/Furniture/Tables). Categories are derived from the folder path relative to Prefab Root. If a prefab has a BuildItemComponent, its metadata is preferred. Generated icons are saved to Icons Folder and imported as Sprites.", MessageType.Info);
        }

        #region Import Logic (main)

        private void ListPrefabs()
        {
            if (!AssetDatabase.IsValidFolder(prefabRoot))
            {
                EditorUtility.DisplayDialog("Invalid Prefab Root", $"Folder '{prefabRoot}' does not exist.", "OK");
                return;
            }

            string[] guids = AssetDatabase.FindAssets("t:Prefab", new[] { prefabRoot });
            List<string> guidsList = guids.ToList();
            if (!recurse)
            {
                guidsList = guidsList.Where(g =>
                {
                    string p = AssetDatabase.GUIDToAssetPath(g);
                    return Path.GetDirectoryName(p).Replace('\\', '/').Equals(prefabRoot.TrimEnd('/'), StringComparison.OrdinalIgnoreCase);
                }).ToList();
            }

            Debug.Log($"[Importer] Found {guidsList.Count} prefabs under {prefabRoot}");
            foreach (var g in guidsList)
            {
                string p = AssetDatabase.GUIDToAssetPath(g);
                Debug.Log(" - " + p);
            }
        }

        private void ImportAll()
        {
            if (!AssetDatabase.IsValidFolder(prefabRoot))
            {
                EditorUtility.DisplayDialog("Invalid Prefab Root", $"Folder '{prefabRoot}' does not exist. Create it or pick another folder.", "OK");
                return;
            }

            if (!AssetDatabase.IsValidFolder(outputFolder))
            {
                // try to create output folder
                string parent = Path.GetDirectoryName(outputFolder);
                string newFolderName = Path.GetFileName(outputFolder);
                if (!AssetDatabase.IsValidFolder(parent))
                {
                    EditorUtility.DisplayDialog("Invalid Output Folder", $"Parent folder '{parent}' does not exist inside Assets.", "OK");
                    return;
                }
                AssetDatabase.CreateFolder(parent, newFolderName);
            }

            if (!AssetDatabase.IsValidFolder(iconsFolder))
            {
                // create icons folder
                string parent = Path.GetDirectoryName(iconsFolder);
                string newFolderName = Path.GetFileName(iconsFolder);
                if (string.IsNullOrEmpty(parent) || !AssetDatabase.IsValidFolder(parent))
                {
                    iconsFolder = "Assets/BuildItemIcons";
                    if (!AssetDatabase.IsValidFolder(iconsFolder))
                        AssetDatabase.CreateFolder("Assets", "BuildItemIcons");
                }
                else
                {
                    AssetDatabase.CreateFolder(parent, newFolderName);
                }
            }

            string[] prefabGuids = AssetDatabase.FindAssets("t:Prefab", new[] { prefabRoot });
            List<string> prefabs = new List<string>();

            foreach (var guid in prefabGuids)
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                if (!recurse)
                {
                    string dir = Path.GetDirectoryName(path).Replace('\\', '/');
                    if (!dir.Equals(prefabRoot.TrimEnd('/'), StringComparison.OrdinalIgnoreCase))
                        continue;
                }
                prefabs.Add(path);
            }

            if (prefabs.Count == 0)
            {
                EditorUtility.DisplayDialog("No Prefabs", $"No prefabs found under {prefabRoot}", "OK");
                return;
            }

            int created = 0, updated = 0, skipped = 0;

            try
            {
                for (int i = 0; i < prefabs.Count; i++)
                {
                    string prefabPath = prefabs[i];
                    EditorUtility.DisplayProgressBar("Importing Build Items", $"Processing {Path.GetFileName(prefabPath)} ({i + 1}/{prefabs.Count})", (float)i / prefabs.Count);

                    // incremental: skip unchanged
                    if (incrementalMode)
                    {
                        long mtimeTicks = GetFileWriteTicksUtc(prefabPath);
                        if (importCache.TryGetValue(prefabPath, out long prevTicks) && prevTicks == mtimeTicks)
                        {
                            skipped++;
                            continue;
                        }
                    }

                    GameObject prefabRootObj = PrefabUtility.LoadPrefabContents(prefabPath);
                    if (prefabRootObj == null) { skipped++; continue; }

                    try
                    {
                        BuildItemComponent comp = prefabRootObj.GetComponent<BuildItemComponent>();

                        string displayName = comp != null && !string.IsNullOrEmpty(comp.displayName) ? comp.displayName : prefabRootObj.name;
                        string relPath = GetRelativePath(prefabPath, prefabRoot);
                        string categoryPath = ComputeCategoryPathFromRelativePath(relPath);
                        string key = GeneratePrefabKeyFromPath(relPath, keyPrefix);
                        if (comp != null && !string.IsNullOrEmpty(comp.prefabKey)) key = comp.prefabKey;

                        int w = 1, h = 1;
                        Vector3 localOffset = Vector3.zero;
                        if (comp != null && comp.footprintWidth > 0 && comp.footprintHeight > 0)
                        {
                            w = comp.footprintWidth;
                            h = comp.footprintHeight;
                            localOffset = comp.localOffset;
                        }
                        else if (autoFillFootprint)
                        {
                            Renderer[] rends = prefabRootObj.GetComponentsInChildren<Renderer>();
                            if (rends != null && rends.Length > 0)
                            {
                                Bounds b = rends[0].bounds;
                                foreach (var r in rends) b.Encapsulate(r.bounds);

                                float cellSize = 1f;
                                GridManager gm = FindGridManagerInScene();
                                if (gm != null) cellSize = gm.cellSize;

                                float worldW = b.size.x;
                                float worldH = b.size.z;
                                w = Mathf.Max(1, Mathf.CeilToInt(worldW / cellSize));
                                h = Mathf.Max(1, Mathf.CeilToInt(worldH / cellSize));
                                localOffset = new Vector3(0f, -b.min.y, 0f);
                            }
                        }

                        GridManager.GridLayer layer = defaultLayer;
                        if (comp != null) layer = comp.suggestedLayer;
                        else layer = GuessLayerFromCategoryPath(categoryPath, defaultLayer);

                        string safeName = MakeSafeAssetName(prefabRootObj.name);
                        string assetPath = Path.Combine(outputFolder, safeName + ".asset").Replace('\\', '/');

                        bool exists = AssetDatabase.LoadAssetAtPath<BuildItemData>(assetPath) != null;

                        // prepare icon request parameters
                        string iconFileName = key.Replace('/', '_') + ".png";
                        string iconAssetPath = Path.Combine(iconsFolder, iconFileName).Replace('\\', '/');
                        bool iconExistsOnDisk = File.Exists(Path.Combine(Application.dataPath.Substring(0, Application.dataPath.Length - 6), iconAssetPath));
                        Sprite spriteIcon = null;

                        // if dry run - don't write anything, just report
                        if (dryRun)
                        {
                            Debug.Log($"[Importer DRY] {prefabPath} -> {assetPath} (name={displayName}, key={key}, cat={categoryPath}, footprint={w}x{h})");
                            if (!exists) created++; else updated++;
                        }
                        else
                        {
                            // create or update BuildItemData
                            BuildItemData data = AssetDatabase.LoadAssetAtPath<BuildItemData>(assetPath);
                            if (data == null)
                            {
                                data = ScriptableObject.CreateInstance<BuildItemData>();
                                AssetDatabase.CreateAsset(data, assetPath);
                                created++;
                            }
                            else
                            {
                                updated++;
                            }

                            // write fields (respect overwriteExisting)
                            if (overwriteExisting || data.displayName == null)
                            {
                                data.displayName = displayName;
                                data.prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
                                data.prefabKey = key;
                                data.categoryPath = categoryPath;
                                data.footprintWidth = Mathf.Max(1, w);
                                data.footprintHeight = Mathf.Max(1, h);
                                data.anchor = comp != null ? comp.anchor : Vector2Int.zero;
                                data.localOffset = localOffset;
                                data.layer = layer;
                            }

                            // if icon exists already and we only regenerate missing, load it now
                            if (regenerateIconsOnlyIfMissing && iconExistsOnDisk)
                            {
                                spriteIcon = AssetDatabase.LoadAssetAtPath<Sprite>(iconAssetPath);
                                if (spriteIcon != null)
                                {
                                    data.icon = spriteIcon;
                                    EditorUtility.SetDirty(data);
                                    AssetDatabase.SaveAssets();
                                }
                            }
                            else
                            {
                                // queue icon generation -> this will create PNG, import it, and assign sprite to asset
                                QueueIconRequest(prefabPath, assetPath, iconAssetPath);
                            }
                        }

                        // update cache for incremental mode
                        if (incrementalMode && !dryRun)
                        {
                            long mtimeTicks = GetFileWriteTicksUtc(prefabPath);
                            importCache[prefabPath] = mtimeTicks;
                            // we'll save cache at end
                        }
                    }
                    finally
                    {
                        PrefabUtility.UnloadPrefabContents(prefabRootObj);
                    }
                } // for

                Debug.Log($"[Importer] Done. Created: {created}, Updated: {updated}, Skipped: {skipped}");
                EditorUtility.DisplayDialog("Import Complete", $"Created: {created}\nUpdated: {updated}\nSkipped: {skipped}", "OK");
            }
            finally
            {
                EditorUtility.ClearProgressBar();
                AssetDatabase.Refresh();
                SaveCache();
            }
        }

        #endregion

        #region Icon queue handling

        private void QueueIconRequest(string prefabPath, string buildItemAssetPath, string iconAssetPath)
        {
            // If icon exists on disk and regenerateIconsOnlyIfMissing is true, skip (handled earlier)
            // Add request to pending list and register update handler
            var existing = pendingIconRequests.FirstOrDefault(r => string.Equals(r.prefabPath, prefabPath, StringComparison.OrdinalIgnoreCase));
            if (existing != null) return;

            var req = new IconRequest
            {
                prefabPath = prefabPath,
                assetPath = buildItemAssetPath,
                iconAssetPath = iconAssetPath,
                startTime = EditorApplication.timeSinceStartup,
                timeoutSeconds = 6.0
            };
            pendingIconRequests.Add(req);
            RegisterIconProcessor();
        }

        private void RegisterIconProcessor()
        {
            if (iconProcessorRegistered) return;
            EditorApplication.update += ProcessIconQueue;
            iconProcessorRegistered = true;
        }

        private void UnregisterIconProcessor()
        {
            if (!iconProcessorRegistered) return;
            EditorApplication.update -= ProcessIconQueue;
            iconProcessorRegistered = false;
        }

        private void ProcessIconQueue()
        {
            if (pendingIconRequests.Count == 0)
            {
                UnregisterIconProcessor();
                return;
            }

            // iterate copy to allow removal during loop
            var copy = pendingIconRequests.ToArray();
            foreach (var req in copy)
            {
                // attempt to get preview texture
                GameObject prefabAsset = AssetDatabase.LoadAssetAtPath<GameObject>(req.prefabPath);
                if (prefabAsset == null)
                {
                    pendingIconRequests.Remove(req);
                    continue;
                }

                Texture2D preview = AssetPreview.GetAssetPreview(prefabAsset);
                if (preview == null)
                {
                    // ask unity to generate preview (may be asynchronous)
                    AssetPreview.GetAssetPreview(prefabAsset);
                    // if timed out, fallback to mini thumbnail
                    if (EditorApplication.timeSinceStartup - req.startTime > req.timeoutSeconds)
                    {
                        Texture2D mini = AssetPreview.GetMiniThumbnail(prefabAsset) as Texture2D;
                        if (mini != null)
                        {
                            SavePreviewToIconAndAssign(req, mini);
                        }
                        else
                        {
                            // last resort: remove request
                            pendingIconRequests.Remove(req);
                        }
                    }
                    // else wait (do nothing this frame)
                    continue;
                }
                // preview available: save and assign
                SavePreviewToIconAndAssign(req, preview);
            }
        }

        private void SavePreviewToIconAndAssign(IconRequest req, Texture2D tex)
        {
            try
            {
                // Ensure directory exists
                string fullIconPath = Path.Combine(Application.dataPath.Substring(0, Application.dataPath.Length - 6), req.iconAssetPath);
                string dir = Path.GetDirectoryName(fullIconPath);
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);

                // encode and write PNG (overwrite)
                byte[] png = tex.EncodeToPNG();
                File.WriteAllBytes(fullIconPath, png);

                // import as sprite
                AssetDatabase.ImportAsset(req.iconAssetPath, ImportAssetOptions.ForceSynchronousImport | ImportAssetOptions.ForceUpdate);
                var importer = AssetImporter.GetAtPath(req.iconAssetPath) as TextureImporter;
                if (importer != null)
                {
                    importer.textureType = TextureImporterType.Sprite;
                    importer.spriteImportMode = SpriteImportMode.Single;
                    importer.mipmapEnabled = false;
                    importer.alphaIsTransparency = true;
                    importer.SaveAndReimport();
                }

                // load sprite and assign to BuildItemData
                Sprite sprite = AssetDatabase.LoadAssetAtPath<Sprite>(req.iconAssetPath);
                if (sprite != null)
                {
                    var data = AssetDatabase.LoadAssetAtPath<BuildItemData>(req.assetPath);
                    if (data != null)
                    {
                        data.icon = sprite;
                        EditorUtility.SetDirty(data);
                        AssetDatabase.SaveAssets();
                    }
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[Importer] Failed to save/assign icon for {req.prefabPath}: {e.Message}");
            }
            finally
            {
                // remove request
                pendingIconRequests.Remove(req);
            }
        }

        #endregion

        #region Cache (JSON on disk)

        private string GetCacheFilePath()
        {
            if (string.IsNullOrEmpty(outputFolder))
                return Path.Combine(Application.dataPath, CACHE_FILENAME);
            string projectRoot = Application.dataPath.Substring(0, Application.dataPath.Length - 6);
            string fullOutput = outputFolder.StartsWith("Assets") ? Path.Combine(projectRoot, outputFolder) : outputFolder;
            return Path.Combine(fullOutput, CACHE_FILENAME);
        }

        private void LoadCache()
        {
            importCache.Clear();
            try
            {
                string cachePath = GetCacheFilePath();
                if (File.Exists(cachePath))
                {
                    string json = File.ReadAllText(cachePath);
                    var dto = JsonUtility.FromJson<ImportCacheDto>(json);
                    if (dto != null && dto.entries != null)
                    {
                        foreach (var e in dto.entries)
                        {
                            importCache[e.path] = e.ticks;
                        }
                    }
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[Importer] Failed to load cache: {e.Message}");
            }
        }

        private void SaveCache()
        {
            try
            {
                string cachePath = GetCacheFilePath();
                string dir = Path.GetDirectoryName(cachePath);
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);

                var dto = new ImportCacheDto { entries = importCache.Select(kv => new CacheEntry { path = kv.Key, ticks = kv.Value }).ToArray() };
                string json = JsonUtility.ToJson(dto, true);
                File.WriteAllText(cachePath, json);
                if (cachePath.StartsWith(Application.dataPath))
                    AssetDatabase.Refresh();
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[Importer] Failed to save cache: {e.Message}");
            }
        }

        [Serializable]
        private class ImportCacheDto
        {
            public CacheEntry[] entries;
        }

        [Serializable]
        private class CacheEntry
        {
            public string path;
            public long ticks;
        }

        private static long GetFileWriteTicksUtc(string assetPath)
        {
            try
            {
                string fullPath = Path.Combine(Application.dataPath.Substring(0, Application.dataPath.Length - 6), assetPath);
                if (File.Exists(fullPath))
                {
                    return File.GetLastWriteTimeUtc(fullPath).ToBinary();
                }
            }
            catch { }
            return 0L;
        }

        #endregion

        #region Helpers

        private static string GetRelativePath(string fullPrefabPath, string rootFolder)
        {
            string fp = fullPrefabPath.Replace('\\', '/');
            string root = rootFolder.TrimEnd('/').Replace('\\', '/');
            if (fp.StartsWith(root + "/"))
                return fp.Substring(root.Length + 1);
            if (fp.StartsWith(root))
                return fp.Substring(root.Length);
            return fp;
        }

        private static string ComputeCategoryPathFromRelativePath(string relPath)
        {
            string dir = Path.GetDirectoryName(relPath).Replace('\\', '/');
            if (string.IsNullOrEmpty(dir)) return "Uncategorized";
            return dir;
        }

        private static string GeneratePrefabKeyFromPath(string relPath, string prefix)
        {
            string withoutExt = relPath;
            if (withoutExt.EndsWith(".prefab")) withoutExt = withoutExt.Substring(0, withoutExt.Length - 7);
            string key = withoutExt.Replace('\\', '/').Trim('/');
            if (!string.IsNullOrEmpty(prefix))
            {
                string p = prefix.Trim('/');
                key = p + "/" + key;
            }
            return key;
        }

        private static string MakeSafeAssetName(string name)
        {
            char[] invalid = Path.GetInvalidFileNameChars();
            string safe = new string(name.Where(c => !invalid.Contains(c)).ToArray());
            if (string.IsNullOrEmpty(safe)) safe = "item";
            return safe;
        }

        private static GridManager FindGridManagerInScene()
        {
            if (!Application.isPlaying)
                return UnityEngine.Object.FindObjectOfType<GridManager>();
            return null;
        }

        private static GridManager.GridLayer GuessLayerFromCategoryPath(string categoryPath, GridManager.GridLayer defaultLayer)
        {
            if (string.IsNullOrEmpty(categoryPath)) return defaultLayer;
            string lower = categoryPath.ToLowerInvariant();
            if (lower.Contains("floor") || lower.Contains("ground")) return GridManager.GridLayer.Ground;
            if (lower.Contains("wall") || lower.Contains("structure") || lower.Contains("building")) return GridManager.GridLayer.Structure;
            if (lower.Contains("roof")) return GridManager.GridLayer.Roof;
            return defaultLayer;
        }

        #endregion
    }
}
#endif
