using Mirror;
using Unity.XR.CoreUtils;
using UnityEngine;

[DisallowMultipleComponent]
public class VRRigReference : NetworkBehaviour
{
    [Header("XR Rig")]
    public Transform xrHead;
    public Transform xrLeftHand;
    public Transform xrRightHand;

    [Header("Network Rig")]
    public Transform networkHead;
    public Transform networkLeftHand;
    public Transform networkRightHand;

    [Header("Pose Synchronization")]
    [Min(5f)] public float sendRate = 20f;
    [Min(1f)] public float remoteInterpolationSpeed = 22f;
    [Min(0.01f)] public float remoteSnapDistance = 0.75f;
    [Min(0.1f)] public float maximumIdleSendInterval = 0.5f;

    [Header("Server Validation")]
    [Min(0.5f)] public float maximumHeadOffset = 2.75f;
    [Min(0.5f)] public float maximumHandOffset = 3f;
    [Min(0.5f)] public float maximumHandReachFromHead = 2.25f;

    [Header("Server Bot Pose")]
    public Vector3 botHeadLocalPosition = new Vector3(0f, 1.67f, 0f);
    public Vector3 botLeftHandLocalPosition = new Vector3(-0.18f, 1.25f, 0.46f);
    public Vector3 botRightHandLocalPosition = new Vector3(0.18f, 1.22f, 0.3f);
    public Vector3 botLeftHandLocalEulerAngles = new Vector3(0f, 0f, 0f);
    public Vector3 botRightHandLocalEulerAngles = new Vector3(0f, 0f, 0f);

    [SyncVar] Vector3 syncedHeadPosition;
    [SyncVar] Quaternion syncedHeadRotation = Quaternion.identity;
    [SyncVar] Vector3 syncedLeftHandPosition;
    [SyncVar] Quaternion syncedLeftHandRotation = Quaternion.identity;
    [SyncVar] Vector3 syncedRightHandPosition;
    [SyncVar] Quaternion syncedRightHandRotation = Quaternion.identity;
    [SyncVar] bool hasSyncedPose;

    PlayerHealth playerHealth;
    bool serverDrivenPose;
    float nextPoseSendAt;
    float lastPoseSentAt = float.NegativeInfinity;
    float nextServerPoseAcceptAt;
    bool hasLastSentPose;
    Vector3 lastSentHeadPosition;
    Quaternion lastSentHeadRotation = Quaternion.identity;
    Vector3 lastSentLeftHandPosition;
    Quaternion lastSentLeftHandRotation = Quaternion.identity;
    Vector3 lastSentRightHandPosition;
    Quaternion lastSentRightHandRotation = Quaternion.identity;

    void Awake()
    {
        playerHealth = GetComponent<PlayerHealth>();
        AutoBindNetworkRig();
    }

    public override void OnStartServer()
    {
        base.OnStartServer();
        AutoBindNetworkRig();
        serverDrivenPose = GetComponent<ServerCombatBot>() != null;
        CaptureCurrentNetworkPose();
    }

    public override void OnStartClient()
    {
        base.OnStartClient();
        AutoBindNetworkRig();

        if (!isLocalPlayer && hasSyncedPose)
            ApplySyncedPose(1f, true);
    }

    public override void OnStartLocalPlayer()
    {
        base.OnStartLocalPlayer();
        BindLocalRig();
    }

    void LateUpdate()
    {
        if (isLocalPlayer)
        {
            if (playerHealth != null && playerHealth.isDead)
                return;

            UpdateTransform(xrHead, networkHead);
            UpdateTransform(xrLeftHand, networkLeftHand);
            UpdateTransform(xrRightHand, networkRightHand);
            TrySendLocalPose();
            return;
        }

        if (isServer && serverDrivenPose)
        {
            ApplyServerDrivenPose();
            CaptureCurrentNetworkPose();
            return;
        }

        if (!isServer && hasSyncedPose)
            ApplySyncedPose(GetInterpolationFactor(), false);
    }

