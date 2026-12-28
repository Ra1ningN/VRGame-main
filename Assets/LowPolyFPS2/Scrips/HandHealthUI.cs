using TMPro;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit.Interactors;

public class WatchUI : MonoBehaviour
{
    [Header("UI References")]
    public TMP_Text healthText;
    public TMP_Text ammoText;

    private PlayerHealth playerHealth;
    private WeaponAmmo currentWeaponAmmo;
    private float nextFindTime;
    private float nextAmmoSourceCheckTime;
    private float reloadEndsAt = -1f;
    private float nextReloadRefreshAt;

    void Start()
    {
        if (ammoText != null)
        {
            ammoText.enableAutoSizing = true;
            ammoText.fontSizeMin = 10f;
        }

        TryFindLocalPlayerData();
    }

    void OnDestroy()
    {
        UnsubscribeHealth();
        UnsubscribeAmmo();
    }

    void Update()
    {
        if (playerHealth == null && Time.time >= nextFindTime)
        {
            nextFindTime = Time.time + 0.5f;
            TryFindLocalPlayerData();
        }

        if (Time.time >= nextAmmoSourceCheckTime)
        {
            nextAmmoSourceCheckTime = Time.time + 0.2f;
            UpdateHeldWeaponAmmoSource();
        }

        if (currentWeaponAmmo != null &&
            currentWeaponAmmo.isReloading &&
            Time.unscaledTime >= nextReloadRefreshAt)
        {
            nextReloadRefreshAt = Time.unscaledTime + 0.05f;
            RefreshAmmo();
        }
    }

    void TryFindLocalPlayerData()
    {
        PlayerHealth[] allHealth = FindObjectsOfType<PlayerHealth>();
        foreach (var health in allHealth)
        {
            if (health == null || !health.isLocalPlayer)
                continue;

            BindHealth(health);
            return;
        }
    }

    void BindHealth(PlayerHealth health)
    {
        if (playerHealth == health)
            return;

        UnsubscribeHealth();
        playerHealth = health;
        playerHealth.HealthChanged += HandleHealthChanged;
        playerHealth.DeadStateChanged += HandleDeadStateChanged;
        RefreshHealth();
    }

    void UnsubscribeHealth()
    {
        if (playerHealth == null)
            return;

        playerHealth.HealthChanged -= HandleHealthChanged;
        playerHealth.DeadStateChanged -= HandleDeadStateChanged;
    }

    void UpdateHeldWeaponAmmoSource()
    {
        XRDirectInteractor interactor = FindObjectOfType<XRDirectInteractor>();
        WeaponAmmo foundAmmo = null;

        if (interactor != null && interactor.hasSelection)
        {
            var interactable = interactor.GetOldestInteractableSelected();
            if (interactable != null)
                foundAmmo = interactable.transform.GetComponentInParent<WeaponAmmo>();
        }

        if (foundAmmo == null && playerHealth != null)
            foundAmmo = playerHealth.GetComponentInChildren<WeaponAmmo>(true);

        if (foundAmmo == currentWeaponAmmo)
            return;

        UnsubscribeAmmo();
        currentWeaponAmmo = foundAmmo;
        reloadEndsAt = -1f;

        if (currentWeaponAmmo != null)
            currentWeaponAmmo.AmmoChanged += HandleAmmoChanged;

        RefreshAmmo();
    }

    void UnsubscribeAmmo()
    {
        if (currentWeaponAmmo == null)
            return;

        currentWeaponAmmo.AmmoChanged -= HandleAmmoChanged;
    }

    void HandleHealthChanged(PlayerHealth health, int oldHealth, int newHealth)
    {
        RefreshHealth();
    }

    void HandleDeadStateChanged(PlayerHealth health, bool isDead)
    {
        RefreshHealth();
    }

    void HandleAmmoChanged(WeaponAmmo ammo)
    {
        if (ammo != null && ammo.isReloading)
        {
            if (reloadEndsAt < Time.unscaledTime)
                reloadEndsAt = Time.unscaledTime + Mathf.Max(0.1f, ammo.reloadTime);
        }
        else
            reloadEndsAt = -1f;

        RefreshAmmo();
    }

    void RefreshHealth()
    {
        if (healthText == null || playerHealth == null)
            return;

        healthText.text = playerHealth.isDead
            ? "DEAD"
            : $"HP: {playerHealth.currentHealth}/{playerHealth.maxHealth}";

        healthText.color = playerHealth.currentHealth <= 30 ? Color.red : Color.white;
    }

    void RefreshAmmo()
    {
        if (ammoText == null)
            return;

        if (currentWeaponAmmo == null)
        {
            ammoText.text = "-- / --";
            ammoText.color = Color.white;
            return;
        }

        PlayerHealth ammoOwner = currentWeaponAmmo.GetComponentInParent<PlayerHealth>();
        if (ammoOwner == null)
            ammoOwner = playerHealth;

        string weaponLabel = ammoOwner != null
            ? WeaponLoadoutCatalog.GetShortLabel(ammoOwner.loadout)
            : "AR";
        if (currentWeaponAmmo.isReloading)
        {
            if (reloadEndsAt < Time.unscaledTime)
                reloadEndsAt = Time.unscaledTime + Mathf.Max(0.1f, currentWeaponAmmo.reloadTime);

            float remaining = Mathf.Max(0f, reloadEndsAt - Time.unscaledTime);
            ammoText.text = $"{weaponLabel}  RELOAD {remaining:F1}s";
            ammoText.color = new Color(1f, 0.78f, 0.2f, 1f);
            return;
        }

        reloadEndsAt = -1f;
        bool empty = currentWeaponAmmo.currentAmmo <= 0;
        int lowAmmoThreshold = Mathf.Max(1, Mathf.CeilToInt(currentWeaponAmmo.maxAmmo * 0.2f));
        ammoText.text = empty
            ? $"{weaponLabel}  EMPTY  0 / {currentWeaponAmmo.reserveAmmo}"
            : $"{weaponLabel}  {currentWeaponAmmo.currentAmmo} / {currentWeaponAmmo.reserveAmmo}";
        ammoText.color = empty
            ? Color.red
            : currentWeaponAmmo.currentAmmo <= lowAmmoThreshold
                ? new Color(1f, 0.55f, 0.12f, 1f)
                : Color.white;
    }
}
