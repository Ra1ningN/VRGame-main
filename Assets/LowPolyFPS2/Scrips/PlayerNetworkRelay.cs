using Mirror;
using System;
using System.Collections;
using UnityEngine;
using UnityEngine.Rendering;

public class PlayerNetworkRelay : NetworkBehaviour
{
    public event Action ShotVisualRequested;

    [Header("Shooting")]
    public float damage = 25f;
    public float range = 100f;
    public float fullDamageDistance = 10f;
    [Range(0f, 1f)]
    public float minDamageMultiplier = 0.45f;

    [Header("Weapon Handling")]
    [Min(0.02f)]
    public float fireInterval = 0.125f;
    [Range(0f, 0.05f)]
    public float fireIntervalGrace = 0.015f;
    [Range(0f, 5f)]
    public float firstShotSpread = 0.08f;
    [Range(0f, 5f)]
    public float spreadPerShot = 0.12f;
    [Range(0f, 10f)]
    public float maxSpread = 1.25f;
    [Min(0f)]
    public float spreadRecoveryPerSecond = 0.55f;
    [Min(0.5f)]
    public float maxMuzzleDistanceFromPlayer = 4f;

    [Header("Movement Accuracy")]
    [Min(0f)]
    public float movementSpreadStartSpeed = 0.6f;
    [Min(0.1f)]
    public float movementSpreadFullSpeed = 5f;
    [Min(0f)]
    public float movementSpreadAtFullSpeed = 0.9f;
    [Min(0f)]
    public float movementSpeedSmoothing = 12f;
    [Min(0.5f)]
    public float movementTeleportThreshold = 4f;

    [Header("Hit Location Damage")]
    public float headMultiplier = 2f;
    public float bodyMultiplier = 1f;
    public float limbMultiplier = 0.75f;

    [Header("Effects")]
    public GameObject impactPrefab;
    public Color bloodColor = new Color(0.75f, 0.02f, 0.02f, 1f);
    public Color sparkColor = new Color(1f, 0.65f, 0.12f, 1f);
    public int bloodParticleCount = 18;
    public int sparkParticleCount = 14;
    public bool showBulletTracer = true;
    public float tracerDuration = 0.12f;
    public float tracerWidth = 0.035f;
    public float tracerStartOffset = 0f;
    public Color tracerHitColor = new Color(1f, 0.9f, 0.25f, 1f);
    public Color tracerMissColor = new Color(0.55f, 0.75f, 1f, 1f);

    [Header("Gunshot Audio")]
    public AudioClip shotAudioClip;
    [Range(0f, 1f)]
    public float shotVolume = 0.9f;
    public Vector2 shotPitchRange = new Vector2(0.96f, 1.04f);
    public float shotMinDistance = 2f;
    public float shotMaxDistance = 45f;

    [Header("Reload and Impact Audio")]
    public AudioClip reloadStartAudioClip;
    public AudioClip reloadCompleteAudioClip;
    public AudioClip characterImpactAudioClip;
    public AudioClip worldImpactAudioClip;
    [Range(0f, 1f)]
    public float reloadVolume = 0.7f;
    [Range(0f, 1f)]
    public float impactVolume = 0.65f;
    public float actionAudioMaxDistance = 18f;

    private static Material tracerMaterial;
    private static Material bloodMaterial;
    private static Material sparkMaterial;
    private WeaponAmmo weaponAmmo;
    private PlayerHealth playerHealth;
    private double nextAllowedShotTime;
    private double lastAcceptedShotTime;
    private float accumulatedSpread;
    private uint acceptedShotSequence;
    private Vector3 lastMovementSamplePosition;
    private double lastMovementSampleTime;

    public float EstimatedHorizontalSpeed { get; private set; }

    void Awake()
    {
        CacheComponents();
    }

    public override void OnStartServer()
    {
        base.OnStartServer();
        nextAllowedShotTime = 0d;
        lastAcceptedShotTime = NetworkTime.time;
        accumulatedSpread = Mathf.Max(0f, firstShotSpread);
        acceptedShotSequence = 0u;
        ResetMovementSample(NetworkTime.time);
    }

    [ServerCallback]
    void Update()
    {
        SampleServerMovement(NetworkTime.time);
    }

