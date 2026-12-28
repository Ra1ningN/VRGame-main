using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Mirror;
using UnityEngine;
using UnityEngine.SceneManagement;

public enum MatchLengthPreset
{
    Standard,
    Quick,
    Extended
}

public class GameNetworkManager : NetworkManager
{
    [Header("VG Flow")]
    public GameObject lobbyPlayerPrefab;
    public GameObject gamePlayerPrefab;
    public string lobbyScenePath = "Assets/LowPolyFPS2/Scenes/LowPolyFPS2_Lobby.unity";
    public string gameScenePath = "Assets/LowPolyFPS2/Scenes/LowPolyFPS2_Demo.unity";
    public string sessionRoomCode = "";

    [Header("Match Rules")]
    public MatchLengthPreset matchLengthPreset = MatchLengthPreset.Standard;

    [Header("Server Bots")]
    public bool enableBotFill = true;
    [Range(0, 4)] public int redBotCount;
    [Range(0, 4)] public int blueBotCount;
    [Range(0, 4)] public int maxBotsPerTeam = 4;
    [Range(0, 8)] public int maxBots = 8;
    public float botFillDelay = 0.6f;
    public float botReconcileInterval = 1.5f;
    public ServerBotDifficulty botDifficulty = ServerBotDifficulty.Normal;

    private readonly Dictionary<int, PlayerTeam> cachedTeams = new Dictionary<int, PlayerTeam>();
    private readonly Dictionary<int, string> cachedPlayerNames = new Dictionary<int, string>();
    private readonly Dictionary<int, WeaponLoadout> cachedLoadouts = new Dictionary<int, WeaponLoadout>();
    private Coroutine clientRecoveryRoutine;
    private bool clientConnected;
    private bool intentionalClientLeave;
    private ServerBotManager serverBotManager;
    private TransportError? lastClientTransportError;
    private string lastClientTransportReason = "";

    public bool HasConfiguredBots => enableBotFill && redBotCount + blueBotCount > 0 && maxBots > 0;
    public bool CanBotsFillMissingTeams => HasConfiguredBots;
    public int ConfiguredScoreLimit => GetScoreLimit(matchLengthPreset);
    public float ConfiguredRoundTime => GetRoundTime(matchLengthPreset);

    public override void Awake()
    {
        if (singleton != null && singleton != this)
        {
            Destroy(gameObject);
            return;
        }

        base.Awake();
        sessionRoomCode = "";
        UseLobbyPlayerPrefabIfNeeded();
    }

    public override void OnStartServer()
    {
        base.OnStartServer();
        UseLobbyPlayerPrefabIfNeeded();
    }

    public override void OnStopServer()
    {
        StopServerBotFill(false);
        cachedTeams.Clear();
        cachedPlayerNames.Clear();
        cachedLoadouts.Clear();
        ResetSession();
        base.OnStopServer();
    }

    public override void OnStartClient()
    {
        base.OnStartClient();
        RegisterClientPrefabIfNeeded(lobbyPlayerPrefab);
        RegisterClientPrefabIfNeeded(gamePlayerPrefab);
    }

    public override void OnClientConnect()
    {
        clientConnected = true;
        base.OnClientConnect();
        lastClientTransportError = null;
        lastClientTransportReason = "";
        Debug.Log("[Lobby] Client connected");
    }

    public override void OnClientError(TransportError error, string reason)
    {
        lastClientTransportError = error;
        lastClientTransportReason = reason ?? "";
        Debug.LogError($"[Lobby] Client transport error={error} reason={lastClientTransportReason}");
        base.OnClientError(error, reason);
    }

