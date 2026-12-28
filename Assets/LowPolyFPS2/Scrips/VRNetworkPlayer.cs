using Mirror;
using System.Collections;
using System.Collections.Generic;
using TMPro;
using Unity.XR.CoreUtils;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using UnityEngine.XR.Interaction.Toolkit.Inputs;

[DefaultExecutionOrder(-10000)]
public class VRNetworkPlayer : NetworkBehaviour
{
    [Header("XR reference")]
    public XROrigin xrOrigin;

    [Header("Remote body visible to other players")]
    public GameObject remoteBodyPrefab;

    [Header("Hit Feedback")]
    public GameObject hitMarker;
    public float hitMarkerDuration = 1f;
    public Color normalHitMarkerColor = Color.white;
    public Color headshotHitMarkerColor = new Color(1f, 0.72f, 0.12f, 1f);
    public Color killHitMarkerColor = new Color(1f, 0.18f, 0.12f, 1f);

    [Header("Death Spectator")]
    public float spectatorDelay = 3f;
    [Min(0f)] public float spectatorViewForwardOffset = 0.16f;
    public float spectatorViewVerticalOffset = 0.02f;
    public Color deathOverlayInnerColor = new Color(0.45f, 0.45f, 0.45f, 0.55f);
    public Color deathOverlayOuterColor = new Color(0.85f, 0f, 0f, 0.82f);

    private bool localPlayerConfigured;
    private bool remoteBodySpawned;
    private bool healthSubscribed;
    private bool localDeathMode;
    private bool spectating;
    private bool gameplayInputEnabled = true;
    private bool locomotionInputEnabled = true;
    private bool pauseMenuOpen;
    private Coroutine hitMarkerRoutine;
    private Coroutine deathRoutine;
    private PlayerHealth playerHealth;
    private GameObject deathOverlay;
    private Texture2D deathOverlayTexture;
    private Camera spectatorCamera;
    private AudioListener spectatorAudioListener;
    private Transform spectatorTarget;
    private PlayerHealth spectatorTargetHealth;
    private float spectatorStartsAt;
    private Transform legacyBodyRoot;
    private Transform legacyHeadRoot;
    private Transform legacyLeftHandRoot;
    private Transform legacyRightHandRoot;

    public bool IsSpectating => localDeathMode && spectating;
    public PlayerHealth SpectatorTargetHealth => spectatorTargetHealth;

    public override void OnStartLocalPlayer()
    {
        base.OnStartLocalPlayer();
        ConfigureAsLocalPlayer();
        SubscribeHealthEvents();

        xrOrigin = GetComponent<XROrigin>();
        if (xrOrigin == null)
            xrOrigin = FindObjectOfType<XROrigin>();

        if (xrOrigin == null)
        {
            Debug.LogError("VRNetworkPlayer: No XROrigin found for local player.");
            return;
        }

        PlayerNetworkRelay relay = GetComponent<PlayerNetworkRelay>();
        WeaponAmmo ammo = GetComponent<WeaponAmmo>();
        VRGunShooter[] shooters = GetComponentsInChildren<VRGunShooter>(true);
        foreach (VRGunShooter shooter in shooters)
        {
            if (shooter == null)
                continue;

            shooter.Setup(
                relay,
                ammo
            );

            Debug.Log("VRGunShooter bound to local network player.");
        }

        ReloadDetector[] reloadDetectors = GetComponentsInChildren<ReloadDetector>(true);
        foreach (ReloadDetector reloadDetector in reloadDetectors)
        {
            if (reloadDetector == null)
                continue;

            reloadDetector.playerRelay = relay;

            if (reloadDetector.gunTransform == null && shooters.Length > 0 && shooters[0] != null)
                reloadDetector.gunTransform = shooters[0].transform;
        }
    }

    public override void OnStartClient()
    {
        base.OnStartClient();
        SubscribeHealthEvents();

        if (!isLocalPlayer && !isOwned)
            ConfigureRemotePlayer();
    }

    void OnDisable()
    {
        if (Application.isPlaying)
            XRIInputActionAssetGuard.DetachSharedActionManagers(
                gameObject,
                "VRNetworkPlayer.OnDisable",
                this);
    }