    void BindLocalRig()
    {
        AutoBindNetworkRig();

        XROrigin xr = GetComponent<XROrigin>();
        if (xr == null)
            xr = GetComponentInChildren<XROrigin>(true);

        if (xr == null)
        {
            Debug.LogError("VRRigReference: No local XROrigin was found on the player.", this);
            return;
        }

        Camera playerCamera = xr.Camera;
        if (playerCamera == null)
            playerCamera = xr.GetComponentInChildren<Camera>(true);

        if (playerCamera == null)
            Debug.LogError("VRRigReference: The local XROrigin has no camera.", this);
        else
            xrHead = playerCamera.transform;

        if (xrLeftHand == null)
            xrLeftHand = FindRigTransform(xr.transform, "Camera Offset/Left Hand", "Body/Left Hand", "Left Hand");

        if (xrRightHand == null)
            xrRightHand = FindRigTransform(xr.transform, "Camera Offset/Right Hand", "Body/Right Hand", "Right Hand");

        if (xrLeftHand == null || xrRightHand == null)
            Debug.LogWarning("VRRigReference: One or both tracked hand transforms could not be found.", this);
    }

    void TrySendLocalPose()
    {
        if (!isClient || !isOwned || xrHead == null || xrLeftHand == null || xrRightHand == null)
            return;

        float interval = 1f / Mathf.Max(5f, sendRate);
        if (Time.unscaledTime < nextPoseSendAt)
            return;

        nextPoseSendAt = Time.unscaledTime + interval;

        Vector3 headPosition = transform.InverseTransformPoint(xrHead.position);
        Quaternion headRotation = ToLocalRotation(xrHead.rotation);
        Vector3 leftHandPosition = transform.InverseTransformPoint(xrLeftHand.position);
        Quaternion leftHandRotation = ToLocalRotation(xrLeftHand.rotation);
        Vector3 rightHandPosition = transform.InverseTransformPoint(xrRightHand.position);
        Quaternion rightHandRotation = ToLocalRotation(xrRightHand.rotation);

        bool idleRefreshDue = Time.unscaledTime - lastPoseSentAt >= Mathf.Max(0.1f, maximumIdleSendInterval);
        if (!idleRefreshDue && !PoseChanged(
                headPosition,
                headRotation,
                leftHandPosition,
                leftHandRotation,
                rightHandPosition,
                rightHandRotation))
        {
            return;
        }

        CmdSendRigPose(
            headPosition,
            headRotation,
            leftHandPosition,
            leftHandRotation,
            rightHandPosition,
            rightHandRotation);

        hasLastSentPose = true;
        lastPoseSentAt = Time.unscaledTime;
        lastSentHeadPosition = headPosition;
        lastSentHeadRotation = headRotation;
        lastSentLeftHandPosition = leftHandPosition;
        lastSentLeftHandRotation = leftHandRotation;
        lastSentRightHandPosition = rightHandPosition;
        lastSentRightHandRotation = rightHandRotation;
    }

    [Command(channel = Channels.Unreliable)]
    void CmdSendRigPose(
        Vector3 headPosition,
        Quaternion headRotation,
        Vector3 leftHandPosition,
        Quaternion leftHandRotation,
        Vector3 rightHandPosition,
        Quaternion rightHandRotation)
    {
        float minimumInterval = 1f / Mathf.Max(5f, sendRate * 1.5f);
        if (Time.unscaledTime < nextServerPoseAcceptAt)
            return;

        nextServerPoseAcceptAt = Time.unscaledTime + minimumInterval;

        bool headOk = ValidPart(headPosition, headRotation, maximumHeadOffset);
        // The server seeds the rig at spawn. Never use a rejected head as a reach origin.
        if (headOk)
        {
            syncedHeadPosition = headPosition;
            syncedHeadRotation = Normalize(headRotation);
        }

        bool hasReference = headOk || (hasSyncedPose &&
            ValidPart(syncedHeadPosition, syncedHeadRotation, maximumHeadOffset));
        bool leftOk = hasReference && ValidHand(leftHandPosition, leftHandRotation, syncedHeadPosition);
        bool rightOk = hasReference && ValidHand(rightHandPosition, rightHandRotation, syncedHeadPosition);
        if (leftOk)
        {
            syncedLeftHandPosition = leftHandPosition;
            syncedLeftHandRotation = Normalize(leftHandRotation);
        }
        if (rightOk)
        {
            syncedRightHandPosition = rightHandPosition;
            syncedRightHandRotation = Normalize(rightHandRotation);
        }

        if (!headOk || !leftOk || !rightOk)
            RecordRejections(headOk, leftOk, rightOk);

        if (!headOk && !leftOk && !rightOk)
            return;

        hasSyncedPose = true;
        if (!isLocalPlayer)
            ApplySyncedPose(1f, true);
    }