    public override void OnServerDisconnect(NetworkConnectionToClient conn)
    {
        if (conn != null && IsLobbyScene(SceneManager.GetActiveScene().path))
            Debug.Log($"[Lobby] Server disconnected connectionId={conn.connectionId} reason=client disconnected");

        PlayerTeam? disconnectedTeam = null;
        string disconnectedName = "";
        if (conn != null && conn.identity != null)
        {
            PlayerHealth health = conn.identity.GetComponent<PlayerHealth>();
            PlayerWaitController waitPlayer = conn.identity.GetComponent<PlayerWaitController>();
            if (health != null)
            {
                disconnectedTeam = health.team;
                disconnectedName = health.GetDisplayName();
            }
            else if (waitPlayer != null)
            {
                disconnectedTeam = waitPlayer.team;
                disconnectedName = waitPlayer.GetDisplayName();
            }
        }

        base.OnServerDisconnect(conn);

        if (conn != null)
        {
            cachedTeams.Remove(conn.connectionId);
            cachedPlayerNames.Remove(conn.connectionId);
            cachedLoadouts.Remove(conn.connectionId);
        }

        if (IsLobbyScene(SceneManager.GetActiveScene().path))
            PlayerWaitController.LogLobbyPlayerCountIfChanged();

        if (disconnectedTeam.HasValue && TeamDeathmatchManager.Instance != null)
            TeamDeathmatchManager.Instance.HandlePlayerDisconnected(disconnectedTeam.Value, disconnectedName);
    }

    public override void OnClientDisconnect()
    {
        bool disconnectedInGame = IsGameScene(SceneManager.GetActiveScene().path);
        bool leftIntentionally = intentionalClientLeave;
        bool wasHost = NetworkServer.active || mode == NetworkManagerMode.Host;
        bool wasConnected = clientConnected;
        bool timedOut = lastClientTransportError == TransportError.Timeout;
        string disconnectReason = wasHost ? "host stopped" : leftIntentionally
            ? "intentional leave"
            : lastClientTransportError.HasValue
                ? $"transport error={lastClientTransportError.Value} detail={lastClientTransportReason}"
                : "connection lost or remote host stopped";
        Debug.Log($"[Lobby] Client disconnected reason={disconnectReason} scene='{SceneManager.GetActiveScene().path}'");
        ResetSession();
        base.OnClientDisconnect();

        if (wasHost)
            return;

        string status = leftIntentionally
            ? disconnectedInGame ? "Left match." : "Left room."
            : !wasConnected ? (timedOut ? "Connection timed out." : "Could not connect to host.")
            : "Connection to host lost.";
        RecoverLocalClientToLobby(status);
    }

    public override void OnStopHost()
    {
        bool stoppedInGame = IsGameScene(SceneManager.GetActiveScene().path);
        base.OnStopHost();

        if (stoppedInGame || IsLobbyScene(SceneManager.GetActiveScene().path))
            RecoverLocalClientToLobby("Host session closed.");
    }

    // Use live identities so leaving or changing scene releases the space immediately.
    static bool LobbySpaceFree(Vector3 point)
    {
        foreach (var connection in NetworkServer.connections.Values)
        {
            if (!connection.identity || !connection.identity.GetComponent<PlayerWaitController>())
                continue;
            Vector3 offset = connection.identity.transform.position - point;
            if (offset.x * offset.x + offset.z * offset.z < 1.2f * 1.2f)
                return false;
        }
        return true;
    }

