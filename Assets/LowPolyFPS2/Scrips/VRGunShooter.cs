using UnityEngine;
using UnityEngine.InputSystem;

public class VRGunShooter : MonoBehaviour
{
    [Header("Shooting")]
    public float fireRate = 0.15f;
    public WeaponFireMode fireMode = WeaponFireMode.Automatic;
    public bool autoReloadOnEmpty = true;
    [Range(0.1f, 1f)]
    public float triggerPressThreshold = 0.7f;
    [Range(0f, 0.9f)]
    public float triggerReleaseThreshold = 0.25f;
    public float shellEjectForce = 2.5f;
    public float shellEjectUpForce = 0.5f;
    public float shellTorque = 4f;

    [Header("References")]
    public Transform firePoint;

    [Header("Input")]
    public InputActionReference triggerAction;

    [Header("Effects")]
    public GameObject muzzleFlashPrefab;
    public float muzzleFlashDuration = 0.08f;

    [Header("Shell")]
    public GameObject shellPrefab;
    public Transform shellEjectPoint;

    [Header("VR Feedback")]
    [Range(0f, 1f)]
    public float shotHapticAmplitude = 0.42f;
    public float shotHapticDuration = 0.055f;
    [Range(0f, 1f)]
    public float emptyHapticAmplitude = 0.12f;
    public float emptyHapticDuration = 0.025f;
    public float emptyFeedbackCooldown = 0.35f;
    [Range(0f, 1f)]
    public float reloadStartHapticAmplitude = 0.16f;
    [Range(0f, 1f)]
    public float reloadCompleteHapticAmplitude = 0.28f;

    [Header("Network")]
    public PlayerNetworkRelay networkRelay;
    public WeaponAmmo weaponAmmo;

    private float nextFireTime;
    private bool reloadRequestedForEmpty;
    private bool semiAutomaticTriggerArmed = true;
    private float nextEmptyFeedbackTime;
    private WeaponAmmo subscribedAmmo;
    private int ammoBeforeReload = -1;

    public bool IsAutomatic => fireMode == WeaponFireMode.Automatic;

    void Update()
    {
        if (LocalMatchStateOverlay.IsLocalPauseMenuOpen)
            return;

        if (networkRelay == null || weaponAmmo == null || firePoint == null)
            return;

        float trigger = XRControllerRuntimeSupport.ReadRightTrigger();
        if (triggerAction != null && triggerAction.action != null)
            trigger = Mathf.Max(trigger, triggerAction.action.ReadValue<float>());

        if (!TryConsumeTriggerPull(trigger, Time.time >= nextFireTime))
            return;

        TryShoot();
    }

    public bool TryConsumeTriggerPull(float triggerValue, bool timingReady)
    {
        float pressThreshold = Mathf.Clamp01(triggerPressThreshold);
        float releaseThreshold = Mathf.Min(pressThreshold - 0.01f, Mathf.Clamp01(triggerReleaseThreshold));

        if (triggerValue <= releaseThreshold)
            semiAutomaticTriggerArmed = true;

        if (triggerValue < pressThreshold || !timingReady)
            return false;

        if (!IsAutomatic)
        {
            if (!semiAutomaticTriggerArmed)
                return false;

            semiAutomaticTriggerArmed = false;
        }

        return true;
    }

    public bool TryShoot()
    {
        if (firePoint == null)
            return false;

        return TryShoot(firePoint.forward);
    }

    public bool TryShoot(Vector3 shotDirection)
    {
        if (LocalMatchStateOverlay.IsLocalPauseMenuOpen)
            return false;

        if (!TeamDeathmatchManager.IsGameplayActive())
            return false;

        if (networkRelay == null || weaponAmmo == null || firePoint == null)
            return false;

        if (Time.time < nextFireTime)
            return false;

        if (!weaponAmmo.CanFire())
        {
            if (!weaponAmmo.isReloading && weaponAmmo.currentAmmo <= 0)
                PlayEmptyFeedback();

            TryAutoReload();
            return false;
        }

        reloadRequestedForEmpty = false;

        if (shotDirection.sqrMagnitude < 0.0001f)
            shotDirection = firePoint.forward;

        nextFireTime = Time.time + GetFireInterval();
        PlayLocalEffects();
        networkRelay.CmdShoot(firePoint.position, shotDirection.normalized);
        return true;
    }