    void OnDestroy()
    {
        if (Application.isPlaying)
            XRIInputActionAssetGuard.DetachSharedActionManagers(
                gameObject,
                "VRNetworkPlayer.OnDestroy",
                this);
        UnsubscribeHealthEvents();
        DestroyDeathOverlay();

        if (spectatorCamera != null)
            Destroy(spectatorCamera.gameObject);
    }

    public override void OnStartAuthority()
    {
        base.OnStartAuthority();
    }

    void LateUpdate()
    {
        if (localDeathMode)
        {
            SetLegacyRigVisualsVisible(false);
            UpdateSpectatorCamera();
            return;
        }

        if (localPlayerConfigured || isLocalPlayer)
        {
            EnsureLocalCameraActive();
            SetLegacyRigVisualsVisible(playerHealth == null || !playerHealth.isDead);
            ApplyGameplayInputState();
        }
    }

    void ConfigureAsLocalPlayer()
    {
        localPlayerConfigured = true;
        EnsureControllerRuntimeSupport();
        XRIInputActionAssetGuard.EnableLocalXriActions(gameObject);
        SetXrTrackingAndUiEnabled(true);
        EnsureSpectatorInputs();
        ConfigureLocalPlayer();
        LogInputLifecycle("ConfigureAsLocalPlayer");
    }

    void ConfigureLocalPlayer()
    {
        SetCamerasEnabled(true);
        SetPlayerCanvasesEnabled(true);
        EnsureLocalCameraActive();
        SetLegacyRigVisualsVisible(playerHealth == null || !playerHealth.isDead);
        SetInputEnabled(true);
        gameplayInputEnabled = true;
        locomotionInputEnabled = true;
        ApplyGameplayInputState(true);
        LogInputLifecycle("ConfigureLocalPlayer");
    }

    void SubscribeHealthEvents()
    {
        if (healthSubscribed)
            return;

        playerHealth = GetComponent<PlayerHealth>();
        if (playerHealth == null)
            return;

        playerHealth.DeadStateChanged += HandleDeadStateChanged;
        healthSubscribed = true;

        if (playerHealth.isDead && (isLocalPlayer || localPlayerConfigured))
            HandleDeadStateChanged(playerHealth, true);
    }

    void UnsubscribeHealthEvents()
    {
        if (!healthSubscribed || playerHealth == null)
            return;

        playerHealth.DeadStateChanged -= HandleDeadStateChanged;
        healthSubscribed = false;
    }

    void HandleDeadStateChanged(PlayerHealth health, bool dead)
    {
        SetDeadCollisionState(dead);

        if (!(isLocalPlayer || localPlayerConfigured))
        {
            if (!dead)
                ConfigureRemotePlayer();

            return;
        }

        if (dead)
            BeginLocalDeathState();
        else
            EndLocalDeathState();
    }

    void BeginLocalDeathState()
    {
        localDeathMode = true;
        spectating = false;
        spectatorTarget = null;
        spectatorTargetHealth = null;
        spectatorStartsAt = Time.unscaledTime + Mathf.Max(0f, spectatorDelay);

        SetInputEnabled(false);
        SetCombatBehavioursEnabled(false);
        SetLocomotionBehavioursEnabled(false);
        SetLegacyRigVisualsVisible(false);

        Camera ownerCamera = GetPrimaryLocalCamera();
        SetCamerasEnabled(true);
        EnsureLocalCameraActive();
        CreateDeathOverlay(ownerCamera);

        if (deathRoutine != null)
            StopCoroutine(deathRoutine);

        deathRoutine = StartCoroutine(DeathSpectatorRoutine());
    }

    void EndLocalDeathState()
    {
        localDeathMode = false;
        spectating = false;
        spectatorTarget = null;
        spectatorTargetHealth = null;
        spectatorStartsAt = 0f;

        if (deathRoutine != null)
        {
            StopCoroutine(deathRoutine);
            deathRoutine = null;
        }

        DestroyDeathOverlay();
        DestroySpectatorCamera();
        ConfigureLocalPlayer();
    }

    IEnumerator DeathSpectatorRoutine()
    {
        yield return new WaitForSeconds(Mathf.Max(0f, spectatorDelay));

        if (!localDeathMode)
            yield break;

        StartSpectatingTeammate();
        deathRoutine = null;
    }

