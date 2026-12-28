using System.Collections.Generic;
using Mirror;
using UnityEngine;
using UnityEngine.Rendering;

[DisallowMultipleComponent]
[RequireComponent(typeof(PlayerHealth))]
[RequireComponent(typeof(VRRigReference))]
public class NetworkAvatarPresentation : MonoBehaviour
{
    [Header("Avatar Model")]
    [Tooltip("Optional full-body character prefab. Leave empty to use the built-in low-poly fallback.")]
    public GameObject avatarPrefab;
    public Vector3 avatarLocalPosition = Vector3.zero;
    public Vector3 avatarLocalEulerAngles = Vector3.zero;
    public Vector3 avatarLocalScale = Vector3.one;
    public RuntimeAnimatorController avatarAnimatorController;
    public bool createFallbackAvatar = true;
    public bool driveHumanoidHeadAndHands = true;
    public bool tintEntireModelByTeam = true;

    [Header("Animation")]
    public string movementSpeedParameter = "MoveSpeed";
    public string shootTriggerParameter = "Shoot";
    [Min(1f)] public float reloadPoseBlendSpeed = 8f;
    public Vector3 reloadRightHandLocalOffset = new Vector3(0.035f, -0.12f, 0.055f);
    public Vector3 reloadRightHandLocalEulerAngles = new Vector3(28f, 0f, 14f);
    public Vector3 reloadLeftHandLocalOffset = new Vector3(-0.14f, -0.18f, 0.045f);
    public Vector3 reloadLeftHandLocalEulerAngles = new Vector3(8f, -22f, -18f);

    [Header("Remote Weapon")]
    public GameObject rifleWeaponPrefab;
    public GameObject smgWeaponPrefab;
    public GameObject marksmanWeaponPrefab;
    public Vector3 weaponGripLocalPosition = new Vector3(0f, 0.015f, 0.015f);
    public Vector3 weaponGripLocalEulerAngles = Vector3.zero;
    public GameObject remoteMuzzleFlashPrefab;
    [Min(0.01f)] public float remoteMuzzleFlashDuration = 0.06f;
    public GameObject remoteShellPrefab;
    [Min(0f)] public float remoteShellEjectForce = 2.4f;
    [Min(0f)] public float remoteShellTorque = 3.5f;

    [Header("Death Presentation")]
    [Min(0.05f)] public float deathFallDuration = 0.55f;
    [Range(45f, 95f)] public float deathFallAngle = 86f;
    [Min(0f)] public float deathGroundOffset = 0.04f;

    [Header("Damage Reaction")]
    [Min(0.05f)] public float damageReactionDuration = 0.22f;
    [Range(0f, 20f)] public float maximumDamageFlinchAngle = 8f;
    [Min(0f)] public float maximumDamageFlinchOffset = 0.035f;
    [Min(1f)] public float headshotFlinchMultiplier = 1.45f;

    [Header("Legacy Placeholder")]
    public bool hideLegacyBodyAndHead = true;

    [Header("Team Colors")]
    public Color redTeamColor = new Color(0.82f, 0.08f, 0.055f, 1f);
    public Color blueTeamColor = new Color(0.055f, 0.24f, 0.88f, 1f);
    public Color uniformColor = new Color(0.12f, 0.14f, 0.16f, 1f);
    public Color equipmentColor = new Color(0.24f, 0.27f, 0.29f, 1f);
    public Color visorColor = new Color(0.08f, 0.38f, 0.5f, 1f);

    [Header("Spawn Protection")]
    public Color spawnProtectionColor = new Color(1f, 0.82f, 0.22f, 1f);
    [Range(0f, 1f)] public float spawnProtectionBlend = 0.48f;
    [Min(0f)] public float spawnProtectionPulseSpeed = 5f;

    [Header("Fallback Proportions")]
    [Range(0.75f, 1.25f)] public float bodyScale = 1f;
    [Min(1f)] public float bodyTurnSpeed = 12f;
    [Min(0f)] public float maximumStride = 0.16f;

    static readonly int ColorProperty = Shader.PropertyToID("_Color");
    static readonly int BaseColorProperty = Shader.PropertyToID("_BaseColor");

    readonly List<Renderer> teamRenderers = new List<Renderer>();
    readonly List<Renderer> uniformRenderers = new List<Renderer>();
    readonly List<Renderer> equipmentRenderers = new List<Renderer>();
    readonly List<Renderer> visorRenderers = new List<Renderer>();
    readonly List<Renderer> presentationRenderers = new List<Renderer>();

    PlayerHealth playerHealth;
    PlayerNetworkRelay networkRelay;
    NetworkIdentity networkIdentity;
    VRRigReference rigReference;
    WeaponAmmo weaponAmmo;
    Transform visualRoot;
    GameObject avatarInstance;
    Animator avatarAnimator;
    Transform avatarHead;
    Transform avatarLeftUpperArm;
    Transform avatarLeftForearm;
    Transform avatarLeftHand;
    Transform avatarRightUpperArm;
    Transform avatarRightForearm;
    Transform avatarRightHand;
    Transform weaponMount;
    GameObject weaponInstance;
    Transform weaponMuzzle;
    Transform weaponShellEject;
    Renderer legacyBodyRenderer;
    Renderer legacyHeadRenderer;
    Material runtimeMaterial;
    PlayerTeam appliedTeam;
    bool hasAppliedTeam;
    WeaponLoadout appliedLoadout;
    bool hasAppliedLoadout;
    bool fallbackBuilt;
    Quaternion fallbackBodyRotation;
    Vector3 previousRootPosition;
    float gaitPhase;
    bool hasMovementSpeedParameter;
    bool hasShootTriggerParameter;
    Quaternion avatarHeadRotationOffset = Quaternion.identity;
    Quaternion avatarLeftHandRotationOffset = Quaternion.identity;
    Quaternion avatarRightHandRotationOffset = Quaternion.identity;
    bool deathPresentationActive;
    float deathPresentationStartedAt;
    float deathFallSide = 1f;
    bool wasReloading;
    float reloadStartedAt;
    float reloadPoseWeight;
    bool damageReactionActive;
    float damageReactionStartedAt;
    float damageReactionStrength;
    Vector3 damageReactionLocalDirection;
    bool appliedSpawnProtection;