    static bool ValidPart(Vector3 position, Quaternion rotation, float limit)
    {
        if (!IsFinite(position) || !IsFinite(rotation) || position.magnitude > Mathf.Max(0.5f, limit))
            return false;

        float normSquared = Quaternion.Dot(rotation, rotation);
        return IsFinite(normSquared) && normSquared >= 1e-8f;
    }

    bool ValidHand(Vector3 position, Quaternion rotation, Vector3 referenceHead)
    {
        return ValidPart(position, rotation, maximumHandOffset) &&
            Vector3.Distance(position, referenceHead) <= Mathf.Max(0.5f, maximumHandReachFromHead);
    }

    public int RejectedHeads { get; private set; }
    public int RejectedLeftHands { get; private set; }
    public int RejectedRightHands { get; private set; }
    float nextRejectLog;

    void RecordRejections(bool headOk, bool leftOk, bool rightOk)
    {
        if (!headOk) RejectedHeads++;
        if (!leftOk) RejectedLeftHands++;
        if (!rightOk) RejectedRightHands++;
        if (Time.unscaledTime < nextRejectLog)
            return;

        nextRejectLog = Time.unscaledTime + 5f;
        Debug.LogWarning($"[RigPose] netId={netId} rejected totals head={RejectedHeads} " +
            $"left={RejectedLeftHands} right={RejectedRightHands}", this);
    }

    void CaptureCurrentNetworkPose()
    {
        if (networkHead == null || networkLeftHand == null || networkRightHand == null)
            return;

        syncedHeadPosition = transform.InverseTransformPoint(networkHead.position);
        syncedHeadRotation = ToLocalRotation(networkHead.rotation);
        syncedLeftHandPosition = transform.InverseTransformPoint(networkLeftHand.position);
        syncedLeftHandRotation = ToLocalRotation(networkLeftHand.rotation);
        syncedRightHandPosition = transform.InverseTransformPoint(networkRightHand.position);
        syncedRightHandRotation = ToLocalRotation(networkRightHand.rotation);
        hasSyncedPose = true;
    }

    void ApplyServerDrivenPose()
    {
        SetLocalPose(networkHead, botHeadLocalPosition, Quaternion.identity);
        SetLocalPose(networkLeftHand, botLeftHandLocalPosition, Quaternion.Euler(botLeftHandLocalEulerAngles));
        SetLocalPose(networkRightHand, botRightHandLocalPosition, Quaternion.Euler(botRightHandLocalEulerAngles));
    }

    void SetLocalPose(Transform target, Vector3 localPosition, Quaternion localRotation)
    {
        if (target == null)
            return;

        target.SetPositionAndRotation(
            transform.TransformPoint(localPosition),
            transform.rotation * localRotation);
    }

    void ApplySyncedPose(float interpolation, bool force)
    {
        ApplyTransform(networkHead, syncedHeadPosition, syncedHeadRotation, interpolation, force);
        ApplyTransform(networkLeftHand, syncedLeftHandPosition, syncedLeftHandRotation, interpolation, force);
        ApplyTransform(networkRightHand, syncedRightHandPosition, syncedRightHandRotation, interpolation, force);
    }

    void ApplyTransform(
        Transform target,
        Vector3 localPosition,
        Quaternion localRotation,
        float interpolation,
        bool force)
    {
        if (target == null)
            return;

        Vector3 targetPosition = transform.TransformPoint(localPosition);
        Quaternion targetRotation = transform.rotation * localRotation;
        bool shouldSnap = force || Vector3.Distance(target.position, targetPosition) >= remoteSnapDistance;

        if (shouldSnap)
        {
            target.SetPositionAndRotation(targetPosition, targetRotation);
            return;
        }

        target.position = Vector3.Lerp(target.position, targetPosition, interpolation);
        target.rotation = Quaternion.Slerp(target.rotation, targetRotation, interpolation);
    }