    float GetFireInterval()
    {
        if (networkRelay != null)
            return Mathf.Max(0.02f, networkRelay.fireInterval);

        return Mathf.Max(0.02f, fireRate);
    }

    void TryAutoReload()
    {
        if (!autoReloadOnEmpty || reloadRequestedForEmpty || networkRelay == null || weaponAmmo == null)
            return;

        if (weaponAmmo.currentAmmo > 0 || !weaponAmmo.CanReload())
            return;

        reloadRequestedForEmpty = true;
        networkRelay.CmdStartReload();
    }

    void PlayLocalEffects()
    {
        VRHapticFeedback.Pulse(UnityEngine.XR.XRNode.RightHand, shotHapticAmplitude, shotHapticDuration);

        if (networkRelay != null && firePoint != null)
            networkRelay.PlayLocalShotAudio(firePoint.position);

        if (firePoint != null && muzzleFlashPrefab != null)
        {
            GameObject flash = Instantiate(muzzleFlashPrefab, firePoint.position, firePoint.rotation);
            Destroy(flash, Mathf.Max(0.01f, muzzleFlashDuration));
        }

        if (shellPrefab == null || shellEjectPoint == null)
            return;

        GameObject shell = Instantiate(shellPrefab, shellEjectPoint.position, shellEjectPoint.rotation);
        Rigidbody rb = shell.GetComponent<Rigidbody>();
        if (rb == null)
            rb = shell.AddComponent<Rigidbody>();

        if (shell.GetComponent<Collider>() == null)
        {
            SphereCollider collider = shell.AddComponent<SphereCollider>();
            collider.radius = 0.015f;
        }

        Vector3 ejectDirection = shellEjectPoint.right + Vector3.up * shellEjectUpForce;
        rb.AddForce(ejectDirection.normalized * shellEjectForce, ForceMode.Impulse);
        rb.AddTorque(Random.insideUnitSphere * shellTorque, ForceMode.Impulse);

        Destroy(shell, 5f);
    }

    void PlayEmptyFeedback()
    {
        if (Time.unscaledTime < nextEmptyFeedbackTime)
            return;

        nextEmptyFeedbackTime = Time.unscaledTime + Mathf.Max(0.05f, emptyFeedbackCooldown);
        GameplayAudioFeedback.Play(GameplayAudioCue.EmptyMagazine, 0.62f);
        VRHapticFeedback.Pulse(
            UnityEngine.XR.XRNode.RightHand,
            emptyHapticAmplitude,
            emptyHapticDuration);
    }

    void HandleReloadingChanged(WeaponAmmo ammo, bool reloading)
    {
        if (ammo == null || ammo != subscribedAmmo)
            return;

        if (reloading)
            ammoBeforeReload = ammo.currentAmmo;
        else if (ammoBeforeReload < 0 || ammo.currentAmmo <= ammoBeforeReload)
        {
            ammoBeforeReload = -1;
            return;
        }

        VRHapticFeedback.Pulse(
            UnityEngine.XR.XRNode.RightHand,
            reloading ? reloadStartHapticAmplitude : reloadCompleteHapticAmplitude,
            reloading ? 0.035f : 0.06f);

        if (!reloading)
            ammoBeforeReload = -1;
    }

    void UnsubscribeAmmo()
    {
        if (subscribedAmmo == null)
            return;

        subscribedAmmo.ReloadingChanged -= HandleReloadingChanged;
        subscribedAmmo = null;
        ammoBeforeReload = -1;
    }

    void OnDestroy()
    {
        UnsubscribeAmmo();
    }

    public void Setup(PlayerNetworkRelay relay, WeaponAmmo ammo)
    {
        UnsubscribeAmmo();
        networkRelay = relay;
        weaponAmmo = ammo;
        subscribedAmmo = ammo;
        if (subscribedAmmo != null)
            subscribedAmmo.ReloadingChanged += HandleReloadingChanged;
    }
}
