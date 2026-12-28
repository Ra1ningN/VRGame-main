using UnityEditor;
using UnityEngine;

[InitializeOnLoad]
public static class XRControllerPrefabSetup
{
    private const string LeftInteractorPath = "Assets/Samples/XR Interaction Toolkit/3.4.0/Starter Assets/Prefabs/Interactors/Left_NearFarInteractor.prefab";
    private const string RightInteractorPath = "Assets/Samples/XR Interaction Toolkit/3.4.0/Starter Assets/Prefabs/Interactors/Right_NearFarInteractor.prefab";

    private static readonly string[] PlayerPrefabPaths =
    {
        "Assets/LowPolyFPS2/Prefabs/Player/Player.prefab",
        "Assets/LowPolyFPS2/Prefabs/Player/PlayerWait.prefab",
    };

    static XRControllerPrefabSetup()
    {
        EditorApplication.delayCall += UpgradePlayerPrefabsSilently;
    }

    [MenuItem("Tools/Yedao War/Repair XR Controller Prefabs")]
    public static void UpgradePlayerPrefabs()
    {
        int changedCount = UpgradeAll();
        Debug.Log(changedCount > 0
            ? $"XR controller support added to {changedCount} player prefab(s)."
            : "XR controller prefabs are already configured.");
    }

    static void UpgradePlayerPrefabsSilently()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling)
            return;

        UpgradeAll();
    }

    static int UpgradeAll()
    {
        GameObject leftInteractor = AssetDatabase.LoadAssetAtPath<GameObject>(LeftInteractorPath);
        GameObject rightInteractor = AssetDatabase.LoadAssetAtPath<GameObject>(RightInteractorPath);
        if (leftInteractor == null || rightInteractor == null)
        {
            Debug.LogWarning("XR controller setup skipped because the XRI Starter Assets interactor prefabs are missing.");
            return 0;
        }

        int changedCount = 0;
        foreach (string prefabPath in PlayerPrefabPaths)
        {
            GameObject root = PrefabUtility.LoadPrefabContents(prefabPath);
            if (root == null)
                continue;

            try
            {
                bool changed = false;
                XRControllerRuntimeSupport support = root.GetComponent<XRControllerRuntimeSupport>();
                if (support == null)
                {
                    support = root.AddComponent<XRControllerRuntimeSupport>();
                    changed = true;
                }

                if (support.leftUiInteractorPrefab != leftInteractor)
                {
                    support.leftUiInteractorPrefab = leftInteractor;
                    changed = true;
                }

                if (support.rightUiInteractorPrefab != rightInteractor)
                {
                    support.rightUiInteractorPrefab = rightInteractor;
                    changed = true;
                }

                if (!changed)
                    continue;

                PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
                changedCount++;
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }

        if (changedCount > 0)
            AssetDatabase.SaveAssets();

        return changedCount;
    }
}
