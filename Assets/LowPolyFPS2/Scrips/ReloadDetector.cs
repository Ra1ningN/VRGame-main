using UnityEngine;
using UnityEngine.InputSystem;

public class ReloadDetector : MonoBehaviour
{
    [Header("Input")]
    public InputActionReference gripAction;

    [Header("Detection")]
    public bool requireHandNearGun;
    public float reloadDistance = 0.25f;

    [Header("References")]
    public Transform gunTransform;

    [Header("Network")]
    public PlayerNetworkRelay playerRelay;

    private bool reloadTriggered;

    void Update()
    {
        if (LocalMatchStateOverlay.IsLocalPauseMenuOpen)
            return;

        if (gunTransform == null || playerRelay == null)
            return;

        float grip = XRControllerRuntimeSupport.ReadLeftGrip();
        if (gripAction != null && gripAction.action != null)
            grip = Mathf.Max(grip, gripAction.action.ReadValue<float>());

        if (grip < 0.2f)
        {
            reloadTriggered = false;
            return;
        }

        if (reloadTriggered || grip <= 0.75f)
            return;

        if (requireHandNearGun)
        {
            float distance = Vector3.Distance(transform.position, gunTransform.position);
            if (distance > reloadDistance)
                return;
        }

        reloadTriggered = true;
        playerRelay.CmdStartReload();
    }
}
