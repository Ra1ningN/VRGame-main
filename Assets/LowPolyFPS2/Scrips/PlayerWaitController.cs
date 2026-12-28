using Mirror;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit.Locomotion.Gravity;
using UnityEngine.XR.Interaction.Toolkit.Locomotion.Jump;
using UnityEngine.XR.Interaction.Toolkit.Locomotion.Movement;
using UnityEngine.XR.Interaction.Toolkit.Locomotion.Turning;

public enum LobbyLocalControlMode
{
    Auto,
    VR,
    Desktop
}

[DefaultExecutionOrder(-10000)]
public class PlayerWaitController : NetworkBehaviour
{
    [Header("Local Control")]
    [Tooltip("Auto uses Desktop in the Editor/Windows build and VR in an Android build.")]
    public LobbyLocalControlMode localControlMode = LobbyLocalControlMode.Auto;

    public bool autoAssignTeam = true;

    [SyncVar]
    public PlayerTeam team = PlayerTeam.Red;

    [SyncVar]
    public bool isReady;

    [SyncVar]
    public string displayName = "";

    [SyncVar]
    public WeaponLoadout loadout = WeaponLoadout.Rifle;

    [SyncVar]
    public ServerBotDifficulty botDifficulty = ServerBotDifficulty.Normal;

    [SyncVar]
    public MatchLengthPreset matchLengthPreset = MatchLengthPreset.Standard;

    [SyncVar]
    public int redBotCount;

    [SyncVar]
    public int blueBotCount;

    [Header("References")]
    public Camera playerCamera;
    public DesktopLobbyTestController desktopTestController;

    private AudioListener audioListener;
    private bool localViewConfigured;
    private GameObject suspendedStandaloneXrRig;
    private static int lastLoggedLobbyPlayerCount = -1;

    public override void OnStartServer()
    {
        isReady = false;
        if (autoAssignTeam)
            team = GetBalancedTeam();

        int connectionId = connectionToClient != null ? connectionToClient.connectionId : (int)netId;
        string fallback = PlayerIdentityUtility.GetFallbackName(connectionId);
        displayName = GetUniqueDisplayName(PlayerIdentityUtility.SanitizeDisplayName(displayName, fallback));

        if (NetworkManager.singleton is GameNetworkManager gameManager)
        {
            botDifficulty = gameManager.botDifficulty;
            matchLengthPreset = gameManager.matchLengthPreset;
            redBotCount = gameManager.redBotCount;
            blueBotCount = gameManager.blueBotCount;
        }

        LogLobbyPlayerSpawn("OnStartServer");
        LogLobbyPlayerCountIfChanged();
    }

    void Awake()
    {
        if (playerCamera == null)
            playerCamera = GetComponentInChildren<Camera>(true);

        if (playerCamera != null)
            audioListener = playerCamera.GetComponent<AudioListener>();

        if (desktopTestController == null && ShouldUseDesktopLobbyMode())
            desktopTestController = gameObject.AddComponent<DesktopLobbyTestController>();
    }

    public override void OnStartClient()
    {
        base.OnStartClient();

        if (!isLocalPlayer && !isOwned)
        {
            ConfigureLocalView(false);

            // TrackedPoseDrivers on every network player reference the same input
            // action asset. Disabling a newly spawned remote rig can therefore
            // disable the already connected local player's tracking actions too.
            // Reassert the existing local rig after the remote copy is configured.
            ReassertExistingLocalPlayerView();
        }

        LogLobbyPlayerSpawn("OnStartClient");
        LogLobbyPlayerCountIfChanged();
    }

    public override void OnStartLocalPlayer()
    {
        base.OnStartLocalPlayer();
        ConfigureLocalView(true);
        if (!ShouldUseDesktopLobbyMode())
            LocalGameplaySettings.ApplyToPlayer(gameObject, true);
        LogLobbyPlayerSpawn("OnStartLocalPlayer");
        LogLobbyPlayerCountIfChanged();
    }

    public override void OnStartAuthority()
    {
        base.OnStartAuthority();
    }

    public override void OnStopLocalPlayer()
    {
        base.OnStopLocalPlayer();
        XRIInputActionAssetGuard.DetachSharedActionManagers(
            gameObject,
            "PlayerWaitController.OnStopLocalPlayer",
            this);
        RestoreStandaloneLobbyRig();
    }

    public override void OnStopClient()
    {
        base.OnStopClient();
        LogLobbyPlayerCountIfChanged();
    }

    void OnDisable()
    {
        if (Application.isPlaying)
            XRIInputActionAssetGuard.DetachSharedActionManagers(
                gameObject,
                "PlayerWaitController.OnDisable",
                this);
    }

