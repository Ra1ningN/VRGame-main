using System;
using Mirror;
using UnityEngine;
using UnityEngine.AI;

public enum ServerBotDifficulty
{
    Easy,
    Normal,
    Hard
}

[DisallowMultipleComponent]
public class ServerCombatBot : MonoBehaviour
{
    [Header("Awareness")]
    public float targetScanInterval = 0.3f;
    public float detectionRange = 55f;
    public float attackRange = 38f;
    public float reactionTime = 0.38f;
    public float targetMemoryDuration = 3.5f;
    public float targetSearchArrivalDistance = 1.4f;
    public float sightConfirmationTime = 0.1f;
    public float sightLossGrace = 0.2f;
    [Range(30f, 180f)] public float horizontalFieldOfView = 115f;
    public float hearingRange = 16f;
    public float hearingMemoryDuration = 4f;
    [Range(0.1f, 1f)] public float occludedHearingMultiplier = 0.55f;
    public float maxPredictionTime = 2.8f;
    public float maxPredictionDistance = 9f;
    [Range(0f, 1f)] public float predictionTravelTimeWeight = 0.65f;
    public float maxTrackedTargetSpeed = 8f;
    [Range(0f, 1f)] public float targetVelocitySmoothing = 0.55f;

    [Header("Movement")]
    public float moveSpeed = 4.4f;
    public float turnSpeed = 260f;
    public float preferredMinRange = 8f;
    public float preferredMaxRange = 16f;
    public float obstacleProbeDistance = 1.25f;
    public float obstacleProbeRadius = 0.28f;
    public float teammateSeparationRadius = 1.8f;
    public float teammateSeparationWeight = 1.15f;
    public float navigationLaneOffset = 1.6f;
    [Range(0.1f, 1.2f)] public float combatSightMoveSpeedMultiplier = 1f;
    [Range(0.05f, 1f)] public float turningMoveSpeedMultiplier = 0.28f;

    [Header("Navigation")]
    public bool useNavMesh = true;
    public float pathRebuildInterval = 0.45f;
    public float pathDestinationThreshold = 1.2f;
    public float cornerReachDistance = 0.65f;
    public float navMeshSampleRadius = 3f;
    public float maxNavMeshVerticalSnap = 1.25f;

    [Header("Tactics")]
    public Vector2 patrolRetargetRange = new Vector2(8f, 14f);
    public float patrolReachDistance = 2f;
    public Vector2 centralPatrolRadius = new Vector2(4f, 12f);
    [Range(2, 6)] public int enemySpawnPatrolFrequency = 3;
    public Vector2 combatRepositionInterval = new Vector2(4.5f, 7.5f);
    public Vector2 combatRepositionDistance = new Vector2(3.5f, 7f);
    public float combatRepositionDuration = 2.2f;
    [Range(0.1f, 0.8f)] public float lowHealthCoverThreshold = 0.4f;
    public Vector2 coverHoldRange = new Vector2(0.7f, 1.35f);

    [Header("Shooting")]
    public Vector2 shotIntervalRange = new Vector2(0.14f, 0.2f);
    public Vector2 burstPauseRange = new Vector2(0.38f, 0.7f);
    public Vector2Int burstShotRange = new Vector2Int(3, 6);
    public float initialAimError = 2.2f;
    public float settledAimError = 0.65f;
    public float aimSettleTime = 1.1f;
    public float movingAimPenalty = 0.85f;
    [Range(0.25f, 1f)] public float longRangeBurstScale = 0.55f;

    public PlayerHealth Health => health;
    public bool IsUsingNavMeshPath => currentPathStatus == NavMeshPathStatus.PathComplete &&
                                      pathCorners != null && pathCorners.Length > 1;
    public int CurrentPathCornerCount => pathCorners != null ? pathCorners.Length : 0;
    public NavMeshPathStatus CurrentPathStatus => currentPathStatus;
    public int SuccessfulPathBuilds { get; private set; }
    public int FailedPathBuilds { get; private set; }
    public int RejectedVerticalSamples { get; private set; }
    public int RejectedPartialPaths { get; private set; }
    public int PatrolSelections { get; private set; }
    public int CentralPatrolSelections { get; private set; }
    public int RepositionSelections { get; private set; }
    public int CoverSelections { get; private set; }
    public int TargetAcquisitions { get; private set; }
    public int TargetsLost { get; private set; }
    public int SightReacquisitions { get; private set; }
    public int ShotsFired { get; private set; }
    public WeaponLoadout CombatLoadout { get; private set; } = WeaponLoadout.Rifle;
    public bool IsRepositioning => Time.time < repositionUntil;
    public bool IsHoldingCover => Time.time < coverHoldUntil;
    public bool HasTargetSight => hadSightLastFrame;
    public Vector3 CurrentTacticalDestination => tacticalDestination;
    public Vector3 CurrentPatrolDestination => patrolDestination;
    public Vector3 LastKnownTargetPosition => lastKnownTargetPosition;
    public Vector3 PredictedTargetPosition => predictedTargetPosition;

    PlayerHealth health;
    PlayerNetworkRelay relay;
    WeaponAmmo ammo;
    CharacterController characterController;
    Transform firePoint;
    PlayerHealth target;
    Vector3 lastKnownTargetPosition;
    PlayerHealth lastHeardTarget;
    Vector3 lastHeardTargetPosition;
    float lastHeardTargetAt = float.NegativeInfinity;
    PlayerHealth perceivedMotionTarget;
    Vector3 previousPerceivedPosition;
    float previousPerceivedAt = float.NegativeInfinity;
    Vector3 estimatedTargetVelocity;
    Vector3 predictedTargetPosition;
    float lastSawTargetAt = float.NegativeInfinity;
    float sightAcquiredAt;
    bool hadSightLastFrame;
    bool rawSightLastFrame;
    float rawSightBeganAt;
    float lastRawSightAt = float.NegativeInfinity;
    float nextTargetScanAt;
    float nextShotAt;
    float burstPauseUntil;
    int shotsRemainingInBurst;
    float strafeSign = 1f;
    float verticalVelocity;
    Vector3 previousProgressPosition;
    float nextProgressCheckAt;
    float dodgeUntil;
    float personalLaneOffset;
    NavMeshPath navigationPath;
    Vector3[] pathCorners = Array.Empty<Vector3>();
    Vector3 lastPathDestination;
    float nextPathRebuildAt;
    int currentPathCorner;
    NavMeshPathStatus currentPathStatus = NavMeshPathStatus.PathInvalid;
    Vector3 patrolDestination;
    Vector3 tacticalDestination;
    float nextPatrolAt;
    float nextRepositionAt;
    float repositionUntil;
    float coverHoldUntil;
    int patrolIndex;
    bool tacticalDestinationIsCover;
    Vector3 lastMovementVelocity;

