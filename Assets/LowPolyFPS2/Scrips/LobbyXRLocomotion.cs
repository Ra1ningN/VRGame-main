using Mirror;
using Unity.XR.CoreUtils;
using UnityEngine;
using UnityEngine.XR;

[RequireComponent(typeof(CharacterController))]
public class LobbyXRLocomotion : MonoBehaviour
{
    public float moveSpeed = 4f;
    public float sprintMultiplier = 1.35f;
    [Range(0f, 0.9f)] public float joystickDeadzone = 0.15f;

    private CharacterController characterController;
    private Camera playerCamera;
    private AudioListener audioListener;
    private XROrigin xrOrigin;
    private InputDevice leftController;
    private InputDevice rightController;
    private float verticalVelocity;
    private bool networkPlayerViewActive;

    void Awake()
    {
        characterController = GetComponent<CharacterController>();
        xrOrigin = GetComponent<XROrigin>();
        playerCamera = GetComponentInChildren<Camera>(true);
        if (playerCamera != null)
            audioListener = playerCamera.GetComponent<AudioListener>();
        UpdateBootstrapView(true);
    }

    void Update()
    {
        UpdateBootstrapView(false);
        if (networkPlayerViewActive || characterController == null || !characterController.enabled)
            return;

        TryReadLeftController(out Vector2 moveInput, out bool sprinting);
        if (moveInput.sqrMagnitude < joystickDeadzone * joystickDeadzone)
            moveInput = Vector2.zero;

        TryReadRightController(out Vector2 turnInput);
        float turn = Mathf.Abs(turnInput.x) >= joystickDeadzone ? turnInput.x : 0f;
        if (!Mathf.Approximately(turn, 0f))
        {
            float angle = turn * LocalGameplaySettings.SmoothTurnSpeed * Time.deltaTime;
            if (xrOrigin != null)
                xrOrigin.RotateAroundCameraUsingOriginUp(angle);
            else
                transform.Rotate(0f, angle, 0f, Space.World);
        }

        Vector3 forward = playerCamera != null ? playerCamera.transform.forward : transform.forward;
        Vector3 right = playerCamera != null ? playerCamera.transform.right : transform.right;
        forward = Vector3.ProjectOnPlane(forward, Vector3.up).normalized;
        right = Vector3.ProjectOnPlane(right, Vector3.up).normalized;

        Vector3 direction = Vector3.ClampMagnitude(forward * moveInput.y + right * moveInput.x, 1f);
        float speed = sprinting ? moveSpeed * sprintMultiplier : moveSpeed;
        if (characterController.isGrounded && verticalVelocity < 0f)
            verticalVelocity = -1f;
        else
            verticalVelocity += Physics.gravity.y * Time.deltaTime;

        Vector3 movement = direction * speed;
        movement.y = verticalVelocity;
        characterController.Move(movement * Time.deltaTime);
    }

    bool TryReadLeftController(out Vector2 moveInput, out bool sprinting)
    {
        if (!leftController.isValid)
            leftController = InputDevices.GetDeviceAtXRNode(XRNode.LeftHand);

        moveInput = Vector2.zero;
        sprinting = false;
        if (!leftController.isValid)
            return false;

        leftController.TryGetFeatureValue(CommonUsages.primary2DAxisClick, out sprinting);
        return leftController.TryGetFeatureValue(CommonUsages.primary2DAxis, out moveInput);
    }

    bool TryReadRightController(out Vector2 turnInput)
    {
        if (!rightController.isValid)
            rightController = InputDevices.GetDeviceAtXRNode(XRNode.RightHand);

        turnInput = Vector2.zero;
        return rightController.isValid &&
               rightController.TryGetFeatureValue(CommonUsages.primary2DAxis, out turnInput);
    }

    void UpdateBootstrapView(bool force)
    {
        bool shouldYield = NetworkClient.active &&
                           NetworkClient.localPlayer != null &&
                           NetworkClient.localPlayer.GetComponent<PlayerWaitController>() != null;
        if (!force && networkPlayerViewActive == shouldYield)
            return;

        networkPlayerViewActive = shouldYield;
        if (playerCamera != null)
            playerCamera.enabled = !shouldYield;
        if (audioListener != null)
            audioListener.enabled = !shouldYield;
        if (characterController != null)
            characterController.enabled = !shouldYield;

        if (!shouldYield)
            verticalVelocity = 0f;
    }
}
