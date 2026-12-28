using System;
using System.Collections;
using Mirror;
using UnityEngine;

public class WeaponAmmo : NetworkBehaviour
{
    [Header("Ammo")]
    [SyncVar(hook = nameof(OnCurrentAmmoChanged))]
    public int currentAmmo = 30;

    [SyncVar]
    public int maxAmmo = 30;

    [SyncVar(hook = nameof(OnReserveAmmoChanged))]
    public int reserveAmmo = 90;

    [Header("Reload")]
    public float reloadTime = 2.1f;

    [SyncVar(hook = nameof(OnReloadingChanged))]
    public bool isReloading = false;

    public event Action<WeaponAmmo> AmmoChanged;
    public event Action<WeaponAmmo, bool> ReloadingChanged;

    public override void OnStartServer()
    {
        currentAmmo = Mathf.Clamp(currentAmmo, 0, maxAmmo);
        reserveAmmo = Mathf.Max(0, reserveAmmo);
        isReloading = false;
    }

    [Server]
    public bool Fire()
    {
        if (isReloading || currentAmmo <= 0)
            return false;

        currentAmmo--;
        return true;
    }

    [Server]
    public void StartReload()
    {
        if (isReloading || currentAmmo >= maxAmmo || reserveAmmo <= 0)
            return;

        StartCoroutine(ReloadRoutine());
    }

    [Server]
    IEnumerator ReloadRoutine()
    {
        isReloading = true;

        yield return new WaitForSeconds(reloadTime);

        if (!isReloading)
            yield break;

        int needed = maxAmmo - currentAmmo;
        int amount = Mathf.Min(needed, reserveAmmo);

        currentAmmo += amount;
        reserveAmmo -= amount;
        isReloading = false;
    }

    [Server]
    public void CancelReload()
    {
        isReloading = false;
    }

    [Server]
    public void RefillAll()
    {
        isReloading = false;
        currentAmmo = maxAmmo;
        reserveAmmo = Mathf.Max(reserveAmmo, maxAmmo * 6);
    }

    [Server]
    public void ConfigureLoadout(int magazineSize, int reserveSize, float configuredReloadTime)
    {
        isReloading = false;
        maxAmmo = Mathf.Max(1, magazineSize);
        currentAmmo = maxAmmo;
        reserveAmmo = Mathf.Max(0, reserveSize);
        reloadTime = Mathf.Max(0.1f, configuredReloadTime);
    }

    public bool CanFire()
    {
        return !isReloading && currentAmmo > 0;
    }

    public bool CanReload()
    {
        return !isReloading && currentAmmo < maxAmmo && reserveAmmo > 0;
    }

    void OnCurrentAmmoChanged(int oldValue, int newValue)
    {
        AmmoChanged?.Invoke(this);
    }

    void OnReserveAmmoChanged(int oldValue, int newValue)
    {
        AmmoChanged?.Invoke(this);
    }

    void OnReloadingChanged(bool oldValue, bool newValue)
    {
        ReloadingChanged?.Invoke(this, newValue);
        AmmoChanged?.Invoke(this);
    }
}