    void Awake()
    {
        health = GetComponent<PlayerHealth>();
        relay = GetComponent<PlayerNetworkRelay>();
        ammo = GetComponentInChildren<WeaponAmmo>();
        characterController = GetComponent<CharacterController>();

        VRGunShooter shooter = GetComponentInChildren<VRGunShooter>(true);
        if (shooter != null)
            firePoint = shooter.firePoint;

        previousProgressPosition = transform.position;
        strafeSign = UnityEngine.Random.value < 0.5f ? -1f : 1f;
        personalLaneOffset = UnityEngine.Random.Range(-1f, 1f);
        if (Mathf.Abs(personalLaneOffset) < 0.3f)
            personalLaneOffset = personalLaneOffset < 0f ? -0.3f : 0.3f;
        navigationPath = new NavMeshPath();
    }

    void Start()
    {
        if (!NetworkServer.active)
        {
            enabled = false;
            return;
        }

        if (health != null)
            health.HealthChanged += HandleHealthChanged;
        NetworkFootstepAudio.ServerFootstepPlayed += HandleServerFootstep;
        ConfigureLoadoutCombatProfile();
        ScheduleNextReposition();
    }

    void OnDestroy()
    {
        if (health != null)
            health.HealthChanged -= HandleHealthChanged;
        NetworkFootstepAudio.ServerFootstepPlayed -= HandleServerFootstep;
    }

    public void ConfigureDifficulty(ServerBotDifficulty difficulty)
    {
        switch (difficulty)
        {
            case ServerBotDifficulty.Easy:
                detectionRange = 45f;
                moveSpeed = 3.8f;
                reactionTime = 0.68f;
                shotIntervalRange = new Vector2(0.22f, 0.3f);
                burstPauseRange = new Vector2(0.65f, 0.95f);
                burstShotRange = new Vector2Int(2, 4);
                initialAimError = 4f;
                settledAimError = 1.65f;
                aimSettleTime = 1.45f;
                break;

            case ServerBotDifficulty.Hard:
                detectionRange = 65f;
                moveSpeed = 4.8f;
                reactionTime = 0.2f;
                shotIntervalRange = new Vector2(0.125f, 0.16f);
                burstPauseRange = new Vector2(0.24f, 0.46f);
                burstShotRange = new Vector2Int(4, 7);
                initialAimError = 1.35f;
                settledAimError = 0.35f;
                aimSettleTime = 0.72f;
                break;

            default:
                detectionRange = 55f;
                moveSpeed = 4.4f;
                reactionTime = 0.38f;
                shotIntervalRange = new Vector2(0.14f, 0.2f);
                burstPauseRange = new Vector2(0.38f, 0.7f);
                burstShotRange = new Vector2Int(3, 6);
                initialAimError = 2.2f;
                settledAimError = 0.65f;
                aimSettleTime = 1.1f;
                break;
        }
    }

    void ConfigureLoadoutCombatProfile()
    {
        CombatLoadout = health != null
            ? WeaponLoadoutCatalog.Normalize(health.loadout)
            : WeaponLoadout.Rifle;

        switch (CombatLoadout)
        {
            case WeaponLoadout.SMG:
                attackRange = Mathf.Min(detectionRange, 30f);
                preferredMinRange = 4.5f;
                preferredMaxRange = 10.5f;
                moveSpeed *= 1.05f;
                reactionTime *= 0.82f;
                targetScanInterval *= 0.85f;
                shotIntervalRange = new Vector2(
                    Mathf.Max(relay != null ? relay.fireInterval : 0.02f, shotIntervalRange.x * 0.72f),
                    Mathf.Max(relay != null ? relay.fireInterval : 0.02f, shotIntervalRange.y * 0.78f));
                burstShotRange = new Vector2Int(
                    Mathf.Max(4, burstShotRange.x + 2),
                    Mathf.Max(7, burstShotRange.y + 2));
                burstPauseRange *= 0.8f;
                initialAimError *= 1.1f;
                settledAimError *= 1.15f;
                combatRepositionInterval = new Vector2(3.5f, 6f);
                combatRepositionDistance = new Vector2(2.5f, 5.5f);
                break;

            case WeaponLoadout.Marksman:
                attackRange = Mathf.Min(detectionRange, 52f);
                preferredMinRange = 17f;
                preferredMaxRange = 29f;
                reactionTime *= 0.62f;
                targetScanInterval *= 0.75f;
                sightConfirmationTime *= 0.6f;
                combatSightMoveSpeedMultiplier = 0.38f;
                float marksmanInterval = relay != null
                    ? Mathf.Max(0.02f, relay.fireInterval)
                    : WeaponLoadoutCatalog.GetStats(WeaponLoadout.Marksman).FireInterval;
                shotIntervalRange = new Vector2(marksmanInterval, marksmanInterval + 0.06f);
                burstShotRange = new Vector2Int(2, 2);
                burstPauseRange = new Vector2(0.5f, 0.8f);
                initialAimError *= 0.68f;
                settledAimError *= 0.62f;
                aimSettleTime *= 0.85f;
                movingAimPenalty = Mathf.Max(movingAimPenalty, 1.2f);
                combatRepositionInterval = new Vector2(5.5f, 9f);
                combatRepositionDistance = new Vector2(5f, 9f);
                break;
        }
    }

