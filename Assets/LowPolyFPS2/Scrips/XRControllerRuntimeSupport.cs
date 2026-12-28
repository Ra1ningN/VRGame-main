using System.Collections;
using System.Text;
using Mirror;
using UnityEngine;
using UnityEngine.InputSystem.XR;
using UnityEngine.XR;
using UnityEngine.XR.Interaction.Toolkit.Inputs;
using Unity.XR.CoreUtils;

public sealed class XRControllerRuntimeSupport : MonoBehaviour
{
    [Header("Startup rig")]
    public bool configureOnStart;
    public bool manageHandVisibility;
    public bool hideWhenOwnerCameraDisabled;
    public Transform leftHandOverride;
    public Transform rightHandOverride;
    public UnityEngine.InputSystem.InputActionAsset uiInputActions;

    [Header("Official XRI UI interactors")]
    public GameObject leftUiInteractorPrefab;
    public GameObject rightUiInteractorPrefab;

    private Transform leftHand;
    private Transform rightHand;
    private GameObject leftUiInteractor;
    private GameObject rightUiInteractor;
    private Coroutine diagnosticRoutine;
    private bool configuredLocal;
    private XROrigin xrOrigin;

    void Awake()
    {
        if (configureOnStart)
            ConfigureForLocalPlayer();
    }

    public void ConfigureForLocalPlayer()
    {
        configuredLocal = true;
        enabled = true;
        ConfigureHeadsetCameras();
        CacheHands();
        SetLocalHandInputEnabled(true);
        XRIInputActionAssetGuard.EnableLocalXriActions(gameObject, uiInputActions);
        SetTrackingEnabled(true);
        EnsureUiInteractors();

        if (diagnosticRoutine == null)
            diagnosticRoutine = StartCoroutine(LogControllerStatusAfterInitialization());

        LogConfigurationState("ConfigureForLocalPlayer");
    }

    public void ConfigureForRemotePlayer()
    {
        NetworkIdentity identity = GetComponentInParent<NetworkIdentity>();
        if (identity != null &&
            NetworkClient.active &&
            (identity.isLocalPlayer || identity.isOwned || NetworkClient.localPlayer == identity))
        {
            Debug.LogWarning(
                $"XRControllerRuntimeSupport refused ConfigureForRemotePlayer on local player '{GetHierarchyPath(transform)}' " +
                $"frame={Time.frameCount} netId={identity.netId} isLocalPlayer={identity.isLocalPlayer} isOwned={identity.isOwned}.",
                this);
            LogConfigurationState("ConfigureForRemotePlayer refused local");
            return;
        }

        configuredLocal = false;
        CacheHands();
        XRIInputActionAssetGuard.DetachSharedActionManagers(
            gameObject,
            "XRControllerRuntimeSupport.ConfigureForRemotePlayer",
            this);
        SetTrackingEnabled(false);
        SetInteractorState(false);
        SetLocalHandInputEnabled(false);
        enabled = false;
        LogConfigurationState("ConfigureForRemotePlayer");
    }

    void LateUpdate()
    {
        if (!configuredLocal)
            return;

        bool ownerCameraEnabled = true;
        if (hideWhenOwnerCameraDisabled)
        {
            Camera ownerCamera = GetComponentInChildren<Camera>(true);
            ownerCameraEnabled = ownerCamera == null || ownerCamera.enabled;
        }

        UpdateTrackedHandPose(leftHand, XRNode.LeftHand);
        UpdateTrackedHandPose(rightHand, XRNode.RightHand);
        SetInteractorState(ownerCameraEnabled);

        if (manageHandVisibility)
            SetHandVisualState(ownerCameraEnabled);
    }

    void ConfigureHeadsetCameras()
    {
        foreach (Camera playerCamera in GetComponentsInChildren<Camera>(true))
        {
            if (playerCamera != null)
                VRPerformanceBootstrap.ConfigureXrCamera(playerCamera);
        }
    }

    void CacheHands()
    {
        xrOrigin = GetComponent<XROrigin>();
        leftHand = ResolveTrackingRoot(leftHandOverride != null
            ? leftHandOverride
            : FindTrackingRoot("Left Hand", "LeftPreviewHand"));
        rightHand = ResolveTrackingRoot(rightHandOverride != null
            ? rightHandOverride
            : FindTrackingRoot("Right Hand", "RightPreviewHand"));
    }

