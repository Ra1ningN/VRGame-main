using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

public static class MaterialStandardConverter
{
    private const string MenuRoot = "Tools/LowPolyFPS2/Materials/";

    [MenuItem(MenuRoot + "Convert Selected To Standard")]
    public static void ConvertSelectedToStandard()
    {
        HashSet<string> materialPaths = new HashSet<string>();
        HashSet<Material> sceneMaterials = new HashSet<Material>();

        foreach (Object selected in Selection.objects)
        {
            string path = AssetDatabase.GetAssetPath(selected);
            if (selected is GameObject selectedObject)
                CollectRendererMaterials(selectedObject, sceneMaterials);

            if (string.IsNullOrEmpty(path) || !path.StartsWith("Assets"))
                continue;

            if (Directory.Exists(path))
            {
                foreach (string guid in AssetDatabase.FindAssets("t:Material", new[] { path }))
                    materialPaths.Add(AssetDatabase.GUIDToAssetPath(guid));
            }
            else if (selected is Material)
            {
                materialPaths.Add(path);
            }
        }

        int converted = ConvertPaths(materialPaths);
        converted += ConvertMaterials(sceneMaterials);
        SaveChanges(converted, "selected materials and renderers");
    }

    [MenuItem(MenuRoot + "Convert Selected To Standard", true)]
    public static bool ValidateConvertSelectedToStandard()
    {
        return Selection.objects != null && Selection.objects.Length > 0;
    }

    [MenuItem(MenuRoot + "Convert All Assets Materials To Standard")]
    public static void ConvertAllAssetsMaterialsToStandard()
    {
        if (!EditorUtility.DisplayDialog(
                "Convert Materials",
                "Convert every Material under Assets to the built-in Standard shader?",
                "Convert",
                "Cancel"))
        {
            return;
        }

        HashSet<string> materialPaths = new HashSet<string>();
        foreach (string guid in AssetDatabase.FindAssets("t:Material", new[] { "Assets" }))
            materialPaths.Add(AssetDatabase.GUIDToAssetPath(guid));

        int converted = ConvertPaths(materialPaths);
        SaveChanges(converted, "all Assets materials");
    }

    [MenuItem(MenuRoot + "Convert Active Scene Renderers To Standard")]
    public static void ConvertActiveSceneRenderersToStandard()
    {
        if (!EditorUtility.DisplayDialog(
                "Convert Scene Materials",
                "Convert every Renderer material in the active scene to the built-in Standard shader?",
                "Convert",
                "Cancel"))
        {
            return;
        }

        Scene activeScene = SceneManager.GetActiveScene();
        HashSet<Material> materials = new HashSet<Material>();
        foreach (GameObject root in activeScene.GetRootGameObjects())
            CollectRendererMaterials(root, materials);

        int converted = ConvertMaterials(materials);
        if (converted > 0)
            EditorSceneManager.MarkSceneDirty(activeScene);

        SaveChanges(converted, "active scene renderer materials");
    }

    [MenuItem(MenuRoot + "Convert Open Scenes And Assets To Standard")]
    public static void ConvertOpenScenesAndAssetsToStandard()
    {
        if (!EditorUtility.DisplayDialog(
                "Convert Materials",
                "Convert every Material under Assets and every Renderer material in open scenes to Standard?",
                "Convert",
                "Cancel"))
        {
            return;
        }

        HashSet<string> materialPaths = new HashSet<string>();
        foreach (string guid in AssetDatabase.FindAssets("t:Material", new[] { "Assets" }))
            materialPaths.Add(AssetDatabase.GUIDToAssetPath(guid));

        HashSet<Material> sceneMaterials = new HashSet<Material>();
        for (int i = 0; i < SceneManager.sceneCount; i++)
        {
            Scene scene = SceneManager.GetSceneAt(i);
            if (!scene.isLoaded)
                continue;

            foreach (GameObject root in scene.GetRootGameObjects())
                CollectRendererMaterials(root, sceneMaterials);
        }

        int converted = ConvertPaths(materialPaths);
        converted += ConvertMaterials(sceneMaterials);

        for (int i = 0; i < SceneManager.sceneCount; i++)
        {
            Scene scene = SceneManager.GetSceneAt(i);
            if (scene.isLoaded)
                EditorSceneManager.MarkSceneDirty(scene);
        }

        SaveChanges(converted, "open scenes and Assets materials");
    }

    static int ConvertPaths(HashSet<string> materialPaths)
    {
        Shader standard = Shader.Find("Standard");
        if (standard == null)
        {
            Debug.LogError("Could not find the built-in Standard shader.");
            return 0;
        }

        int converted = 0;
        foreach (string path in materialPaths)
        {
            Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (material == null)
                continue;

            if (ConvertMaterial(material, standard))
            {
                EditorUtility.SetDirty(material);
                converted++;
            }
        }

        return converted;
    }