    void Update()
    {
        if (!NetworkServer.active || health == null || relay == null)
            return;

        if (health.isDead || !TeamDeathmatchManager.IsGameplayActive())
        {
            ForgetTarget(false);
            verticalVelocity = -1f;
            CancelTacticalMovement();
            ClearPath();
            return;
        }

        if (Time.time >= nextTargetScanAt || !IsValidTarget(target))
        {
            nextTargetScanAt = Time.time + Mathf.Max(0.1f, targetScanInterval);
            SelectTarget();
        }

        if (target == null)
        {
            CancelTacticalMovement();
            MoveTowards(GetFallbackDestination(), false, 0f);
            return;
        }

        Vector3 aimPoint = GetAimPoint(target);
        Vector3 toTarget = aimPoint - GetFireOrigin();
        float distance = toTarget.magnitude;
        bool rawHasSight = distance <= attackRange && CanSeeTarget(target, aimPoint);
        if (rawHasSight)
        {
            if (!rawSightLastFrame)
                rawSightBeganAt = Time.time;

            lastRawSightAt = Time.time;
            lastKnownTargetPosition = target.transform.position;
            lastSawTargetAt = Time.time;
            RecordPerceivedPosition(target, target.transform.position);
        }

        bool hasSight = rawHasSight &&
                        (hadSightLastFrame ||
                         Time.time - rawSightBeganAt >= Mathf.Max(0f, sightConfirmationTime));
        if (!rawHasSight && hadSightLastFrame &&
            Time.time - lastRawSightAt <= Mathf.Max(0f, sightLossGrace))
        {
            hasSight = true;
        }

        Vector3 investigationTarget = rawHasSight
            ? target.transform.position
            : GetPredictedInvestigationPosition();

        if (hasSight)
        {
            if (!hadSightLastFrame)
            {
                if (lastSawTargetAt > float.NegativeInfinity)
                    SightReacquisitions++;

                sightAcquiredAt = Time.time;
                shotsRemainingInBurst = 0;
                burstPauseUntil = Mathf.Max(burstPauseUntil, Time.time + Mathf.Max(0f, reactionTime));
            }

        }
        else if (Time.time - lastSawTargetAt > Mathf.Max(0.25f, targetMemoryDuration) ||
                 (PlanarDistance(transform.position, investigationTarget) <=
                  Mathf.Max(0.4f, targetSearchArrivalDistance) &&
                  Time.time - lastSawTargetAt > 0.75f))
        {
            ForgetTarget(true);
            CancelTacticalMovement();
            MoveTowards(GetFallbackDestination(), false, 0f);
            return;
        }

        hadSightLastFrame = hasSight;
        rawSightLastFrame = rawHasSight;

        UpdateTacticalMovement(hasSight);

        if (IsHoldingCover && !hasSight)
        {
            ApplyMovement(Vector3.zero);
            return;
        }

        bool repositioning = IsRepositioning;
        if (repositioning && PlanarDistance(transform.position, tacticalDestination) <= 0.85f)
        {
            repositionUntil = 0f;
            repositioning = false;
            if (tacticalDestinationIsCover)
            {
                float minHold = Mathf.Min(coverHoldRange.x, coverHoldRange.y);
                float maxHold = Mathf.Max(coverHoldRange.x, coverHoldRange.y);
                coverHoldUntil = Time.time + UnityEngine.Random.Range(
                    Mathf.Max(0f, minHold),
                    Mathf.Max(0f, maxHold));
            }
        }

        Vector3 movementTarget = repositioning
            ? tacticalDestination
            : rawHasSight
                ? target.transform.position
                : investigationTarget;
        MoveTowards(movementTarget, hasSight && !repositioning, distance);

        if (rawHasSight && hasSight && Time.time - sightAcquiredAt >= Mathf.Max(0f, reactionTime))
            TryShoot(aimPoint, distance);
    }

    void SelectTarget()
    {
        PlayerHealth bestTarget = null;
        float bestScore = float.PositiveInfinity;
        float maxDistance = Mathf.Max(5f, detectionRange);

        foreach (PlayerHealth candidate in FindObjectsOfType<PlayerHealth>())
        {
            if (!IsValidTarget(candidate))
                continue;

            float distance = Vector3.Distance(transform.position, candidate.transform.position);
            bool isCurrentTarget = candidate == target;
            bool isRemembered = isCurrentTarget &&
                                Time.time - lastSawTargetAt <= Mathf.Max(0.25f, targetMemoryDuration);
            if (distance > maxDistance && !isRemembered)
                continue;

            bool hasSight = CanSeeTarget(candidate, GetAimPoint(candidate));
            bool heardRecently = candidate == lastHeardTarget &&
                                 Time.time - lastHeardTargetAt <= Mathf.Max(0.25f, hearingMemoryDuration);
            if (!hasSight && !heardRecently && !isRemembered)
                continue;

            float score = distance;
            if (hasSight)
                score -= 14f;
            else if (heardRecently)
                score += 4f;
            if (isCurrentTarget)
                score -= 4f;
            if (candidate.isRespawnProtected)
                score += 8f;

            if (score < bestScore)
            {
                bestScore = score;
                bestTarget = candidate;
            }
        }

        if (target == bestTarget)
            return;

        if (bestTarget == null)
        {
            ForgetTarget(true);
            CancelTacticalMovement();
            return;
        }

        target = bestTarget;
        sightAcquiredAt = Time.time;
        hadSightLastFrame = false;
        shotsRemainingInBurst = 0;
        burstPauseUntil = Time.time + Mathf.Max(0f, reactionTime);

        bool acquiredWithSight = CanSeeTarget(target, GetAimPoint(target));
        bool acquiredWithHearing = target == lastHeardTarget &&
                                   Time.time - lastHeardTargetAt <= Mathf.Max(0.25f, hearingMemoryDuration);
        lastKnownTargetPosition = acquiredWithSight
            ? target.transform.position
            : acquiredWithHearing ? lastHeardTargetPosition : target.transform.position;
        if (acquiredWithSight)
        {
            lastSawTargetAt = Time.time;
            RecordPerceivedPosition(target, target.transform.position);
        }
        else if (acquiredWithHearing)
            lastSawTargetAt = lastHeardTargetAt;

        hadSightLastFrame = acquiredWithSight;
        rawSightLastFrame = acquiredWithSight;
        rawSightBeganAt = Time.time;
        lastRawSightAt = acquiredWithSight ? Time.time : float.NegativeInfinity;
        TargetAcquisitions++;
        ScheduleNextReposition();
    }

    void ForgetTarget(bool countAsLost)
    {
        PlayerHealth forgottenTarget = target;
        if (target != null && countAsLost)
            TargetsLost++;

        target = null;
        lastKnownTargetPosition = Vector3.zero;
        lastSawTargetAt = float.NegativeInfinity;
        sightAcquiredAt = 0f;
        hadSightLastFrame = false;
        rawSightLastFrame = false;
        rawSightBeganAt = 0f;
        lastRawSightAt = float.NegativeInfinity;
        shotsRemainingInBurst = 0;
        predictedTargetPosition = Vector3.zero;
        if (perceivedMotionTarget == forgottenTarget)
        {
            perceivedMotionTarget = null;
            previousPerceivedAt = float.NegativeInfinity;
            estimatedTargetVelocity = Vector3.zero;
        }
        if (lastHeardTarget == forgottenTarget)
        {
            lastHeardTarget = null;
            lastHeardTargetPosition = Vector3.zero;
            lastHeardTargetAt = float.NegativeInfinity;
        }
    }