    Transform FindTrackingRoot(string trackedHandName, string previewHandName)
    {
        Transform[] candidates = GetComponentsInChildren<Transform>(true);
        foreach (Transform candidate in candidates)
            if (candidate != null && candidate.name == trackedHandName &&
                candidate.GetComponent<TrackedPoseDriver>() != null)
                return candidate;

        foreach (Transform candidate in candidates)
            if (candidate != null && candidate.name == trackedHandName)
                return candidate;

        foreach (Transform candidate in candidates)
            if (candidate != null && candidate.name == previewHandName)
                return candidate;

        return null;
    }

    Transform ResolveTrackingRoot(Transform candidate)
    {
        for (Transform current = candidate; current != null; current = current.parent)
        {
            if (current.GetComponent<TrackedPoseDriver>() != null)
                return current;

            if (current == transform)
                break;
        }

        return candidate;
    }

    void UpdateTrackedHandPose(Transform hand, XRNode node)
    {
        if (hand == null || HasEnabledTrackedPoseDriverInParentChain(hand))
            return;

        InputDevice device = InputDevices.GetDeviceAtXRNode(node);
        if (!device.isValid)
            return;

        bool hasPosition = device.TryGetFeatureValue(CommonUsages.devicePosition, out Vector3 position);
        bool hasRotation = device.TryGetFeatureValue(CommonUsages.deviceRotation, out Quaternion rotation);
        if (!hasPosition && !hasRotation)
            return;

        Transform trackingSpace = xrOrigin != null && xrOrigin.CameraFloorOffsetObject != null
            ? xrOrigin.CameraFloorOffsetObject.transform
            : hand.parent;

        if (trackingSpace == null)
        {
            if (hasPosition)
                hand.localPosition = position;
            if (hasRotation)
                hand.localRotation = rotation;
            return;
        }

        Vector3 worldPosition = hasPosition ? trackingSpace.TransformPoint(position) : hand.position;
        Quaternion worldRotation = hasRotation ? trackingSpace.rotation * rotation : hand.rotation;
        hand.SetPositionAndRotation(worldPosition, worldRotation);
    }

    static bool HasEnabledTrackedPoseDriverInParentChain(Transform hand)
    {
        for (Transform current = hand; current != null; current = current.parent)
        {
            foreach (TrackedPoseDriver driver in current.GetComponents<TrackedPoseDriver>())
            {
                if (driver != null && driver.enabled)
                    return true;
            }
        }

        return false;
    }

    void EnsureUiInteractors()
    {
        leftUiInteractor = EnsureUiInteractor(leftHand, leftUiInteractorPrefab, "Left_NearFarInteractor");
        rightUiInteractor = EnsureUiInteractor(rightHand, rightUiInteractorPrefab, "Right_NearFarInteractor");
        SetInteractorState(true);
    }

    static GameObject EnsureUiInteractor(Transform hand, GameObject prefab, string instanceName)
    {
        if (hand == null)
            return null;

        Transform existing = hand.Find(instanceName);
        if (existing != null)
            return existing.gameObject;

        if (prefab == null)
            return null;

        GameObject instance = Instantiate(prefab, hand);
        instance.name = instanceName;
        instance.transform.localPosition = Vector3.zero;
        instance.transform.localRotation = Quaternion.identity;
        instance.transform.localScale = Vector3.one;
        return instance;
    }

    void SetTrackingEnabled(bool enabledState)
    {
        if (enabledState)
            XRIInputActionAssetGuard.EnableLocalXriActions(gameObject, uiInputActions);

        foreach (TrackedPoseDriver driver in GetComponentsInChildren<TrackedPoseDriver>(true))
        {
            if (driver != null)
                driver.enabled = enabledState;
        }
    }

    void SetInteractorState(bool enabledState)
    {
        foreach (Transform hand in new[] { leftHand, rightHand })
        {
            if (hand == null)
                continue;

            foreach (Behaviour behaviour in hand.GetComponentsInChildren<Behaviour>(true))
            {
                if (behaviour == null)
                    continue;

                System.Type type = behaviour.GetType();
                string typeNamespace = type.Namespace ?? "";
                if (typeNamespace.StartsWith("UnityEngine.XR.Interaction.Toolkit.Interactors", System.StringComparison.Ordinal) &&
                    (type.Name.Contains("Interactor") || type.Name.Contains("InteractionGroup")))
                {
                    behaviour.enabled = enabledState;
                }
            }
        }

        if (leftUiInteractor != null)
            leftUiInteractor.SetActive(enabledState);
        if (rightUiInteractor != null)
            rightUiInteractor.SetActive(enabledState);
    }

