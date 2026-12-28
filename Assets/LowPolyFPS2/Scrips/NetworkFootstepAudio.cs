using Mirror;
using UnityEngine;

[DisallowMultipleComponent]
public class NetworkFootstepAudio : NetworkBehaviour
{
    public event System.Action<Vector3> FootstepPlayed;
    public static event System.Action<PlayerHealth, Vector3, float> ServerFootstepPlayed;

    [Header("Footstep Clips")]
    public AudioClip[] footstepClips;

    [Header("Movement Detection")]
    public float minimumMoveSpeed = 0.35f;
    public float walkStrideLength = 1.55f;
    public float sprintStrideLength = 1.15f;
    public float sprintSpeedReference = 7f;
    public float groundedGraceTime = 0.15f;
    public float teleportResetDistance = 2.5f;

    [Header("Spatial Audio")]
    [Range(0f, 1f)]
    public float volume = 0.48f;
    public Vector2 pitchRange = new Vector2(0.94f, 1.06f);
    public float minDistance = 1.2f;
    public float maxDistance = 16f;

    [Header("Network Validation")]
    public float serverMinimumInterval = 0.12f;
    public float maximumReportedOffset = 2.5f;

    CharacterController characterController;
    PlayerHealth playerHealth;
    Vector3 previousPosition;
    float accumulatedDistance;
    float lastGroundedTime = -10f;
    double lastServerFootstepTime = -10d;
    int previousClipIndex = -1;
    bool initialized;

    void Awake()
    {
        characterController = GetComponent<CharacterController>();
        playerHealth = GetComponent<PlayerHealth>();
    }

    public override void OnStartLocalPlayer()
    {
        base.OnStartLocalPlayer();
        ResetTracking();
    }

    void Update()
    {
        if (!isLocalPlayer)
            return;

        Vector3 currentPosition = transform.position;
        if (!initialized)
        {
            previousPosition = currentPosition;
            initialized = true;
            return;
        }

        Vector3 frameDelta = currentPosition - previousPosition;
        previousPosition = currentPosition;
        float horizontalDistance = new Vector2(frameDelta.x, frameDelta.z).magnitude;

        if (!CanProduceFootsteps())
        {
            accumulatedDistance = 0f;
            return;
        }

        if (IsGrounded())
            lastGroundedTime = Time.time;

        if (Time.time - lastGroundedTime > Mathf.Max(0f, groundedGraceTime))
        {
            accumulatedDistance = 0f;
            return;
        }

        if (horizontalDistance > Mathf.Max(0.1f, teleportResetDistance))
        {
            accumulatedDistance = 0f;
            return;
        }

        float horizontalSpeed = horizontalDistance / Mathf.Max(0.0001f, Time.deltaTime);
        if (horizontalSpeed < Mathf.Max(0f, minimumMoveSpeed))
            return;

        accumulatedDistance += horizontalDistance;
        float sprintBlend = Mathf.InverseLerp(minimumMoveSpeed, Mathf.Max(minimumMoveSpeed + 0.1f, sprintSpeedReference), horizontalSpeed);
        float strideLength = Mathf.Lerp(walkStrideLength, sprintStrideLength, sprintBlend);
        strideLength = Mathf.Max(0.35f, strideLength);

        if (accumulatedDistance < strideLength)
            return;

        accumulatedDistance = Mathf.Repeat(accumulatedDistance, strideLength);
        int clipIndex = GetNextClipIndex();
        Vector3 footPosition = transform.position + Vector3.up * 0.08f;
        float intensity = Mathf.Lerp(0.85f, 1f, sprintBlend);

        PlayFootstep(clipIndex, footPosition, intensity);
        CmdBroadcastFootstep(clipIndex, footPosition, intensity);
    }

