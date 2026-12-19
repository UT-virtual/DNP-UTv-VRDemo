using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace NextGenWorkshop.Editor
{
    /// <summary>
    /// Project-level setup for NextGen Workshop: player settings and build scene order.
    /// Run from the menu, or headless: Unity.exe -batchmode -projectPath Basis -executeMethod NextGenWorkshop.Editor.NextGenWorkshopProjectSetup.RunAll -quit
    /// </summary>
    public static class NextGenWorkshopProjectSetup
    {
        public const string Root = "Assets/NextGenWorkshop";
        public const string MainScenePath = Root + "/Scenes/NextGenWorkshop_Main.unity";
        const string InitScenePath = "Packages/com.basis.framework/Scenes/initialization.unity";

        public const string ProductName = "NextGen Workshop";
        public const string CompanyName = "UT-Virtual";
        public const string AndroidAppId = "com.utvirtual.nextgenworkshop";

        [MenuItem("NextGen Workshop/Setup/Run All")]
        public static void RunAll()
        {
            ApplyPlayerSettings();
            ApplyBuildScenes();
            AssetDatabase.SaveAssets();
            Debug.Log("[NextGenWorkshop] Setup complete.");
        }

        [MenuItem("NextGen Workshop/Setup/Apply Player Settings")]
        public static void ApplyPlayerSettings()
        {
            PlayerSettings.productName = ProductName;
            PlayerSettings.companyName = CompanyName;
            PlayerSettings.SetApplicationIdentifier(UnityEditor.Build.NamedBuildTarget.Android, AndroidAppId);
            DemoBuildVersionPolicy.Apply();
        }

        [MenuItem("NextGen Workshop/Setup/Apply Build Scenes")]
        public static void ApplyBuildScenes()
        {
            // The demo scene boots directly as the world (it carries its own BasisScene).
            // initialization stays in the list but disabled so it can be switched back for debugging.
            var scenes = new List<EditorBuildSettingsScene>
            {
                new EditorBuildSettingsScene(MainScenePath, true),
            };
            foreach (EditorBuildSettingsScene existing in EditorBuildSettings.scenes)
            {
                if (existing.path == MainScenePath)
                {
                    continue;
                }
                scenes.Add(new EditorBuildSettingsScene(existing.path, existing.path != InitScenePath && existing.enabled));
            }
            EditorBuildSettings.scenes = scenes.ToArray();
        }
    }
}