    void StartSpectatingTeammate()
    {
        spectating = true;
        SelectSpectatorTarget(1, false);
        UpdateSpectatorCamera();
    }

    void UpdateSpectatorCamera()
    {
        if (!spectating)
            return;

        if (spectatorTargetHealth == null || spectatorTargetHealth.isDead || spectatorTarget == null)
            SelectSpectatorTarget(1, false);

        if (spectatorTarget == null || !EnsureSpectatorCamera())
            return;

        Vector3 viewPosition =
            spectatorTarget.position +
            spectatorTarget.forward * Mathf.Max(0f, spectatorViewForwardOffset) +
            spectatorTarget.up * spectatorViewVerticalOffset;
        spectatorCamera.transform.SetPositionAndRotation(viewPosition, spectatorTarget.rotation);
    }

    public bool CycleSpectatorTarget(int direction)
    {
        if (!IsSpectating)
            return false;

        return SelectSpectatorTarget(direction, true);
    }

    public int GetSpectatorDelaySecondsRemaining()
    {
        if (!localDeathMode || spectating)
            return 0;

        return Mathf.Max(0, Mathf.CeilToInt(spectatorStartsAt - Time.unscaledTime));
    }

    bool SelectSpectatorTarget(int direction, bool cycleFromCurrent)
    {
        List<PlayerHealth> candidates = GetSpectatorCandidates();
        if (candidates.Count == 0)
        {
            spectatorTargetHealth = null;
            spectatorTarget = null;
            return false;
        }

        int step = direction < 0 ? -1 : 1;
        int currentIndex = cycleFromCurrent ? candidates.IndexOf(spectatorTargetHealth) : -1;
        int nextIndex = currentIndex < 0
            ? step > 0 ? 0 : candidates.Count - 1
            : (currentIndex + step + candidates.Count) % candidates.Count;

        spectatorTargetHealth = candidates[nextIndex];
        spectatorTarget = FindSpectatorViewTransform(spectatorTargetHealth.transform);
        if (spectatorTarget == null)
            spectatorTarget = spectatorTargetHealth.transform;

        return EnsureSpectatorCamera();
    }

    List<PlayerHealth> GetSpectatorCandidates()
    {
        if (playerHealth == null)
            playerHealth = GetComponent<PlayerHealth>();

        List<PlayerHealth> candidates = new List<PlayerHealth>();
        if (playerHealth == null)
            return candidates;

        foreach (PlayerHealth candidate in FindObjectsOfType<PlayerHealth>())
        {
            if (candidate == null || candidate == playerHealth || candidate.isDead)
                continue;

            if (candidate.team == playerHealth.team)
                candidates.Add(candidate);
        }

        candidates.Sort((left, right) => left.netId.CompareTo(right.netId));
        return candidates;
    }

    bool EnsureSpectatorCamera()
    {
        if (spectatorCamera != null)
            return true;

        Camera sourceCamera = GetPrimaryLocalCamera();
        if (sourceCamera == null)
            return false;

        SetCamerasEnabled(false);

        GameObject spectatorObject = new GameObject("LocalSpectatorCamera");
        spectatorCamera = spectatorObject.AddComponent<Camera>();
        spectatorCamera.CopyFrom(sourceCamera);
        VRPerformanceBootstrap.ConfigureXrCamera(spectatorCamera);
        spectatorCamera.nearClipPlane = Mathf.Min(sourceCamera.nearClipPlane, 0.03f);
        spectatorCamera.enabled = true;
        spectatorAudioListener = spectatorObject.AddComponent<AudioListener>();
        CreateDeathOverlay(spectatorCamera);
        return true;
    }

    Transform FindSpectatorViewTransform(Transform root)
    {
        VRRigReference rigReference = root.GetComponent<VRRigReference>();
        if (rigReference != null && rigReference.networkHead != null)
            return rigReference.networkHead;

        foreach (Camera targetCamera in root.GetComponentsInChildren<Camera>(true))
        {
            if (targetCamera != null)
                return targetCamera.transform;
        }

        foreach (Transform child in root.GetComponentsInChildren<Transform>(true))
        {
            if (child != null && child.name == "Head")
                return child;
        }

        return null;
    }

