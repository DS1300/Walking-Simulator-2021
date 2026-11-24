using System;
using UnityEditor;
using UnityEditor.Rendering;
using UnityEditor.Rendering.Universal;
using UnityEngine;

// Embedded model materials must be converted during import so fresh copies render correctly.
public class StudentModelMaterials : AssetPostprocessor
{
    const string ModelFolder = "Assets/Prefabs/3D StudentsAssets/";

    public override uint GetVersion() { return 1; }

    void OnPostprocessMaterial(Material material)
    {
        if (!assetPath.StartsWith(ModelFolder, StringComparison.OrdinalIgnoreCase))
            return;

        if (material.shader == null)
            return;

        string shaderName = material.shader.name;
        if (shaderName == "Standard" || shaderName == "Standard (Specular setup)")
            new StandardUpgrader(shaderName).Upgrade(material, MaterialUpgrader.UpgradeFlags.None);
    }

    [MenuItem("Tools/Materials/Reimport Student Models")]
    public static void ReimportModels()
    {
        int models = 0;
        int converted = 0;
        int unsupported = 0;
        foreach (string guid in AssetDatabase.FindAssets("t:Model", new[] { ModelFolder.TrimEnd('/') }))
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate |
                ImportAssetOptions.ForceSynchronousImport);
            models++;
            foreach (UnityEngine.Object asset in AssetDatabase.LoadAllAssetsAtPath(path))
            {
                Material material = asset as Material;
                if (material == null) continue;
                if (material.shader != null && material.shader.name == "Universal Render Pipeline/Lit")
                    converted++;
                else
                {
                    unsupported++;
                    Debug.LogWarning("Check model material: " + path + " / " + material.name +
                        " / " + (material.shader != null ? material.shader.name : "Missing"));
                }
            }
        }
        Debug.Log("Student model import complete. Models: " + models +
            ", URP materials: " + converted + ", materials to review: " + unsupported);
    }
}