    static bool TryLobbySpawn(out Vector3 position, out Quaternion rotation)
    {
        position = default;
        rotation = Quaternion.identity;
        var starts = startPositions.Where(t => t && t.gameObject.activeInHierarchy &&
            t.gameObject.scene == SceneManager.GetActiveScene()).ToList();
        if (starts.Count == 0)
            return false;
        int first = Random.Range(0, starts.Count);
        for (int i = 0; i < starts.Count; i++)
        {
            Transform start = starts[(first + i) % starts.Count];
            if (!LobbySpaceFree(start.position))
                continue;
            position = start.position;
            rotation = start.rotation;
            return true;
        }

        // Limit overflow to walkable, clear positions inside the lobby marker bounds.
        Bounds area = new Bounds(starts[0].position, Vector3.zero);
        foreach (var start in starts)
            area.Encapsulate(start.position);
        for (float x = area.min.x; x <= area.max.x; x += 1.5f)
        for (float z = area.min.z; z <= area.max.z; z += 1.5f)
        {
            var candidate = new Vector3(x, area.center.y, z);
            if (!LobbySpaceFree(candidate) ||
                !Physics.Raycast(candidate + Vector3.up * 0.5f, Vector3.down, out var hit,
                    1f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore) ||
                hit.normal.y < 0.9f || Physics.CheckCapsule(hit.point + Vector3.up * 0.45f,
                    hit.point + Vector3.up * 1.55f, 0.4f, Physics.DefaultRaycastLayers,
                    QueryTriggerInteraction.Ignore))
                continue;
            position = hit.point + Vector3.up * 0.03f;
            rotation = starts[first].rotation;
            return true;
        }
        return false;
    }

    public override void OnServerAddPlayer(NetworkConnectionToClient conn)
    {
        bool inGameScene = IsGameScene(SceneManager.GetActiveScene().path);
        GameObject prefab = inGameScene ? gamePlayerPrefab : lobbyPlayerPrefab;
        if (prefab == null)
            prefab = playerPrefab;

        if (prefab == null)
        {
            Debug.LogError("GameNetworkManager has no player prefab for this scene.");
            return;
        }

        PlayerTeam team = GetTeamForConnection(conn);
        string displayName = GetNameForConnection(conn);
        WeaponLoadout loadout = GetLoadoutForConnection(conn);
        Debug.Log(
            $"[NetFlow] OnServerAddPlayer conn={conn.connectionId} scene='{SceneManager.GetActiveScene().path}' " +
            $"prefab='{prefab.name}' team={team} loadout={loadout} frame={Time.frameCount}.");
        cachedTeams[conn.connectionId] = team;
        cachedPlayerNames[conn.connectionId] = displayName;
        cachedLoadouts[conn.connectionId] = loadout;

        Vector3 spawnPosition;
        Quaternion spawnRotation;
        bool hasSpawnPose = inGameScene
            ? TeamSpawnPoint.TryGetSafeSpawnPose(team, null, out spawnPosition, out spawnRotation)
            : TryLobbySpawn(out spawnPosition, out spawnRotation);
        if (!inGameScene && !hasSpawnPose)
        {
            Debug.LogWarning($"[Lobby] No free spawn for connection {conn.connectionId}.");
            conn.Disconnect();
            return;
        }

        GameObject player = hasSpawnPose
            ? Instantiate(prefab, spawnPosition, spawnRotation)
            : Instantiate(prefab);

        player.name = $"{prefab.name} [connId={conn.connectionId}]";
        ApplyPlayerIdentity(player, team, displayName, loadout);
        if (inGameScene && hasSpawnPose && player.TryGetComponent(out PlayerHealth health))
            health.ServerUseCurrentTransformAsInitialSpawn();

        NetworkServer.AddPlayerForConnection(conn, player);

        if (!inGameScene)
            PlayerWaitController.LogLobbyPlayerCountIfChanged();

        if (inGameScene && TeamDeathmatchManager.Instance != null)
            TeamDeathmatchManager.Instance.NotifyPlayerRosterChanged();
    }

    [Server]
    public void StartGameFromLobby(string targetScenePath)
    {
        if (!NetworkServer.active)
            return;

        string targetScene = string.IsNullOrWhiteSpace(targetScenePath) ? gameScenePath : targetScenePath;
        gameScenePath = targetScene;

        Debug.Log($"[NetFlow] StartGameFromLobby target='{targetScene}' frame={Time.frameCount}.");
        CacheCurrentTeams();
        playerPrefab = gamePlayerPrefab != null ? gamePlayerPrefab : playerPrefab;

        RemoveCurrentPlayers();

        ServerChangeScene(targetScene);
    }

