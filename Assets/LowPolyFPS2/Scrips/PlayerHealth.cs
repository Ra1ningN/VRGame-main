using System;
using System.Collections;
using Mirror;
using Unity.XR.CoreUtils;
using UnityEngine;

public class PlayerHealth : NetworkBehaviour
{
    [Header("Health")]
    public int maxHealth = 100;
    public float respawnDelay = 3f;
    public float respawnProtectionTime = 2f;

    [Header("Team Deathmatch")]
    public bool autoAssignTeam = true;

    [SyncVar]
    public PlayerTeam team = PlayerTeam.Red;

    [SyncVar]
    public string displayName = "";

    [SyncVar(hook = nameof(OnLoadoutChanged))]
    public WeaponLoadout loadout = WeaponLoadout.Rifle;

    [SyncVar(hook = nameof(OnHealthChanged))]
    public int currentHealth = 100;

    [SyncVar(hook = nameof(OnDeadStateChanged))]
    public bool isDead = false;

    [SyncVar]
    public bool isRespawnProtected = false;

    [SyncVar]
    public int kills;

    [SyncVar]
    public int deaths;

    [SyncVar]
    Vector3 damagePresentationAttackerPosition;

    [SyncVar]
    bool damagePresentationHasAttacker;

    [SyncVar]
    float damagePresentationRatio;

    [SyncVar]
    bool damagePresentationHeadshot;

    [SyncVar]
    bool damagePresentationFatal;

    [SyncVar(hook = nameof(OnDamagePresentationSequenceChanged))]
    uint damagePresentationSequence;

    public event Action<PlayerHealth, int, int> HealthChanged;
    public event Action<PlayerHealth, bool> DeadStateChanged;
    public event Action<PlayerHealth, Vector3, bool, float, bool, bool> DamagePresentationRequested;

    private Coroutine respawnRoutine;
    private Coroutine protectionRoutine;
    private WeaponAmmo weaponAmmo;
    private PlayerHealth lastAttacker;
    private bool initialSpawnPositionPrepared;

    void Awake()
    {
        weaponAmmo = GetComponentInChildren<WeaponAmmo>();
    }

    public override void OnStartServer()
    {
        if (autoAssignTeam)
            team = GetBalancedTeam();

        int connectionId = connectionToClient != null ? connectionToClient.connectionId : (int)netId;
        displayName = PlayerIdentityUtility.SanitizeDisplayName(
            displayName,
            PlayerIdentityUtility.GetFallbackName(connectionId));

        currentHealth = Mathf.Max(1, maxHealth);
        isDead = false;
        isRespawnProtected = false;
        loadout = WeaponLoadoutCatalog.Normalize(loadout);
        WeaponLoadoutCatalog.Apply(gameObject, loadout);

        StartCoroutine(InitialSpawnRoutine());
    }

    public override void OnStartClient()
    {
        base.OnStartClient();
        WeaponLoadoutCatalog.Apply(gameObject, loadout);
    }

    [Server]
    public void TakeDamage(float damage, PlayerHealth attacker = null)
    {
        ApplyDamage(damage, attacker, false);
    }

    [Server]
    public void TakeHitDamage(float damage, PlayerHealth attacker, bool headshot)
    {
        ApplyDamage(damage, attacker, headshot);
    }

    [Server]
    void ApplyDamage(float damage, PlayerHealth attacker, bool headshot)
    {
        if (isDead || isRespawnProtected || damage <= 0f)
            return;

        if (TeamDeathmatchManager.IsMatchEnded())
            return;

        lastAttacker = attacker;

        int damageAmount = Mathf.RoundToInt(damage);
        currentHealth = Mathf.Max(0, currentHealth - damageAmount);
        bool fatal = currentHealth <= 0;
        bool hasAttacker = attacker != null && attacker != this;
        Vector3 attackerPosition = hasAttacker ? attacker.transform.position : transform.position;
        float damageRatio = damageAmount / (float)Mathf.Max(1, maxHealth);
        damagePresentationAttackerPosition = attackerPosition;
        damagePresentationHasAttacker = hasAttacker;
        damagePresentationRatio = damageRatio;
        damagePresentationHeadshot = headshot;
        damagePresentationFatal = fatal;
        damagePresentationSequence++;

        if (connectionToClient != null)
        {
            TargetPlayDamageFeedback(
                connectionToClient,
                fatal,
                hasAttacker,
                attackerPosition,
                damageRatio);
        }

        if (currentHealth <= 0)
            Die();
    }