    Transform torso;
    Transform chestPlate;
    Transform pelvis;
    Transform head;
    Transform helmet;
    Transform visor;
    Transform leftUpperArm;
    Transform leftLowerArm;
    Transform leftGlove;
    Transform rightUpperArm;
    Transform rightLowerArm;
    Transform rightGlove;
    Transform leftThigh;
    Transform leftShin;
    Transform leftBoot;
    Transform rightThigh;
    Transform rightShin;
    Transform rightBoot;

    public float ReloadPoseWeight => reloadPoseWeight;
    public bool IsDamageReactionActive => damageReactionActive;
    public float CurrentDamageReactionAmount { get; private set; }
    public bool LastDamageWasHeadshot { get; private set; }

    void Awake()
    {
        playerHealth = GetComponent<PlayerHealth>();
        networkRelay = GetComponent<PlayerNetworkRelay>();
        networkIdentity = GetComponent<NetworkIdentity>();
        rigReference = GetComponent<VRRigReference>();
        weaponAmmo = GetComponentInChildren<WeaponAmmo>(true);
        FindLegacyRenderers();
        BuildPresentation();
        SuppressLegacyPlaceholders();
        previousRootPosition = transform.position;
        fallbackBodyRotation = transform.rotation;
    }

    void OnEnable()
    {
        if (playerHealth == null)
            playerHealth = GetComponent<PlayerHealth>();

        if (playerHealth != null)
        {
            playerHealth.DeadStateChanged += HandleDeadStateChanged;
            playerHealth.DamagePresentationRequested += HandleDamagePresentationRequested;
        }
        if (networkRelay != null)
            networkRelay.ShotVisualRequested += HandleShotVisualRequested;
    }

    void Start()
    {
        if (playerHealth != null && playerHealth.isDead)
            BeginDeathPresentation();

        RefreshVisibility();
    }

    void OnDisable()
    {
        if (playerHealth != null)
        {
            playerHealth.DeadStateChanged -= HandleDeadStateChanged;
            playerHealth.DamagePresentationRequested -= HandleDamagePresentationRequested;
        }
        if (networkRelay != null)
            networkRelay.ShotVisualRequested -= HandleShotVisualRequested;
    }

    void OnDestroy()
    {
        if (runtimeMaterial != null)
            Destroy(runtimeMaterial);
    }

    void LateUpdate()
    {
        SuppressLegacyPlaceholders();
        RefreshVisibility();

        if (visualRoot == null || !visualRoot.gameObject.activeSelf)
            return;

        if (!hasAppliedLoadout || appliedLoadout != playerHealth.loadout)
            RefreshWeaponVisual();

        bool spawnProtected = playerHealth != null && playerHealth.isRespawnProtected;
        if (!hasAppliedTeam ||
            appliedTeam != playerHealth.team ||
            appliedSpawnProtection != spawnProtected ||
            spawnProtected)
        {
            ApplyTeamColors();
        }

        if (playerHealth != null && playerHealth.isDead)
        {
            if (!deathPresentationActive)
                BeginDeathPresentation();

            UpdateDeathPresentation();
            return;
        }

        if (deathPresentationActive)
            ResetDeathPresentation();

        UpdateDamageReaction();
        UpdateReloadPresentation();

        if (fallbackBuilt)
            UpdateFallbackAvatar();
        else
            UpdateModelAvatar();

        UpdateWeaponPose();
    }

    void BuildPresentation()
    {
        GameObject rootObject = new GameObject("AvatarVisual");
        visualRoot = rootObject.transform;
        visualRoot.SetParent(transform, false);

        if (avatarPrefab != null)
        {
            avatarInstance = Instantiate(avatarPrefab, visualRoot);
            avatarInstance.name = "AvatarModel";
            avatarInstance.transform.localPosition = avatarLocalPosition;
            avatarInstance.transform.localRotation = Quaternion.Euler(avatarLocalEulerAngles);
            avatarInstance.transform.localScale = avatarLocalScale;
            BindAvatarModel();
            return;
        }

        if (createFallbackAvatar)
            BuildFallbackAvatar();
    }

    void BindAvatarModel()
    {
        avatarAnimator = avatarInstance.GetComponentInChildren<Animator>(true);
        if (avatarAnimator != null)
        {
            if (avatarAnimatorController != null)
                avatarAnimator.runtimeAnimatorController = avatarAnimatorController;
            avatarAnimator.applyRootMotion = false;

            if (avatarAnimator.isHuman)
            {
                avatarHead = avatarAnimator.GetBoneTransform(HumanBodyBones.Head);
                avatarLeftUpperArm = avatarAnimator.GetBoneTransform(HumanBodyBones.LeftUpperArm);
                avatarLeftForearm = avatarAnimator.GetBoneTransform(HumanBodyBones.LeftLowerArm);
                avatarLeftHand = avatarAnimator.GetBoneTransform(HumanBodyBones.LeftHand);
                avatarRightUpperArm = avatarAnimator.GetBoneTransform(HumanBodyBones.RightUpperArm);
                avatarRightForearm = avatarAnimator.GetBoneTransform(HumanBodyBones.RightLowerArm);
                avatarRightHand = avatarAnimator.GetBoneTransform(HumanBodyBones.RightHand);
            }
            else
            {
                avatarHead = FindAvatarBone("Bip001 Head", "Head");
                avatarLeftUpperArm = FindAvatarBone("Bip001 L UpperArm", "LeftUpperArm", "L UpperArm");
                avatarLeftForearm = FindAvatarBone("Bip001 L Forearm", "LeftForearm", "L Forearm");
                avatarLeftHand = FindAvatarBone("Bip001 L Hand", "LeftHand", "L Hand");
                avatarRightUpperArm = FindAvatarBone("Bip001 R UpperArm", "RightUpperArm", "R UpperArm");
                avatarRightForearm = FindAvatarBone("Bip001 R Forearm", "RightForearm", "R Forearm");
                avatarRightHand = FindAvatarBone("Bip001 R Hand", "RightHand", "R Hand");
            }

            hasMovementSpeedParameter = HasAnimatorParameter(movementSpeedParameter, AnimatorControllerParameterType.Float);
            hasShootTriggerParameter = HasAnimatorParameter(shootTriggerParameter, AnimatorControllerParameterType.Trigger);
            avatarHeadRotationOffset = GetModelSpaceRotation(avatarHead);
            avatarLeftHandRotationOffset = GetModelSpaceRotation(avatarLeftHand);
            avatarRightHandRotationOffset = GetModelSpaceRotation(avatarRightHand);
        }

        foreach (Renderer modelRenderer in avatarInstance.GetComponentsInChildren<Renderer>(true))
        {
            if (modelRenderer == null)
                continue;

            presentationRenderers.Add(modelRenderer);
            string rendererName = modelRenderer.name.ToLowerInvariant();
            if (tintEntireModelByTeam || rendererName.Contains("team") || rendererName.Contains("vest") || rendererName.Contains("armor"))
                teamRenderers.Add(modelRenderer);
        }
    }

