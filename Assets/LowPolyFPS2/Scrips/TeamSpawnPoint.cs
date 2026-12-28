using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

public enum PlayerTeam
{
    Red,
    Blue
}

public class TeamSpawnPoint : MonoBehaviour
{
    private static readonly List<TeamSpawnPoint> spawnPoints = new();
    private static readonly Dictionary<int, int> lastSpawnByPlayer = new();
    private static readonly Dictionary<int, float> reservedUntil = new();
    private static int nextRedSpawnIndex;
    private static int nextBlueSpawnIndex;

    public PlayerTeam team;

    [Header("Safety Scoring")]
    public float enemyAvoidDistance = 14f;
    public float teammateSpacing = 2.5f;
    public float lineOfSightPenalty = 18f;
    public float repeatSpawnPenalty = 12f;

    [Header("Placement Validation")]
    public float groundProbeHeight = 1.5f;
    public float groundProbeDistance = 3f;
    public float maxGroundOffset = 0.75f;
    public float maxGroundSlope = 50f;
    public float navMeshSampleRadius = 1.5f;
    public float maxNavMeshOffset = 0.75f;
    public bool requireNearbyNavMesh;

    [Header("Local Placement Search")]
    [Min(0f)] public float placementSearchRadius = 2f;
    [Range(0, 32)] public int placementSearchSamples = 16;
    [Min(0.1f)] public float obstacleProbeRadius = 0.3f;
    [Min(0.5f)] public float obstacleProbeDistance = 3f;
    [Min(0f)] public float minimumObstacleClearance = 1.1f;

    [Header("Initial Facing")]
    [Min(1f)] public float facingProbeDistance = 8f;
    [Min(0f)] public float facingProbeRadius = 0.2f;
    [Range(0f, 90f)] public float maximumFacingOffset = 75f;
    [Range(1, 6)] public int facingSearchSteps = 3;

    void OnEnable()
    {
        if (!spawnPoints.Contains(this))
            spawnPoints.Add(this);
    }

    void OnDisable()
    {
        spawnPoints.Remove(this);

        if (spawnPoints.Count == 0)
        {
            lastSpawnByPlayer.Clear();
            reservedUntil.Clear();
            nextRedSpawnIndex = 0;
            nextBlueSpawnIndex = 0;
        }
    }

    public static Transform GetSpawnPoint(PlayerTeam team)
    {
        int index = team == PlayerTeam.Red ? nextRedSpawnIndex++ : nextBlueSpawnIndex++;
        return GetSpawnPoint(team, index);
    }

    public static Transform GetSpawnPoint(PlayerTeam team, int index)
    {
        List<TeamSpawnPoint> matchingPoints = GetMatchingPoints(team);

        if (matchingPoints.Count == 0)
            return null;

        int safeIndex = Mathf.Abs(index) % matchingPoints.Count;
        return matchingPoints[safeIndex].transform;
    }

    public static Transform GetSafeSpawnPoint(PlayerTeam team, PlayerHealth spawningPlayer)
    {
        TeamSpawnPoint selected = SelectSafeSpawnPoint(team, spawningPlayer, out _);
        return selected != null ? selected.transform : null;
    }

    public static bool TryGetSafeSpawnPose(
        PlayerTeam team,
        PlayerHealth spawningPlayer,
        out Vector3 position,
        out Quaternion rotation)
    {
        TeamSpawnPoint selected = SelectSafeSpawnPoint(team, spawningPlayer, out position);
        if (selected == null)
        {
            rotation = Quaternion.identity;
            return false;
        }

        rotation = GetFacingRotation(selected.transform, team);
        return true;
    }