    bool IsValidTarget(PlayerHealth candidate)
    {
        return candidate != null &&
               candidate != health &&
               candidate.team != health.team &&
               !candidate.isDead;
    }

    void TryShoot(Vector3 aimPoint, float distance)
    {
        if (ammo == null)
            ammo = GetComponentInChildren<WeaponAmmo>();

        if (ammo == null)
            return;

        if (ammo.currentAmmo <= 0)
        {
            relay.ServerStartReload();
            shotsRemainingInBurst = 0;
            nextShotAt = Time.time + Mathf.Max(0.2f, ammo.reloadTime);
            return;
        }

        if (ammo.isReloading || Time.time < nextShotAt || Time.time < burstPauseUntil)
            return;

        if (shotsRemainingInBurst <= 0)
        {
            int minimumBurst = Mathf.Max(1, burstShotRange.x);
            int maximumBurst = Mathf.Max(minimumBurst, burstShotRange.y);
            float rangeFactor = Mathf.InverseLerp(
                Mathf.Max(1f, preferredMaxRange),
                Mathf.Max(preferredMaxRange + 1f, attackRange),
                distance);
            int distanceAdjustedMaximum = Mathf.RoundToInt(Mathf.Lerp(
                maximumBurst,
                Mathf.Max(minimumBurst, maximumBurst * Mathf.Clamp(longRangeBurstScale, 0.25f, 1f)),
                rangeFactor));
            shotsRemainingInBurst = UnityEngine.Random.Range(
                minimumBurst,
                Mathf.Max(minimumBurst + 1, distanceAdjustedMaximum + 1));
        }

        Vector3 origin = GetFireOrigin();
        Vector3 direction = aimPoint - origin;
        if (direction.sqrMagnitude < 0.001f)
            return;

        float settle = Mathf.InverseLerp(0f, Mathf.Max(0.01f, aimSettleTime), Time.time - sightAcquiredAt);
        float aimError = Mathf.Lerp(initialAimError, settledAimError, settle);
        aimError += Mathf.InverseLerp(8f, Mathf.Max(9f, attackRange), distance) * 0.35f;
        float movementFactor = Mathf.Clamp01(
            lastMovementVelocity.magnitude / Mathf.Max(0.1f, moveSpeed));
        aimError += movementFactor * Mathf.Max(0f, movingAimPenalty);
        direction = ApplyAimError(direction.normalized, aimError);

        if (!relay.ServerTryShoot(origin, direction))
            return;

        ShotsFired++;
        shotsRemainingInBurst--;
        float minShotInterval = Mathf.Min(shotIntervalRange.x, shotIntervalRange.y);
        float maxShotInterval = Mathf.Max(shotIntervalRange.x, shotIntervalRange.y);
        nextShotAt = Time.time + UnityEngine.Random.Range(
            Mathf.Max(relay.fireInterval, minShotInterval),
            Mathf.Max(relay.fireInterval, maxShotInterval));

        if (shotsRemainingInBurst > 0)
            return;

        float minPause = Mathf.Min(burstPauseRange.x, burstPauseRange.y);
        float maxPause = Mathf.Max(burstPauseRange.x, burstPauseRange.y);
        float distancePause = Mathf.InverseLerp(
            Mathf.Max(1f, preferredMaxRange),
            Mathf.Max(preferredMaxRange + 1f, attackRange),
            distance) * 0.2f;
        burstPauseUntil = Time.time + UnityEngine.Random.Range(
            Mathf.Max(0f, minPause),
            Mathf.Max(0f, maxPause)) + distancePause;
    }

    Vector3 ApplyAimError(Vector3 direction, float errorDegrees)
    {
        if (errorDegrees <= 0f)
            return direction;

        Vector3 referenceUp = Mathf.Abs(Vector3.Dot(direction, Vector3.up)) > 0.98f
            ? Vector3.right
            : Vector3.up;
        Vector3 right = Vector3.Cross(referenceUp, direction).normalized;
        Vector3 up = Vector3.Cross(direction, right).normalized;
        float horizontal = UnityEngine.Random.Range(-errorDegrees, errorDegrees);
        float vertical = UnityEngine.Random.Range(-errorDegrees, errorDegrees);
        return Quaternion.AngleAxis(horizontal, up) * Quaternion.AngleAxis(vertical, right) * direction;
    }

    void MoveTowards(Vector3 destination, bool hasSight, float distanceToTarget)
    {
        Vector3 navigationDestination = IsRepositioning
            ? destination
            : GetLaneAdjustedDestination(destination);
        Vector3 movementDestination = hasSight
            ? destination
            : ResolveNavigationPoint(navigationDestination);
        Vector3 planar = movementDestination - transform.position;
        planar.y = 0f;
        Vector3 forward = planar.sqrMagnitude > 0.01f ? planar.normalized : transform.forward;
        Vector3 desiredDirection = forward;

        if (target != null && hasSight)
        {
            if (distanceToTarget < preferredMinRange)
                desiredDirection = Vector3.zero;
            else if (distanceToTarget <= preferredMaxRange)
                desiredDirection = Vector3.zero;
            else
                desiredDirection = forward;
        }

        if (Time.time < dodgeUntil)
            desiredDirection = (Vector3.Cross(Vector3.up, forward) * strafeSign - forward * 0.15f).normalized;

        Vector3 separation = GetTeammateSeparation();
        if (separation.sqrMagnitude > 0.001f)
            desiredDirection = (desiredDirection + separation * Mathf.Max(0f, teammateSeparationWeight)).normalized;

        desiredDirection = SteerAroundObstacle(desiredDirection);
        TrackMovementProgress(desiredDirection);
        if (desiredDirection.sqrMagnitude <= 0.001f)
        {
            if (target != null && hasSight)
                RotateTowards(GetAimPoint(target) - transform.position);

            ApplyMovement(Vector3.zero);
            return;
        }

        RotateTowards(desiredDirection);
        float facingAlignment = Vector3.Dot(transform.forward, desiredDirection.normalized);
        float turnProgress = Mathf.InverseLerp(-0.75f, 0.9f, facingAlignment);
        float facingSpeedMultiplier = Mathf.Lerp(
            Mathf.Clamp(turningMoveSpeedMultiplier, 0.05f, 1f),
            1f,
            turnProgress);
        float speedMultiplier = target != null && hasSight
            ? Mathf.Clamp(combatSightMoveSpeedMultiplier, 0.1f, 1.2f)
            : 1f;
        Vector3 curvedForward = Vector3.ProjectOnPlane(transform.forward, Vector3.up).normalized;
        ApplyMovement(curvedForward * Mathf.Max(0f, moveSpeed) * speedMultiplier * facingSpeedMultiplier);
    }

