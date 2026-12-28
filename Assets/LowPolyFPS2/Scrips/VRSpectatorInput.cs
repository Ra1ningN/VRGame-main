using UnityEngine;
using UnityEngine.InputSystem;

[DisallowMultipleComponent]
public class VRSpectatorInput : MonoBehaviour
{
    private VRNetworkPlayer networkPlayer;
    private InputAction previousTargetAction;
    private InputAction nextTargetAction;

    public void Initialize(VRNetworkPlayer owner)
    {
        networkPlayer = owner;
        EnsureActions();
    }

    void Awake()
    {
        if (networkPlayer == null)
            networkPlayer = GetComponent<VRNetworkPlayer>();
        EnsureActions();
    }

    void OnEnable()
    {
        EnsureActions();
        previousTargetAction.Enable();
        nextTargetAction.Enable();
    }

    void OnDisable()
    {
        previousTargetAction?.Disable();
        nextTargetAction?.Disable();
    }

    void OnDestroy()
    {
        previousTargetAction?.Dispose();
        nextTargetAction?.Dispose();
    }

    void Update()
    {
        if (networkPlayer == null || !networkPlayer.IsSpectating ||
            LocalMatchStateOverlay.IsLocalPauseMenuOpen)
        {
            return;
        }

        if (previousTargetAction.WasPressedThisFrame())
            networkPlayer.CycleSpectatorTarget(-1);
        else if (nextTargetAction.WasPressedThisFrame())
            networkPlayer.CycleSpectatorTarget(1);
    }

    void EnsureActions()
    {
        if (previousTargetAction != null)
            return;

        previousTargetAction = new InputAction("PreviousSpectatorTarget", InputActionType.Button);
        previousTargetAction.AddBinding("<XRController>{LeftHand}/primaryButton");

        nextTargetAction = new InputAction("NextSpectatorTarget", InputActionType.Button);
        nextTargetAction.AddBinding("<XRController>{RightHand}/primaryButton");
    }
}