    void RefreshWeaponVisual()
    {
        RemoveWeaponVisual();

        appliedLoadout = WeaponLoadoutCatalog.Normalize(playerHealth.loadout);
        hasAppliedLoadout = true;
        GameObject selectedPrefab = GetWeaponPrefab(appliedLoadout);
        if (selectedPrefab == null || visualRoot == null)
            return;

        GameObject mountObject = new GameObject("RemoteWeaponMount");
        weaponMount = mountObject.transform;
        weaponMount.SetParent(avatarInstance != null ? avatarInstance.transform : visualRoot, false);

        weaponInstance = Instantiate(selectedPrefab, weaponMount);
        weaponInstance.name = $"RemoteWeapon_{WeaponLoadoutCatalog.GetShortLabel(appliedLoadout)}";
        weaponInstance.transform.localPosition = Vector3.zero;
        weaponInstance.transform.localRotation = Quaternion.identity;
        weaponInstance.transform.localScale = Vector3.one;
        SetLayerRecursively(weaponInstance.transform, gameObject.layer);

        foreach (Collider weaponCollider in weaponInstance.GetComponentsInChildren<Collider>(true))
        {
            if (weaponCollider != null)
                Destroy(weaponCollider);
        }

        foreach (Rigidbody weaponRigidbody in weaponInstance.GetComponentsInChildren<Rigidbody>(true))
        {
            if (weaponRigidbody != null)
                Destroy(weaponRigidbody);
        }

        foreach (Renderer weaponRenderer in weaponInstance.GetComponentsInChildren<Renderer>(true))
        {
            if (weaponRenderer == null)
                continue;

            presentationRenderers.Add(weaponRenderer);
            equipmentRenderers.Add(weaponRenderer);
        }

        weaponMuzzle = FindDescendant(weaponInstance.transform, "MuzzlePoint");
        weaponShellEject = FindDescendant(weaponInstance.transform, "ShellEjectPoint");
        hasAppliedTeam = false;
    }

    void RemoveWeaponVisual()
    {
        if (weaponInstance != null)
        {
            presentationRenderers.RemoveAll(renderer =>
                renderer == null || renderer.transform.IsChildOf(weaponInstance.transform));
            equipmentRenderers.RemoveAll(renderer =>
                renderer == null || renderer.transform.IsChildOf(weaponInstance.transform));
        }

        if (weaponMount != null)
            Destroy(weaponMount.gameObject);

        weaponMount = null;
        weaponInstance = null;
        weaponMuzzle = null;
        weaponShellEject = null;
    }

    GameObject GetWeaponPrefab(WeaponLoadout loadout)
    {
        switch (WeaponLoadoutCatalog.Normalize(loadout))
        {
            case WeaponLoadout.SMG:
                return smgWeaponPrefab != null ? smgWeaponPrefab : rifleWeaponPrefab;
            case WeaponLoadout.Marksman:
                return marksmanWeaponPrefab != null ? marksmanWeaponPrefab : rifleWeaponPrefab;
            default:
                return rifleWeaponPrefab;
        }
    }

    void UpdateWeaponPose()
    {
        if (weaponMount == null || rigReference == null || rigReference.networkRightHand == null)
            return;

        GetPresentedRightHandPose(
            rigReference.networkRightHand.position,
            rigReference.networkRightHand.rotation,
            out Vector3 handPosition,
            out Quaternion handRotation);
        weaponMount.SetPositionAndRotation(
            handPosition + handRotation * weaponGripLocalPosition,
            handRotation * Quaternion.Euler(weaponGripLocalEulerAngles));
    }

    void UpdateReloadPresentation()
    {
        if (weaponAmmo == null)
            weaponAmmo = GetComponentInChildren<WeaponAmmo>(true);

        bool isReloading = weaponAmmo != null && weaponAmmo.isReloading;
        if (isReloading && !wasReloading)
            reloadStartedAt = Time.unscaledTime;

        float targetWeight = 0f;
        if (isReloading)
        {
            float reloadDuration = Mathf.Max(0.1f, weaponAmmo.reloadTime);
            float progress = Mathf.Clamp01((Time.unscaledTime - reloadStartedAt) / reloadDuration);
            const float enterEnd = 0.18f;
            const float exitStart = 0.82f;
            if (progress < enterEnd)
                targetWeight = Mathf.SmoothStep(0f, 1f, progress / enterEnd);
            else if (progress > exitStart)
                targetWeight = Mathf.SmoothStep(1f, 0f, (progress - exitStart) / (1f - exitStart));
            else
                targetWeight = 1f;
        }

        reloadPoseWeight = Mathf.MoveTowards(
            reloadPoseWeight,
            targetWeight,
            Mathf.Max(1f, reloadPoseBlendSpeed) * Time.unscaledDeltaTime);
        wasReloading = isReloading;
    }

