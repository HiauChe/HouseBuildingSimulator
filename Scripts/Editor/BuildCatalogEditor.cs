#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;

namespace HouseBuildingSimulator
{
    [CustomEditor(typeof(BuildCatalog))]
    public class BuildCatalogEditor : Editor
    {
        public override void OnInspectorGUI()
        {
            DrawDefaultInspector();

            BuildCatalog catalog = (BuildCatalog)target;

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Catalog Tools", EditorStyles.boldLabel);

            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button("Refresh From Folders"))
            {
                catalog.RefreshFromFolders(catalog.editorAutoAddNew, true);
            }
            if (GUILayout.Button("Remove Missing Entries"))
            {
                catalog.RefreshFromFolders(false, true); // don't add, only remove missing
            }
            EditorGUILayout.EndHorizontal();

            if (GUILayout.Button("Open Importer Window"))
            {
                // Open the importer window we made earlier (if present)
                var w = EditorWindow.GetWindow(System.Type.GetType("HouseBuildingSimulator.BuildItemImporterWindow, Assembly-CSharp-Editor"));
                if (w != null) w.Show();
                else
                {
                    // fallback: try menu
                    EditorApplication.ExecuteMenuItem("Window/HouseBuilding/Build Item Importer");
                }
            }

            if (GUI.changed)
            {
                EditorUtility.SetDirty(catalog);
            }
        }
    }
}
#endif