    void OnDestroy()
    {
        if (Application.isPlaying)
            XRIInputActionAssetGuard.DetachSharedActionManagers(
                gameObject,
                "PlayerWaitController.OnDestroy",
                this);
        RestoreStandaloneLobbyRig();
    }

    public void RequestTeam(PlayerTeam requestedTeam)
    {
        if (!isLocalPlayer)
            return;

        if (NetworkClient.active)
            CmdRequestTeam(requestedTeam);
        else
        {
            team = requestedTeam;
            isReady = false;
        }
    }

    [Command]
    void CmdRequestTeam(PlayerTeam requestedTeam)
    {
        team = requestedTeam == PlayerTeam.Blue ? PlayerTeam.Blue : PlayerTeam.Red;
        isReady = false;
    }

    public void RequestReady(bool ready)
    {
        if (!isLocalPlayer)
            return;

        if (NetworkClient.active)
            CmdSetReady(ready);
        else
            isReady = ready;
    }

    public void RequestLoadout(WeaponLoadout requestedLoadout)
    {
        if (!isLocalPlayer)
            return;

        WeaponLoadout normalized = WeaponLoadoutCatalog.Normalize(requestedLoadout);
        if (NetworkClient.active)
            CmdSetLoadout(normalized);
        else
        {
            loadout = normalized;
            isReady = false;
        }
    }

    [Command]
    void CmdSetLoadout(WeaponLoadout requestedLoadout)
    {
        loadout = WeaponLoadoutCatalog.Normalize(requestedLoadout);
        isReady = false;
    }

    [Command]
    void CmdSetReady(bool ready)
    {
        isReady = ready;
    }

    public void RequestDisplayName(string requestedName)
    {
        if (!isLocalPlayer)
            return;

        if (NetworkClient.active)
            CmdSetDisplayName(requestedName);
        else
            displayName = PlayerIdentityUtility.SanitizeDisplayName(requestedName, "Player");
    }

    public string GetDisplayName()
    {
        return PlayerIdentityUtility.SanitizeDisplayName(displayName, $"Player {netId}");
    }

    [Server]
    public void SetBotDifficulty(ServerBotDifficulty difficulty)
    {
        botDifficulty = difficulty;
    }

    [Server]
    public void SetMatchLengthPreset(MatchLengthPreset preset)
    {
        matchLengthPreset = preset;
    }

    [Server]
    public void SetBotCounts(int redCount, int blueCount)
    {
        redBotCount = Mathf.Max(0, redCount);
        blueBotCount = Mathf.Max(0, blueCount);
    }

    [Command]
    void CmdSetDisplayName(string requestedName)
    {
        int connectionId = connectionToClient != null ? connectionToClient.connectionId : (int)netId;
        string fallback = PlayerIdentityUtility.GetFallbackName(connectionId);
        displayName = GetUniqueDisplayName(PlayerIdentityUtility.SanitizeDisplayName(requestedName, fallback));
    }

    [Server]
    string GetUniqueDisplayName(string requestedName)
    {
        string baseName = requestedName;
        string candidate = baseName;
        int suffix = 2;

        while (IsDisplayNameInUse(candidate))
        {
            string suffixText = $" {suffix++}";
            int baseLength = Mathf.Max(1, PlayerIdentityUtility.MaxDisplayNameLength - suffixText.Length);
            string trimmedBase = baseName.Length > baseLength ? baseName.Substring(0, baseLength) : baseName;
            candidate = trimmedBase + suffixText;
        }

        return candidate;
    }