    bool CanProduceFootsteps()
    {
        if (footstepClips == null || footstepClips.Length == 0)
            return false;

        if (LocalMatchStateOverlay.IsLocalPauseMenuOpen || !TeamDeathmatchManager.IsGameplayActive())
            return false;

        if (playerHealth == null)
            playerHealth = GetComponent<PlayerHealth>();

        return playerHealth == null || !playerHealth.isDead;
    }

    bool IsGrounded()
    {
        if (characterController == null)
            characterController = GetComponent<CharacterController>();

        if (characterController == null || !characterController.enabled)
            return true;

        return characterController.isGrounded;
    }

    int GetNextClipIndex()
    {
        if (footstepClips == null || footstepClips.Length <= 1)
            return 0;

        int index = Random.Range(0, footstepClips.Length - 1);
        if (index >= previousClipIndex)
            index++;

        previousClipIndex = index;
        return index;
    }

    [Command]
    void CmdBroadcastFootstep(int clipIndex, Vector3 reportedPosition, float intensity)
    {
        if (footstepClips == null || footstepClips.Length == 0)
            return;

        if (!TeamDeathmatchManager.IsGameplayActive())
            return;

        if (playerHealth == null)
            playerHealth = GetComponent<PlayerHealth>();

        if (playerHealth != null && playerHealth.isDead)
            return;

        double now = NetworkTime.time;
        if (now - lastServerFootstepTime < Mathf.Max(0.05f, serverMinimumInterval))
            return;

        lastServerFootstepTime = now;
        clipIndex = Mathf.Clamp(clipIndex, 0, Mathf.Max(0, footstepClips.Length - 1));
        intensity = Mathf.Clamp(intensity, 0.5f, 1f);

        Vector3 position = reportedPosition;
        float maxOffset = Mathf.Max(0.1f, maximumReportedOffset);
        if ((position - transform.position).sqrMagnitude > maxOffset * maxOffset)
            position = transform.position + Vector3.up * 0.08f;

        ServerFootstepPlayed?.Invoke(playerHealth, position, intensity);

        foreach (NetworkConnectionToClient connection in NetworkServer.connections.Values)
        {
            if (connection == null || !connection.isReady || connection == connectionToClient)
                continue;

            TargetPlayRemoteFootstep(connection, clipIndex, position, intensity);
        }
    }

    [TargetRpc]
    void TargetPlayRemoteFootstep(NetworkConnectionToClient target, int clipIndex, Vector3 position, float intensity)
    {
        PlayFootstep(clipIndex, position, intensity);
    }

    void PlayFootstep(int clipIndex, Vector3 position, float intensity)
    {
        if (footstepClips == null || footstepClips.Length == 0)
            return;

        clipIndex = Mathf.Clamp(clipIndex, 0, footstepClips.Length - 1);
        AudioClip clip = footstepClips[clipIndex];
        if (clip == null)
            return;

        GameObject audioObject = new GameObject($"FootstepAudio_{clip.name}");
        audioObject.transform.position = position;

        AudioSource source = audioObject.AddComponent<AudioSource>();
        source.clip = clip;
        source.playOnAwake = false;
        source.spatialBlend = 1f;
        source.rolloffMode = AudioRolloffMode.Logarithmic;
        source.minDistance = Mathf.Max(0.1f, minDistance);
        source.maxDistance = Mathf.Max(source.minDistance, maxDistance);
        source.dopplerLevel = 0f;
        source.volume = Mathf.Clamp01(volume * intensity);
        float minimumPitch = Mathf.Min(pitchRange.x, pitchRange.y);
        float maximumPitch = Mathf.Max(pitchRange.x, pitchRange.y);
        source.pitch = Random.Range(minimumPitch, maximumPitch);
        source.Play();
        FootstepPlayed?.Invoke(position);

        float lifetime = clip.length / Mathf.Max(0.01f, Mathf.Abs(source.pitch));
        Destroy(audioObject, lifetime + 0.1f);
    }

    void ResetTracking()
    {
        previousPosition = transform.position;
        accumulatedDistance = 0f;
        lastGroundedTime = Time.time;
        initialized = true;
    }
}