    void CacheComponents()
    {
        if (weaponAmmo == null)
            weaponAmmo = GetComponentInChildren<WeaponAmmo>();

        if (playerHealth == null)
            playerHealth = GetComponent<PlayerHealth>();
    }

    [Command]
    public void CmdShoot(Vector3 origin, Vector3 direction)
    {
        ServerTryShoot(origin, direction);
    }

    [Server]
    public bool ServerTryShoot(Vector3 origin, Vector3 direction)
    {
        CacheComponents();

        if (TeamDeathmatchManager.IsMatchEnded())
            return false;

        if (playerHealth != null && playerHealth.isDead)
            return false;

        if (direction.sqrMagnitude < 0.0001f)
            return false;

        direction.Normalize();

        float maxMuzzleDistance = Mathf.Max(0.5f, maxMuzzleDistanceFromPlayer);
        if ((origin - transform.position).sqrMagnitude > maxMuzzleDistance * maxMuzzleDistance)
            return false;

        double shotTime = NetworkTime.time;
        double interval = Mathf.Max(0.02f, fireInterval);
        double intervalGrace = Math.Min(interval * 0.25d, Mathf.Clamp(fireIntervalGrace, 0f, 0.05f));
        if (shotTime + intervalGrace < nextAllowedShotTime)
            return false;

        if (weaponAmmo == null || !weaponAmmo.Fire())
            return false;

        if (playerHealth != null)
            playerHealth.CancelRespawnProtectionOnAttack();

        SampleServerMovement(shotTime);
        float recoveredWeaponSpread = GetRecoveredSpread(shotTime);
        float movementSpread = GetMovementSpreadForSpeed(EstimatedHorizontalSpeed);
        float shotSpread = recoveredWeaponSpread + movementSpread;
        direction = ApplyShotSpread(direction, shotSpread, acceptedShotSequence++);
        accumulatedSpread = Mathf.Min(
            Mathf.Max(firstShotSpread, maxSpread),
            recoveredWeaponSpread + Mathf.Max(0f, spreadPerShot));
        lastAcceptedShotTime = shotTime;
        nextAllowedShotTime = Math.Max(shotTime, nextAllowedShotTime) + interval;

        SendRemoteShotAudio(origin);

        Ray ray = new Ray(origin, direction);
        Vector3 endPoint = origin + direction * range;
        Vector3 tracerStart = GetTracerStart(origin, endPoint, direction);

        if (!TryGetShotHit(ray, out RaycastHit hit))
        {
            RpcPlayTracer(tracerStart, endPoint, false);
            return true;
        }

        endPoint = hit.point;
        tracerStart = GetTracerStart(origin, endPoint, direction);
        bool damagedEnemy = false;
        bool hitEnemyPlayer = false;
        bool hitHead = false;

        PlayerHitbox targetHitbox = hit.collider.GetComponent<PlayerHitbox>();
        PlayerHealth targetHealth = targetHitbox != null
            ? targetHitbox.Owner
            : hit.collider.GetComponentInParent<PlayerHealth>();
        if (targetHealth != null && targetHealth != playerHealth)
        {
            if (playerHealth != null && targetHealth.team == playerHealth.team)
            {
                RpcPlayTracer(tracerStart, endPoint, true);
                RpcPlayImpact(hit.point, hit.normal);
                return true;
            }

            hitEnemyPlayer = true;
            hitHead = targetHitbox != null
                ? targetHitbox.Region == PlayerHitRegion.Head
                : IsHeadHit(hit.collider.transform, targetHealth.transform);
            float finalDamage = CalculateDamage(hit, targetHealth.transform, targetHitbox);
            int healthBeforeHit = targetHealth.currentHealth;
            targetHealth.TakeHitDamage(finalDamage, playerHealth, hitHead);
            damagedEnemy = targetHealth.currentHealth < healthBeforeHit;
        }

        RpcPlayTracer(tracerStart, endPoint, true);
        if (hitEnemyPlayer)
            RpcPlayCharacterImpact(hit.point, hit.normal, hitHead);
        else
            RpcPlayImpact(hit.point, hit.normal);

        if (damagedEnemy && connectionToClient != null)
            TargetShowHitFeedback(connectionToClient, targetHealth != null && targetHealth.isDead, hitHead);

        return true;
    }