    [Server]
    public void ReturnToLobby()
    {
        if (!NetworkServer.active || IsLobbyScene(SceneManager.GetActiveScene().path))
            return;

        CacheCurrentTeams();
        playerPrefab = lobbyPlayerPrefab != null ? lobbyPlayerPrefab : playerPrefab;
        RemoveCurrentPlayers();
        ServerChangeScene(lobbyScenePath);
    }

    public void SetSessionRoomCode(string roomCode)
    {
        if (!string.IsNullOrWhiteSpace(roomCode))
            sessionRoomCode = roomCode;
    }

    [Server]
    public void SetBotDifficulty(ServerBotDifficulty difficulty)
    {
        botDifficulty = difficulty;
        foreach (PlayerWaitController player in FindObjectsOfType<PlayerWaitController>())
        {
            if (player != null)
                player.SetBotDifficulty(difficulty);
        }
    }

    [Server]
    public int AdjustBotCount(PlayerTeam team, int delta)
    {
        return SetBotCount(team, GetBotCount(team) + delta);
    }

    [Server]
    public int SetBotCount(PlayerTeam team, int requestedCount)
    {
        int otherCount = GetBotCount(team == PlayerTeam.Red ? PlayerTeam.Blue : PlayerTeam.Red);
        int teamLimit = Mathf.Min(Mathf.Max(0, maxBotsPerTeam), Mathf.Max(0, maxBots - otherCount));
        int clampedCount = Mathf.Clamp(requestedCount, 0, teamLimit);
        if (team == PlayerTeam.Red)
            redBotCount = clampedCount;
        else
            blueBotCount = clampedCount;

        SyncLobbyBotCounts();
        return clampedCount;
    }

    public int GetBotCount(PlayerTeam team)
    {
        return team == PlayerTeam.Red ? redBotCount : blueBotCount;
    }

    public bool HasConfiguredParticipant(PlayerTeam team)
    {
        return enableBotFill && GetBotCount(team) > 0;
    }

    [Server]
    void SyncLobbyBotCounts()
    {
        foreach (PlayerWaitController player in FindObjectsOfType<PlayerWaitController>())
        {
            if (player != null)
                player.SetBotCounts(redBotCount, blueBotCount);
        }
    }

    [Server]
    public void SetMatchLengthPreset(MatchLengthPreset preset)
    {
        matchLengthPreset = preset;
        foreach (PlayerWaitController player in FindObjectsOfType<PlayerWaitController>())
        {
            if (player != null)
                player.SetMatchLengthPreset(preset);
        }
    }

    public void LeaveCurrentSession()
    {
        if (NetworkServer.active)
            return;

        if (!NetworkClient.active && !NetworkClient.isConnected)
            return;

        intentionalClientLeave = true;
        StopClient();
    }

    void ResetSession()
    {
        intentionalClientLeave = false;
        clientConnected = false;
        lastClientTransportError = null;
        lastClientTransportReason = "";
        sessionRoomCode = "";
        networkAddress = "localhost";
        UseLobbyPlayerPrefabIfNeeded();
    }

    public override void OnServerSceneChanged(string sceneName)
    {
        base.OnServerSceneChanged(sceneName);
        Debug.Log($"[NetFlow] OnServerSceneChanged scene='{sceneName}' frame={Time.frameCount}.");

        if (IsGameScene(sceneName))
        {
            playerPrefab = gamePlayerPrefab != null ? gamePlayerPrefab : playerPrefab;
            StartCoroutine(ApplyMatchRulesWhenReady());
            StartServerBotFill();
        }
        else if (IsLobbyScene(sceneName))
        {
            UseLobbyPlayerPrefabIfNeeded();
            StopServerBotFill(true);
        }
    }