    void HandleServerFootstep(PlayerHealth source, Vector3 position, float intensity)
    {
        if (!NetworkServer.active || health == null || health.isDead || !IsValidTarget(source))
            return;

        float audibleRange = Mathf.Max(1f, hearingRange) * Mathf.Lerp(0.65f, 1f, Mathf.Clamp01(intensity));
        if (IsFootstepOccluded(source, position))
            audibleRange *= Mathf.Clamp(occludedHearingMultiplier, 0.1f, 1f);

        if (PlanarDistance(transform.position, position) > audibleRange)
            return;

        lastHeardTarget = source;
        lastHeardTargetPosition = position;
        lastHeardTargetAt = Time.time;
        RecordPerceivedPosition(source, position);

        if (target == source && !hadSightLastFrame)
        {
            lastKnownTargetPosition = position;
            lastSawTargetAt = Time.time;
            nextPathRebuildAt = 0f;
        }

        nextTargetScanAt = 0f;
    }

    void RecordPerceivedPosition(PlayerHealth source, Vector3 position)
    {
        if (source == null)
            return;

        float now = Time.time;
        if (perceivedMotionTarget == source && previousPerceivedAt > float.NegativeInfinity)
        {
            float elapsed = now - previousPerceivedAt;
            if (elapsed < 0.04f)
                return;

            if (elapsed <= Mathf.Max(1.5f, hearingMemoryDuration))
            {
                Vector3 measuredVelocity = (position - previousPerceivedPosition) / elapsed;
                measuredVelocity.y = 0f;
                measuredVelocity = Vector3.ClampMagnitude(
                    measuredVelocity,
                    Mathf.Max(1f, maxTrackedTargetSpeed));
                float blend = 1f - Mathf.Pow(
                    1f - Mathf.Clamp01(targetVelocitySmoothing),
                    Mathf.Max(1f, elapsed * 10f));
                estimatedTargetVelocity = Vector3.Lerp(
                    estimatedTargetVelocity,
                    measuredVelocity,
                    blend);
            }
            else
            {
                estimatedTargetVelocity = Vector3.zero;
            }
        }
        else
        {
            perceivedMotionTarget = source;
            estimatedTargetVelocity = Vector3.zero;
        }

        previousPerceivedPosition = position;
        previousPerceivedAt = now;
    }

    Vector3 GetPredictedInvestigationPosition()
    {
        predictedTargetPosition = lastKnownTargetPosition;
        if (target == null || perceivedMotionTarget != target ||
            float.IsNegativeInfinity(previousPerceivedAt) ||
            estimatedTargetVelocity.sqrMagnitude < 0.04f)
        {
            return predictedTargetPosition;
        }

        float perceptionAge = Mathf.Max(0f, Time.time - previousPerceivedAt);
        float travelTime = PlanarDistance(transform.position, lastKnownTargetPosition) /
                           Mathf.Max(0.5f, moveSpeed);
        float predictionTime = Mathf.Clamp(
            perceptionAge + travelTime * Mathf.Clamp01(predictionTravelTimeWeight),
            0f,
            Mathf.Max(0f, maxPredictionTime));
        Vector3 predictionOffset = Vector3.ClampMagnitude(
            estimatedTargetVelocity * predictionTime,
            Mathf.Max(0f, maxPredictionDistance));
        Vector3 requestedPrediction = lastKnownTargetPosition + predictionOffset;

        if (useNavMesh && TrySampleNavigationPosition(
                requestedPrediction,
                Mathf.Max(0.75f, navMeshSampleRadius),
                out NavMeshHit predictedHit))
        {
            predictedTargetPosition = predictedHit.position;
        }
        else
        {
            predictedTargetPosition = requestedPrediction;
        }

        return predictedTargetPosition;
    }

    bool IsFootstepOccluded(PlayerHealth source, Vector3 position)
    {
        Vector3 origin = transform.position + Vector3.up * 1.35f;
        Vector3 soundProbePoint = position + Vector3.up * 0.8f;
        Vector3 direction = soundProbePoint - origin;
        float distance = direction.magnitude;
        if (distance <= 0.01f)
            return false;

        RaycastHit[] hits = Physics.RaycastAll(
            origin,
            direction / distance,
            distance + 0.2f,
            Physics.DefaultRaycastLayers,
            QueryTriggerInteraction.Ignore);
        Array.Sort(hits, (left, right) => left.distance.CompareTo(right.distance));

        foreach (RaycastHit hit in hits)
        {
            if (hit.collider == null || hit.collider.transform.IsChildOf(transform))
                continue;

            PlayerHealth hitHealth = hit.collider.GetComponentInParent<PlayerHealth>();
            return hitHealth != source;
        }

        return false;
    }

    Vector3 SteerAroundObstacle(Vector3 desiredDirection)
    {
        if (desiredDirection.sqrMagnitude < 0.001f)
            return Vector3.zero;

        if (!TryGetBlockingHit(desiredDirection, out RaycastHit hit))
            return desiredDirection;

        Vector3 tangent = Vector3.Cross(Vector3.up, hit.normal).normalized;
        if (Vector3.Dot(tangent, desiredDirection) * strafeSign < 0f)
            tangent = -tangent;

        return (tangent + desiredDirection * 0.18f).normalized;
    }