    void HandleDamagePresentationRequested(
        PlayerHealth health,
        Vector3 attackerPosition,
        bool hasAttacker,
        float damageRatio,
        bool headshot,
        bool fatal)
    {
        LastDamageWasHeadshot = headshot;
        if (fatal || deathPresentationActive)
        {
            damageReactionActive = false;
            CurrentDamageReactionAmount = 0f;
            return;
        }

        Vector3 awayDirection = hasAttacker
            ? transform.position - attackerPosition
            : -transform.forward;
        awayDirection = Vector3.ProjectOnPlane(awayDirection, transform.up);
        if (awayDirection.sqrMagnitude < 0.001f)
            awayDirection = -transform.forward;

        damageReactionLocalDirection =
            transform.InverseTransformDirection(awayDirection.normalized);
        float strength = Mathf.Clamp01(0.28f + Mathf.Clamp01(damageRatio) * 2.2f);
        if (headshot)
            strength = Mathf.Clamp01(strength * Mathf.Max(1f, headshotFlinchMultiplier));

        damageReactionStrength = strength;
        damageReactionStartedAt = Time.unscaledTime;
        damageReactionActive = true;
    }

    void UpdateDamageReaction()
    {
        if (!damageReactionActive)
            return;

        float duration = Mathf.Max(0.05f, damageReactionDuration);
        float progress = (Time.unscaledTime - damageReactionStartedAt) / duration;
        if (progress >= 1f)
        {
            damageReactionActive = false;
            CurrentDamageReactionAmount = 0f;
            RestoreDamageReactionPose();
            return;
        }

        float pulse = Mathf.Sin(Mathf.Clamp01(progress) * Mathf.PI);
        float amount = pulse * damageReactionStrength;
        CurrentDamageReactionAmount = amount;
        Transform reactionRoot = avatarInstance != null
            ? avatarInstance.transform
            : visualRoot;
        if (reactionRoot == null)
            return;

        Vector3 basePosition = avatarInstance != null ? avatarLocalPosition : Vector3.zero;
        Quaternion baseRotation = avatarInstance != null
            ? Quaternion.Euler(avatarLocalEulerAngles)
            : Quaternion.identity;
        Vector3 localOffsetDirection = new Vector3(
            damageReactionLocalDirection.x,
            0f,
            damageReactionLocalDirection.z);
        float flinchAngle = Mathf.Max(0f, maximumDamageFlinchAngle) * amount;
        Quaternion flinchRotation = Quaternion.Euler(
            -damageReactionLocalDirection.z * flinchAngle,
            0f,
            -damageReactionLocalDirection.x * flinchAngle);

        reactionRoot.localPosition =
            basePosition + localOffsetDirection * (Mathf.Max(0f, maximumDamageFlinchOffset) * amount);
        reactionRoot.localRotation = baseRotation * flinchRotation;
    }

    void RestoreDamageReactionPose()
    {
        Transform reactionRoot = avatarInstance != null
            ? avatarInstance.transform
            : visualRoot;
        if (reactionRoot == null || deathPresentationActive)
            return;

        reactionRoot.localPosition = avatarInstance != null ? avatarLocalPosition : Vector3.zero;
        reactionRoot.localRotation = avatarInstance != null
            ? Quaternion.Euler(avatarLocalEulerAngles)
            : Quaternion.identity;
    }

    void GetPresentedRightHandPose(
        Vector3 fallbackPosition,
        Quaternion fallbackRotation,
        out Vector3 position,
        out Quaternion rotation)
    {
        Transform handTarget = rigReference != null ? rigReference.networkRightHand : null;
        Vector3 trackedPosition = handTarget != null ? handTarget.position : fallbackPosition;
        Quaternion trackedRotation = handTarget != null ? handTarget.rotation : fallbackRotation;
        Quaternion reloadRotation =
            trackedRotation * Quaternion.Euler(reloadRightHandLocalEulerAngles);
        Vector3 reloadPosition =
            trackedPosition + trackedRotation * reloadRightHandLocalOffset;

        position = Vector3.Lerp(trackedPosition, reloadPosition, reloadPoseWeight);
        rotation = Quaternion.Slerp(trackedRotation, reloadRotation, reloadPoseWeight);
    }

    void GetPresentedLeftHandPose(
        Vector3 fallbackPosition,
        Quaternion fallbackRotation,
        Vector3 presentedRightHandPosition,
        Quaternion presentedRightHandRotation,
        out Vector3 position,
        out Quaternion rotation)
    {
        Transform handTarget = rigReference != null ? rigReference.networkLeftHand : null;
        Vector3 trackedPosition = handTarget != null ? handTarget.position : fallbackPosition;
        Quaternion trackedRotation = handTarget != null ? handTarget.rotation : fallbackRotation;
        Vector3 reloadPosition =
            presentedRightHandPosition + presentedRightHandRotation * reloadLeftHandLocalOffset;
        Quaternion reloadRotation =
            presentedRightHandRotation * Quaternion.Euler(reloadLeftHandLocalEulerAngles);

        position = Vector3.Lerp(trackedPosition, reloadPosition, reloadPoseWeight);
        rotation = Quaternion.Slerp(trackedRotation, reloadRotation, reloadPoseWeight);
    }

    static Transform FindDescendant(Transform root, string objectName)
    {
        if (root == null)
            return null;

        foreach (Transform candidate in root.GetComponentsInChildren<Transform>(true))
        {
            if (candidate.name == objectName)
                return candidate;
        }

        return null;
    }

    static void SetLayerRecursively(Transform root, int layer)
    {
        if (root == null)
            return;

        root.gameObject.layer = layer;
        foreach (Transform child in root)
            SetLayerRecursively(child, layer);
    }

    Transform FindAvatarBone(params string[] candidateNames)
    {
        if (avatarInstance == null)
            return null;

        foreach (Transform candidate in avatarInstance.GetComponentsInChildren<Transform>(true))
        {
            foreach (string candidateName in candidateNames)
            {
                if (candidate.name.Equals(candidateName, System.StringComparison.OrdinalIgnoreCase))
                    return candidate;
            }
        }

        return null;
    }

    bool HasAnimatorParameter(string parameterName, AnimatorControllerParameterType parameterType)
    {
        if (avatarAnimator == null || string.IsNullOrWhiteSpace(parameterName))
            return false;

        foreach (AnimatorControllerParameter parameter in avatarAnimator.parameters)
        {
            if (parameter.type == parameterType && parameter.name == parameterName)
                return true;
        }

        return false;
    }