    [Server]
    bool IsDisplayNameInUse(string candidate)
    {
        foreach (PlayerWaitController player in FindObjectsOfType<PlayerWaitController>())
        {
            if (player == null || player == this)
                continue;

            if (string.Equals(player.displayName, candidate, System.StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }

    void ConfigureLocalView(bool local)
    {
        XRControllerRuntimeSupport controllerSupport = GetComponent<XRControllerRuntimeSupport>();
        bool desktopMode = ShouldUseDesktopLobbyMode();
        if (desktopMode && desktopTestController == null)
            desktopTestController = gameObject.AddComponent<DesktopLobbyTestController>();
        if (desktopTestController != null)
            desktopTestController.ConfigureForLobbyPlayer(local, desktopMode);

        if (local)
        {
            localViewConfigured = true;
            SuspendStandaloneLobbyRig(controllerSupport);
            if (!desktopMode)
            {
                if (controllerSupport == null)
                    controllerSupport = gameObject.AddComponent<XRControllerRuntimeSupport>();

                controllerSupport.ConfigureForLocalPlayer();
            }
        }
        else
        {
            if (NetworkClient.active && (isLocalPlayer || isOwned || NetworkClient.localPlayer == netIdentity))
            {
                Debug.LogWarning(
                    $"PlayerWaitController refused ConfigureForRemotePlayer on local player '{name}' " +
                    $"frame={Time.frameCount} netId={netId} isLocalPlayer={isLocalPlayer} isOwned={isOwned}.",
                    this);
                return;
            }

            localViewConfigured = false;
            XRIInputActionAssetGuard.DetachSharedActionManagers(
                gameObject,
                "PlayerWaitController.ConfigureRemotePlayer",
                this);
            if (controllerSupport != null)
                controllerSupport.ConfigureForRemotePlayer();

            // Disable providers on this rig without disabling the shared action maps.
            foreach (var move in GetComponentsInChildren<ContinuousMoveProvider>(true))
                move.enabled = false;
            foreach (var turn in GetComponentsInChildren<ContinuousTurnProvider>(true))
                turn.enabled = false;
            foreach (var snap in GetComponentsInChildren<SnapTurnProvider>(true))
                snap.enabled = false;
        }

        // NetworkTransform drives remote height. Desktop movement applies its own gravity.
        if (!local || desktopMode)
        {
            foreach (var jump in GetComponentsInChildren<JumpProvider>(true))
                jump.enabled = false;
            foreach (var gravity in GetComponentsInChildren<GravityProvider>(true))
                gravity.enabled = false;
        }

        if (local && !desktopMode)
            DisableOtherAudioListeners();

        if (playerCamera != null)
        {
            if (local && !desktopMode)
                VRPerformanceBootstrap.ConfigureXrCamera(playerCamera);

            playerCamera.enabled = local && !desktopMode;
        }

        if (audioListener != null)
            audioListener.enabled = local && !desktopMode;
    }

    public bool ShouldUseDesktopLobbyMode()
    {
        return ShouldUseDesktopLobbyMode(localControlMode);
    }

    public static bool ShouldUseDesktopLobbyMode(LobbyLocalControlMode controlMode)
    {
        if (controlMode == LobbyLocalControlMode.Desktop)
            return true;

        if (controlMode == LobbyLocalControlMode.VR)
            return false;

#if UNITY_ANDROID && !UNITY_EDITOR
        return false;
#else
        return true;
#endif
    }

    public static void LogLobbyPlayerCountIfChanged()
    {
        int count = FindObjectsOfType<PlayerWaitController>().Length;
        if (count == lastLoggedLobbyPlayerCount)
            return;

        lastLoggedLobbyPlayerCount = count;
        Debug.Log($"[Lobby] player count = {count}");
    }

    void LogLobbyPlayerSpawn(string phase)
    {
        int connectionId = -1;
        if (connectionToClient != null)
            connectionId = connectionToClient.connectionId;

        Debug.Log(
            $"[LobbyPlayer Spawn] phase={phase} netId={netId} connectionId={connectionId} " +
            $"isLocalPlayer={isLocalPlayer} isOwned={isOwned} isServer={isServer} isClient={isClient} " +
            $"displayName={GetDisplayName()}",
            this);
    }

    static void ReassertExistingLocalPlayerView()
    {
        if (!NetworkClient.active || NetworkClient.localPlayer == null)
            return;

        PlayerWaitController localPlayer = NetworkClient.localPlayer.GetComponent<PlayerWaitController>();
        if (localPlayer == null || !localPlayer.isLocalPlayer)
            return;

        localPlayer.ConfigureLocalView(true);
    }

    void SuspendStandaloneLobbyRig(XRControllerRuntimeSupport playerSupport)
    {
        if (suspendedStandaloneXrRig != null)
            return;

        foreach (XRControllerRuntimeSupport support in FindObjectsOfType<XRControllerRuntimeSupport>(true))
        {
            if (support == null || support == playerSupport || support.transform.IsChildOf(transform))
                continue;

            if (support.GetComponent<LobbyXRLocomotion>() == null)
                continue;

            suspendedStandaloneXrRig = support.gameObject;
            suspendedStandaloneXrRig.SetActive(false);
            break;
        }
    }

    void RestoreStandaloneLobbyRig()
    {
        if (suspendedStandaloneXrRig == null)
            return;

        if (suspendedStandaloneXrRig.scene.IsValid() && suspendedStandaloneXrRig.scene.isLoaded)
            suspendedStandaloneXrRig.SetActive(true);

        suspendedStandaloneXrRig = null;
    }

    void DisableOtherAudioListeners()
    {
        foreach (AudioListener listener in FindObjectsOfType<AudioListener>(true))
        {
            if (listener != null && listener != audioListener)
                listener.enabled = false;
        }
    }

    [Server]
    PlayerTeam GetBalancedTeam()
    {
        int redCount = 0;
        int blueCount = 0;

        foreach (PlayerWaitController player in FindObjectsOfType<PlayerWaitController>())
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
