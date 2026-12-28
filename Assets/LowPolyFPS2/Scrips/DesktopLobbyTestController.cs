using System.Collections.Generic;
using Mirror;
using Unity.XR.CoreUtils;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.XR;
using UnityEngine.XR.Interaction.Toolkit.Inputs;
using UnityEngine.XR.Interaction.Toolkit.Interactors;
using UnityEngine.XR.Interaction.Toolkit.Locomotion.Movement;
using UnityEngine.XR.Interaction.Toolkit.Locomotion.Turning;

[DisallowMultipleComponent]
[RequireComponent(typeof(CharacterController))]
public sealed class DesktopLobbyTestController : MonoBehaviour
{
    public Transform cameraRoot;
    public Camera desktopCamera;
    public GameObject desktopPlayerVisual;
    public Renderer[] visualRenderers;

    [Header("Movement")]
    public float moveSpeed = 4.2f;
    public float mouseSensitivity = 0.12f;
    public float cameraHeight = 1.62f;
    public float gravity = -18f;
    public bool requireRightMouseForLook = true;
    public bool hideLocalVisualRenderers = true;

    [Header("Team Colors")]
    public Color redTeamColor = new Color(0.82f, 0.08f, 0.055f, 1f);
    public Color blueTeamColor = new Color(0.055f, 0.24f, 0.88f, 1f);

    static readonly int ColorProperty = Shader.PropertyToID("_Color");
    static readonly int BaseColorProperty = Shader.PropertyToID("_BaseColor");

    readonly List<Renderer> cachedRenderers = new List<Renderer>();
    PlayerWaitController lobbyPlayer;
    CharacterController characterController;
    AudioListener desktopAudioListener;
    bool useDesktopPresentation;
    bool hasLocalControl;
    float cameraPitch;
    float verticalVelocity;
    PlayerTeam appliedTeam;
    bool hasAppliedTeam;

    public bool UseDesktopPresentation => useDesktopPresentation;
    public bool HasLocalDesktopControl => useDesktopPresentation && hasLocalControl;

    void Awake()
    {
        CacheReferences();
        EnsureDesktopRig();
        RefreshPresentation();
    }

    void Update()
    {
        if (!useDesktopPresentation)
            return;

        RefreshPresentation();
        if (!hasLocalControl)
            return;

        UpdateMouseLook();
        UpdateMovement();
    }

    void LateUpdate()
    {
        RefreshPresentation();
    }

    public void ConfigureForLobbyPlayer(bool localControl, bool desktopMode)
    {
        CacheReferences();
        EnsureDesktopRig();

        hasLocalControl = localControl && desktopMode;
        useDesktopPresentation = desktopMode;

        if (hasLocalControl)
        {
            Cursor.visible = true;
            Cursor.lockState = CursorLockMode.None;
            cameraPitch = cameraRoot != null ? NormalizeAngle(cameraRoot.localEulerAngles.x) : 0f;
            DisableOtherAudioListeners();
            IsolateLocalXrComponents();
        }

        RefreshPresentation();
    }

    public static bool ShouldUseDesktopPresentation(PlayerWaitController player)
    {
        return player != null && PlayerWaitController.ShouldUseDesktopLobbyMode(player.localControlMode);
    }

    void CacheReferences()
    {
        if (lobbyPlayer == null)
            lobbyPlayer = GetComponent<PlayerWaitController>();
        if (characterController == null)
            characterController = GetComponent<CharacterController>();
        if (cameraRoot == null)
        {
            Transform existingRoot = transform.Find("DesktopCameraRoot");
            if (existingRoot != null)
                cameraRoot = existingRoot;
        }
        if (desktopCamera == null && cameraRoot != null)
            desktopCamera = cameraRoot.GetComponentInChildren<Camera>(true);
        if (desktopCamera != null && desktopAudioListener == null)
            desktopAudioListener = desktopCamera.GetComponent<AudioListener>();
    }

