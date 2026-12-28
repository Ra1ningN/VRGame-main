using Mirror;
using UnityEngine;

public enum WeaponLoadout
{
    Rifle,
    SMG,
    Marksman
}

public enum WeaponFireMode
{
    SemiAutomatic,
    Automatic
}

public readonly struct WeaponLoadoutStats
{
    public readonly float Damage;
    public readonly float Range;
    public readonly float FullDamageDistance;
    public readonly float MinDamageMultiplier;
    public readonly float FireInterval;
    public readonly float FirstShotSpread;
    public readonly float SpreadPerShot;
    public readonly float MaxSpread;
    public readonly float SpreadRecoveryPerSecond;
    public readonly float MovementSpreadStartSpeed;
    public readonly float MovementSpreadFullSpeed;
    public readonly float MovementSpreadAtFullSpeed;
    public readonly int MagazineSize;
    public readonly int ReserveMagazineCount;
    public readonly float ReloadTime;
    public readonly WeaponFireMode FireMode;

    public int ReserveAmmo => MagazineSize * ReserveMagazineCount;
    public int RoundsPerMinute => Mathf.RoundToInt(60f / Mathf.Max(0.02f, FireInterval));
    public int CloseRangeBodyShotsToKill => Mathf.CeilToInt(100f / Mathf.Max(1f, Damage));

    public WeaponLoadoutStats(
        float damage,
        float range,
        float fullDamageDistance,
        float minDamageMultiplier,
        float fireInterval,
        float firstShotSpread,
        float spreadPerShot,
        float maxSpread,
        float spreadRecoveryPerSecond,
        float movementSpreadStartSpeed,
        float movementSpreadFullSpeed,
        float movementSpreadAtFullSpeed,
        int magazineSize,
        int reserveMagazineCount,
        float reloadTime,
        WeaponFireMode fireMode)
    {
        Damage = damage;
        Range = range;
        FullDamageDistance = fullDamageDistance;
        MinDamageMultiplier = minDamageMultiplier;
        FireInterval = fireInterval;
        FirstShotSpread = firstShotSpread;
        SpreadPerShot = spreadPerShot;
        MaxSpread = maxSpread;
        SpreadRecoveryPerSecond = spreadRecoveryPerSecond;
        MovementSpreadStartSpeed = movementSpreadStartSpeed;
        MovementSpreadFullSpeed = movementSpreadFullSpeed;
        MovementSpreadAtFullSpeed = movementSpreadAtFullSpeed;
        MagazineSize = magazineSize;
        ReserveMagazineCount = reserveMagazineCount;
        ReloadTime = reloadTime;
        FireMode = fireMode;
    }
}

public static class WeaponLoadoutCatalog
{
    public static WeaponLoadout Normalize(WeaponLoadout loadout)
    {
        return loadout == WeaponLoadout.SMG || loadout == WeaponLoadout.Marksman
            ? loadout
            : WeaponLoadout.Rifle;
    }

    public static WeaponLoadoutStats GetStats(WeaponLoadout loadout)
    {
        switch (Normalize(loadout))
        {
            case WeaponLoadout.SMG:
                return new WeaponLoadoutStats(
                    damage: 20f,
                    range: 65f,
                    fullDamageDistance: 11f,
                    minDamageMultiplier: 0.36f,
                    fireInterval: 0.082f,
                    firstShotSpread: 0.14f,
                    spreadPerShot: 0.19f,
                    maxSpread: 1.8f,
                    spreadRecoveryPerSecond: 0.9f,
                    movementSpreadStartSpeed: 0.75f,
                    movementSpreadFullSpeed: 5.5f,
                    movementSpreadAtFullSpeed: 1.75f,
                    magazineSize: 36,
                    reserveMagazineCount: 6,
                    reloadTime: 1.75f,
                    fireMode: WeaponFireMode.Automatic);

            case WeaponLoadout.Marksman:
                return new WeaponLoadoutStats(
                    damage: 52f,
                    range: 130f,
                    fullDamageDistance: 30f,
                    minDamageMultiplier: 0.7f,
                    fireInterval: 0.42f,
                    firstShotSpread: 0.02f,
                    spreadPerShot: 0.18f,
                    maxSpread: 0.75f,
                    spreadRecoveryPerSecond: 1.15f,
                    movementSpreadStartSpeed: 0.55f,
                    movementSpreadFullSpeed: 4.5f,
                    movementSpreadAtFullSpeed: 1.8f,
                    magazineSize: 12,
                    reserveMagazineCount: 6,
                    reloadTime: 2.45f,
                    fireMode: WeaponFireMode.SemiAutomatic);

            default:
                return new WeaponLoadoutStats(
                    damage: 26f,
                    range: 100f,
                    fullDamageDistance: 18f,
                    minDamageMultiplier: 0.55f,
                    fireInterval: 0.12f,
                    firstShotSpread: 0.06f,
                    spreadPerShot: 0.11f,
                    maxSpread: 1.2f,
                    spreadRecoveryPerSecond: 0.7f,
                    movementSpreadStartSpeed: 0.6f,
                    movementSpreadFullSpeed: 5f,
                    movementSpreadAtFullSpeed: 0.85f,
                    magazineSize: 30,
                    reserveMagazineCount: 6,
                    reloadTime: 2.1f,
                    fireMode: WeaponFireMode.Automatic);
        }
    }