    void BuildFallbackAvatar()
    {
        runtimeMaterial = new Material(FindLitShader())
        {
            name = "Runtime Avatar Material"
        };

        torso = CreateBox("Torso", teamRenderers);
        chestPlate = CreateBox("Chest Plate", equipmentRenderers);
        pelvis = CreateBox("Pelvis", teamRenderers);
        head = CreateBox("Head Visual", uniformRenderers);
        helmet = CreateBox("Helmet", equipmentRenderers);
        visor = CreateBox("Visor", visorRenderers);
        leftUpperArm = CreateBox("Left Upper Arm", uniformRenderers);
        leftLowerArm = CreateBox("Left Lower Arm", uniformRenderers);
        leftGlove = CreateBox("Left Glove", equipmentRenderers);
        rightUpperArm = CreateBox("Right Upper Arm", uniformRenderers);
        rightLowerArm = CreateBox("Right Lower Arm", uniformRenderers);
        rightGlove = CreateBox("Right Glove", equipmentRenderers);
        leftThigh = CreateBox("Left Thigh", uniformRenderers);
        leftShin = CreateBox("Left Shin", uniformRenderers);
        leftBoot = CreateBox("Left Boot", equipmentRenderers);
        rightThigh = CreateBox("Right Thigh", uniformRenderers);
        rightShin = CreateBox("Right Shin", uniformRenderers);
        rightBoot = CreateBox("Right Boot", equipmentRenderers);
        fallbackBuilt = true;
    }

    Transform CreateBox(string objectName, List<Renderer> colorGroup)
    {
        GameObject part = GameObject.CreatePrimitive(PrimitiveType.Cube);
        part.name = objectName;
        part.layer = gameObject.layer;
        part.transform.SetParent(visualRoot, false);

        Collider generatedCollider = part.GetComponent<Collider>();
        if (generatedCollider != null)
            Destroy(generatedCollider);

        Renderer partRenderer = part.GetComponent<Renderer>();
        partRenderer.sharedMaterial = runtimeMaterial;
        partRenderer.shadowCastingMode = ShadowCastingMode.On;
        partRenderer.receiveShadows = true;
        presentationRenderers.Add(partRenderer);
        colorGroup.Add(partRenderer);
        return part.transform;
    }

    void UpdateFallbackAvatar()
    {
        float deltaTime = Mathf.Max(0.0001f, Time.unscaledDeltaTime);
        Vector3 up = transform.up;
        Vector3 planarForward = rigReference != null && rigReference.networkHead != null
            ? Vector3.ProjectOnPlane(rigReference.networkHead.forward, up)
            : Vector3.ProjectOnPlane(transform.forward, up);
        if (planarForward.sqrMagnitude < 0.001f)
            planarForward = Vector3.ProjectOnPlane(transform.forward, up);
        planarForward.Normalize();

        Quaternion desiredBodyRotation = Quaternion.LookRotation(planarForward, up);
        float turnFactor = 1f - Mathf.Exp(-Mathf.Max(1f, bodyTurnSpeed) * deltaTime);
        fallbackBodyRotation = Quaternion.Slerp(fallbackBodyRotation, desiredBodyRotation, turnFactor);

        Vector3 right = fallbackBodyRotation * Vector3.right;
        Vector3 forward = fallbackBodyRotation * Vector3.forward;
        Vector3 rootPosition = transform.position;
        Vector3 headPosition = rigReference != null && rigReference.networkHead != null
            ? rigReference.networkHead.position
            : rootPosition + up * 1.65f;
        Quaternion headRotation = rigReference != null && rigReference.networkHead != null
            ? rigReference.networkHead.rotation
            : fallbackBodyRotation;

        float trackedHeight = Mathf.Clamp(Vector3.Dot(headPosition - rootPosition, up), 1.35f, 2.05f);
        float scale = Mathf.Max(0.5f, bodyScale);
        float pelvisHeight = Mathf.Clamp(trackedHeight * 0.5f, 0.68f, 0.94f);
        float shoulderHeight = Mathf.Clamp(trackedHeight - 0.34f, 1.04f, 1.62f);
        Vector3 pelvisCenter = rootPosition + up * pelvisHeight;
        Vector3 shoulderCenter = rootPosition + up * shoulderHeight;
        Vector3 torsoCenter = Vector3.Lerp(pelvisCenter + up * 0.1f, shoulderCenter, 0.48f);

        SetBox(torso, torsoCenter, fallbackBodyRotation, new Vector3(0.48f, 0.56f, 0.24f) * scale);
        SetBox(chestPlate, torsoCenter + forward * 0.135f, fallbackBodyRotation, new Vector3(0.4f, 0.34f, 0.055f) * scale);
        SetBox(pelvis, pelvisCenter, fallbackBodyRotation, new Vector3(0.39f, 0.2f, 0.23f) * scale);
        SetBox(head, headPosition, headRotation, new Vector3(0.25f, 0.28f, 0.25f) * scale);
        SetBox(helmet, headPosition + up * 0.1f, headRotation, new Vector3(0.29f, 0.13f, 0.29f) * scale);
        SetBox(visor, headPosition + headRotation * new Vector3(0f, 0.025f, 0.132f), headRotation,
            new Vector3(0.19f, 0.065f, 0.025f) * scale);

        Vector3 fallbackLeftHandPosition =
            shoulderCenter - right * 0.3f - up * 0.42f + forward * 0.12f;
        Vector3 fallbackRightHandPosition =
            shoulderCenter + right * 0.3f - up * 0.42f + forward * 0.12f;
        GetPresentedRightHandPose(
            fallbackRightHandPosition,
            fallbackBodyRotation,
            out Vector3 rightHandPosition,
            out Quaternion rightHandRotation);
        GetPresentedLeftHandPose(
            fallbackLeftHandPosition,
            fallbackBodyRotation,
            rightHandPosition,
            rightHandRotation,
            out Vector3 leftHandPosition,
            out Quaternion leftHandRotation);
        UpdateArm(-1f, shoulderCenter, leftHandPosition, leftHandRotation, right, forward, up, scale);
        UpdateArm(1f, shoulderCenter, rightHandPosition, rightHandRotation, right, forward, up, scale);

        Vector3 planarVelocity = (rootPosition - previousRootPosition) / deltaTime;
        planarVelocity = Vector3.ProjectOnPlane(planarVelocity, up);
        if (planarVelocity.magnitude > 12f)
            planarVelocity = Vector3.zero;
        previousRootPosition = rootPosition;

        float speedRatio = Mathf.Clamp01(planarVelocity.magnitude / 4.5f);
        gaitPhase += planarVelocity.magnitude * deltaTime * 5.5f;
        float stride = Mathf.Sin(gaitPhase) * Mathf.Max(0f, maximumStride) * speedRatio;
        UpdateLeg(-1f, pelvisCenter, stride, right, forward, up, scale);
        UpdateLeg(1f, pelvisCenter, -stride, right, forward, up, scale);
    }