    static TeamSpawnPoint SelectSafeSpawnPoint(
        PlayerTeam team,
        PlayerHealth spawningPlayer,
        out Vector3 selectedPosition)
    {
        List<TeamSpawnPoint> matchingPoints = GetMatchingPoints(team);
        if (matchingPoints.Count == 0)
        {
            selectedPosition = Vector3.zero;
            return null;
        }

        int fallbackIndex = team == PlayerTeam.Red ? nextRedSpawnIndex++ : nextBlueSpawnIndex++;
        int preferredIndex = Mathf.Abs(fallbackIndex) % matchingPoints.Count;
        int playerKey = spawningPlayer != null ? spawningPlayer.GetInstanceID() : 0;
        lastSpawnByPlayer.TryGetValue(playerKey, out int previousSpawnId);

        TeamSpawnPoint bestPoint = null;
        selectedPosition = matchingPoints[preferredIndex].transform.position;
        bool bestPlacementValid = false;
        float bestScore = float.NegativeInfinity;
        for (int index = 0; index < matchingPoints.Count; index++)
        {
            TeamSpawnPoint candidate = matchingPoints[index];
            bool placementValid = candidate.TryResolveSpawnPosition(spawningPlayer, out Vector3 candidatePosition);
            float score = candidate.CalculateSafetyScore(spawningPlayer, candidatePosition);
            if (!placementValid)
                score -= 10000f;

            int candidateId = candidate.GetInstanceID();
            if (candidateId == previousSpawnId)
                score -= Mathf.Max(0f, candidate.repeatSpawnPenalty);

            if (reservedUntil.TryGetValue(candidateId, out float reservationEnd) && reservationEnd > Time.time)
                score -= 1000f;

            int circularDistance = Mathf.Min(
                Mathf.Abs(index - preferredIndex),
                matchingPoints.Count - Mathf.Abs(index - preferredIndex));
            score -= circularDistance * 0.05f;

            if (bestPoint == null || score > bestScore)
            {
                bestPoint = candidate;
                bestScore = score;
                bestPlacementValid = placementValid;
                selectedPosition = candidatePosition;
            }
        }

        if (bestPoint == null)
        {
            bestPoint = matchingPoints[preferredIndex];
            bestPoint.TryResolveSpawnPosition(spawningPlayer, out selectedPosition);
        }

        if (!bestPlacementValid)
        {
            Debug.LogWarning(
                $"No fully clear {team} spawn point was available. Using {bestPoint.name} as fallback.");
        }

        int selectedId = bestPoint.GetInstanceID();
        lastSpawnByPlayer[playerKey] = selectedId;
        reservedUntil[selectedId] = Time.time + 0.35f;
        return bestPoint;
    }

    float CalculateSafetyScore(PlayerHealth spawningPlayer, Vector3 candidatePosition)
    {
        float score = 0f;

        foreach (PlayerHealth other in FindObjectsOfType<PlayerHealth>())
        {
            if (other == null || other == spawningPlayer)
                continue;

            float distance = Vector3.Distance(candidatePosition, other.transform.position);
            if (other.team == team)
            {
                if (!other.isDead && distance < teammateSpacing)
                    score -= (teammateSpacing - distance) * 10f;
                continue;
            }

            if (other.isDead)
                continue;

            score += Mathf.Min(distance, 35f) * 0.6f;
            if (distance < enemyAvoidDistance)
                score -= (enemyAvoidDistance - distance) * 12f;

            if (HasDirectSightTo(candidatePosition, other))
            {
                float distanceFactor = 1f - Mathf.InverseLerp(4f, 35f, distance);
                score -= Mathf.Max(0f, lineOfSightPenalty) * Mathf.Lerp(0.25f, 1f, distanceFactor);
            }
        }

        return score;
    }

    bool HasDirectSightTo(Vector3 candidatePosition, PlayerHealth enemy)
    {
        Vector3 start = candidatePosition + Vector3.up * 1.25f;
        Vector3 end = enemy.transform.position + Vector3.up * 1.1f;
        Vector3 direction = end - start;
        float distance = direction.magnitude;
        if (distance <= 0.01f)
            return true;

        RaycastHit[] hits = Physics.RaycastAll(
            start,
            direction / distance,
            distance,
            Physics.DefaultRaycastLayers,
            QueryTriggerInteraction.Ignore);
        System.Array.Sort(hits, (left, right) => left.distance.CompareTo(right.distance));

        foreach (RaycastHit hit in hits)
        {
            if (hit.collider == null)
                continue;

            PlayerHealth hitPlayer = hit.collider.GetComponentInParent<PlayerHealth>();
            if (hitPlayer == enemy)
                return true;

            if (hitPlayer != null)
                continue;

            return false;
        }

        return true;
    }

    bool TryResolveSpawnPosition(PlayerHealth spawningPlayer, out Vector3 resolvedPosition)
    {
        resolvedPosition = transform.position;
        int sampleCount = Mathf.Clamp(placementSearchSamples, 0, 32);
        float searchRadius = Mathf.Max(0f, placementSearchRadius);
        bool foundPosition = false;
        float bestScore = float.NegativeInfinity;
        Vector3 inwardDirection = GetOpposingSpawnCenter(team) - transform.position;
        inwardDirection.y = 0f;
        if (inwardDirection.sqrMagnitude > 0.001f)
            inwardDirection.Normalize();

        for (int sampleIndex = 0; sampleIndex <= sampleCount; sampleIndex++)
        {
            Vector3 requestedPosition = transform.position;
            if (sampleIndex > 0 && searchRadius > 0.01f)
            {
                float normalizedIndex = sampleIndex / (float)sampleCount;
                float radius = searchRadius * Mathf.Sqrt(normalizedIndex);
                float angle = sampleIndex * 137.50776f * Mathf.Deg2Rad;
                requestedPosition += new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * radius;
            }

            if (!TryProjectSpawnPosition(requestedPosition, spawningPlayer, out Vector3 candidatePosition))
                continue;

            float clearance = MeasureObstacleClearance(candidatePosition);
            float anchorDistance = Vector3.Distance(transform.position, candidatePosition);
            Vector3 planarOffset = candidatePosition - transform.position;
            planarOffset.y = 0f;
            float inwardProgress = inwardDirection.sqrMagnitude > 0.001f
                ? Vector3.Dot(planarOffset, inwardDirection)
                : 0f;
            float clearanceShortfall = Mathf.Max(0f, minimumObstacleClearance - clearance);
            float outwardPenalty = Mathf.Max(0f, -inwardProgress) * 10f;
            float score = clearance * 8f - anchorDistance * 1.75f + inwardProgress * 1.5f -
                          clearanceShortfall * 40f - outwardPenalty;
            if (!foundPosition || score > bestScore)
            {
                foundPosition = true;
                bestScore = score;
                resolvedPosition = candidatePosition;
            }
        }

        return foundPosition;
    }