    bool TryGetBlockingHit(Vector3 direction, out RaycastHit blockingHit)
    {
        RaycastHit[] hits = Physics.SphereCastAll(
            transform.position + Vector3.up * 0.55f,
            Mathf.Max(0.05f, obstacleProbeRadius),
            direction.normalized,
            Mathf.Max(0.2f, obstacleProbeDistance),
            Physics.DefaultRaycastLayers,
            QueryTriggerInteraction.Ignore);
        Array.Sort(hits, (left, right) => left.distance.CompareTo(right.distance));

        foreach (RaycastHit hit in hits)
        {
            if (hit.collider == null || hit.collider.transform.IsChildOf(transform))
                continue;

            blockingHit = hit;
            return true;
        }

        blockingHit = new RaycastHit();
        return false;
    }

    void TrackMovementProgress(Vector3 desiredDirection)
    {
        if (Time.time < nextProgressCheckAt)
            return;

        float moved = Vector3.Distance(transform.position, previousProgressPosition);
        if (desiredDirection.sqrMagnitude > 0.1f && moved < 0.22f)
        {
            strafeSign *= -1f;
            dodgeUntil = Time.time + 1.1f;
            nextPathRebuildAt = 0f;
        }

        previousProgressPosition = transform.position;
        nextProgressCheckAt = Time.time + 0.9f;
    }

    Vector3 ResolveNavigationPoint(Vector3 destination)
    {
        if (!useNavMesh)
            return destination;

        bool destinationMoved = (destination - lastPathDestination).sqrMagnitude >
                                pathDestinationThreshold * pathDestinationThreshold;
        if (Time.time >= nextPathRebuildAt || destinationMoved || currentPathStatus != NavMeshPathStatus.PathComplete)
            RebuildPath(destination);

        if (pathCorners == null || pathCorners.Length < 2)
            return transform.position;

        float reachDistance = Mathf.Max(0.15f, cornerReachDistance);
        while (currentPathCorner < pathCorners.Length - 1 &&
               PlanarDistance(transform.position, pathCorners[currentPathCorner]) <= reachDistance)
        {
            currentPathCorner++;
        }

        return pathCorners[Mathf.Clamp(currentPathCorner, 0, pathCorners.Length - 1)];
    }

    Vector3 GetLaneAdjustedDestination(Vector3 destination)
    {
        Vector3 toDestination = destination - transform.position;
        toDestination.y = 0f;
        if (toDestination.sqrMagnitude < 0.01f)
            return destination;

        Vector3 side = Vector3.Cross(Vector3.up, toDestination.normalized);
        return destination + side * personalLaneOffset * Mathf.Max(0f, navigationLaneOffset);
    }

    Vector3 GetTeammateSeparation()
    {
        float radius = Mathf.Max(0.1f, teammateSeparationRadius);
        Vector3 separation = Vector3.zero;
        foreach (PlayerHealth teammate in FindObjectsOfType<PlayerHealth>())
        {
            if (teammate == null || teammate == health || teammate.isDead || teammate.team != health.team)
                continue;

            Vector3 away = transform.position - teammate.transform.position;
            away.y = 0f;
            float distance = away.magnitude;
            if (distance >= radius)
                continue;

            if (distance <= 0.001f)
            {
                away = GetInstanceID() < teammate.GetInstanceID() ? Vector3.left : Vector3.right;
                distance = 0.001f;
            }

            separation += away / distance * (1f - distance / radius);
        }

        return separation.sqrMagnitude > 0.001f ? separation.normalized : Vector3.zero;
    }

    void HandleHealthChanged(PlayerHealth changedHealth, int oldHealth, int newHealth)
    {
        if (!NetworkServer.active || changedHealth != health || newHealth >= oldHealth || newHealth <= 0)
            return;

        BeginTacticalReposition(true);
    }

    void UpdateTacticalMovement(bool hasSight)
    {
        if (hasSight && IsHoldingCover)
            coverHoldUntil = 0f;

        if (!hasSight || IsRepositioning || Time.time < nextRepositionAt)
            return;

        bool preferCover = health != null && health.GetHealthPercent() <= lowHealthCoverThreshold;
        BeginTacticalReposition(preferCover);
    }

    void BeginTacticalReposition(bool preferCover)
    {
        ScheduleNextReposition();
        if (target == null || health == null || health.isDead)
            return;

        if (!TryFindTacticalDestination(
                preferCover,
                out Vector3 destination,
                out bool isCover,
                out float routeDistance))
        {
            return;
        }

        tacticalDestination = destination;
        tacticalDestinationIsCover = isCover;
        float estimatedTravelTime = routeDistance / Mathf.Max(0.75f, moveSpeed * 0.45f) + 2f;
        estimatedTravelTime = Mathf.Min(10f, estimatedTravelTime);
        repositionUntil = Time.time + Mathf.Max(0.5f, combatRepositionDuration, estimatedTravelTime);
        coverHoldUntil = 0f;
        nextPathRebuildAt = 0f;
        RepositionSelections++;
        if (isCover)
            CoverSelections++;
    }

    bool TryFindTacticalDestination(
        bool preferCover,
        out Vector3 destination,
        out bool isCover,
        out float routeDistance)
    {
        destination = transform.position;
        isCover = false;
        routeDistance = 0f;
        if (target == null)
            return false;

        float minDistance = Mathf.Min(combatRepositionDistance.x, combatRepositionDistance.y);
        float maxDistance = Mathf.Max(combatRepositionDistance.x, combatRepositionDistance.y);
        minDistance = Mathf.Max(1.5f, minDistance);
        maxDistance = Mathf.Max(minDistance, maxDistance);

        Vector3 awayFromTarget = transform.position - target.transform.position;
        awayFromTarget.y = 0f;
        if (awayFromTarget.sqrMagnitude < 0.01f)
            awayFromTarget = -transform.forward;
        awayFromTarget.Normalize();

        float startingAngle = UnityEngine.Random.Range(0f, 360f);
        float bestScore = float.NegativeInfinity;
        bool found = false;
        NavMeshPath candidatePath = new NavMeshPath();
        if (!TrySampleNavigationPosition(
                transform.position,
                Mathf.Max(0.5f, navMeshSampleRadius),
                out NavMeshHit startHit))
        {
            return false;
        }

        for (int index = 0; index < 10; index++)
        {
            float angle = startingAngle + index * 36f;
            Vector3 radialDirection = Quaternion.Euler(0f, angle, 0f) * Vector3.forward;
            if (preferCover)
                radialDirection = (radialDirection * 0.55f + awayFromTarget * 0.8f).normalized;

            float sampleDistance = Mathf.Lerp(minDistance, maxDistance, (index % 4) / 3f);
            Vector3 samplePoint = transform.position + radialDirection * sampleDistance;
            if (!TrySampleNavigationPosition(samplePoint, 2.5f, out NavMeshHit hit))
                continue;

            if (!TryCalculateCompletePath(startHit.position, hit.position, candidatePath))
                continue;

            bool hiddenFromTarget = !HasLineOfSightFrom(hit.position + Vector3.up * 1.15f, target);
            Vector3 travelDirection = hit.position - transform.position;
            travelDirection.y = 0f;
            float travelDistance = travelDirection.magnitude;
            if (travelDistance < 1.2f)
                continue;

            float awayAlignment = Vector3.Dot(travelDirection / travelDistance, awayFromTarget);
            float desiredDistance = (minDistance + maxDistance) * 0.5f;
            float score = -Mathf.Abs(travelDistance - desiredDistance) * 0.45f;
            score += hiddenFromTarget ? (preferCover ? 14f : 5f) : preferCover ? -4f : 0f;
            score += awayAlignment * (preferCover ? 3.5f : 0.7f);
            score += GetNearestTeammateDistance(hit.position) * 0.15f;

            if (!found || score > bestScore)
            {
                found = true;
                bestScore = score;
                destination = hit.position;
                isCover = hiddenFromTarget;
                routeDistance = GetPathLength(candidatePath.corners);
            }
        }

        return found;
    }