    float GetRecoveredSpread(double shotTime)
    {
        float minimumSpread = Mathf.Max(0f, firstShotSpread);
        float elapsed = Mathf.Max(0f, (float)(shotTime - lastAcceptedShotTime));
        return Mathf.Max(
            minimumSpread,
            accumulatedSpread - Mathf.Max(0f, spreadRecoveryPerSecond) * elapsed);
    }

    public float GetMovementSpreadForSpeed(float horizontalSpeed)
    {
        float startSpeed = Mathf.Max(0f, movementSpreadStartSpeed);
        float fullSpeed = Mathf.Max(startSpeed + 0.01f, movementSpreadFullSpeed);
        float speedRatio = Mathf.InverseLerp(startSpeed, fullSpeed, Mathf.Max(0f, horizontalSpeed));
        return speedRatio * Mathf.Max(0f, movementSpreadAtFullSpeed);
    }

    [Server]
    void SampleServerMovement(double sampleTime)
    {
        if (lastMovementSampleTime <= 0d)
        {
            ResetMovementSample(sampleTime);
            return;
        }

        double elapsed = sampleTime - lastMovementSampleTime;
        if (elapsed <= 0.0001d)
            return;

        Vector3 currentPosition = transform.position;
        Vector3 movement = currentPosition - lastMovementSamplePosition;
        movement.y = 0f;

        float teleportThreshold = Mathf.Max(0.5f, movementTeleportThreshold);
        if (movement.sqrMagnitude > teleportThreshold * teleportThreshold || elapsed > 1d)
        {
            EstimatedHorizontalSpeed = 0f;
        }
        else
        {
            float rawSpeed = movement.magnitude / Mathf.Max(0.0001f, (float)elapsed);
            float smoothing = Mathf.Max(0f, movementSpeedSmoothing);
            float blend = smoothing <= 0f
                ? 1f
                : 1f - Mathf.Exp(-smoothing * (float)elapsed);
            EstimatedHorizontalSpeed = Mathf.Lerp(EstimatedHorizontalSpeed, rawSpeed, blend);
        }

        lastMovementSamplePosition = currentPosition;
        lastMovementSampleTime = sampleTime;
    }

    [Server]
    void ResetMovementSample(double sampleTime)
    {
        lastMovementSamplePosition = transform.position;
        lastMovementSampleTime = sampleTime;
        EstimatedHorizontalSpeed = 0f;
    }

    Vector3 ApplyShotSpread(Vector3 direction, float spreadDegrees, uint sequence)
    {
        if (spreadDegrees <= 0.0001f)
            return direction;

        uint seed = sequence * 747796405u + netId * 2891336453u + 277803737u;
        float radialSample = HashToUnitFloat(ref seed);
        float angularSample = HashToUnitFloat(ref seed);
        float radius = Mathf.Sqrt(radialSample) * Mathf.Tan(spreadDegrees * Mathf.Deg2Rad);
        float angle = angularSample * Mathf.PI * 2f;

        Vector3 referenceUp = Mathf.Abs(Vector3.Dot(direction, Vector3.up)) > 0.98f
            ? Vector3.right
            : Vector3.up;
        Vector3 right = Vector3.Cross(referenceUp, direction).normalized;
        Vector3 up = Vector3.Cross(direction, right).normalized;

        return (direction + right * (Mathf.Cos(angle) * radius) + up * (Mathf.Sin(angle) * radius)).normalized;
    }

    static float HashToUnitFloat(ref uint value)
    {
        value ^= value >> 16;
        value *= 2246822519u;
        value ^= value >> 13;
        value *= 3266489917u;
        value ^= value >> 16;
        return (value & 0x00FFFFFFu) / 16777216f;
    }

    Vector3 GetTracerStart(Vector3 origin, Vector3 endPoint, Vector3 direction)
    {
        float shotLength = Vector3.Distance(origin, endPoint);
        if (shotLength <= tracerStartOffset + 0.05f)
            return origin;

        return origin + direction * tracerStartOffset;
    }