    bool TryProjectSpawnPosition(
        Vector3 requestedPosition,
        PlayerHealth spawningPlayer,
        out Vector3 projectedPosition)
    {
        projectedPosition = requestedPosition;
        Vector3 rayOrigin = requestedPosition + Vector3.up * Mathf.Max(0.25f, groundProbeHeight);
        float rayDistance = Mathf.Max(0.5f, groundProbeHeight + groundProbeDistance);
        RaycastHit[] hits = Physics.RaycastAll(
            rayOrigin,
            Vector3.down,
            rayDistance,
            Physics.DefaultRaycastLayers,
            QueryTriggerInteraction.Ignore);
        System.Array.Sort(hits, (left, right) => left.distance.CompareTo(right.distance));

        bool foundGround = false;
        foreach (RaycastHit hit in hits)
        {
            if (hit.collider == null || hit.collider.GetComponentInParent<PlayerHealth>() != null)
                continue;

            if (Mathf.Abs(hit.point.y - transform.position.y) > Mathf.Max(0.1f, maxGroundOffset))
                continue;

            if (Vector3.Angle(hit.normal, Vector3.up) > Mathf.Clamp(maxGroundSlope, 0f, 89f))
                continue;

            projectedPosition = new Vector3(requestedPosition.x, hit.point.y + 0.03f, requestedPosition.z);
            foundGround = true;
            break;
        }

        if (!foundGround)
            return false;

        bool hasNearbyNavMesh = NavMesh.SamplePosition(
            projectedPosition,
            out NavMeshHit navHit,
            Mathf.Max(0.25f, navMeshSampleRadius),
            NavMesh.AllAreas);
        if (hasNearbyNavMesh)
        {
            Vector3 planarOffset = navHit.position - projectedPosition;
            planarOffset.y = 0f;
            hasNearbyNavMesh = planarOffset.magnitude <= Mathf.Max(0.25f, navMeshSampleRadius) &&
                               Mathf.Abs(navHit.position.y - projectedPosition.y) <=
                               Mathf.Max(0.1f, maxNavMeshOffset);
        }

        if (requireNearbyNavMesh && !hasNearbyNavMesh)
            return false;

        return HasCapsuleClearance(projectedPosition, spawningPlayer);
    }

    float MeasureObstacleClearance(Vector3 position)
    {
        float maxDistance = Mathf.Max(0.5f, obstacleProbeDistance);
        float probeRadius = Mathf.Max(0.1f, obstacleProbeRadius);
        float minimumDistance = maxDistance;
        Vector3 origin = position + Vector3.up * 0.9f;

        const int DirectionCount = 24;
        for (int index = 0; index < DirectionCount; index++)
        {
            Vector3 direction = Quaternion.Euler(0f, index * (360f / DirectionCount), 0f) * Vector3.forward;
            if (Physics.SphereCast(
                    origin,
                    probeRadius,
                    direction,
                    out RaycastHit hit,
                    maxDistance,
                    Physics.DefaultRaycastLayers,
                    QueryTriggerInteraction.Ignore))
            {
                minimumDistance = Mathf.Min(minimumDistance, hit.distance);
            }
        }

        return minimumDistance;
    }