    [Server]
    public void Heal(int amount)
    {
        if (isDead || amount <= 0)
            return;

        currentHealth = Mathf.Min(maxHealth, currentHealth + amount);
    }

    [Server]
    public void ResetMatchStats()
    {
        kills = 0;
        deaths = 0;
    }

    [Server]
    public void RecordKill()
    {
        kills++;
    }

    [Server]
    public void RecordDeath()
    {
        deaths++;
    }

    [Server]
    void Die()
    {
        if (isDead)
            return;

        currentHealth = 0;
        isDead = true;
        isRespawnProtected = false;
        Debug.Log($"Player {netId} died.");
        TeamDeathmatchManager.TryRegisterDeath(lastAttacker, this);
        lastAttacker = null;

        if (respawnRoutine != null)
            StopCoroutine(respawnRoutine);

        if (TeamDeathmatchManager.CanPlayersRespawn())
            respawnRoutine = StartCoroutine(RespawnRoutine());
    }

    [Server]
    public void Respawn()
    {
        PrepareForRound(true, true);
    }

    [Server]
    public void PrepareForRound(bool moveToSpawn, bool beginProtection)
    {
        if (respawnRoutine != null)
        {
            StopCoroutine(respawnRoutine);
            respawnRoutine = null;
        }

        StopRespawnProtection();
        currentHealth = Mathf.Max(1, maxHealth);
        isDead = false;
        RefillAmmo();
        if (moveToSpawn)
            MoveToRespawnPoint();
        if (beginProtection)
            StartRespawnProtection();
    }

    [Server]
    public void BeginRoundProtection()
    {
        if (!isDead)
            StartRespawnProtection();
    }

    [Server]
    public void CancelRespawnProtectionOnAttack()
    {
        if (isRespawnProtected)
            StopRespawnProtection();
    }

    [Server]
    public void HandleOutOfBounds()
    {
        if (isDead)
            return;

        if (!TeamDeathmatchManager.IsGameplayActive())
        {
            Respawn();
            return;
        }

        isRespawnProtected = false;
        TakeDamage(Mathf.Max(currentHealth, maxHealth), null);
    }

    [Server]
    IEnumerator RespawnRoutine()
    {
        yield return new WaitForSeconds(Mathf.Max(0f, respawnDelay));
        if (TeamDeathmatchManager.CanPlayersRespawn())
            Respawn();

        respawnRoutine = null;
    }

    [Server]
    IEnumerator InitialSpawnRoutine()
    {
        yield return null;
        if (!initialSpawnPositionPrepared)
            MoveToRespawnPoint();

        initialSpawnPositionPrepared = false;
        yield return null;

        if (TeamDeathmatchManager.IsGameplayActive())
            StartRespawnProtection();
    }

    [Server]
    void MoveToRespawnPoint()
    {
        bool hasSpawnPose = TeamSpawnPoint.TryGetSafeSpawnPose(
            team,
            this,
            out Vector3 spawnPosition,
            out Quaternion spawnRotation);
        if (!hasSpawnPose && NetworkManager.singleton != null)
        {
            Transform fallback = NetworkManager.singleton.GetStartPosition();
            if (fallback != null)
            {
                spawnPosition = fallback.position;
                spawnRotation = fallback.rotation;
                hasSpawnPose = true;
            }
        }

        if (!hasSpawnPose)
            return;

        transform.SetPositionAndRotation(spawnPosition, spawnRotation);

        if (connectionToClient != null)
            TargetMoveOwnerToRespawn(connectionToClient, spawnPosition, spawnRotation);
    }

    [Server]
    public void ServerUseCurrentTransformAsInitialSpawn()
    {
        initialSpawnPositionPrepared = true;
    }

