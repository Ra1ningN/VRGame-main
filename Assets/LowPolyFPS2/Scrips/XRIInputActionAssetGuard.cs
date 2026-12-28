using System.Text;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.XR;
using UnityEngine.XR.Interaction.Toolkit.Inputs;

public static class XRIInputActionAssetGuard
{
    public static void EnableLocalXriActions(GameObject root, InputActionAsset extraAsset = null)
    {
        if (root == null)
            return;

        if (extraAsset != null)
            extraAsset.Enable();

        foreach (InputActionManager manager in root.GetComponentsInChildren<InputActionManager>(true))
        {
            if (manager == null)
                continue;

            if (!manager.enabled)
                manager.enabled = true;

            if (manager.actionAssets != null)
            {
                foreach (InputActionAsset asset in manager.actionAssets)
                    EnableAsset(asset);
            }

            manager.EnableInput();
        }

        foreach (TrackedPoseDriver driver in root.GetComponentsInChildren<TrackedPoseDriver>(true))
        {
            if (driver == null)
                continue;

            EnableActionAsset(driver.positionInput.action);
            EnableActionAsset(driver.rotationInput.action);
            EnableActionAsset(driver.trackingStateInput.action);
        }
    }

    public static void DetachSharedActionManagers(GameObject root, string reason, Object context = null)
    {
        if (root == null)
            return;

        foreach (InputActionManager manager in root.GetComponentsInChildren<InputActionManager>(true))
        {
            if (manager == null || manager.actionAssets == null || manager.actionAssets.Count == 0)
                continue;

            string assetSummary = DescribeActionAssets(manager);
            foreach (InputActionAsset asset in manager.actionAssets)
                EnableAsset(asset);

            manager.actionAssets.Clear();

            Debug.Log(
                $"[XRIInputGuard] Detached shared InputActionAsset ownership from '{GetHierarchyPath(manager.transform)}' " +
                $"reason={reason} assets='{assetSummary}'. The assets stay enabled, but this network object can no longer disable XRI pose maps.",
                context != null ? context : manager);
        }
    }

    public static string DescribePoseDrivers(GameObject root)
    {
        if (root == null)
            return "root=null";

        StringBuilder builder = new StringBuilder();
        foreach (TrackedPoseDriver driver in root.GetComponentsInChildren<TrackedPoseDriver>(true))
        {
            if (driver == null)
                continue;

            if (builder.Length > 0)
                builder.Append(" | ");

            builder.Append(GetHierarchyPath(driver.transform));
            builder.Append(driver.enabled ? " driver=on " : " driver=off ");
            builder.Append("pos=");
            builder.Append(DescribeAction(driver.positionInput.action));
            builder.Append(" rot=");
            builder.Append(DescribeAction(driver.rotationInput.action));
            builder.Append(" state=");
            builder.Append(DescribeAction(driver.trackingStateInput.action));
        }

        return builder.Length > 0 ? builder.ToString() : "none";
    }

    public static string DescribeManagers(GameObject root)
    {
        if (root == null)
            return "root=null";

        StringBuilder builder = new StringBuilder();
        foreach (InputActionManager manager in root.GetComponentsInChildren<InputActionManager>(true))
        {
            if (manager == null)
                continue;

            if (builder.Length > 0)
                builder.Append(" | ");

            builder.Append(GetHierarchyPath(manager.transform));
            builder.Append(manager.enabled ? "=on assets=" : "=off assets=");
            builder.Append(DescribeActionAssets(manager));
        }

        return builder.Length > 0 ? builder.ToString() : "none";
    }

    static void EnableActionAsset(InputAction action)
    {
        if (action == null)
            return;

        InputActionAsset asset = action.actionMap != null ? action.actionMap.asset : null;
        if (asset != null)
            EnableAsset(asset);
        else
            action.Enable();
    }

    static void EnableAsset(InputActionAsset asset)
    {
        if (asset != null)
            asset.Enable();
    }

    static string DescribeAction(InputAction action)
    {
        if (action == null)
            return "null";

        string assetName = action.actionMap != null && action.actionMap.asset != null
            ? action.actionMap.asset.name
            : "inline";
        string mapName = action.actionMap != null ? action.actionMap.name : "no-map";
        bool mapEnabled = action.actionMap != null && action.actionMap.enabled;

        return $"{assetName}/{mapName}/{action.name}(map={(mapEnabled ? "on" : "off")}, action={(action.enabled ? "on" : "off")}, controls={action.controls.Count})";
    }

    static string DescribeActionAssets(InputActionManager manager)
    {
        if (manager == null || manager.actionAssets == null || manager.actionAssets.Count == 0)
            return "none";

        StringBuilder builder = new StringBuilder();
        foreach (InputActionAsset asset in manager.actionAssets)
        {
            if (builder.Length > 0)
                builder.Append(", ");

            builder.Append(DescribeActionAsset(asset));
        }

        return builder.ToString();
    }

    static string DescribeActionAsset(InputActionAsset asset)
    {
        if (asset == null)
            return "null";

        StringBuilder builder = new StringBuilder(asset.name);
        builder.Append("[");
        bool first = true;
        foreach (InputActionMap map in asset.actionMaps)
        {
            if (!first)
                builder.Append(",");

            builder.Append(map.name);
            builder.Append("=");
            builder.Append(map.enabled ? "on" : "off");
            first = false;
        }

        builder.Append("]");
        return builder.ToString();
    }

    static string GetHierarchyPath(Transform target)
    {
        if (target == null)
            return "<null>";

        StringBuilder path = new StringBuilder(target.name);
        Transform current = target.parent;
        while (current != null)
        {
            path.Insert(0, current.name + "/");
            current = current.parent;
        }

        return path.ToString();
    }
}
