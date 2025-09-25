#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;
using System.Linq;

namespace HouseBuildingSimulator
{
    [CustomEditor(typeof(BuildItemData))]
    public class BuildItemDataEditor : Editor
    {
        SerializedProperty displayNameProp;
        SerializedProperty descriptionProp;
        SerializedProperty iconProp;
        SerializedProperty categoryProp;
        SerializedProperty tagsProp;
        SerializedProperty authorProp;
        SerializedProperty prefabProp;
        SerializedProperty prefabKeyProp;
        SerializedProperty footprintWidthProp;
        SerializedProperty footprintHeightProp;
        SerializedProperty anchorProp;
        SerializedProperty layerProp;
        SerializedProperty localOffsetProp;
        SerializedProperty costProp;
        SerializedProperty hiddenProp;

        void OnEnable()
        {
            displayNameProp = serializedObject.FindProperty("displayName");
            descriptionProp = serializedObject.FindProperty("description");
            iconProp = serializedObject.FindProperty("icon");
            categoryProp = serializedObject.FindProperty("categoryPath");
            tagsProp = serializedObject.FindProperty("tags");
            authorProp = serializedObject.FindProperty("author");
            prefabProp = serializedObject.FindProperty("prefab");
            prefabKeyProp = serializedObject.FindProperty("prefabKey");
            footprintWidthProp = serializedObject.FindProperty("footprintWidth");
            footprintHeightProp = serializedObject.FindProperty("footprintHeight");
            anchorProp = serializedObject.FindProperty("anchor");
            layerProp = serializedObject.FindProperty("layer");
            localOffsetProp = serializedObject.FindProperty("localOffset");
            costProp = serializedObject.FindProperty("cost");
            hiddenProp = serializedObject.FindProperty("hidden");
        }

        public override void OnInspectorGUI()
        {
            serializedObject.Update();

            BuildItemData item = (BuildItemData)target;

            EditorGUILayout.BeginHorizontal(GUILayout.Height(72));
            // Icon preview
            Rect iconRect = GUILayoutUtility.GetRect(72, 72, GUILayout.ExpandWidth(false));
            if (item.icon != null && item.icon.texture != null)
                EditorGUI.DrawPreviewTexture(iconRect, item.icon.texture);
            else
                EditorGUI.HelpBox(iconRect, "No Icon", MessageType.None);
            EditorGUILayout.BeginVertical();
            // Display name bigger
            EditorGUILayout.PropertyField(displayNameProp, new GUIContent("Name"));
            EditorGUILayout.PropertyField(categoryProp, new GUIContent("Category Path"));
            EditorGUILayout.EndVertical();
            EditorGUILayout.EndHorizontal();

            // Prefab and key row
            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.PropertyField(prefabProp, new GUIContent("Prefab"));
            if (GUILayout.Button("Generate Key", GUILayout.Width(110)))
            {
                GeneratePrefabKey(item);
            }
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.PropertyField(prefabKeyProp, new GUIContent("Prefab Key"));

            // Description
            EditorGUILayout.PropertyField(descriptionProp, new GUIContent("Description"));

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Placement", EditorStyles.boldLabel);
            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.PropertyField(footprintWidthProp, new GUIContent("Width"));
            EditorGUILayout.PropertyField(footprintHeightProp, new GUIContent("Height"));
            EditorGUILayout.EndHorizontal();
            EditorGUILayout.PropertyField(anchorProp, new GUIContent("Anchor"));
            EditorGUILayout.PropertyField(layerProp, new GUIContent("Layer"));
            EditorGUILayout.PropertyField(localOffsetProp, new GUIContent("Local Offset"));

            // Utilities
            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button("Auto-fill footprint from prefab"))
            {
                AutoFillFootprintFromPrefab(item);
            }
            if (GUILayout.Button("Center prefab pivot"))
            {
                CenterPrefabPivot(item);
            }
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.Space();
            EditorGUILayout.PropertyField(iconProp, new GUIContent("Icon"));
            EditorGUILayout.PropertyField(tagsProp, true);
            EditorGUILayout.PropertyField(authorProp);
            EditorGUILayout.PropertyField(costProp);
            EditorGUILayout.PropertyField(hiddenProp);