    Camera GetPrimaryLocalCamera()
    {
        Camera[] cameras = GetComponentsInChildren<Camera>(true);
        return cameras.Length > 0 ? cameras[0] : Camera.main;
    }

    void EnsureSpectatorInputs()
    {
        VRSpectatorInput vrInput = GetComponent<VRSpectatorInput>();
        if (vrInput == null)
            vrInput = gameObject.AddComponent<VRSpectatorInput>();
        vrInput.Initialize(this);
    }

    void CreateDeathOverlay(Camera targetCamera)
    {
        DestroyDeathOverlay();

        if (targetCamera == null)
            return;

        deathOverlay = new GameObject("DeathOverlay");
        deathOverlay.transform.SetParent(targetCamera.transform, false);
        deathOverlay.transform.localPosition = new Vector3(0f, 0f, 0.6f);
        deathOverlay.transform.localRotation = Quaternion.identity;

        Canvas canvas = deathOverlay.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace;
        canvas.worldCamera = targetCamera;
        canvas.sortingOrder = 1000;

        RectTransform canvasRect = canvas.GetComponent<RectTransform>();
        canvasRect.sizeDelta = new Vector2(1.8f, 1f);
        canvasRect.localScale = Vector3.one;

        RawImage overlayImage = deathOverlay.AddComponent<RawImage>();
        overlayImage.raycastTarget = false;
        deathOverlayTexture = CreateDeathOverlayTexture(256);
        overlayImage.texture = deathOverlayTexture;

        RectTransform imageRect = overlayImage.GetComponent<RectTransform>();
        imageRect.anchorMin = Vector2.zero;
        imageRect.anchorMax = Vector2.one;
        imageRect.offsetMin = Vector2.zero;
        imageRect.offsetMax = Vector2.zero;
    }