    void EnsureDesktopRig()
    {
        if (cameraRoot == null)
        {
            GameObject rootObject = new GameObject("DesktopCameraRoot");
            cameraRoot = rootObject.transform;
            cameraRoot.SetParent(transform, false);
        }

        cameraRoot.localPosition = new Vector3(0f, Mathf.Max(0.1f, cameraHeight), 0f);
        if (desktopCamera == null)
        {
            GameObject cameraObject = new GameObject("DesktopCamera");
            cameraObject.transform.SetParent(cameraRoot, false);
            desktopCamera = cameraObject.AddComponent<Camera>();
        }

        desktopCamera.transform.localPosition = Vector3.zero;
        desktopCamera.transform.localRotation = Quaternion.identity;
        desktopCamera.nearClipPlane = 0.05f;
        desktopCamera.fieldOfView = 72f;
        desktopCamera.stereoTargetEye = StereoTargetEyeMask.None;
        desktopCamera.tag = "MainCamera";

        if (desktopAudioListener == null)
            desktopAudioListener = desktopCamera.GetComponent<AudioListener>();
        if (desktopAudioListener == null)
            desktopAudioListener = desktopCamera.gameObject.AddComponent<AudioListener>();

        EnsureDesktopVisual();
    }

    void EnsureDesktopVisual()
    {
        if (desktopPlayerVisual == null)
        {
            Transform existingVisual = transform.Find("DesktopVisual");
            if (existingVisual == null)
                existingVisual = transform.Find("DesktopPlayerVisual");

            desktopPlayerVisual = existingVisual != null ? existingVisual.gameObject : null;
        }

        if (desktopPlayerVisual == null)
        {
            desktopPlayerVisual = new GameObject("DesktopVisual");
            desktopPlayerVisual.transform.SetParent(transform, false);

            GameObject capsule = GameObject.CreatePrimitive(PrimitiveType.Capsule);
            capsule.name = "Capsule";
            capsule.transform.SetParent(desktopPlayerVisual.transform, false);
            capsule.transform.localPosition = new Vector3(0f, 0.9f, 0f);
            capsule.transform.localScale = new Vector3(0.7f, 0.9f, 0.7f);
            Destroy(capsule.GetComponent<Collider>());
        }

        desktopPlayerVisual.transform.localPosition = Vector3.zero;
        desktopPlayerVisual.transform.localRotation = Quaternion.identity;
        desktopPlayerVisual.transform.localScale = Vector3.one;
        CacheVisualRenderers();
    }

    void CacheVisualRenderers()
    {
        cachedRenderers.Clear();
        if (visualRenderers != null)
        {
            foreach (Renderer renderer in visualRenderers)
                if (renderer != null && !cachedRenderers.Contains(renderer))
                    cachedRenderers.Add(renderer);
        }

        if (desktopPlayerVisual == null)
            return;

        foreach (Renderer renderer in desktopPlayerVisual.GetComponentsInChildren<Renderer>(true))
            if (renderer != null && !cachedRenderers.Contains(renderer))
                cachedRenderers.Add(renderer);
    }

    void RefreshPresentation()
    {
        if (desktopPlayerVisual != null && desktopPlayerVisual.activeSelf != useDesktopPresentation)
            desktopPlayerVisual.SetActive(useDesktopPresentation);

        bool showVisualRenderers = useDesktopPresentation && (!hasLocalControl || !hideLocalVisualRenderers);
        foreach (Renderer renderer in cachedRenderers)
            if (renderer != null)
                renderer.enabled = showVisualRenderers;

        if (desktopCamera != null)
            desktopCamera.enabled = hasLocalControl;
        if (desktopAudioListener != null)
            desktopAudioListener.enabled = hasLocalControl;

        if (useDesktopPresentation && (!hasAppliedTeam || lobbyPlayer == null || appliedTeam != lobbyPlayer.team))
            ApplyTeamColor();
    }

    void UpdateMouseLook()
    {
        Mouse mouse = Mouse.current;
        if (mouse == null)
            return;

        if (requireRightMouseForLook && !mouse.rightButton.isPressed)
            return;

        Vector2 delta = mouse.delta.ReadValue();
        if (delta.sqrMagnitude <= 0.0001f)
            return;

        transform.Rotate(0f, delta.x * mouseSensitivity, 0f, Space.World);
        cameraPitch = Mathf.Clamp(cameraPitch - delta.y * mouseSensitivity, -75f, 75f);
        if (cameraRoot != null)
            cameraRoot.localRotation = Quaternion.Euler(cameraPitch, 0f, 0f);
    }