    void UpdateArm(
        float side,
        Vector3 shoulderCenter,
        Vector3 handPosition,
        Quaternion handRotation,
        Vector3 right,
        Vector3 forward,
        Vector3 up,
        float scale)
    {
        Vector3 shoulder = shoulderCenter + right * (0.3f * side);
        Vector3 elbow = Vector3.Lerp(shoulder, handPosition, 0.52f) - up * 0.1f + right * (0.06f * side) - forward * 0.025f;
        Transform upper = side < 0f ? leftUpperArm : rightUpperArm;
        Transform lower = side < 0f ? leftLowerArm : rightLowerArm;
        Transform glove = side < 0f ? leftGlove : rightGlove;
        SetSegment(upper, shoulder, elbow, up, 0.12f * scale);
        SetSegment(lower, elbow, handPosition, up, 0.1f * scale);
        SetBox(glove, handPosition, handRotation, new Vector3(0.14f, 0.11f, 0.18f) * scale);
    }

    void UpdateLeg(
        float side,
        Vector3 pelvisCenter,
        float stride,
        Vector3 right,
        Vector3 forward,
        Vector3 up,
        float scale)
    {
        Vector3 hip = pelvisCenter + right * (0.13f * side) - up * 0.03f;
        Vector3 foot = transform.position + right * (0.14f * side) + up * 0.1f + forward * stride;
        Vector3 knee = Vector3.Lerp(hip, foot, 0.5f) + forward * (0.06f + Mathf.Abs(stride) * 0.35f);
        Transform thigh = side < 0f ? leftThigh : rightThigh;
        Transform shin = side < 0f ? leftShin : rightShin;
        Transform boot = side < 0f ? leftBoot : rightBoot;
        SetSegment(thigh, hip, knee, up, 0.14f * scale);
        SetSegment(shin, knee, foot, up, 0.125f * scale);
        SetBox(boot, foot + forward * 0.055f, fallbackBodyRotation, new Vector3(0.17f, 0.11f, 0.28f) * scale);
    }

    void UpdateModelAvatar()
    {
        float deltaTime = Mathf.Max(0.0001f, Time.unscaledDeltaTime);
        Vector3 rootPosition = transform.position;
        Vector3 planarVelocity = (rootPosition - previousRootPosition) / deltaTime;
        planarVelocity = Vector3.ProjectOnPlane(planarVelocity, transform.up);
        if (planarVelocity.magnitude > 12f)
            planarVelocity = Vector3.zero;
        previousRootPosition = rootPosition;

        if (avatarAnimator != null && hasMovementSpeedParameter)
            avatarAnimator.SetFloat(movementSpeedParameter, planarVelocity.magnitude, 0.12f, deltaTime);

        if (!driveHumanoidHeadAndHands || rigReference == null)
            return;

        DriveBoneRotation(avatarHead, rigReference.networkHead, avatarHeadRotationOffset);

        GetPresentedRightHandPose(
            avatarRightHand != null ? avatarRightHand.position : transform.position,
            avatarInstance != null ? avatarInstance.transform.rotation : transform.rotation,
            out Vector3 rightHandPosition,
            out Quaternion rightHandRotation);
        GetPresentedLeftHandPose(
            avatarLeftHand != null ? avatarLeftHand.position : transform.position,
            avatarInstance != null ? avatarInstance.transform.rotation : transform.rotation,
            rightHandPosition,
            rightHandRotation,
            out Vector3 leftHandPosition,
            out Quaternion leftHandRotation);

        SolveArmIkToPose(
            avatarLeftUpperArm,
            avatarLeftForearm,
            avatarLeftHand,
            leftHandPosition,
            leftHandRotation,
            avatarLeftHandRotationOffset,
            -1f);
        SolveArmIkToPose(
            avatarRightUpperArm,
            avatarRightForearm,
            avatarRightHand,
            rightHandPosition,
            rightHandRotation,
            avatarRightHandRotationOffset,
            1f);
    }

    void HandleShotVisualRequested()
    {
        if (deathPresentationActive)
            return;

        if (avatarAnimator != null && hasShootTriggerParameter)
            avatarAnimator.SetTrigger(shootTriggerParameter);

        PlayRemoteWeaponShot();
    }

    void PlayRemoteWeaponShot()
    {
        if (networkIdentity != null && networkIdentity.isLocalPlayer)
            return;

        if ((!hasAppliedLoadout || appliedLoadout != playerHealth.loadout) && visualRoot != null &&
            visualRoot.gameObject.activeSelf)
        {
            RefreshWeaponVisual();
        }

        if (weaponMuzzle != null && remoteMuzzleFlashPrefab != null)
        {
            GameObject flash = Instantiate(
                remoteMuzzleFlashPrefab,
                weaponMuzzle.position,
                weaponMuzzle.rotation);
            float loadoutDurationMultiplier = appliedLoadout == WeaponLoadout.SMG
                ? 0.75f
                : appliedLoadout == WeaponLoadout.Marksman ? 1.4f : 1f;
            Destroy(flash, Mathf.Max(0.01f, remoteMuzzleFlashDuration * loadoutDurationMultiplier));
        }

        if (weaponShellEject == null || remoteShellPrefab == null)
            return;

        GameObject shell = Instantiate(
            remoteShellPrefab,
            weaponShellEject.position,
            weaponShellEject.rotation);
        SetLayerRecursively(shell.transform, gameObject.layer);

        Rigidbody shellRigidbody = shell.GetComponent<Rigidbody>();
        if (shellRigidbody == null)
            shellRigidbody = shell.AddComponent<Rigidbody>();

        if (shell.GetComponent<Collider>() == null)
        {
            SphereCollider shellCollider = shell.AddComponent<SphereCollider>();
            shellCollider.radius = 0.012f;
        }

        Vector3 ejectDirection = weaponShellEject.right + weaponShellEject.up * 0.35f;
        shellRigidbody.AddForce(
            ejectDirection.normalized * Mathf.Max(0f, remoteShellEjectForce),
            ForceMode.Impulse);
        shellRigidbody.AddTorque(
            Random.insideUnitSphere * Mathf.Max(0f, remoteShellTorque),
            ForceMode.Impulse);
        Destroy(shell, 4f);
    }