    bool TryGetShotHit(Ray ray, out RaycastHit shotHit)
    {
        RaycastHit[] hits = Physics.RaycastAll(
            ray,
            range,
            Physics.DefaultRaycastLayers,
            QueryTriggerInteraction.Collide);

        Array.Sort(hits, (left, right) => left.distance.CompareTo(right.distance));

        foreach (RaycastHit hit in hits)
        {
            if (hit.collider == null)
                continue;

            if (hit.collider.transform.IsChildOf(transform))
                continue;

            PlayerHitbox targetHitbox = hit.collider.GetComponent<PlayerHitbox>();
            PlayerHealth targetHealth = targetHitbox != null
                ? targetHitbox.Owner
                : hit.collider.GetComponentInParent<PlayerHealth>();
            if (targetHealth != null && targetHitbox == null)
            {
                PlayerHitboxRig hitboxRig = targetHealth.GetComponent<PlayerHitboxRig>();
                if (hitboxRig != null && hitboxRig.HasBuiltHitboxes)
                    continue;
            }

            shotHit = hit;
            return true;
        }

        shotHit = new RaycastHit();
        return false;
    }

    float CalculateDamage(RaycastHit hit, Transform targetRoot, PlayerHitbox targetHitbox)
    {
        float distanceRatio = Mathf.InverseLerp(fullDamageDistance, range, hit.distance);
        float distanceMultiplier = Mathf.Lerp(1f, minDamageMultiplier, distanceRatio);
        float locationMultiplier = GetHitLocationMultiplier(
            hit.collider.transform,
            targetRoot,
            targetHitbox);

        return damage * distanceMultiplier * locationMultiplier;
    }

    bool IsHeadHit(Transform hitTransform, Transform targetRoot)
    {
        Transform current = hitTransform;
        while (current != null && current != targetRoot.parent)
        {
            if (current.name.ToLowerInvariant().Contains("head"))
                return true;

            if (current == targetRoot)
                break;

            current = current.parent;
        }

        return false;
    }

    float GetHitLocationMultiplier(
        Transform hitTransform,
        Transform targetRoot,
        PlayerHitbox targetHitbox)
    {
        if (targetHitbox != null)
        {
            switch (targetHitbox.Region)
            {
                case PlayerHitRegion.Head:
                    return headMultiplier;
                case PlayerHitRegion.Limb:
                    return limbMultiplier;
                default:
                    return bodyMultiplier;
            }
        }

        Transform current = hitTransform;
        while (current != null && current != targetRoot.parent)
        {
            string objectName = current.name.ToLowerInvariant();

            if (objectName.Contains("head"))
                return headMultiplier;

            if (objectName.Contains("hand") ||
                objectName.Contains("arm") ||
                objectName.Contains("leg") ||
                objectName.Contains("foot"))
                return limbMultiplier;

            if (objectName.Contains("body") ||
                objectName.Contains("chest") ||
                objectName.Contains("spine"))
                return bodyMultiplier;

            if (current == targetRoot)
                break;

            current = current.parent;
        }

        return bodyMultiplier;
    }

    [ClientRpc]
    void RpcPlayImpact(Vector3 point, Vector3 normal)
    {
        PlaySpatialAudio(worldImpactAudioClip, point, impactVolume, 1f, actionAudioMaxDistance);

        if (impactPrefab == null)
            return;

        Quaternion rotation = Quaternion.LookRotation(normal);
        GameObject impact = Instantiate(impactPrefab, point, rotation);
        Destroy(impact, 2f);
    }

    [ClientRpc]
    void RpcPlayCharacterImpact(Vector3 point, Vector3 normal, bool headshot)
    {
        PlaySpatialAudio(characterImpactAudioClip, point, impactVolume, 0.8f, actionAudioMaxDistance);

        Quaternion rotation = Quaternion.LookRotation(normal);
        CreateBurstParticles(
            "BloodImpact",
            point,
            rotation,
            bloodColor,
            bloodParticleCount,
            0.08f,
            0.32f,
            0.45f,
            GetBloodMaterial());

        if (!headshot)
            return;

        PlaySpatialAudio(worldImpactAudioClip, point, impactVolume * 0.7f, 0.8f, actionAudioMaxDistance);

        CreateBurstParticles(
            "HeadSparkImpact",
            point,
            rotation,
            sparkColor,
            sparkParticleCount,
            0.035f,
            0.18f,
            1.4f,
            GetSparkMaterial());
    }