    static float GetPathLength(Vector3[] corners)
    {
        float length = 0f;
        if (corners == null)
            return length;

        for (int index = 1; index < corners.Length; index++)
            length += Vector3.Distance(corners[index - 1], corners[index]);

        return length;
    }

    float GetNearestTeammateDistance(Vector3 position)
    {
        float nearest = 6f;
        foreach (PlayerHealth teammate in FindObjectsOfType<PlayerHealth>())
        {
            if (teammate == null || teammate == health || teammate.isDead || teammate.team != health.team)
                continue;

            nearest = Mathf.Min(nearest, PlanarDistance(position, teammate.transform.position));
        }

        return nearest;
    }

    bool HasLineOfSightFrom(Vector3 origin, PlayerHealth candidate)
    {
        Vector3 aimPoint = GetAimPoint(candidate);
        Vector3 direction = aimPoint - origin;
        float distance = direction.magnitude;
        if (distance <= 0.01f)
            return true;

        RaycastHit[] hits = Physics.RaycastAll(
            origin,
            direction / distance,
            distance + 0.1f,
            Physics.DefaultRaycastLayers,
            QueryTriggerInteraction.Collide);
        Array.Sort(hits, (left, right) => left.distance.CompareTo(right.distance));

        foreach (RaycastHit hit in hits)
        {
            if (hit.collider == null || hit.collider.transform.IsChildOf(transform))
                continue;

            PlayerHealth hitHealth = hit.collider.GetComponentInParent<PlayerHealth>();
            return hitHealth == candidate;
        }

        return true;
    }

    void ScheduleNextReposition()
    {
        float minimum = Mathf.Min(combatRepositionInterval.x, combatRepositionInterval.y);
        float maximum = Mathf.Max(combatRepositionInterval.x, combatRepositionInterval.y);
        nextRepositionAt = Time.time + UnityEngine.Random.Range(
            Mathf.Max(0.5f, minimum),
            Mathf.Max(0.5f, maximum));
    }

    void CancelTacticalMovement()
    {
        repositionUntil = 0f;
        coverHoldUntil = 0f;
        tacticalDestinationIsCover = false;
    }

    void RebuildPath(Vector3 destination)
    {
        nextPathRebuildAt = Time.time + Mathf.Max(0.15f, pathRebuildInterval);
        lastPathDestination = destination;

        float sampleRadius = Mathf.Max(0.5f, navMeshSampleRadius);
        if (!TrySampleNavigationPosition(transform.position, sampleRadius, out NavMeshHit startHit) ||
            !TrySampleNavigationPosition(destination, sampleRadius, out NavMeshHit destinationHit))
        {
            FailedPathBuilds++;
            ClearPath(false);
            return;
        }

        if (navigationPath == null)
            navigationPath = new NavMeshPath();

        if (!TryCalculateCompletePath(startHit.position, destinationHit.position, navigationPath))
        {
            FailedPathBuilds++;
            ClearPath(false);
            return;
        }

        pathCorners = navigationPath.corners;
        currentPathStatus = navigationPath.status;
        currentPathCorner = pathCorners.Length > 1 ? 1 : 0;
        SuccessfulPathBuilds++;
    }

    bool TrySampleNavigationPosition(Vector3 requestedPosition, float radius, out NavMeshHit hit)
    {
        if (!NavMesh.SamplePosition(requestedPosition, out hit, radius, NavMesh.AllAreas))
            return false;

        float verticalLimit = Mathf.Max(0.25f, maxNavMeshVerticalSnap);
        if (Mathf.Abs(hit.position.y - requestedPosition.y) <= verticalLimit)
            return true;

        RejectedVerticalSamples++;
        hit = new NavMeshHit();
        return false;
    }

    bool TryCalculateCompletePath(Vector3 start, Vector3 destination, NavMeshPath path)
    {
        if (!NavMesh.CalculatePath(start, destination, NavMesh.AllAreas, path))
            return false;

        if (path.status == NavMeshPathStatus.PathComplete)
            return true;

        if (path.status == NavMeshPathStatus.PathPartial)
            RejectedPartialPaths++;

        return false;
    }

    void ClearPath(bool resetDestination = true)
    {
        pathCorners = Array.Empty<Vector3>();
        currentPathCorner = 0;
        currentPathStatus = NavMeshPathStatus.PathInvalid;
        if (resetDestination)
            lastPathDestination = Vector3.zero;
    }

    static float PlanarDistance(Vector3 left, Vector3 right)
    {
        left.y = 0f;
        right.y = 0f;
        return Vector3.Distance(left, right);
    }

    void ApplyMovement(Vector3 horizontalVelocity)
    {
        lastMovementVelocity = horizontalVelocity;
        if (characterController != null && characterController.enabled)
        {
            if (characterController.isGrounded)
                verticalVelocity = -1f;
            else
                verticalVelocity += Physics.gravity.y * Time.deltaTime;

            Vector3 movement = horizontalVelocity + Vector3.up * verticalVelocity;
            characterController.Move(movement * Time.deltaTime);
            return;
        }

        transform.position += horizontalVelocity * Time.deltaTime;
    }