    void BeginDeathPresentation()
    {
        if (deathPresentationActive)
            return;

        deathPresentationActive = true;
        deathPresentationStartedAt = Time.unscaledTime;
        uint stableId = networkIdentity != null ? networkIdentity.netId : (uint)Mathf.Abs(GetInstanceID());
        deathFallSide = (stableId & 1u) == 0u ? 1f : -1f;

        if (avatarAnimator != null)
        {
            if (hasMovementSpeedParameter)
                avatarAnimator.SetFloat(movementSpeedParameter, 0f);

            if (avatarAnimator.gameObject.activeInHierarchy)
                avatarAnimator.Update(0f);
            avatarAnimator.enabled = false;
        }

        reloadPoseWeight = 0f;
        wasReloading = false;
        damageReactionActive = false;
        CurrentDamageReactionAmount = 0f;
    }

    void UpdateDeathPresentation()
    {
        float duration = Mathf.Max(0.05f, deathFallDuration);
        float progress = Mathf.Clamp01((Time.unscaledTime - deathPresentationStartedAt) / duration);
        float easedProgress = progress * progress * (3f - 2f * progress);
        Quaternion fallRotation = Quaternion.Euler(0f, 0f, deathFallSide * deathFallAngle);
        Vector3 groundOffset = Vector3.up * Mathf.Max(0f, deathGroundOffset);

        if (avatarInstance != null)
        {
            avatarInstance.transform.localPosition = Vector3.Lerp(
                avatarLocalPosition,
                avatarLocalPosition + groundOffset,
                easedProgress);
            avatarInstance.transform.localRotation = Quaternion.Slerp(
                Quaternion.Euler(avatarLocalEulerAngles),
                Quaternion.Euler(avatarLocalEulerAngles) * fallRotation,
                easedProgress);
            return;
        }

        if (visualRoot != null)
        {
            visualRoot.localPosition = Vector3.Lerp(Vector3.zero, groundOffset, easedProgress);
            visualRoot.localRotation = Quaternion.Slerp(Quaternion.identity, fallRotation, easedProgress);
        }
    }

    void ResetDeathPresentation()
    {
        deathPresentationActive = false;
        deathPresentationStartedAt = 0f;

        if (visualRoot != null)
        {
            visualRoot.localPosition = Vector3.zero;
            visualRoot.localRotation = Quaternion.identity;
        }

        if (avatarInstance != null)
        {
            avatarInstance.transform.localPosition = avatarLocalPosition;
            avatarInstance.transform.localRotation = Quaternion.Euler(avatarLocalEulerAngles);
            avatarInstance.transform.localScale = avatarLocalScale;
        }

        if (avatarAnimator != null)
        {
            avatarAnimator.enabled = true;
            avatarAnimator.Rebind();
            if (avatarAnimator.gameObject.activeInHierarchy)
                avatarAnimator.Update(0f);
        }

        previousRootPosition = transform.position;
        reloadPoseWeight = 0f;
        wasReloading = false;
        damageReactionActive = false;
        CurrentDamageReactionAmount = 0f;
    }

    Quaternion GetModelSpaceRotation(Transform avatarBone)
    {
        if (avatarBone == null || avatarInstance == null)
            return Quaternion.identity;

        return Quaternion.Inverse(avatarInstance.transform.rotation) * avatarBone.rotation;
    }

    static void DriveBoneRotation(
        Transform avatarBone,
        Transform networkTarget,
        Quaternion rotationOffset)
    {
        if (avatarBone != null && networkTarget != null)
            avatarBone.rotation = networkTarget.rotation * rotationOffset;
    }

    void SolveArmIk(
        Transform upperArm,
        Transform forearm,
        Transform hand,
        Transform handTarget,
        Quaternion handRotationOffset,
        float side)
    {
        if (handTarget == null)
            return;

        SolveArmIkToPose(
            upperArm,
            forearm,
            hand,
            handTarget.position,
            handTarget.rotation,
            handRotationOffset,
            side);
    }

    void SolveArmIkToPose(
        Transform upperArm,
        Transform forearm,
        Transform hand,
        Vector3 handTargetPosition,
        Quaternion handTargetRotation,
        Quaternion handRotationOffset,
        float side)
    {
        if (upperArm == null || forearm == null || hand == null)
            return;

        Vector3 shoulderPosition = upperArm.position;
        float upperLength = Vector3.Distance(shoulderPosition, forearm.position);
        float lowerLength = Vector3.Distance(forearm.position, hand.position);
        if (upperLength < 0.01f || lowerLength < 0.01f)
        {
            hand.rotation = handTargetRotation * handRotationOffset;
            return;
        }

        Vector3 toTarget = handTargetPosition - shoulderPosition;
        float rawDistance = toTarget.magnitude;
        if (rawDistance < 0.001f)
            return;

        Vector3 targetDirection = toTarget / rawDistance;
        float minimumReach = Mathf.Abs(upperLength - lowerLength) + 0.001f;
        float maximumReach = upperLength + lowerLength - 0.001f;
        float targetDistance = Mathf.Clamp(rawDistance, minimumReach, maximumReach);

        Vector3 modelUp = avatarInstance != null ? avatarInstance.transform.up : transform.up;
        Vector3 modelRight = avatarInstance != null ? avatarInstance.transform.right : transform.right;
        Vector3 modelForward = avatarInstance != null ? avatarInstance.transform.forward : transform.forward;
        Vector3 poleDirection = Vector3.ProjectOnPlane(
            modelForward * 0.45f - modelUp * 0.35f + modelRight * (0.35f * side),
            targetDirection);
        if (poleDirection.sqrMagnitude < 0.001f)
            poleDirection = Vector3.ProjectOnPlane(transform.forward, targetDirection);
        poleDirection.Normalize();

        float along = (upperLength * upperLength - lowerLength * lowerLength + targetDistance * targetDistance) /
                      (2f * targetDistance);
        float perpendicular = Mathf.Sqrt(Mathf.Max(0f, upperLength * upperLength - along * along));
        Vector3 elbowPosition = shoulderPosition + targetDirection * along + poleDirection * perpendicular;

        RotateBoneToward(upperArm, forearm.position - shoulderPosition, elbowPosition - shoulderPosition);
        Vector3 forearmPosition = forearm.position;
        RotateBoneToward(forearm, hand.position - forearmPosition, handTargetPosition - forearmPosition);
        hand.rotation = handTargetRotation * handRotationOffset;
    }