    private IEnumerator ApplyMatchRulesWhenReady()
    {
        float deadline = Time.realtimeSinceStartup + 5f;
        TeamDeathmatchManager matchManager = null;
        while (matchManager == null && Time.realtimeSinceStartup < deadline)
        {
            matchManager = TeamDeathmatchManager.Instance;
            if (matchManager == null)
                matchManager = FindObjectOfType<TeamDeathmatchManager>();

            if (matchManager == null)
                yield return null;
        }

        if (matchManager == null)
        {
            Debug.LogError("GameNetworkManager could not apply match rules: no TeamDeathmatchManager found.");
            yield break;
        }

        matchManager.scoreLimit = ConfiguredScoreLimit;
        matchManager.roundTimeLimit = ConfiguredRoundTime;
        Debug.Log($"Match preset {matchLengthPreset}: first to {ConfiguredScoreLimit}, " +
                  $"round time {ConfiguredRoundTime:0}s.");
    }

    public static int GetScoreLimit(MatchLengthPreset preset)
    {
        switch (preset)
        {
            case MatchLengthPreset.Quick:
                return 3;
            case MatchLengthPreset.Extended:
                return 7;
            default:
                return 5;
        }
    }

    public static float GetRoundTime(MatchLengthPreset preset)
    {
        switch (preset)
        {
            case MatchLengthPreset.Quick:
                return 120f;
            case MatchLengthPreset.Extended:
                return 240f;
            default:
                return 180f;
        }
    }

    private void StartServerBotFill()
    {
        if (!NetworkServer.active || !HasConfiguredBots)
            return;

        if (serverBotManager == null)
            serverBotManager = GetComponent<ServerBotManager>();
        if (serverBotManager == null)
            serverBotManager = gameObject.AddComponent<ServerBotManager>();

        serverBotManager.Begin(this);
    }

    private void StopServerBotFill(bool destroyBots)
    {
        if (serverBotManager == null)
            serverBotManager = GetComponent<ServerBotManager>();

        if (serverBotManager != null)
            serverBotManager.StopBotFill(destroyBots);
    }

    private void UseLobbyPlayerPrefabIfNeeded()
    {
        string activePath = SceneManager.GetActiveScene().path;
        if ((string.IsNullOrEmpty(activePath) || IsLobbyScene(activePath)) && lobbyPlayerPrefab != null)
            playerPrefab = lobbyPlayerPrefab;
    }

    private void RegisterClientPrefabIfNeeded(GameObject prefab)
    {
        if (prefab == null || !prefab.TryGetComponent(out NetworkIdentity identity) || identity.assetId == 0)
            return;

        if (!NetworkClient.prefabs.ContainsKey(identity.assetId))
            NetworkClient.RegisterPrefab(prefab);
    }

    [Server]
    private void RemoveCurrentPlayers()
    {
        foreach (NetworkConnectionToClient conn in NetworkServer.connections.Values.ToList())
        {
            if (conn != null && conn.identity != null)
            {
                XRIInputActionAssetGuard.DetachSharedActionManagers(
                    conn.identity.gameObject,
                    "GameNetworkManager.RemoveCurrentPlayers",
                    conn.identity);
                NetworkServer.RemovePlayerForConnection(conn, RemovePlayerOptions.Destroy);
            }
        }
    }

    private void RecoverLocalClientToLobby(string status)
    {
        if (IsLobbyScene(SceneManager.GetActiveScene().path))
        {
            LobbyRoomScreen.ShowRecoveryStatusNow(status);
            return;
        }

        LobbyRoomScreen.SetPendingRecoveryStatus(status);
        if (clientRecoveryRoutine != null)
            return;

        // Mirror already loads its configured offline scene after disconnecting.
        // Starting a second load here can create duplicate lobby roots and UI.
        if (!string.IsNullOrWhiteSpace(offlineScene))
            return;

        clientRecoveryRoutine = StartCoroutine(LoadLobbyAfterDisconnect());
    }

    private IEnumerator LoadLobbyAfterDisconnect()
    {
        AsyncOperation loadOperation = SceneManager.LoadSceneAsync(lobbyScenePath);
        if (loadOperation != null)
            yield return loadOperation;

        clientRecoveryRoutine = null;
    }