    void RotateTowards(Vector3 direction)
    {
        direction.y = 0f;
        if (direction.sqrMagnitude < 0.001f)
            return;

        Quaternion targetRotation = Quaternion.LookRotation(direction.normalized, Vector3.up);
        transform.rotation = Quaternion.RotateTowards(
            transform.rotation,
            targetRotation,
            Mathf.Max(0f, turnSpeed) * Time.deltaTime);
    }

    bool HasLineOfSight(PlayerHealth candidate, Vector3 aimPoint)
    {
        Vector3 origin = GetFireOrigin();
        Vector3 direction = aimPoint - origin;
        float distance = direction.magnitude;
        if (distance <= 0.01f)
            return true;

        RaycastHit[] hits = Physics.RaycastAll(
            origin,
            direction / distance,
            distance + 0.1f,
            Physics.DefaultRaycastLayers,
            QueryTriggerInteraction.Collide);
        Array.Sort(hits, (left, right) => left.distance.CompareTo(right.distance));

        foreach (RaycastHit hit in hits)
        {
            if (hit.collider == null || hit.collider.transform.IsChildOf(transform))
                continue;

            PlayerHealth hitHealth = hit.collider.GetComponentInParent<PlayerHealth>();
            return hitHealth == candidate;
        }

        return true;
    }

    bool CanSeeTarget(PlayerHealth candidate, Vector3 aimPoint)
    {
        Vector3 toTarget = aimPoint - GetFireOrigin();
        Vector3 planarDirection = Vector3.ProjectOnPlane(toTarget, Vector3.up);
        float maxRange = Mathf.Max(1f, detectionRange);
        if (planarDirection.sqrMagnitude > maxRange * maxRange)
            return false;

        if (planarDirection.sqrMagnitude > 0.001f)
        {
            float halfAngle = Mathf.Clamp(horizontalFieldOfView, 30f, 180f) * 0.5f;
            if (Vector3.Angle(transform.forward, planarDirection) > halfAngle)
                return false;
        }

        return HasLineOfSight(candidate, aimPoint);
    }

    Vector3 GetFireOrigin()
    {
        if (firePoint != null)
        {
            float maxDistance = Mathf.Max(0.5f, relay.maxMuzzleDistanceFromPlayer) - 0.05f;
            if ((firePoint.position - transform.position).sqrMagnitude <= maxDistance * maxDistance)
                return firePoint.position;
        }

        return transform.position + Vector3.up * 1.35f;
    }

    static Vector3 GetAimPoint(PlayerHealth candidate)
    {
        return candidate.transform.position + Vector3.up * 1.05f;
    }

    Vector3 GetFallbackDestination()
    {
        PlayerTeam opposingTeam = health.team == PlayerTeam.Red ? PlayerTeam.Blue : PlayerTeam.Red;
        bool needsPatrolPoint = Time.time >= nextPatrolAt ||
                                PlanarDistance(transform.position, patrolDestination) <= Mathf.Max(0.5f, patrolReachDistance);
        if (needsPatrolPoint)
        {
            int identityOffset = Mathf.Abs(GetInstanceID());
            patrolIndex++;
            int patrolSeed = patrolIndex + identityOffset;
            int spawnFrequency = Mathf.Clamp(enemySpawnPatrolFrequency, 2, 6);
            bool useCentralRoute = Mathf.Abs(patrolSeed) % spawnFrequency != 0;
            if (useCentralRoute && TryGetCentralPatrolDestination(patrolSeed, out Vector3 centralDestination))
            {
                patrolDestination = centralDestination;
                CentralPatrolSelections++;
            }
            else
            {
                Transform nextPoint = TeamSpawnPoint.GetSpawnPoint(opposingTeam, patrolSeed);
                if (nextPoint != null)
                    patrolDestination = nextPoint.position;
            }

            float minimum = Mathf.Min(patrolRetargetRange.x, patrolRetargetRange.y);
            float maximum = Mathf.Max(patrolRetargetRange.x, patrolRetargetRange.y);
            nextPatrolAt = Time.time + UnityEngine.Random.Range(
                Mathf.Max(1f, minimum),
                Mathf.Max(1f, maximum));
            PatrolSelections++;
        }

        if (patrolDestination != Vector3.zero)
            return patrolDestination;

        Transform opposingSpawn = TeamSpawnPoint.GetSpawnPoint(opposingTeam, patrolIndex + Mathf.Abs(GetInstanceID()));
        if (opposingSpawn != null)
            return opposingSpawn.position;

        return transform.position + transform.forward * 4f;
    }

    bool TryGetCentralPatrolDestination(int seed, out Vector3 destination)
    {
        destination = transform.position;
        if (!TryGetSpawnCenter(PlayerTeam.Red, out Vector3 redCenter) ||
            !TryGetSpawnCenter(PlayerTeam.Blue, out Vector3 blueCenter))
        {
            return false;
        }

        Vector3 arenaCenter = (redCenter + blueCenter) * 0.5f;
        float minimumRadius = Mathf.Max(0f, Mathf.Min(centralPatrolRadius.x, centralPatrolRadius.y));
        float maximumRadius = Mathf.Max(minimumRadius, Mathf.Max(centralPatrolRadius.x, centralPatrolRadius.y));
        float normalizedRadius = Mathf.Repeat(Mathf.Abs(seed) * 0.618034f, 1f);
        float radius = Mathf.Lerp(minimumRadius, maximumRadius, normalizedRadius);
        float angle = Mathf.Repeat(seed * 137.50776f, 360f);
        Vector3 radialDirection = Quaternion.Euler(0f, angle, 0f) * Vector3.forward;
        Vector3 requestedPosition = arenaCenter + radialDirection * radius;

        if (!TrySampleNavigationPosition(requestedPosition, 5f, out NavMeshHit hit) &&
            !TrySampleNavigationPosition(arenaCenter, 8f, out hit))
        {
            return false;
        }

        destination = hit.position;
        return true;
    }

    static bool TryGetSpawnCenter(PlayerTeam team, out Vector3 center)
    {
        center = Vector3.zero;
        int count = 0;
        foreach (TeamSpawnPoint point in FindObjectsOfType<TeamSpawnPoint>())
        {
            if (point == null || point.team != team)
                continue;

            center += point.transform.position;
            count++;
        }

        if (count == 0)
            return false;

        center /= count;
        return true;
    }
}