    bool HasCapsuleClearance(Vector3 position, PlayerHealth spawningPlayer)
    {
        CharacterController controller = spawningPlayer != null
            ? spawningPlayer.GetComponent<CharacterController>()
            : null;
        Vector3 scale = spawningPlayer != null ? spawningPlayer.transform.lossyScale : Vector3.one;
        float radius = controller != null
            ? controller.radius * Mathf.Max(Mathf.Abs(scale.x), Mathf.Abs(scale.z))
            : 0.35f;
        float height = controller != null
            ? controller.height * Mathf.Abs(scale.y)
            : 1.8f;
        float centerY = controller != null
            ? controller.center.y * Mathf.Abs(scale.y)
            : height * 0.5f;

        float clearanceRadius = Mathf.Max(0.1f, radius * 0.85f);
        float halfSegment = Mathf.Max(0f, height * 0.5f - clearanceRadius);
        Vector3 center = position + Vector3.up * centerY;
        Vector3 bottom = center - Vector3.up * halfSegment;
        Vector3 top = center + Vector3.up * halfSegment;
        Collider[] overlaps = Physics.OverlapCapsule(
            bottom,
            top,
            clearanceRadius,
            Physics.DefaultRaycastLayers,
            QueryTriggerInteraction.Ignore);

        foreach (Collider overlap in overlaps)
        {
            if (overlap == null || overlap.GetComponentInParent<PlayerHealth>() != null)
                continue;

            return false;
        }

        return true;
    }

    public static Quaternion GetFacingRotation(Transform spawnPoint, PlayerTeam team)
    {
        if (spawnPoint == null)
            return Quaternion.identity;

        Vector3 opposingCenter = GetOpposingSpawnCenter(team, out int opposingCount);

        if (opposingCount == 0)
            return spawnPoint.rotation;

        Vector3 desiredDirection = opposingCenter - spawnPoint.position;
        desiredDirection.y = 0f;
        if (desiredDirection.sqrMagnitude <= 0.001f)
            return spawnPoint.rotation;

        TeamSpawnPoint settings = spawnPoint.GetComponent<TeamSpawnPoint>();
        Vector3 facingDirection = settings != null
            ? settings.FindClearFacingDirection(spawnPoint.position, desiredDirection.normalized)
            : desiredDirection.normalized;
        return Quaternion.LookRotation(facingDirection, Vector3.up);
    }

    static Vector3 GetOpposingSpawnCenter(PlayerTeam team)
    {
        return GetOpposingSpawnCenter(team, out _);
    }

    static Vector3 GetOpposingSpawnCenter(PlayerTeam team, out int opposingCount)
    {
        Vector3 opposingCenter = Vector3.zero;
        opposingCount = 0;
        IReadOnlyList<TeamSpawnPoint> availablePoints = spawnPoints.Count > 0
            ? spawnPoints
            : FindObjectsOfType<TeamSpawnPoint>();
        foreach (TeamSpawnPoint point in availablePoints)
        {
            if (point == null || point.team == team)
                continue;

            opposingCenter += point.transform.position;
            opposingCount++;
        }

        return opposingCount > 0 ? opposingCenter / opposingCount : Vector3.zero;
    }

    Vector3 FindClearFacingDirection(Vector3 position, Vector3 desiredDirection)
    {
        int steps = Mathf.Clamp(facingSearchSteps, 1, 6);
        float maximumOffset = Mathf.Clamp(maximumFacingOffset, 0f, 90f);
        float probeDistance = Mathf.Max(1f, facingProbeDistance);
        Vector3 origin = position + Vector3.up * 1.25f;
        Vector3 bestDirection = desiredDirection;
        float bestScore = float.NegativeInfinity;

        for (int step = -steps; step <= steps; step++)
        {
            float angle = steps > 0 ? maximumOffset * step / steps : 0f;
            Vector3 direction = Quaternion.AngleAxis(angle, Vector3.up) * desiredDirection;
            float clearance = probeDistance;
            bool blocked = facingProbeRadius > 0.01f
                ? Physics.SphereCast(
                    origin,
                    facingProbeRadius,
                    direction,
                    out RaycastHit sphereHit,
                    probeDistance,
                    Physics.DefaultRaycastLayers,
                    QueryTriggerInteraction.Ignore)
                : Physics.Raycast(
                    origin,
                    direction,
                    out sphereHit,
                    probeDistance,
                    Physics.DefaultRaycastLayers,
                    QueryTriggerInteraction.Ignore);
            if (blocked)
                clearance = sphereHit.distance;

            float alignment = Vector3.Dot(desiredDirection, direction);
            float score = clearance + alignment * 2.5f;
            if (score > bestScore)
            {
                bestScore = score;
                bestDirection = direction;
            }
        }

        return bestDirection.normalized;
    }

    static List<TeamSpawnPoint> GetMatchingPoints(PlayerTeam team)
    {
        List<TeamSpawnPoint> matchingPoints = new();
        foreach (TeamSpawnPoint spawnPoint in spawnPoints)
        {
            if (spawnPoint != null && spawnPoint.team == team)
                matchingPoints.Add(spawnPoint);
        }

        matchingPoints.Sort((left, right) => string.CompareOrdinal(left.name, right.name));
        return matchingPoints;
    }
}