    static int ConvertMaterials(HashSet<Material> materials)
    {
        Shader standard = Shader.Find("Standard");
        if (standard == null)
        {
            Debug.LogError("Could not find the built-in Standard shader.");
            return 0;
        }

        int converted = 0;
        foreach (Material material in materials)
        {
            if (material == null)
                continue;

            if (ConvertMaterial(material, standard))
            {
                EditorUtility.SetDirty(material);
                converted++;
            }
        }

        return converted;
    }

    static void SaveChanges(int converted, string label)
    {
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        Debug.Log($"Converted {converted} {label} to Standard shader.");
    }

    static void CollectRendererMaterials(GameObject root, HashSet<Material> materials)
    {
        foreach (Renderer renderer in root.GetComponentsInChildren<Renderer>(true))
        {
            foreach (Material material in renderer.sharedMaterials)
            {
                if (material != null)
                    materials.Add(material);
            }
        }
    }

    static bool ConvertMaterial(Material material, Shader standard)
    {
        if (IsMaterialVariant(material))
        {
            Material parent = GetMaterialVariantParent(material);
            if (parent != null && parent != material)
            {
                bool convertedParent = ConvertMaterial(parent, standard);
                if (convertedParent)
                    EditorUtility.SetDirty(parent);

                return convertedParent;
            }

            Debug.LogWarning($"Skipped Material Variant without a parent: {material.name}");
            return false;
        }

        Texture mainTexture = GetTexture(material, "_BaseMap", "_MainTex", "_BaseColorMap", "_Albedo");
        Color baseColor = GetColor(material, Color.white, "_BaseColor", "_Color");
        Texture normalTexture = GetTexture(material, "_BumpMap", "_NormalMap");
        Texture metallicTexture = GetTexture(material, "_MetallicGlossMap", "_MetallicMap");
        float metallic = GetFloat(material, 0f, "_Metallic");
        float smoothness = GetFloat(material, 0.5f, "_Smoothness", "_Glossiness");
        Color emissionColor = GetColor(material, Color.black, "_EmissionColor");
        Texture emissionTexture = GetTexture(material, "_EmissionMap");

        material.shader = standard;

        if (material.HasProperty("_Color"))
            material.SetColor("_Color", baseColor);
        if (mainTexture != null && material.HasProperty("_MainTex"))
            material.SetTexture("_MainTex", mainTexture);

        if (normalTexture != null && material.HasProperty("_BumpMap"))
        {
            material.SetTexture("_BumpMap", normalTexture);
            material.EnableKeyword("_NORMALMAP");
        }

        if (metallicTexture != null && material.HasProperty("_MetallicGlossMap"))
        {
            material.SetTexture("_MetallicGlossMap", metallicTexture);
            material.EnableKeyword("_METALLICGLOSSMAP");
        }

        if (material.HasProperty("_Metallic"))
            material.SetFloat("_Metallic", metallic);
        if (material.HasProperty("_Glossiness"))
            material.SetFloat("_Glossiness", smoothness);

        if ((emissionTexture != null || emissionColor.maxColorComponent > 0.001f) && material.HasProperty("_EmissionColor"))
        {
            material.SetColor("_EmissionColor", emissionColor);
            if (emissionTexture != null && material.HasProperty("_EmissionMap"))
                material.SetTexture("_EmissionMap", emissionTexture);
            material.EnableKeyword("_EMISSION");
        }

        return true;
    }

    static bool IsMaterialVariant(Material material)
    {
        System.Reflection.PropertyInfo property = typeof(Material).GetProperty("isVariant");
        if (property == null || property.PropertyType != typeof(bool))
            return false;

        return (bool)property.GetValue(material);
    }

    static Material GetMaterialVariantParent(Material material)
    {
        System.Reflection.PropertyInfo property = typeof(Material).GetProperty("parent");
        if (property == null)
            return null;

        return property.GetValue(material) as Material;
    }

    static Texture GetTexture(Material material, params string[] propertyNames)
    {
        foreach (string propertyName in propertyNames)
        {
            if (material.HasProperty(propertyName))
                return material.GetTexture(propertyName);
        }

        return null;
    }

    static Color GetColor(Material material, Color fallback, params string[] propertyNames)
    {
        foreach (string propertyName in propertyNames)
        {
            if (material.HasProperty(propertyName))
                return material.GetColor(propertyName);
        }

        return fallback;
    }

    static float GetFloat(Material material, float fallback, params string[] propertyNames)
    {
        foreach (string propertyName in propertyNames)
        {
            if (material.HasProperty(propertyName))
                return material.GetFloat(propertyName);
        }

        return fallback;
    }
}