    static void CreateBurstParticles(
        string effectName,
        Vector3 point,
        Quaternion rotation,
        Color color,
        int particleCount,
        float startSize,
        float lifetime,
        float speed,
        Material material)
    {
        GameObject effect = new GameObject(effectName);
        effect.transform.SetPositionAndRotation(point, rotation);

        ParticleSystem particles = effect.AddComponent<ParticleSystem>();
        particles.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        ParticleSystem.MainModule main = particles.main;
        main.duration = 0.05f;
        main.loop = false;
        main.startLifetime = lifetime;
        main.startSpeed = speed;
        main.startSize = startSize;
        main.startColor = color;
        main.simulationSpace = ParticleSystemSimulationSpace.World;

        ParticleSystem.EmissionModule emission = particles.emission;
        emission.enabled = false;

        ParticleSystem.ShapeModule shape = particles.shape;
        shape.enabled = true;
        shape.shapeType = ParticleSystemShapeType.Cone;
        shape.angle = 35f;
        shape.radius = 0.015f;

        ParticleSystemRenderer renderer = particles.GetComponent<ParticleSystemRenderer>();
        if (material != null)
            renderer.material = material;

        particles.Emit(Mathf.Max(1, particleCount));
        Destroy(effect, lifetime + 0.2f);
    }

    [ClientRpc]
    void RpcPlayTracer(Vector3 start, Vector3 end, bool hit)
    {
        ShotVisualRequested?.Invoke();

        if (!showBulletTracer)
            return;

        GameObject tracerObject = new GameObject("BulletTracer");
        LineRenderer line = tracerObject.AddComponent<LineRenderer>();
        line.positionCount = 2;
        line.SetPosition(0, start);
        line.SetPosition(1, end);
        line.startWidth = tracerWidth;
        line.endWidth = tracerWidth;
        line.useWorldSpace = true;
        line.alignment = LineAlignment.View;
        line.numCapVertices = 4;
        line.shadowCastingMode = ShadowCastingMode.Off;
        line.receiveShadows = false;

        Material material = GetTracerMaterial();
        if (material != null)
            line.material = material;

        Color tracerColor = hit ? tracerHitColor : tracerMissColor;
        tracerColor.a = 1f;
        line.startColor = tracerColor;
        line.endColor = tracerColor;

        Destroy(tracerObject, Mathf.Max(0.01f, tracerDuration));
    }

    static Material GetTracerMaterial()
    {
        if (tracerMaterial != null)
            return tracerMaterial;

        Shader shader = Shader.Find("Sprites/Default");
        if (shader == null)
            shader = Shader.Find("Universal Render Pipeline/Unlit");
        if (shader == null)
            shader = Shader.Find("Unlit/Color");
        if (shader == null)
            return null;

        tracerMaterial = new Material(shader)
        {
            name = "Runtime Bullet Tracer",
            hideFlags = HideFlags.HideAndDontSave
        };

        return tracerMaterial;
    }

    static Material GetBloodMaterial()
    {
        if (bloodMaterial != null)
            return bloodMaterial;

        bloodMaterial = CreateRuntimeParticleMaterial("Runtime Blood Particle");
        return bloodMaterial;
    }

    static Material GetSparkMaterial()
    {
        if (sparkMaterial != null)
            return sparkMaterial;

        sparkMaterial = CreateRuntimeParticleMaterial("Runtime Spark Particle");
        return sparkMaterial;
    }

    static Material CreateRuntimeParticleMaterial(string materialName)
    {
        Shader shader = Shader.Find("Sprites/Default");
        if (shader == null)
            shader = Shader.Find("Universal Render Pipeline/Particles/Unlit");
        if (shader == null)
            shader = Shader.Find("Particles/Standard Unlit");
        if (shader == null)
            return null;

        return new Material(shader)
        {
            name = materialName,
            hideFlags = HideFlags.HideAndDontSave
        };
    }

    [Client]
    public void PlayLocalShotAudio(Vector3 position)
    {
        PlayShotAudio(position);
    }