    private void CacheCurrentTeams()
    {
        cachedTeams.Clear();
        cachedPlayerNames.Clear();
        cachedLoadouts.Clear();

        foreach (NetworkConnectionToClient conn in NetworkServer.connections.Values)
        {
            if (conn == null)
                continue;

            PlayerTeam team = GetBalancedCachedTeam();
            string displayName = PlayerIdentityUtility.GetFallbackName(conn.connectionId);
            WeaponLoadout loadout = WeaponLoadout.Rifle;
            if (conn.identity != null)
            {
                PlayerWaitController waitPlayer = conn.identity.GetComponent<PlayerWaitController>();
                PlayerHealth gamePlayer = conn.identity.GetComponent<PlayerHealth>();

                if (waitPlayer != null)
                {
                    team = waitPlayer.team;
                    displayName = waitPlayer.GetDisplayName();
                    loadout = waitPlayer.loadout;
                }
                else if (gamePlayer != null)
                {
                    team = gamePlayer.team;
                    displayName = gamePlayer.GetDisplayName();
                    loadout = gamePlayer.loadout;
                }
            }

            cachedTeams[conn.connectionId] = team;
            cachedPlayerNames[conn.connectionId] = displayName;
            cachedLoadouts[conn.connectionId] = WeaponLoadoutCatalog.Normalize(loadout);
        }
    }

    private PlayerTeam GetTeamForConnection(NetworkConnectionToClient conn)
    {
        if (conn != null && cachedTeams.TryGetValue(conn.connectionId, out PlayerTeam team))
            return team;

        return GetBalancedCachedTeam();
    }

    private string GetNameForConnection(NetworkConnectionToClient conn)
    {
        if (conn != null && cachedPlayerNames.TryGetValue(conn.connectionId, out string displayName))
            return PlayerIdentityUtility.SanitizeDisplayName(displayName, PlayerIdentityUtility.GetFallbackName(conn.connectionId));

        int connectionId = conn != null ? conn.connectionId : 0;
        return PlayerIdentityUtility.GetFallbackName(connectionId);
    }

    private WeaponLoadout GetLoadoutForConnection(NetworkConnectionToClient conn)
    {
        if (conn != null && cachedLoadouts.TryGetValue(conn.connectionId, out WeaponLoadout loadout))
            return WeaponLoadoutCatalog.Normalize(loadout);

        return WeaponLoadout.Rifle;
    }

    private PlayerTeam GetBalancedCachedTeam()
    {
        int red = 0;
        int blue = 0;

        foreach (PlayerTeam team in cachedTeams.Values)
        {
            if (team == PlayerTeam.Red)
                red++;
            else
                blue++;
        }

        return red <= blue ? PlayerTeam.Red : PlayerTeam.Blue;
    }

    private void ApplyPlayerIdentity(
        GameObject player,
        PlayerTeam team,
        string displayName,
        WeaponLoadout loadout)
    {
        PlayerWaitController waitPlayer = player.GetComponent<PlayerWaitController>();
        if (waitPlayer != null)
        {
            waitPlayer.autoAssignTeam = false;
            waitPlayer.team = team;
            waitPlayer.displayName = displayName;
            waitPlayer.loadout = WeaponLoadoutCatalog.Normalize(loadout);
        }

        PlayerHealth health = player.GetComponent<PlayerHealth>();
        if (health != null)
        {
            health.autoAssignTeam = false;
            health.team = team;
            health.displayName = displayName;
            health.loadout = WeaponLoadoutCatalog.Normalize(loadout);
        }
    }

    private bool IsLobbyScene(string sceneName)
    {
        return NormalizeScene(sceneName) == NormalizeScene(lobbyScenePath);
    }

    private bool IsGameScene(string sceneName)
    {
        return NormalizeScene(sceneName) == NormalizeScene(gameScenePath);
    }

    private string NormalizeScene(string sceneName)
    {
        return string.IsNullOrWhiteSpace(sceneName) ? "" : sceneName.Replace("\\", "/");
    }
}