    public static string GetDisplayName(WeaponLoadout loadout)
    {
        switch (Normalize(loadout))
        {
            case WeaponLoadout.SMG:
                return "Submachine Gun";
            case WeaponLoadout.Marksman:
                return "Marksman Rifle";
            default:
                return "Assault Rifle";
        }
    }

    public static string GetShortLabel(WeaponLoadout loadout)
    {
        switch (Normalize(loadout))
        {
            case WeaponLoadout.SMG:
                return "SMG";
            case WeaponLoadout.Marksman:
                return "DMR";
            default:
                return "AR";
        }
    }

    public static string GetDescription(WeaponLoadout loadout)
    {
        WeaponLoadout normalized = Normalize(loadout);
        WeaponLoadoutStats stats = GetStats(normalized);
        string role;
        switch (normalized)
        {
            case WeaponLoadout.SMG:
                role = "Close-range automatic";
                break;
            case WeaponLoadout.Marksman:
                role = "Long-range semi-auto";
                break;
            default:
                role = "Balanced automatic";
                break;
        }

        return $"{role} | {stats.Damage:0} damage | {stats.RoundsPerMinute} RPM | " +
               $"{stats.MagazineSize} rounds | {stats.CloseRangeBodyShotsToKill} body shots";
    }

    public static void Apply(GameObject player, WeaponLoadout requestedLoadout)
    {
        if (player == null)
            return;

        WeaponLoadout loadout = Normalize(requestedLoadout);
        WeaponLoadoutStats stats = GetStats(loadout);
        PlayerNetworkRelay relay = player.GetComponent<PlayerNetworkRelay>();
        WeaponAmmo ammo = player.GetComponentInChildren<WeaponAmmo>(true);
        VRGunShooter[] shooters = player.GetComponentsInChildren<VRGunShooter>(true);

        float hapticAmplitude;
        float hapticDuration;
        float tracerWidth;
        float shotVolume;
        Vector2 shotPitchRange;
        float shotMaxDistance;
        float muzzleFlashDuration;
        float shellEjectForce;
        float shellTorque;

        switch (loadout)
        {
            case WeaponLoadout.SMG:
                hapticAmplitude = 0.32f;
                hapticDuration = 0.045f;
                tracerWidth = 0.025f;
                shotVolume = 0.76f;
                shotPitchRange = new Vector2(1.08f, 1.16f);
                shotMaxDistance = 38f;
                muzzleFlashDuration = 0.045f;
                shellEjectForce = 2.9f;
                shellTorque = 5f;
                break;
            case WeaponLoadout.Marksman:
                hapticAmplitude = 0.55f;
                hapticDuration = 0.08f;
                tracerWidth = 0.045f;
                shotVolume = 1f;
                shotPitchRange = new Vector2(0.86f, 0.94f);
                shotMaxDistance = 60f;
                muzzleFlashDuration = 0.1f;
                shellEjectForce = 2.2f;
                shellTorque = 3f;
                break;
            default:
                hapticAmplitude = 0.42f;
                hapticDuration = 0.055f;
                tracerWidth = 0.035f;
                shotVolume = 0.9f;
                shotPitchRange = new Vector2(0.96f, 1.04f);
                shotMaxDistance = 45f;
                muzzleFlashDuration = 0.08f;
                shellEjectForce = 2.5f;
                shellTorque = 4f;
                break;
        }

        ConfigureRelay(relay, stats);
        if (relay != null)
        {
            relay.tracerWidth = tracerWidth;
            relay.shotVolume = shotVolume;
            relay.shotPitchRange = shotPitchRange;
            relay.shotMaxDistance = shotMaxDistance;
        }

        if (ammo != null)
        {
            ammo.reloadTime = stats.ReloadTime;
            if (NetworkServer.active)
                ammo.ConfigureLoadout(stats.MagazineSize, stats.ReserveAmmo, stats.ReloadTime);
        }

        foreach (VRGunShooter shooter in shooters)
        {
            if (shooter == null)
                continue;

            shooter.fireRate = relay != null ? relay.fireInterval : shooter.fireRate;
            shooter.fireMode = stats.FireMode;
            shooter.shotHapticAmplitude = hapticAmplitude;
            shooter.shotHapticDuration = hapticDuration;
            shooter.muzzleFlashDuration = muzzleFlashDuration;
            shooter.shellEjectForce = shellEjectForce;
            shooter.shellTorque = shellTorque;
        }
    }

    static void ConfigureRelay(
        PlayerNetworkRelay relay,
        WeaponLoadoutStats stats)
    {
        if (relay == null)
            return;

        relay.damage = stats.Damage;
        relay.range = stats.Range;
        relay.fullDamageDistance = stats.FullDamageDistance;
        relay.minDamageMultiplier = stats.MinDamageMultiplier;
        relay.fireInterval = stats.FireInterval;
        relay.firstShotSpread = stats.FirstShotSpread;
        relay.spreadPerShot = stats.SpreadPerShot;
        relay.maxSpread = stats.MaxSpread;
        relay.spreadRecoveryPerSecond = stats.SpreadRecoveryPerSecond;
        relay.movementSpreadStartSpeed = stats.MovementSpreadStartSpeed;
        relay.movementSpreadFullSpeed = stats.MovementSpreadFullSpeed;
        relay.movementSpreadAtFullSpeed = stats.MovementSpreadAtFullSpeed;
    }
}