    [TargetRpc]
    void TargetMoveOwnerToRespawn(NetworkConnectionToClient target, Vector3 position, Quaternion rotation)
    {
        transform.SetPositionAndRotation(position, rotation);

        XROrigin xrOrigin = GetComponent<XROrigin>();
        if (xrOrigin == null)
            xrOrigin = FindObjectOfType<XROrigin>();

        if (xrOrigin != null)
            xrOrigin.transform.SetPositionAndRotation(position, rotation);
    }

    [Server]
    void RefillAmmo()
    {
        if (weaponAmmo == null)
            weaponAmmo = GetComponentInChildren<WeaponAmmo>();

        if (weaponAmmo != null)
            weaponAmmo.RefillAll();
    }

    [Server]
    void StartRespawnProtection()
    {
        StopRespawnProtection();

        protectionRoutine = StartCoroutine(RespawnProtectionRoutine());
    }

    [Server]
    void StopRespawnProtection()
    {
        if (protectionRoutine != null)
            StopCoroutine(protectionRoutine);

        protectionRoutine = null;
        isRespawnProtected = false;
    }

    [Server]
    IEnumerator RespawnProtectionRoutine()
    {
        isRespawnProtected = true;
        yield return new WaitForSeconds(Mathf.Max(0f, respawnProtectionTime));
        isRespawnProtected = false;
        protectionRoutine = null;
    }

    void OnHealthChanged(int oldHealth, int newHealth)
    {
        HealthChanged?.Invoke(this, oldHealth, newHealth);

        if (isLocalPlayer && newHealth < oldHealth)
            Debug.Log("Local player took damage.");
    }

    void OnDeadStateChanged(bool oldValue, bool newValue)
    {
        DeadStateChanged?.Invoke(this, newValue);

        if (newValue)
            Debug.Log($"Player {netId} dead state synced.");
    }

    void OnDamagePresentationSequenceChanged(uint oldValue, uint newValue)
    {
        if (newValue == 0)
            return;

        DamagePresentationRequested?.Invoke(
            this,
            damagePresentationAttackerPosition,
            damagePresentationHasAttacker,
            damagePresentationRatio,
            damagePresentationHeadshot,
            damagePresentationFatal);
    }

    void OnLoadoutChanged(WeaponLoadout oldValue, WeaponLoadout newValue)
    {
        WeaponLoadoutCatalog.Apply(gameObject, newValue);
    }

    [TargetRpc]
    void TargetPlayDamageFeedback(
        NetworkConnectionToClient target,
        bool fatal,
        bool hasAttacker,
        Vector3 attackerPosition,
        float damageRatio)
    {
        GameplayAudioFeedback.Play(
            fatal ? GameplayAudioCue.Death : GameplayAudioCue.Damage,
            fatal ? 0.9f : 0.78f);

        if (fatal)
        {
            VRHapticFeedback.PulseBoth(0.72f, 0.16f);
            LocalDamageDirectionFeedback existing = GetComponent<LocalDamageDirectionFeedback>();
            if (existing != null)
                existing.HideImmediate();
            return;
        }

        LocalDamageDirectionFeedback feedback = GetComponent<LocalDamageDirectionFeedback>();
        if (feedback == null)
            feedback = gameObject.AddComponent<LocalDamageDirectionFeedback>();

        feedback.ShowDamage(attackerPosition, hasAttacker, damageRatio);
        VRHapticFeedback.PulseBoth(Mathf.Lerp(0.2f, 0.58f, Mathf.Clamp01(damageRatio)), 0.08f);
    }

    public float GetHealthPercent()
    {
        if (maxHealth <= 0)
            return 0f;

        return (float)currentHealth / maxHealth;
    }

    public string GetDisplayName()
    {
        return PlayerIdentityUtility.SanitizeDisplayName(displayName, $"Player {netId}");
    }

    [Server]
    PlayerTeam GetBalancedTeam()
    {
        int redCount = 0;
        int blueCount = 0;

        foreach (PlayerHealth player in FindObjectsOfType<PlayerHealth>())
        {
            if (player == null || player == this)
                continue;

            if (player.team == PlayerTeam.Red)
                redCount++;
            else
                blueCount++;
        }

        return redCount <= blueCount ? PlayerTeam.Red : PlayerTeam.Blue;
    }
}