    void SetLocalHandInputEnabled(bool enabledState)
    {
        foreach (Transform hand in new[] { leftHand, rightHand })
        {
            if (hand == null)
                continue;

            foreach (MonoBehaviour behaviour in hand.GetComponentsInChildren<MonoBehaviour>(true))
            {
                if (behaviour == null)
                    continue;

                string typeName = behaviour.GetType().Name;
                if (typeName == "InputAnimatedHands" || typeName == "AnimateHandOnInput")
                    behaviour.enabled = enabledState;
            }
        }
    }

    void SetHandVisualState(bool visible)
    {
        foreach (Transform hand in new[] { leftHand, rightHand })
        {
            if (hand == null)
                continue;

            foreach (Renderer renderer in hand.GetComponentsInChildren<Renderer>(true))
            {
                if (renderer != null && renderer.gameObject.name != "LineVisual")
                    renderer.enabled = visible;
            }
        }
    }

    IEnumerator LogControllerStatusAfterInitialization()
    {
        yield return new WaitForSecondsRealtime(2f);

        InputDevice left = InputDevices.GetDeviceAtXRNode(XRNode.LeftHand);
        InputDevice right = InputDevices.GetDeviceAtXRNode(XRNode.RightHand);
        if (left.isValid || right.isValid)
        {
            Debug.Log($"XR controllers ready. Left='{left.name}', Right='{right.name}'.");
        }
        else
        {
            Debug.LogWarning("XR controllers were not detected. Check that both controllers are awake and the correct PICO OpenXR controller profile is enabled.");
        }

        diagnosticRoutine = null;
    }

    void LogConfigurationState(string action)
    {
        CacheHands();

        NetworkIdentity identity = GetComponentInParent<NetworkIdentity>();
        Camera mainCamera = GetComponentInChildren<Camera>(true);
        TrackedPoseDriver mainCameraDriver = mainCamera != null ? mainCamera.GetComponent<TrackedPoseDriver>() : null;
        TrackedPoseDriver leftDriver = leftHand != null ? leftHand.GetComponent<TrackedPoseDriver>() : null;
        TrackedPoseDriver rightDriver = rightHand != null ? rightHand.GetComponent<TrackedPoseDriver>() : null;

        Debug.Log(
            $"[XRInit] {action} object='{GetHierarchyPath(transform)}' frame={Time.frameCount} " +
            $"netId={(identity != null ? identity.netId.ToString() : "none")} " +
            $"isLocalPlayer={(identity != null && identity.isLocalPlayer)} " +
            $"isOwned={(identity != null && identity.isOwned)} " +
            $"clientActive={NetworkClient.active} serverActive={NetworkServer.active} " +
            $"mainCameraTPD={(mainCameraDriver != null && mainCameraDriver.enabled)} " +
            $"leftTPD={(leftDriver != null && leftDriver.enabled)} rightTPD={(rightDriver != null && rightDriver.enabled)} " +
            $"poseActions='{XRIInputActionAssetGuard.DescribePoseDrivers(gameObject)}' " +
            $"inputActionManagers='{XRIInputActionAssetGuard.DescribeManagers(gameObject)}'",
            this);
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

    public static float ReadRightTrigger()
    {
        return ReadAxis(XRNode.RightHand, CommonUsages.trigger);
    }

    public static float ReadLeftGrip()
    {
        return ReadAxis(XRNode.LeftHand, CommonUsages.grip);
    }

    public static bool ReadLeftSecondaryButton()
    {
        InputDevice left = InputDevices.GetDeviceAtXRNode(XRNode.LeftHand);
        return left.isValid &&
               left.TryGetFeatureValue(CommonUsages.secondaryButton, out bool pressed) &&
               pressed;
    }

    static float ReadAxis(XRNode node, InputFeatureUsage<float> usage)
    {
        InputDevice device = InputDevices.GetDeviceAtXRNode(node);
        return device.isValid && device.TryGetFeatureValue(usage, out float value)
            ? Mathf.Clamp01(value)
            : 0f;
    }
}