    static void RotateBoneToward(Transform bone, Vector3 currentDirection, Vector3 desiredDirection)
    {
        if (bone == null || currentDirection.sqrMagnitude < 0.0001f || desiredDirection.sqrMagnitude < 0.0001f)
            return;

        bone.rotation = Quaternion.FromToRotation(currentDirection, desiredDirection) * bone.rotation;
    }

    void RefreshVisibility()
    {
        if (visualRoot == null)
            return;

        bool isLocalView = networkIdentity != null && networkIdentity.isLocalPlayer;
        bool shouldShow = !isLocalView;
        if (visualRoot.gameObject.activeSelf != shouldShow)
            visualRoot.gameObject.SetActive(shouldShow);

        if (shouldShow)
            SetPresentationRenderersEnabled(true);
    }

    void SetPresentationRenderersEnabled(bool enabledState)
    {
        if (visualRoot == null)
            return;

        foreach (Renderer presentationRenderer in presentationRenderers)
        {
            if (presentationRenderer != null)
                presentationRenderer.enabled = enabledState;
        }
    }

    void HandleDeadStateChanged(PlayerHealth health, bool dead)
    {
        if (dead)
            BeginDeathPresentation();
        else
            ResetDeathPresentation();

        RefreshVisibility();
    }

    void FindLegacyRenderers()
    {
        Transform body = transform.Find("Body");
        Transform headTarget = transform.Find("Camera Offset/MainCamera/Head");
        if (body != null)
            legacyBodyRenderer = body.GetComponent<Renderer>();
        if (headTarget != null)
            legacyHeadRenderer = headTarget.GetComponent<Renderer>();
    }

    void SuppressLegacyPlaceholders()
    {
        if (!hideLegacyBodyAndHead || visualRoot == null || (avatarInstance == null && !fallbackBuilt))
            return;

        if (legacyBodyRenderer != null && legacyBodyRenderer.enabled)
            legacyBodyRenderer.enabled = false;
        if (legacyHeadRenderer != null && legacyHeadRenderer.enabled)
            legacyHeadRenderer.enabled = false;
    }

    void ApplyTeamColors()
    {
        if (playerHealth == null)
            return;

        Color teamColor = playerHealth.team == PlayerTeam.Red ? redTeamColor : blueTeamColor;
        float protectionBlend = 0f;
        if (playerHealth.isRespawnProtected)
        {
            float pulse = 0.5f + Mathf.Sin(Time.unscaledTime * Mathf.Max(0f, spawnProtectionPulseSpeed)) * 0.5f;
            protectionBlend = Mathf.Clamp01(spawnProtectionBlend) * Mathf.Lerp(0.45f, 1f, pulse);
        }

        ApplyColor(teamRenderers, Color.Lerp(teamColor, spawnProtectionColor, protectionBlend));
        ApplyColor(uniformRenderers, Color.Lerp(uniformColor, spawnProtectionColor, protectionBlend));
        ApplyColor(equipmentRenderers, Color.Lerp(equipmentColor, spawnProtectionColor, protectionBlend));
        ApplyColor(visorRenderers, Color.Lerp(visorColor, spawnProtectionColor, protectionBlend));
        appliedTeam = playerHealth.team;
        appliedSpawnProtection = playerHealth.isRespawnProtected;
        hasAppliedTeam = true;
    }

    static void ApplyColor(List<Renderer> renderers, Color color)
    {
        MaterialPropertyBlock properties = new MaterialPropertyBlock();
        properties.SetColor(ColorProperty, color);
        properties.SetColor(BaseColorProperty, color);
        foreach (Renderer targetRenderer in renderers)
        {
            if (targetRenderer != null)
                targetRenderer.SetPropertyBlock(properties);
        }
    }

    static Vector3 GetHandPosition(Transform handTarget, Vector3 fallback)
    {
        return handTarget != null ? handTarget.position : fallback;
    }

    static Quaternion GetHandRotation(Transform handTarget, Quaternion fallback)
    {
        return handTarget != null ? handTarget.rotation : fallback;
    }

    static void SetBox(Transform part, Vector3 position, Quaternion rotation, Vector3 size)
    {
        if (part == null)
            return;

        part.SetPositionAndRotation(position, rotation);
        part.localScale = size;
    }

    static void SetSegment(Transform part, Vector3 start, Vector3 end, Vector3 up, float thickness)
    {
        if (part == null)
            return;

        Vector3 direction = end - start;
        float length = direction.magnitude;
        if (length < 0.001f)
        {
            part.gameObject.SetActive(false);
            return;
        }

        if (!part.gameObject.activeSelf)
            part.gameObject.SetActive(true);
        part.SetPositionAndRotation(Vector3.Lerp(start, end, 0.5f), Quaternion.LookRotation(direction / length, up));
        part.localScale = new Vector3(thickness, thickness, length);
    }

    static Shader FindLitShader()
    {
        Shader shader = GraphicsSettings.currentRenderPipeline == null
            ? Shader.Find("Standard")
            : Shader.Find("Universal Render Pipeline/Lit");
        if (shader == null)
            shader = Shader.Find("Standard");
        return shader;
    }
}
