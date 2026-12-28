using TMPro;
using UnityEngine;
using Mirror;

public class GunAmmoUI : MonoBehaviour
{
    [Header("UI References")]
    public TMP_Text ammoText;

    private WeaponAmmo weaponAmmo;
    private PlayerHealth playerHealth;
    private float reloadEndsAt = -1f;
    private float nextReloadRefreshAt;

    void Start()
    {
        Canvas canvas = GetComponent<Canvas>();
        if (canvas != null && Camera.main != null)
            canvas.worldCamera = Camera.main;

        weaponAmmo = GetComponentInParent<WeaponAmmo>();
        playerHealth = GetComponentInParent<PlayerHealth>();

        if (ammoText != null)
        {
            ammoText.enableAutoSizing = true;
            ammoText.fontSizeMin = 10f;
        }

        NetworkBehaviour net = GetComponentInParent<NetworkBehaviour>();
        if (net != null && !net.isLocalPlayer)
        {
            gameObject.SetActive(false);
            return;
        }

        if (weaponAmmo != null)
            weaponAmmo.AmmoChanged += HandleAmmoChanged;

        RefreshAmmo();
    }

    void Update()
    {
        if (weaponAmmo == null || !weaponAmmo.isReloading || Time.unscaledTime < nextReloadRefreshAt)
            return;

        nextReloadRefreshAt = Time.unscaledTime + 0.05f;
        RefreshAmmo();
    }

    void OnDestroy()
    {
        if (weaponAmmo != null)
            weaponAmmo.AmmoChanged -= HandleAmmoChanged;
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

    void RefreshAmmo()
    {
        if (weaponAmmo == null || ammoText == null)
            return;

        string weaponLabel = playerHealth != null
            ? WeaponLoadoutCatalog.GetShortLabel(playerHealth.loadout)
            : "AR";
        if (weaponAmmo.isReloading)
        {
            if (reloadEndsAt < Time.unscaledTime)
                reloadEndsAt = Time.unscaledTime + Mathf.Max(0.1f, weaponAmmo.reloadTime);

            float remaining = Mathf.Max(0f, reloadEndsAt - Time.unscaledTime);
            ammoText.text = $"{weaponLabel}  RELOAD {remaining:F1}s";
            ammoText.color = new Color(1f, 0.78f, 0.2f, 1f);
            return;
        }

        reloadEndsAt = -1f;
        bool empty = weaponAmmo.currentAmmo <= 0;
        int lowAmmoThreshold = Mathf.Max(1, Mathf.CeilToInt(weaponAmmo.maxAmmo * 0.2f));
        ammoText.text = empty
            ? $"{weaponLabel}  EMPTY  0 / {weaponAmmo.reserveAmmo}"
            : $"{weaponLabel}  {weaponAmmo.currentAmmo} / {weaponAmmo.reserveAmmo}";
        ammoText.color = empty
            ? Color.red
            : weaponAmmo.currentAmmo <= lowAmmoThreshold
                ? new Color(1f, 0.55f, 0.12f, 1f)
                : Color.white;
    }
}