    [Server]
    void SendRemoteShotAudio(Vector3 position)
    {
        foreach (NetworkConnectionToClient connection in NetworkServer.connections.Values)
        {
            if (connection == null || !connection.isReady || connection == connectionToClient)
                continue;

            TargetPlayRemoteShotAudio(connection, position);
        }
    }

    [TargetRpc]
    void TargetPlayRemoteShotAudio(NetworkConnectionToClient target, Vector3 position)
    {
        PlayShotAudio(position);
    }

    void PlayShotAudio(Vector3 position)
    {
        float minPitch = Mathf.Min(shotPitchRange.x, shotPitchRange.y);
        float maxPitch = Mathf.Max(shotPitchRange.x, shotPitchRange.y);
        PlaySpatialAudio(
            shotAudioClip,
            position,
            shotVolume,
            shotMinDistance,
            shotMaxDistance,
            UnityEngine.Random.Range(minPitch, maxPitch));
    }

    [TargetRpc]
    void TargetShowHitFeedback(NetworkConnectionToClient target, bool killed, bool headshot)
    {
        VRNetworkPlayer networkPlayer = GetComponent<VRNetworkPlayer>();
        if (networkPlayer != null)
            networkPlayer.ShowHitMarker(killed, headshot);

        GameplayAudioCue cue = killed
            ? headshot ? GameplayAudioCue.HeadshotKill : GameplayAudioCue.Kill
            : headshot ? GameplayAudioCue.Headshot : GameplayAudioCue.Hit;
        GameplayAudioFeedback.Play(cue, killed ? 0.92f : headshot ? 0.82f : 0.72f);

        float hapticAmplitude = killed ? 0.42f : headshot ? 0.28f : 0.16f;
        float hapticDuration = killed ? 0.06f : headshot ? 0.045f : 0.03f;
        VRHapticFeedback.Pulse(UnityEngine.XR.XRNode.RightHand, hapticAmplitude, hapticDuration);
    }

    [Command]
    public void CmdStartReload()
    {
        ServerStartReload();
    }

    [Server]
    public bool ServerStartReload()
    {
        CacheComponents();

        if (TeamDeathmatchManager.IsMatchEnded())
            return false;

        if (playerHealth != null && playerHealth.isDead)
            return false;

        if (weaponAmmo == null || !weaponAmmo.CanReload())
            return false;

        int ammoBeforeReload = weaponAmmo.currentAmmo;
        weaponAmmo.StartReload();
        RpcPlayReloadAudio(transform.position, false);
        StartCoroutine(PlayReloadCompleteAudio(ammoBeforeReload));
        return true;
    }

    [Server]
    IEnumerator PlayReloadCompleteAudio(int ammoBeforeReload)
    {
        yield return new WaitForSeconds(Mathf.Max(0f, weaponAmmo.reloadTime) + 0.05f);

        if (weaponAmmo != null && weaponAmmo.currentAmmo > ammoBeforeReload)
            RpcPlayReloadAudio(transform.position, true);
    }

    [ClientRpc]
    void RpcPlayReloadAudio(Vector3 position, bool completed)
    {
        AudioClip clip = completed ? reloadCompleteAudioClip : reloadStartAudioClip;
        PlaySpatialAudio(clip, position, reloadVolume, 0.6f, actionAudioMaxDistance);
    }

    void PlaySpatialAudio(
        AudioClip clip,
        Vector3 position,
        float volume,
        float minDistance,
        float maxDistance,
        float pitch = 1f)
    {
        if (clip == null)
            return;

        GameObject audioObject = new GameObject($"SpatialAudio_{clip.name}");
        audioObject.transform.position = position;

        AudioSource source = audioObject.AddComponent<AudioSource>();
        source.clip = clip;
        source.playOnAwake = false;
        source.spatialBlend = 1f;
        source.rolloffMode = AudioRolloffMode.Logarithmic;
        source.minDistance = Mathf.Max(0.1f, minDistance);
        source.maxDistance = Mathf.Max(source.minDistance, maxDistance);
        source.dopplerLevel = 0f;
        source.volume = Mathf.Clamp01(volume);
        source.pitch = Mathf.Clamp(pitch, 0.1f, 3f);
        source.Play();

        float lifetime = clip.length / Mathf.Max(0.01f, Mathf.Abs(source.pitch));
        Destroy(audioObject, lifetime + 0.1f);
    }
}