    bool PoseChanged(
        Vector3 headPosition,
        Quaternion headRotation,
        Vector3 leftHandPosition,
        Quaternion leftHandRotation,
        Vector3 rightHandPosition,
        Quaternion rightHandRotation)
    {
        if (!hasLastSentPose)
            return true;

        const float positionThresholdSquared = 0.000025f;
        const float rotationThreshold = 0.5f;
        return (headPosition - lastSentHeadPosition).sqrMagnitude >= positionThresholdSquared ||
               Quaternion.Angle(headRotation, lastSentHeadRotation) >= rotationThreshold ||
               (leftHandPosition - lastSentLeftHandPosition).sqrMagnitude >= positionThresholdSquared ||
               Quaternion.Angle(leftHandRotation, lastSentLeftHandRotation) >= rotationThreshold ||
               (rightHandPosition - lastSentRightHandPosition).sqrMagnitude >= positionThresholdSquared ||
               Quaternion.Angle(rightHandRotation, lastSentRightHandRotation) >= rotationThreshold;
    }

    float GetInterpolationFactor()
    {
        float speed = Mathf.Max(1f, remoteInterpolationSpeed);
        return 1f - Mathf.Exp(-speed * Time.unscaledDeltaTime);
    }

    Quaternion ToLocalRotation(Quaternion worldRotation)
    {
        return Normalize(Quaternion.Inverse(transform.rotation) * worldRotation);
    }

    static void UpdateTransform(Transform source, Transform target)
    {
        if (source == null || target == null || source == target)
            return;

        target.SetPositionAndRotation(source.position, source.rotation);
    }

    void AutoBindNetworkRig()
    {
        if (networkHead == null)
            networkHead = transform.Find("Head");

        Transform trackingSpace = transform.Find("Camera Offset");
        Transform body = transform.Find("Body");
        if (networkLeftHand == null)
            networkLeftHand = trackingSpace != null ? trackingSpace.Find("Left Hand") : null;

        if (networkRightHand == null)
            networkRightHand = trackingSpace != null ? trackingSpace.Find("Right Hand") : null;

        if (networkLeftHand == null && body != null)
            networkLeftHand = body.Find("Left Hand");

        if (networkRightHand == null && body != null)
            networkRightHand = body.Find("Right Hand");
    }

    static Transform FindRigTransform(Transform root, params string[] pathsOrNames)
    {
        foreach (string pathOrName in pathsOrNames)
        {
            Transform direct = root.Find(pathOrName);
            if (direct != null)
                return direct;
        }

        foreach (Transform candidate in root.GetComponentsInChildren<Transform>(true))
        {
            foreach (string pathOrName in pathsOrNames)
            {
                int separator = pathOrName.LastIndexOf('/');
                string expectedName = separator >= 0 ? pathOrName.Substring(separator + 1) : pathOrName;
                if (candidate.name == expectedName)
                    return candidate;
            }
        }

        return null;
    }

    static Quaternion Normalize(Quaternion rotation)
    {
        float magnitude = Mathf.Sqrt(
            rotation.x * rotation.x +
            rotation.y * rotation.y +
            rotation.z * rotation.z +
            rotation.w * rotation.w);

        if (magnitude < 0.0001f)
            return Quaternion.identity;

        float inverseMagnitude = 1f / magnitude;
        return new Quaternion(
            rotation.x * inverseMagnitude,
            rotation.y * inverseMagnitude,
            rotation.z * inverseMagnitude,
            rotation.w * inverseMagnitude);
    }

    static bool IsFinite(Vector3 value)
    {
        return IsFinite(value.x) && IsFinite(value.y) && IsFinite(value.z);
    }

    static bool IsFinite(Quaternion value)
    {
        return IsFinite(value.x) && IsFinite(value.y) && IsFinite(value.z) && IsFinite(value.w);
    }

    static bool IsFinite(float value)
    {
        return !float.IsNaN(value) && !float.IsInfinity(value);
    }
}