    void UpdateMovement()
    {
        Keyboard keyboard = Keyboard.current;
        if (keyboard == null || characterController == null || !characterController.enabled)
            return;

        Vector2 input = Vector2.zero;
        if (keyboard.wKey.isPressed)
            input.y += 1f;
        if (keyboard.sKey.isPressed)
            input.y -= 1f;
        if (keyboard.dKey.isPressed)
            input.x += 1f;
        if (keyboard.aKey.isPressed)
            input.x -= 1f;

        input = Vector2.ClampMagnitude(input, 1f);
        Vector3 direction = transform.forward * input.y + transform.right * input.x;

        if (characterController.isGrounded && verticalVelocity < 0f)
            verticalVelocity = -1f;
        else
            verticalVelocity += gravity * Time.deltaTime;

        Vector3 velocity = direction * moveSpeed;
        velocity.y = verticalVelocity;
        characterController.Move(velocity * Time.deltaTime);
    }

    void IsolateLocalXrComponents()
    {
        XRIInputActionAssetGuard.DetachSharedActionManagers(
            gameObject,
            "DesktopLobbyTestController.ConfigureForDesktopPlayer",
            this);

        XRControllerRuntimeSupport support = GetComponent<XRControllerRuntimeSupport>();
        if (support != null)
            support.enabled = false;

        foreach (TrackedPoseDriver driver in GetComponentsInChildren<TrackedPoseDriver>(true))
            if (driver != null)
                driver.enabled = false;

        foreach (InputActionManager manager in GetComponentsInChildren<InputActionManager>(true))
            if (manager != null)
                manager.enabled = false;

        foreach (LobbyXRLocomotion locomotion in GetComponentsInChildren<LobbyXRLocomotion>(true))
            if (locomotion != null)
                locomotion.enabled = false;

        foreach (ContinuousMoveProvider provider in GetComponentsInChildren<ContinuousMoveProvider>(true))
            if (provider != null)
                provider.enabled = false;

        foreach (ContinuousTurnProvider provider in GetComponentsInChildren<ContinuousTurnProvider>(true))
            if (provider != null)
                provider.enabled = false;

        foreach (SnapTurnProvider provider in GetComponentsInChildren<SnapTurnProvider>(true))
            if (provider != null)
                provider.enabled = false;

        foreach (XROrigin origin in GetComponentsInChildren<XROrigin>(true))
            if (origin != null)
                origin.enabled = false;

        foreach (XRBaseInteractor interactor in GetComponentsInChildren<XRBaseInteractor>(true))
            if (interactor != null)
                interactor.enabled = false;

        foreach (MonoBehaviour behaviour in GetComponentsInChildren<MonoBehaviour>(true))
        {
            if (behaviour == null || behaviour == this)
                continue;

            string typeName = behaviour.GetType().Name;
            if (typeName == "AnimateHandOnInput" ||
                typeName == "InputAnimatedHands" ||
                typeName.Contains("Interactor") ||
                typeName.Contains("InteractionGroup"))
                behaviour.enabled = false;
        }
    }

    void DisableOtherAudioListeners()
    {
        foreach (AudioListener listener in FindObjectsOfType<AudioListener>(true))
        {
            if (listener != null && listener != desktopAudioListener)
                listener.enabled = false;
        }
    }

    void ApplyTeamColor()
    {
        if (lobbyPlayer == null)
            return;

        Color teamColor = lobbyPlayer.team == PlayerTeam.Red ? redTeamColor : blueTeamColor;
        MaterialPropertyBlock properties = new MaterialPropertyBlock();
        properties.SetColor(ColorProperty, teamColor);
        properties.SetColor(BaseColorProperty, teamColor);
        foreach (Renderer renderer in cachedRenderers)
            if (renderer != null)
                renderer.SetPropertyBlock(properties);

        appliedTeam = lobbyPlayer.team;
        hasAppliedTeam = true;
    }

    static float NormalizeAngle(float angle)
    {
        return angle > 180f ? angle - 360f : angle;
    }
}