            // Validation & helpful hints
            ValidateAndShowHints(item);

            serializedObject.ApplyModifiedProperties();
        }

        private void GeneratePrefabKey(BuildItemData item)
        {
            if (item == null) return;
            if (!string.IsNullOrEmpty(item.prefabKey)) return;
            string baseName = item.displayName;
            if (string.IsNullOrEmpty(baseName) && item.prefab != null) baseName = item.prefab.name;
            if (string.IsNullOrEmpty(baseName)) baseName = "item";
            string key = baseName.ToLowerInvariant().Replace(" ", "_");
            item.prefabKey = key;
            EditorUtility.SetDirty(item);
        }

        private void AutoFillFootprintFromPrefab(BuildItemData item)
        {
            if (item == null || item.prefab == null)
            {
                EditorUtility.DisplayDialog("Auto-fill footprint", "Assign a prefab first.", "OK");
                return;
            }

            string path = UnityEditor.AssetDatabase.GetAssetPath(item.prefab);
            if (string.IsNullOrEmpty(path))
            {
                EditorUtility.DisplayDialog("Auto-fill footprint", "Cannot find prefab asset path.", "OK");
                return;
            }

            GameObject tmp = UnityEditor.PrefabUtility.LoadPrefabContents(path);
            try
            {
                Renderer[] rends = tmp.GetComponentsInChildren<Renderer>();
                if (rends == null || rends.Length == 0)
                {
                    EditorUtility.DisplayDialog("Auto-fill footprint", "Prefab has no Renderer components.", "OK");
                    return;
                }
                Bounds b = rends[0].bounds;
                foreach (var r in rends) b.Encapsulate(r.bounds);

                // find grid cellSize (try to find GridManager in scene, fallback to 1)
                float cellSize = 1f;
                var gm = UnityEngine.Object.FindObjectOfType<GridManager>();
                if (gm != null) cellSize = gm.cellSize;

                float worldW = b.size.x;
                float worldH = b.size.z;

                int w = Mathf.Max(1, Mathf.CeilToInt(worldW / cellSize));
                int h = Mathf.Max(1, Mathf.CeilToInt(worldH / cellSize));

                item.footprintWidth = w;
                item.footprintHeight = h;

                // optionally set localOffset y so object sits on grid origin (approx)
                item.localOffset = new Vector3(item.localOffset.x, -b.min.y + item.localOffset.y, item.localOffset.z);

                EditorUtility.SetDirty(item);
                UnityEditor.PrefabUtility.SaveAsPrefabAsset(tmp, path);
            }
            finally
            {
                UnityEditor.PrefabUtility.UnloadPrefabContents(tmp);
            }
        }

        private void CenterPrefabPivot(BuildItemData item)
        {
            // This button is only a hint: changing prefab pivot is not trivial.
            EditorUtility.DisplayDialog("Center prefab pivot", "Re-centering prefab pivot requires editing prefab in modeler or using an editor tool. This button is a placeholder.", "OK");
        }

        private void ValidateAndShowHints(BuildItemData item)
        {
            if (string.IsNullOrEmpty(item.displayName))
                EditorGUILayout.HelpBox("Display name is empty. Fill it so UI shows a friendly name.", MessageType.Warning);

            if (item.prefab == null)
                EditorGUILayout.HelpBox("Prefab not assigned. You won't be able to place this item at runtime.", MessageType.Error);

            if (string.IsNullOrEmpty(item.prefabKey))
                EditorGUILayout.HelpBox("Prefab Key is empty. It's recommended to have a stable key for saving and mod support. Use 'Generate Key' button.", MessageType.Info);
        }
    }
}
#endif