    Texture2D CreateDeathOverlayTexture(int size)
    {
        Texture2D texture = new Texture2D(size, size, TextureFormat.RGBA32, false);
        texture.wrapMode = TextureWrapMode.Clamp;

        Vector2 center = new Vector2((size - 1) * 0.5f, (size - 1) * 0.5f);
        float maxDistance = center.magnitude;

        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float distance = Vector2.Distance(new Vector2(x, y), center) / maxDistance;
                float edge = Mathf.SmoothStep(0.25f, 1f, distance);
                Color color = Color.Lerp(deathOverlayInnerColor, deathOverlayOuterColor, edge);
                texture.SetPixel(x, y, color);
            }
        }

        texture.Apply();
        return texture;
    }

    void DestroyDeathOverlay()
    {
        if (deathOverlay != null)
            Destroy(deathOverlay);

        if (deathOverlayTexture != null)
            Destroy(deathOverlayTexture);

        deathOverlay = null;
        deathOverlayTexture = null;
    }

    void DestroySpectatorCamera()
    {
        if (spectatorAudioListener != null)
            spectatorAudioListener.enabled = false;

        if (spectatorCamera != null)
            Destroy(spectatorCamera.gameObject);

        spectatorAudioListener = null;
        spectatorCamera = null;
    }

    void SetDeadCollisionState(bool dead)
    {
        CharacterController characterController = GetComponent<CharacterController>();
        if (characterController != null)
            characterController.enabled = !dead;

        foreach (Collider collider in GetComponentsInChildren<Collider>(true))
        {
            if (collider == null || collider is CharacterController)
                continue;

            if (IsBodyOrHeadTransform(collider.transform))
                collider.enabled = !dead;
        }
    }

    bool IsBodyOrHeadTransform(Transform target)
    {
        while (target != null && target != transform)
        {
            string objectName = target.name;
            if (objectName == "Head" || objectName == "Body")
                return true;

            target = target.parent;
        }

        return false;
    }

    void ConfigureRemotePlayer()
    {
        if (localPlayerConfigured ||
            (NetworkClient.active && (isLocalPlayer || isOwned || NetworkClient.localPlayer == netIdentity)))
        {
            Debug.LogWarning(
                $"VRNetworkPlayer refused ConfigureRemotePlayer on local player '{name}' " +
                $"frame={Time.frameCount} netId={netId} isLocalPlayer={isLocalPlayer} isOwned={isOwned}.",
                this);
            return;
        }

        XRControllerRuntimeSupport controllerSupport = GetComponent<XRControllerRuntimeSupport>();
        XRIInputActionAssetGuard.DetachSharedActionManagers(
            gameObject,
            "VRNetworkPlayer.ConfigureRemotePlayer",
            this);

        if (controllerSupport != null)
            controllerSupport.ConfigureForRemotePlayer();

        VRHeadCollisionGuard headCollisionGuard = GetComponent<VRHeadCollisionGuard>();
        if (headCollisionGuard != null)
            headCollisionGuard.ConfigureForRemotePlayer();

        SetXrTrackingAndUiEnabled(false);
        SetLegacyRigVisualsVisible(false);
        SetCamerasEnabled(false);
        SetPlayerCanvasesEnabled(false);
        SetInputEnabled(false);
        SetCombatBehavioursEnabled(false);
        SetLocomotionBehavioursEnabled(false);

        if (!remoteBodySpawned && remoteBodyPrefab != null)
        {
            Instantiate(remoteBodyPrefab, transform);
            remoteBodySpawned = true;
        }

        LogInputLifecycle("ConfigureRemotePlayer");
    }

    void SetPlayerCanvasesEnabled(bool enabledState)
    {
        foreach (Canvas playerCanvas in GetComponentsInChildren<Canvas>(true))
        {
            if (playerCanvas != null)
                playerCanvas.enabled = enabledState;
        }
    }

    void ApplyGameplayInputState(bool force = false)
    {
        bool playerAlive = playerHealth == null || !playerHealth.isDead;
        bool matchActive = TeamDeathmatchManager.IsGameplayActive();
        bool shouldEnableLocomotion = playerAlive && !pauseMenuOpen && matchActive;
        bool shouldEnableCombat = shouldEnableLocomotion;

        if (force || locomotionInputEnabled != shouldEnableLocomotion)
        {
            locomotionInputEnabled = shouldEnableLocomotion;
            SetLocomotionBehavioursEnabled(shouldEnableLocomotion);
        }

        if (force || gameplayInputEnabled != shouldEnableCombat)
        {
            gameplayInputEnabled = shouldEnableCombat;
            SetCombatBehavioursEnabled(shouldEnableCombat);
        }
    }

    public void SetPauseMenuOpen(bool open)
    {
        if (!(isLocalPlayer || localPlayerConfigured))
            return;

        pauseMenuOpen = open;
        ApplyGameplayInputState(true);
    }

    void SetCamerasEnabled(bool enabledState)
    {
        foreach (Camera playerCamera in GetComponentsInChildren<Camera>(true))
        {
            if (playerCamera == null)
                continue;

            if (enabledState)
            {
                ActivateHierarchy(playerCamera.transform);
                VRPerformanceBootstrap.ConfigureXrCamera(playerCamera);
            }

            playerCamera.enabled = enabledState;
        }

        foreach (AudioListener listener in GetComponentsInChildren<AudioListener>(true))
        {
            if (listener == null)
                continue;

            if (enabledState)
                ActivateHierarchy(listener.transform);

            listener.enabled = enabledState;
        }
    }

    void EnsureLocalCameraActive()
    {
        Camera[] cameras = GetComponentsInChildren<Camera>(true);
        if (cameras.Length == 0)
            return;

        for (int i = 0; i < cameras.Length; i++)
        {
            Camera playerCamera = cameras[i];
            if (playerCamera == null)
                continue;

            ActivateHierarchy(playerCamera.transform);
            VRPerformanceBootstrap.ConfigureXrCamera(playerCamera);
            playerCamera.enabled = true;

            if (i == 0 && playerCamera.tag != "MainCamera")
                playerCamera.tag = "MainCamera";
        }

        foreach (AudioListener listener in GetComponentsInChildren<AudioListener>(true))
        {
            if (listener == null)
                continue;

            ActivateHierarchy(listener.transform);
            listener.enabled = true;
        }
    }

    void ActivateHierarchy(Transform child)
    {
        while (child != null && child != transform.parent)
        {
            if (!child.gameObject.activeSelf)
                child.gameObject.SetActive(true);

            if (child == transform)
                break;

            child = child.parent;
        }
    }

    void SetLegacyRigVisualsVisible(bool localPlayerAlive)
    {
        CacheLegacyRigRoots();

        foreach (Renderer playerRenderer in GetComponentsInChildren<Renderer>(true))
        {
            if (playerRenderer == null)
                continue;

            Transform rendererTransform = playerRenderer.transform;
            if (legacyHeadRoot != null &&
                (rendererTransform == legacyHeadRoot || rendererTransform.IsChildOf(legacyHeadRoot)))
            {
                playerRenderer.enabled = false;
                continue;
            }

            if (legacyBodyRoot != null && rendererTransform == legacyBodyRoot)
            {
                playerRenderer.enabled = false;
                continue;
            }

            bool isLegacyHandVisual =
                (legacyLeftHandRoot != null &&
                 (rendererTransform == legacyLeftHandRoot || rendererTransform.IsChildOf(legacyLeftHandRoot))) ||
                (legacyRightHandRoot != null &&
                 (rendererTransform == legacyRightHandRoot || rendererTransform.IsChildOf(legacyRightHandRoot)));
            if (isLegacyHandVisual)
                playerRenderer.enabled = localPlayerAlive;
        }

        SetLegacyRigCollidersEnabled(localPlayerAlive);
    }

    void CacheLegacyRigRoots()
    {
        if (legacyBodyRoot == null)
            legacyBodyRoot = transform.Find("Body");

        Transform trackingSpace = transform.Find("Camera Offset");
        if (legacyLeftHandRoot == null && trackingSpace != null)
            legacyLeftHandRoot = trackingSpace.Find("Left Hand");
        if (legacyRightHandRoot == null && trackingSpace != null)
            legacyRightHandRoot = trackingSpace.Find("Right Hand");

        if (legacyLeftHandRoot == null && legacyBodyRoot != null)
            legacyLeftHandRoot = legacyBodyRoot.Find("Left Hand");
        if (legacyRightHandRoot == null && legacyBodyRoot != null)
            legacyRightHandRoot = legacyBodyRoot.Find("Right Hand");

        if (legacyHeadRoot == null)
        {
            legacyHeadRoot = transform.Find("Camera Offset/MainCamera/Head");
            if (legacyHeadRoot == null)
            {
                foreach (Transform candidate in GetComponentsInChildren<Transform>(true))
                {
                    if (candidate != null && candidate.name == "Head" && !IsInsideAvatarPresentation(candidate))
                    {
                        legacyHeadRoot = candidate;
                        break;
                    }
                }
            }
        }
    }

    void SetLegacyRigCollidersEnabled(bool localPlayerAlive)
    {
        if (legacyHeadRoot != null)
        {
            foreach (Collider collider in legacyHeadRoot.GetComponentsInChildren<Collider>(true))
            {
                if (collider != null)
                    collider.enabled = false;
            }
        }

        foreach (Transform handRoot in new[] { legacyLeftHandRoot, legacyRightHandRoot })
        {
            if (handRoot == null)
                continue;

            foreach (Collider collider in handRoot.GetComponentsInChildren<Collider>(true))
            {
                if (collider != null)
                    collider.enabled = localPlayerAlive;
            }
        }
    }

    bool IsInsideAvatarPresentation(Transform target)
    {
        while (target != null && target != transform)
        {
            if (target.name == "AvatarVisual" || target.name == "AvatarModel")
                return true;

            target = target.parent;
        }

        return false;
    }

    void SetInputEnabled(bool enabledState)
    {
        foreach (PlayerInput input in GetComponentsInChildren<PlayerInput>(true))
        {
            if (input != null)
                input.enabled = enabledState;
        }

        if (enabledState)
            XRIInputActionAssetGuard.EnableLocalXriActions(gameObject);

        LogInputLifecycle($"SetInputEnabled({enabledState})");
    }

    void LogInputLifecycle(string action)
    {
        Debug.Log(
            $"[PlayerInputFlow] {action} object='{name}' frame={Time.frameCount} " +
            $"netId={netId} isLocalPlayer={isLocalPlayer} isOwned={isOwned} " +
            $"localConfigured={localPlayerConfigured} gameplayActive={TeamDeathmatchManager.IsGameplayActive()} " +
            $"poseActions='{XRIInputActionAssetGuard.DescribePoseDrivers(gameObject)}' " +
            $"inputActionManagers='{XRIInputActionAssetGuard.DescribeManagers(gameObject)}'",
            this);
    }

    void SetCombatBehavioursEnabled(bool enabledState)
    {
        foreach (VRGunShooter shooter in GetComponentsInChildren<VRGunShooter>(true))
        {
            if (shooter != null)
                shooter.enabled = enabledState;
        }

        foreach (ReloadDetector reloadDetector in GetComponentsInChildren<ReloadDetector>(true))
        {
            if (reloadDetector != null)
                reloadDetector.enabled = enabledState;
        }

    }

    void SetLocomotionBehavioursEnabled(bool enabledState)
    {
        foreach (Behaviour behaviour in GetComponentsInChildren<Behaviour>(true))
        {
            if (behaviour == null || behaviour == this)
                continue;

            string typeName = behaviour.GetType().Name;
            if (typeName.Contains("MoveProvider") ||
                typeName.Contains("TurnProvider") ||
                typeName.Contains("JumpProvider") ||
                typeName.Contains("ClimbProvider") ||
                typeName.Contains("TeleportationProvider"))
            {
                behaviour.enabled = enabledState;
            }
        }

        if (enabledState)
            LocalGameplaySettings.ApplyToPlayer(gameObject, true);
    }

    void EnsureControllerRuntimeSupport()
    {
        XRControllerRuntimeSupport support = GetComponent<XRControllerRuntimeSupport>();
        if (support == null)
            support = gameObject.AddComponent<XRControllerRuntimeSupport>();

        support.ConfigureForLocalPlayer();

        VRHeadCollisionGuard headCollisionGuard = GetComponent<VRHeadCollisionGuard>();
        if (headCollisionGuard == null)
            headCollisionGuard = gameObject.AddComponent<VRHeadCollisionGuard>();

        headCollisionGuard.ConfigureForLocalPlayer(xrOrigin != null ? xrOrigin : GetComponent<XROrigin>());
    }

    void SetXrTrackingAndUiEnabled(bool enabledState)
    {
        foreach (Behaviour behaviour in GetComponentsInChildren<Behaviour>(true))
        {
            if (behaviour == null)
                continue;

            System.Type type = behaviour.GetType();
            string typeName = type.Name;
            string typeNamespace = type.Namespace ?? "";
            bool isTrackedPoseDriver = typeName.Contains("TrackedPoseDriver");
            bool isXrUiOrInteractor = typeNamespace.StartsWith("UnityEngine.XR", System.StringComparison.Ordinal) &&
                                      (typeName.Contains("Interactor") || typeName.Contains("Controller"));
            if (isTrackedPoseDriver || isXrUiOrInteractor)
                behaviour.enabled = enabledState;
        }
    }

    public void ShowHitMarker(bool killed = false, bool headshot = false)
    {
        if (hitMarker == null)
            hitMarker = FindChildGameObject("HitMarker");

        if (hitMarker == null)
            return;

        TMP_Text markerText = hitMarker.GetComponent<TMP_Text>();
        if (markerText != null)
        {
            markerText.text = killed ? "KILL" : headshot ? "HEAD" : "X";
            markerText.color = killed
                ? killHitMarkerColor
                : headshot ? headshotHitMarkerColor : normalHitMarkerColor;
            markerText.fontSize = killed ? 34f : headshot ? 30f : 48f;
            markerText.enableWordWrapping = false;
            markerText.overflowMode = TextOverflowModes.Overflow;
            markerText.alignment = TextAlignmentOptions.Center;
            markerText.raycastTarget = false;
        }

        if (hitMarkerRoutine != null)
            StopCoroutine(hitMarkerRoutine);

        hitMarkerRoutine = StartCoroutine(HitMarkerRoutine());
    }

    IEnumerator HitMarkerRoutine()
    {
        hitMarker.SetActive(true);
        yield return new WaitForSecondsRealtime(Mathf.Max(0.01f, hitMarkerDuration));
        hitMarker.SetActive(false);
        hitMarkerRoutine = null;
    }

    GameObject FindChildGameObject(string childName)
    {
        foreach (Transform child in GetComponentsInChildren<Transform>(true))
        {
            if (child != null && child.name == childName)
                return child.gameObject;
        }

        return null;
    }
}
