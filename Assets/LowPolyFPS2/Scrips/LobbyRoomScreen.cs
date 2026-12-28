using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using LowPolyFPS2.Networking;
using Mirror;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using UnityEngine.XR.Interaction.Toolkit.UI;

public class LobbyRoomScreen : MonoBehaviour
{
    private const int RoomDiscoveryPort = 47777;
    private const string DiscoveryPrefix = "VG_ROOM";

    [Header("Scenes")]
    public string gameScenePath = "Assets/LowPolyFPS2/Scenes/LowPolyFPS2_Demo.unity";

    [Header("Screen")]
    public Vector2 screenSize = new Vector2(900f, 620f);
    public float pixelsPerUnit = 900f;
    [Range(0.5f, 1f)] public float screenFill = 0.88f;
    public float canvasForwardOffset = 0.08f;
    public float roomDiscoveryTimeout = 6f;
    public float playerSpawnWaitTimeout = 10f;

    [Header("Debug")]
    public bool autoStartHostInEditor;
    public bool requireBothTeamsToStart = true;
    public bool requireAllPlayersReady = true;

    private Canvas canvas;
    private GameObject mainPanel;
    private GameObject lobbyPanel;
    private GameObject keypadPanel;
    private GameObject nameKeyboardPanel;
    private GameObject localSettingsPanel;
    private TMP_InputField roomInput;
    private TMP_InputField nameInput;
    private TMP_Text statusText;
    private TMP_Text lobbyStatusText;
    private TMP_Text roomText;
    private TMP_Text redTeamText;
    private TMP_Text blueTeamText;
    private Button serverButton;
    private Button clientButton;
    private Button mainSettingsButton;
    private Button lobbySettingsButton;
    private Button enterGameButton;
    private Button cancelButton;
    private Button readyButton;
    private Button botDifficultyButton;
    private Button matchPresetButton;
    private Button loadoutButton;
    private Button joinRedButton;
    private Button joinBlueButton;
    private Button redBotDecreaseButton;
    private Button redBotIncreaseButton;
    private Button blueBotDecreaseButton;
    private Button blueBotIncreaseButton;
    private TMP_Text redBotCountText;
    private TMP_Text blueBotCountText;
    private Button smoothTurnSettingsButton;
    private TMP_Text volumeSettingsText;
    private TMP_Text moveSpeedSettingsText;
    private TMP_Text turnAmountSettingsText;
    private string currentRoomCode = "";
    private string pendingPlayerName = "Player";
    private WeaponLoadout? pendingLocalLoadout;
    private float nextNameRequestTime;
    private string lastRequestedPlayerName = "";
    private PlayerWaitController lastNameRequestTarget;
    private Coroutine broadcastRoutine;
    private Coroutine discoveryRoutine;
    private bool joining;
    private float joinDeadline;
    private UdpClient discoveryUdp;
    private GameObject persistenceRoot;
    private Vector2 fittedWorldSize;
    private Camera canvasEventCamera;
    private bool settingsReturnToLobby;
    private static bool pendingStartGame;
    private static string pendingRecoveryStatus;
    private static LobbyRoomScreen activeInstance;

    public static void SetPendingRecoveryStatus(string status)
    {
        pendingRecoveryStatus = status ?? "";
    }

    public static void ShowRecoveryStatusNow(string status)
    {
        pendingRecoveryStatus = status ?? "";
        if (activeInstance == null)
            return;

        activeInstance.StopDiscovery();
        activeInstance.StopBroadcast();
        activeInstance.ShowMain();
        activeInstance.SetStatus(pendingRecoveryStatus);
        pendingRecoveryStatus = "";
    }

    void Awake()
    {
        if (activeInstance != null && activeInstance != this)
        {
            GameObject duplicateRoot = transform.root != null ? transform.root.gameObject : gameObject;
            Destroy(duplicateRoot);
            return;
        }

        activeInstance = this;
        HideLocatorFrame();
        NormalizeScreenTransform();
        persistenceRoot = transform.root != null ? transform.root.gameObject : gameObject;
        DontDestroyOnLoad(persistenceRoot);
        EnsureEventSystem();
        BuildScreen();
        WireButtons();
        SceneManager.sceneLoaded += HandleSceneLoaded;
    }

    void HideLocatorFrame()
    {
        GameObject frame = transform.parent != null && transform.parent.name == "LobbyRoomScreen_Frame"
            ? transform.parent.gameObject
            : GameObject.Find("LobbyRoomScreen_Frame");
        if (frame == null)
            return;

        Renderer frameRenderer = frame.GetComponent<Renderer>();
        if (frameRenderer != null)
            frameRenderer.enabled = false;

        Collider frameCollider = frame.GetComponent<Collider>();
        if (frameCollider != null)
            frameCollider.enabled = false;
    }

    void Start()
    {
        if (!string.IsNullOrWhiteSpace(pendingRecoveryStatus))
        {
            string staticRecoveryStatus = pendingRecoveryStatus;
            pendingRecoveryStatus = "";
            ShowMain();
            SetStatus(staticRecoveryStatus);
            return;
        }

        if (NetworkServer.active || NetworkClient.active || NetworkClient.isConnected)
        {
            RestoreConnectedLobby();
            return;
        }

#if UNITY_EDITOR
        if (autoStartHostInEditor && !IsParrelSyncClone() && !NetworkServer.active && !NetworkClient.active)
            StartServerRoom();
#endif
    }

    void RestoreConnectedLobby()
    {
        if (NetworkManager.singleton is GameNetworkManager gameManager)
        {
            currentRoomCode = NormalizeRoomCode(gameManager.sessionRoomCode, "1111");
            if (gameManager.lobbyPlayerPrefab != null)
                gameManager.playerPrefab = gameManager.lobbyPlayerPrefab;
        }

        roomInput.text = currentRoomCode;
        ShowLobby(NetworkServer.active);
        SetStatus(NetworkServer.active
            ? $"Room {currentRoomCode} ready."
            : $"Joined {currentRoomCode}.");

        if (NetworkServer.active)
            StartBroadcast();
    }

    void OnDestroy()
    {
        if (activeInstance == this)
            activeInstance = null;

        SceneManager.sceneLoaded -= HandleSceneLoaded;
        StopBroadcast();
        StopDiscovery();
    }

    void Update()
    {
        RefreshCanvasEventCamera();

        if (joining && NetworkClient.isConnected && NetworkClient.ready && NetworkClient.localPlayer != null)
        {
            joining = false;
            ShowLobby(false);
        }
        else if (joining && Time.realtimeSinceStartup >= joinDeadline)
        {
            joining = false;
            NetworkManager.singleton.StopClient();
            ShowMain();
            SetStatus("Connection timed out.");
        }
        RefreshLobbyList();
    }

    void RefreshCanvasEventCamera()
    {
        if (canvas == null)
            return;

        Camera activeCamera = FindLocalLobbyCamera();
        if (activeCamera == null || canvasEventCamera == activeCamera)
            return;

        canvasEventCamera = activeCamera;
        canvas.worldCamera = activeCamera;
    }

    Camera FindLocalLobbyCamera()
    {
        if (NetworkClient.localPlayer != null)
        {
            foreach (Camera playerCamera in NetworkClient.localPlayer.GetComponentsInChildren<Camera>(true))
            {
                if (playerCamera != null && playerCamera.isActiveAndEnabled)
                    return playerCamera;
            }
        }

        Camera mainCamera = Camera.main;
        if (mainCamera != null && mainCamera.isActiveAndEnabled)
            return mainCamera;

        foreach (Camera activeCamera in Camera.allCameras)
        {
            if (activeCamera != null && activeCamera.isActiveAndEnabled)
                return activeCamera;
        }

        return null;
    }

    void BuildScreen()
    {
        if (canvas != null)
            return;

        GameObject canvasObject = new GameObject("LobbyWorldCanvas");
        canvasObject.transform.SetParent(transform, false);
        canvasObject.transform.localPosition = Vector3.forward * canvasForwardOffset;
        canvasObject.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);

        canvas = canvasObject.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace;
        canvas.overrideSorting = true;
        canvas.sortingOrder = 30000;
        canvas.worldCamera = Camera.main;
        canvasEventCamera = canvas.worldCamera;

        RectTransform canvasRect = canvas.GetComponent<RectTransform>();
        canvasRect.sizeDelta = screenSize;
        float canvasScale = 1f / Mathf.Max(1f, pixelsPerUnit);
        if (fittedWorldSize.x > 0f && fittedWorldSize.y > 0f)
        {
            canvasScale = Mathf.Min(
                fittedWorldSize.x / Mathf.Max(1f, screenSize.x),
                fittedWorldSize.y / Mathf.Max(1f, screenSize.y));
        }

        canvasRect.localScale = Vector3.one * canvasScale;

        canvasObject.AddComponent<GraphicRaycaster>();
        TryAddTrackedDeviceGraphicRaycaster(canvasObject);

        GameObject root = CreatePanel("Root", canvasObject.transform, Color.clear);
        Stretch(root.GetComponent<RectTransform>());

        mainPanel = CreateVerticalPanel("MainPanel", root.transform, new Vector2(820f, 540f), new Color(0.015f, 0.02f, 0.025f, 0.98f));
        AddText(mainPanel.transform, "ROOM", 62, FontStyles.Bold, TextAlignmentOptions.Center, new Color(1f, 0.88f, 0.18f, 1f));

        GameObject identityFields = CreateHorizontal("IdentityFields", mainPanel.transform, 680f, 62f, 18f);
        nameInput = AddInput(identityFields.transform, "PLAYER NAME", TMP_InputField.ContentType.Standard, PlayerIdentityUtility.MaxDisplayNameLength);
        roomInput = AddInput(identityFields.transform, "ROOM CODE", TMP_InputField.ContentType.IntegerNumber, 4);

        pendingPlayerName = PlayerIdentityUtility.SanitizeDisplayName(PlayerPrefs.GetString("VG.PlayerName", "Player"), "Player");
        nameInput.text = pendingPlayerName;
        nameInput.onSelect.AddListener(_ => ShowNameKeyboard(true));
        nameInput.onEndEdit.AddListener(CommitPlayerName);
        roomInput.onSelect.AddListener(_ => ShowKeypad(true));

        GameObject mainButtons = CreateHorizontal("MainButtons", mainPanel.transform, 680f, 70f, 18f);
        serverButton = AddButton(mainButtons.transform, "Create Room", new Color(0.5f, 0.08f, 0.08f, 1f));
        clientButton = AddButton(mainButtons.transform, "Enter Room", new Color(0.08f, 0.2f, 0.55f, 1f));
        mainSettingsButton = AddButton(mainButtons.transform, "Settings", new Color(0.12f, 0.32f, 0.3f, 1f));
        ConfigureCompactButtonText(serverButton);
        ConfigureCompactButtonText(clientButton);
        ConfigureCompactButtonText(mainSettingsButton);

        keypadPanel = CreateKeypad(mainPanel.transform);
        keypadPanel.SetActive(false);

        statusText = AddText(mainPanel.transform, "", 30, FontStyles.Bold, TextAlignmentOptions.Center, new Color(0.35f, 1f, 0.65f, 1f));

        lobbyPanel = CreateVerticalPanel("LobbyPanel", root.transform, new Vector2(820f, 580f), new Color(0.015f, 0.02f, 0.025f, 0.98f));
        lobbyPanel.SetActive(false);
        VerticalLayoutGroup lobbyLayout = lobbyPanel.GetComponent<VerticalLayoutGroup>();
        lobbyLayout.padding = new RectOffset(18, 18, 18, 18);
        lobbyLayout.spacing = 10f;

        roomText = AddText(lobbyPanel.transform, "Room: 1111", 38, FontStyles.Bold, TextAlignmentOptions.Center, new Color(1f, 0.88f, 0.18f, 1f));

        GameObject table = CreateHorizontal("TeamTable", lobbyPanel.transform, 740f, 250f, 20f);
        GameObject redColumn = CreateVerticalPanel("RedColumn", table.transform, new Vector2(360f, 230f), new Color(0.45f, 0.03f, 0.03f, 0.95f));
        GameObject blueColumn = CreateVerticalPanel("BlueColumn", table.transform, new Vector2(360f, 230f), new Color(0.02f, 0.12f, 0.5f, 0.95f));
        ConfigureTeamColumn(redColumn);
        ConfigureTeamColumn(blueColumn);

        AddText(redColumn.transform, "RED", 34, FontStyles.Bold, TextAlignmentOptions.Center, new Color(1f, 0.92f, 0.92f, 1f));
        redTeamText = AddText(redColumn.transform, "Waiting...", 24, FontStyles.Bold, TextAlignmentOptions.TopLeft, Color.white);
        ConfigurePlayerListText(redTeamText);
        GameObject redActions = CreateHorizontal("RedTeamActions", redColumn.transform, 0f, 56f, 6f);
        redBotDecreaseButton = AddButton(redActions.transform, "-", new Color(0.28f, 0.06f, 0.06f, 1f));
        redBotCountText = AddText(redActions.transform, "BOT 0", 20, FontStyles.Bold, TextAlignmentOptions.Center, Color.white);
        redBotIncreaseButton = AddButton(redActions.transform, "+", new Color(0.48f, 0.08f, 0.08f, 1f));
        joinRedButton = AddButton(redActions.transform, "Join Red", new Color(0.62f, 0.08f, 0.08f, 1f));
        ConfigureTeamActionRow(redBotDecreaseButton, redBotCountText, redBotIncreaseButton, joinRedButton);
        AddText(blueColumn.transform, "BLUE", 34, FontStyles.Bold, TextAlignmentOptions.Center, new Color(0.9f, 0.96f, 1f, 1f));
        blueTeamText = AddText(blueColumn.transform, "Waiting...", 24, FontStyles.Bold, TextAlignmentOptions.TopLeft, Color.white);
        ConfigurePlayerListText(blueTeamText);
        GameObject blueActions = CreateHorizontal("BlueTeamActions", blueColumn.transform, 0f, 56f, 6f);
        blueBotDecreaseButton = AddButton(blueActions.transform, "-", new Color(0.04f, 0.12f, 0.32f, 1f));
        blueBotCountText = AddText(blueActions.transform, "BOT 0", 20, FontStyles.Bold, TextAlignmentOptions.Center, Color.white);
        blueBotIncreaseButton = AddButton(blueActions.transform, "+", new Color(0.05f, 0.22f, 0.58f, 1f));
        joinBlueButton = AddButton(blueActions.transform, "Join Blue", new Color(0.06f, 0.24f, 0.66f, 1f));
        ConfigureTeamActionRow(blueBotDecreaseButton, blueBotCountText, blueBotIncreaseButton, joinBlueButton);

        lobbyStatusText = AddText(lobbyPanel.transform, "Choose a team.", 22, FontStyles.Bold, TextAlignmentOptions.Center, new Color(0.35f, 1f, 0.65f, 1f));

        GameObject settingsButtons = CreateHorizontal("MatchSettings", lobbyPanel.transform, 700f, 54f, 16f);
        botDifficultyButton = AddButton(settingsButtons.transform, "Bots: Normal", new Color(0.35f, 0.25f, 0.08f, 1f));
        matchPresetButton = AddButton(settingsButtons.transform, "Match: Standard", new Color(0.16f, 0.3f, 0.42f, 1f));
        loadoutButton = AddButton(settingsButtons.transform, "Assault Rifle", new Color(0.24f, 0.18f, 0.36f, 1f));
        lobbySettingsButton = AddButton(settingsButtons.transform, "Settings", new Color(0.12f, 0.32f, 0.3f, 1f));
        ConfigureCompactButtonText(botDifficultyButton);
        ConfigureCompactButtonText(matchPresetButton);
        ConfigureCompactButtonText(loadoutButton);
        ConfigureCompactButtonText(lobbySettingsButton);

        GameObject lobbyButtons = CreateHorizontal("LobbyActions", lobbyPanel.transform, 700f, 58f, 18f);
        readyButton = AddButton(lobbyButtons.transform, "Ready", new Color(0.12f, 0.42f, 0.48f, 1f));
        enterGameButton = AddButton(lobbyButtons.transform, "Enter Game", new Color(0.16f, 0.46f, 0.16f, 1f));
        cancelButton = AddButton(lobbyButtons.transform, "Cancel", new Color(0.22f, 0.22f, 0.22f, 1f));

        nameKeyboardPanel = CreateNameKeyboard(root.transform);
        nameKeyboardPanel.SetActive(false);

        localSettingsPanel = CreateLocalSettingsPanel(root.transform);
        localSettingsPanel.SetActive(false);
    }

    void NormalizeScreenTransform()
    {
        if (transform.parent == null)
            return;

        Renderer frameRenderer = transform.parent.GetComponent<Renderer>();
        if (frameRenderer != null)
        {
            Vector3 frameSize = frameRenderer.bounds.size;
            float fill = Mathf.Clamp(screenFill, 0.5f, 1f);
            fittedWorldSize = new Vector2(frameSize.x * fill, frameSize.y * fill);
        }

        Vector3 position = transform.position;
        Quaternion rotation = transform.rotation;
        transform.SetParent(null, true);
        transform.SetPositionAndRotation(position, rotation);
        transform.localScale = Vector3.one;
    }

    void WireButtons()
    {
        serverButton.onClick.AddListener(StartServerRoom);
        clientButton.onClick.AddListener(StartClientRoom);
        mainSettingsButton.onClick.AddListener(() => ShowLocalSettings(false));
        lobbySettingsButton.onClick.AddListener(() => ShowLocalSettings(true));
        enterGameButton.onClick.AddListener(StartGame);
        cancelButton.onClick.AddListener(Cancel);
        readyButton.onClick.AddListener(ToggleReady);
        botDifficultyButton.onClick.AddListener(CycleBotDifficulty);
        matchPresetButton.onClick.AddListener(CycleMatchPreset);
        loadoutButton.onClick.AddListener(CycleLoadout);
        joinRedButton.onClick.AddListener(() => ChooseTeam(PlayerTeam.Red));
        joinBlueButton.onClick.AddListener(() => ChooseTeam(PlayerTeam.Blue));
        redBotDecreaseButton.onClick.AddListener(() => ChangeBotCount(PlayerTeam.Red, -1));
        redBotIncreaseButton.onClick.AddListener(() => ChangeBotCount(PlayerTeam.Red, 1));
        blueBotDecreaseButton.onClick.AddListener(() => ChangeBotCount(PlayerTeam.Blue, -1));
        blueBotIncreaseButton.onClick.AddListener(() => ChangeBotCount(PlayerTeam.Blue, 1));
    }

    void StartServerRoom()
    {
        if (NetworkServer.active || NetworkClient.active || joining) return;
        StopDiscovery();
        CommitPlayerName(nameInput.text);
        currentRoomCode = NormalizeRoomCode(roomInput.text, "1111");
        if (!IsFourDigitRoomCode(currentRoomCode))
        {
            SetStatus("Enter 4 digits.");
            return;
        }

        NetworkManager manager = NetworkManager.singleton;
        if (manager == null)
        {
            SetStatus("No NetworkManager.");
            return;
        }

        // Mirror enters Host mode before KCP binds. Check for a busy UDP port first.
        if (manager.transport is PortTransport port)
        {
            try { using (new UdpClient(port.Port)) { } }
            catch (SocketException)
            {
                currentRoomCode = "";
                SetStatus($"Game port {port.Port} unavailable.");
                return;
            }
        }
        manager.networkAddress = "localhost";
        manager.onlineScene = "";
        if (manager is GameNetworkManager gameManager)
        {
            gameManager.SetSessionRoomCode(currentRoomCode);
            if (gameManager.lobbyPlayerPrefab != null)
                gameManager.playerPrefab = gameManager.lobbyPlayerPrefab;
        }

        Debug.Log($"LobbyRoomScreen: StartHost room={currentRoomCode}, playerPrefab={(manager.playerPrefab != null ? manager.playerPrefab.name : "null")}.");
        try { manager.StartHost(); }
        catch (SocketException ex)
        {
            Debug.LogWarning($"[Lobby] Host start failed: {ex.Message}");
            manager.StopHost();
            if (!NetworkServer.active) NetworkServer.Shutdown();
            if (manager is GameNetworkManager failed) failed.sessionRoomCode = "";
            ShowMain();
            SetStatus("Cannot start host. Check the game port.");
            return;
        }
        if (!NetworkServer.active || !manager.transport.ServerActive())
        {
            manager.StopHost();
            ShowMain();
            SetStatus("Host did not start.");
            return;
        }
        Debug.Log($"LobbyRoomScreen: Host state server={NetworkServer.active}, clientActive={NetworkClient.active}, clientConnected={NetworkClient.isConnected}.");
        Debug.Log($"[Lobby] HOST started\nroom={currentRoomCode}");
        StartBroadcast();
        ShowLobby(true);
        SetStatus($"Room {currentRoomCode} created.");
    }

    void StartClientRoom()
    {
        if (joining || discoveryRoutine != null)
        {
            Cancel();
            SetStatus("Join cancelled.");
            return;
        }
        if (NetworkClient.active || NetworkServer.active) return;
        StopDiscovery();
        CommitPlayerName(nameInput.text);
        currentRoomCode = NormalizeRoomCode(roomInput.text, "");
        if (!IsFourDigitRoomCode(currentRoomCode))
        {
            SetStatus("Enter 4 digits.");
            return;
        }

        SetStatus($"Searching {currentRoomCode}...");
        Debug.Log($"[Lobby] Searching room {currentRoomCode}");
        StartDiscovery(currentRoomCode);
    }

    void StartGame()
    {
        if (!NetworkServer.active || NetworkManager.singleton == null)
            return;

        if (requireBothTeamsToStart && !HasParticipantsOnBothTeams())
        {
            SetStatus("Need at least one player on each team.");
            return;
        }

        if (requireAllPlayersReady && !AreAllLobbyPlayersReady())
        {
            SetStatus("Waiting for all players to be ready.");
            return;
        }

        StopBroadcast();
        StopDiscovery();
        pendingStartGame = true;

        if (NetworkManager.singleton is GameNetworkManager gameManager)
        {
            gameManager.SetSessionRoomCode(currentRoomCode);
            gameManager.StartGameFromLobby(gameScenePath);
        }
        else
            NetworkManager.singleton.ServerChangeScene(gameScenePath);

        canvas.gameObject.SetActive(false);
    }

    void Cancel()
    {
        StopBroadcast();
        StopDiscovery();

        NetworkManager manager = NetworkManager.singleton;
        bool leftClientRoom = !NetworkServer.active && (NetworkClient.active || NetworkClient.isConnected);
        if (manager != null)
        {
            if (NetworkServer.active && NetworkClient.isConnected)
                manager.StopHost();
            else if (NetworkClient.active || NetworkClient.isConnected)
            {
                if (manager is GameNetworkManager gameManager)
                    gameManager.LeaveCurrentSession();
                else
                    manager.StopClient();
            }
            else if (NetworkServer.active)
                manager.StopServer();
        }

        ShowMain();
        if (leftClientRoom)
            SetStatus("Left room.");
    }

    void HandleSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        if (scene.path.Replace("\\", "/") != gameScenePath)
            return;

        if (!pendingStartGame || !NetworkServer.active)
        {
            Destroy(persistenceRoot != null ? persistenceRoot : gameObject);
            return;
        }

        StartCoroutine(StartGameAfterSceneSettles());
    }

    IEnumerator StartGameAfterSceneSettles()
    {
        yield return null;
        yield return null;

        float deadline = Time.realtimeSinceStartup + Mathf.Max(1f, playerSpawnWaitTimeout);
        while ((!AreAllServerGamePlayersReady() || !AreConfiguredBotsReady()) &&
               Time.realtimeSinceStartup < deadline)
            yield return null;

        TeamDeathmatchManager manager = TeamDeathmatchManager.Instance;
        if (manager == null)
            manager = FindObjectOfType<TeamDeathmatchManager>();

        if (manager != null)
            manager.StartGame();

        pendingStartGame = false;
        Destroy(persistenceRoot != null ? persistenceRoot : gameObject);
    }

    bool AreAllServerGamePlayersReady()
    {
        if (!NetworkServer.active || NetworkServer.connections.Count == 0)
            return false;

        foreach (NetworkConnectionToClient connection in NetworkServer.connections.Values)
        {
            if (connection == null || connection.identity == null)
                return false;

            if (connection.identity.GetComponent<PlayerHealth>() == null)
                return false;
        }

        return true;
    }

    bool AreConfiguredBotsReady()
    {
        if (!NetworkServer.active || !(NetworkManager.singleton is GameNetworkManager gameManager))
            return true;

        int redBots = 0;
        int blueBots = 0;
        foreach (ServerCombatBot bot in FindObjectsOfType<ServerCombatBot>())
        {
            if (bot == null || bot.Health == null)
                continue;

            if (bot.Health.team == PlayerTeam.Red)
                redBots++;
            else
                blueBots++;
        }

        return redBots >= gameManager.redBotCount && blueBots >= gameManager.blueBotCount;
    }

    void ShowMain()
    {
        joining = false;
        serverButton.interactable = true;
        SetButtonLabel(clientButton, "Enter Room");
        ClearInputFocus();
        currentRoomCode = "";
        roomInput.text = "";
        SetStatus("");
        mainPanel.SetActive(true);
        lobbyPanel.SetActive(false);
        keypadPanel.SetActive(false);
        nameKeyboardPanel.SetActive(false);
        localSettingsPanel.SetActive(false);
        canvas.gameObject.SetActive(true);
    }

    void ShowLobby(bool isServer)
    {
        ClearInputFocus();
        mainPanel.SetActive(false);
        lobbyPanel.SetActive(true);
        keypadPanel.SetActive(false);
        nameKeyboardPanel.SetActive(false);
        localSettingsPanel.SetActive(false);
        enterGameButton.gameObject.SetActive(isServer);
        botDifficultyButton.gameObject.SetActive(true);
        botDifficultyButton.interactable = isServer;
        matchPresetButton.gameObject.SetActive(true);
        matchPresetButton.interactable = isServer;
        loadoutButton.gameObject.SetActive(true);
        loadoutButton.interactable = true;
        cancelButton.gameObject.SetActive(true);
        roomText.text = $"Room: {currentRoomCode}";
        RefreshBotDifficultyLabel();
        RefreshMatchPresetLabel();
        RefreshBotCountControls();
    }

    void ClearInputFocus()
    {
        if (roomInput != null && roomInput.isFocused)
            roomInput.DeactivateInputField();
        if (nameInput != null && nameInput.isFocused)
            nameInput.DeactivateInputField();

        EventSystem currentEventSystem = EventSystem.current;
        if (currentEventSystem != null && currentEventSystem.currentSelectedGameObject != null)
            currentEventSystem.SetSelectedGameObject(null);
    }

    void ShowKeypad(bool visible)
    {
        if (keypadPanel != null)
            keypadPanel.SetActive(visible);
        if (visible && nameKeyboardPanel != null)
            nameKeyboardPanel.SetActive(false);
    }

    void ShowNameKeyboard(bool visible)
    {
        if (nameKeyboardPanel != null)
            nameKeyboardPanel.SetActive(visible);
        if (visible && keypadPanel != null)
            keypadPanel.SetActive(false);
    }

    GameObject CreateLocalSettingsPanel(Transform parent)
    {
        GameObject panel = CreateVerticalPanel(
            "LocalSettingsPanel",
            parent,
            new Vector2(820f, 560f),
            new Color(0.015f, 0.02f, 0.025f, 0.99f));
        VerticalLayoutGroup panelLayout = panel.GetComponent<VerticalLayoutGroup>();
        panelLayout.padding = new RectOffset(28, 28, 24, 24);
        panelLayout.spacing = 12f;

        AddText(
            panel.transform,
            "LOCAL SETTINGS",
            44,
            FontStyles.Bold,
            TextAlignmentOptions.Center,
            new Color(1f, 0.88f, 0.18f, 1f));

        CreateLocalSettingsStepper(
            panel.transform,
            "VOLUME",
            () => ChangeLobbyVolume(-1),
            () => ChangeLobbyVolume(1),
            out volumeSettingsText);
        CreateLocalSettingsStepper(
            panel.transform,
            "MOVE SPEED",
            () => ChangeLobbyMoveSpeed(-1),
            () => ChangeLobbyMoveSpeed(1),
            out moveSpeedSettingsText);
        CreateLobbyTurnModeRow(panel.transform);
        CreateLocalSettingsStepper(
            panel.transform,
            "TURN",
            () => ChangeLobbyTurnAmount(-1),
            () => ChangeLobbyTurnAmount(1),
            out turnAmountSettingsText);

        Button backButton = AddButton(panel.transform, "Back", new Color(0.22f, 0.24f, 0.28f, 1f));
        backButton.GetComponent<RectTransform>().sizeDelta = new Vector2(0f, 60f);
        backButton.onClick.AddListener(CloseLocalSettings);
        return panel;
    }

    void CreateLocalSettingsStepper(
        Transform parent,
        string label,
        UnityEngine.Events.UnityAction decreaseAction,
        UnityEngine.Events.UnityAction increaseAction,
        out TMP_Text valueText)
    {
        GameObject row = CreateLocalSettingsRow(parent, label);

        Button decreaseButton = AddButton(row.transform, "-", new Color(0.12f, 0.16f, 0.2f, 1f));
        ConfigureLocalSettingsChild(decreaseButton.gameObject, 72f, 0f);
        decreaseButton.onClick.AddListener(decreaseAction);

        valueText = AddText(row.transform, "", 28, FontStyles.Bold, TextAlignmentOptions.Center, Color.white);
        valueText.enableAutoSizing = true;
        valueText.fontSizeMin = 20f;
        valueText.fontSizeMax = 28f;
        valueText.enableWordWrapping = false;
        ConfigureLocalSettingsChild(valueText.gameObject, 220f, 1f);

        Button increaseButton = AddButton(row.transform, "+", new Color(0.12f, 0.16f, 0.2f, 1f));
        ConfigureLocalSettingsChild(increaseButton.gameObject, 72f, 0f);
        increaseButton.onClick.AddListener(increaseAction);
    }

    void CreateLobbyTurnModeRow(Transform parent)
    {
        GameObject row = CreateLocalSettingsRow(parent, "TURN MODE");

        smoothTurnSettingsButton = AddButton(
            row.transform,
            "Smooth",
            new Color(0.08f, 0.42f, 0.36f, 1f));
        ConfigureLocalSettingsChild(smoothTurnSettingsButton.gameObject, 426f, 1f);
        smoothTurnSettingsButton.interactable = false;
    }

    GameObject CreateLocalSettingsRow(Transform parent, string label)
    {
        GameObject row = CreateHorizontal(label.Replace(" ", "") + "SettingRow", parent, 740f, 62f, 12f);
        HorizontalLayoutGroup rowLayout = row.GetComponent<HorizontalLayoutGroup>();
        rowLayout.childForceExpandWidth = false;

        TMP_Text labelText = AddText(
            row.transform,
            label,
            26,
            FontStyles.Bold,
            TextAlignmentOptions.Left,
            new Color(0.72f, 0.76f, 0.8f, 1f));
        labelText.enableAutoSizing = true;
        labelText.fontSizeMin = 20f;
        labelText.fontSizeMax = 26f;
        labelText.enableWordWrapping = false;
        ConfigureLocalSettingsChild(labelText.gameObject, 210f, 0f);
        return row;
    }

    void ConfigureLocalSettingsChild(GameObject child, float preferredWidth, float flexibleWidth)
    {
        if (child == null)
            return;

        LayoutElement layout = child.GetComponent<LayoutElement>();
        if (layout == null)
            layout = child.AddComponent<LayoutElement>();
        layout.preferredWidth = preferredWidth;
        layout.flexibleWidth = flexibleWidth;
    }

    void ShowLocalSettings(bool returnToLobby)
    {
        settingsReturnToLobby = returnToLobby;
        mainPanel.SetActive(false);
        lobbyPanel.SetActive(false);
        keypadPanel.SetActive(false);
        nameKeyboardPanel.SetActive(false);
        localSettingsPanel.SetActive(true);
        canvas.gameObject.SetActive(true);
        RefreshLocalSettingsPanel();
    }

    void CloseLocalSettings()
    {
        localSettingsPanel.SetActive(false);
        if (settingsReturnToLobby)
            lobbyPanel.SetActive(true);
        else
            mainPanel.SetActive(true);
    }

    void ChangeLobbyVolume(int direction)
    {
        LocalGameplaySettings.ChangeMasterVolume(direction);
        ApplyLobbyLocalSettings();
    }

    void ChangeLobbyMoveSpeed(int direction)
    {
        LocalGameplaySettings.ChangeMoveSpeed(direction);
        ApplyLobbyLocalSettings();
    }

    void ChangeLobbyTurnAmount(int direction)
    {
        LocalGameplaySettings.ChangeTurnAmount(direction);
        ApplyLobbyLocalSettings();
    }

    void ApplyLobbyLocalSettings()
    {
        foreach (PlayerWaitController player in FindObjectsOfType<PlayerWaitController>())
        {
            if (player != null && player.isLocalPlayer)
                LocalGameplaySettings.ApplyToPlayer(player.gameObject, true);
        }

        AudioListener.volume = LocalGameplaySettings.MasterVolume;
        RefreshLocalSettingsPanel();
    }

    void RefreshLocalSettingsPanel()
    {
        if (volumeSettingsText != null)
            volumeSettingsText.text = $"{Mathf.RoundToInt(LocalGameplaySettings.MasterVolume * 100f)}%";
        if (moveSpeedSettingsText != null)
            moveSpeedSettingsText.text = LocalGameplaySettings.MoveSpeed.ToString("0.0");

        if (turnAmountSettingsText != null)
            turnAmountSettingsText.text = $"{LocalGameplaySettings.SmoothTurnSpeed:0} DEG/S";

        SetLobbyButtonColor(
            smoothTurnSettingsButton,
            new Color(0.08f, 0.42f, 0.36f, 1f));
    }

    void SetLobbyButtonColor(Button button, Color color)
    {
        if (button == null)
            return;

        Image image = button.GetComponent<Image>();
        if (image != null)
            image.color = color;

        ColorBlock colors = button.colors;
        colors.normalColor = color;
        colors.highlightedColor = color * 1.35f;
        colors.pressedColor = color * 0.75f;
        colors.selectedColor = colors.highlightedColor;
        button.colors = colors;
    }

    void AppendDigit(string digit)
    {
        string value = NormalizeRoomCode(roomInput.text + digit, "");
        if (value.Length > 4)
            value = value.Substring(0, 4);

        roomInput.text = value;
        roomInput.caretPosition = roomInput.text.Length;
    }

    void BackspaceDigit()
    {
        if (string.IsNullOrEmpty(roomInput.text))
            return;

        roomInput.text = roomInput.text.Substring(0, roomInput.text.Length - 1);
        roomInput.caretPosition = roomInput.text.Length;
    }

    void AppendNameCharacter(string character)
    {
        if (nameInput == null || string.IsNullOrEmpty(character))
            return;

        string value = nameInput.text ?? "";
        if (value.Length >= PlayerIdentityUtility.MaxDisplayNameLength)
            return;

        nameInput.SetTextWithoutNotify(value + character);
        nameInput.caretPosition = nameInput.text.Length;
    }

    void BackspaceName()
    {
        if (nameInput == null || string.IsNullOrEmpty(nameInput.text))
            return;

        nameInput.SetTextWithoutNotify(nameInput.text.Substring(0, nameInput.text.Length - 1));
        nameInput.caretPosition = nameInput.text.Length;
    }

    void CommitPlayerName(string rawName)
    {
        string sanitizedName = PlayerIdentityUtility.SanitizeDisplayName(rawName, "Player");
        if (nameInput != null)
            nameInput.SetTextWithoutNotify(sanitizedName);

        if (pendingPlayerName != sanitizedName)
        {
            pendingPlayerName = sanitizedName;
            lastRequestedPlayerName = "";
            lastNameRequestTarget = null;
        }

        PlayerPrefs.SetString("VG.PlayerName", pendingPlayerName);
        PlayerPrefs.Save();
        TryApplyPendingPlayerName();
    }

    void TryApplyPendingPlayerName(PlayerWaitController localPlayer = null)
    {
        if (Time.unscaledTime < nextNameRequestTime)
            return;

        if (localPlayer == null)
        {
            foreach (PlayerWaitController player in FindObjectsOfType<PlayerWaitController>())
            {
                if (player != null && player.isLocalPlayer)
                {
                    localPlayer = player;
                    break;
                }
            }
        }

        if (localPlayer == null || !localPlayer.isLocalPlayer)
            return;

        if (lastNameRequestTarget == localPlayer && lastRequestedPlayerName == pendingPlayerName)
            return;

        nextNameRequestTime = Time.unscaledTime + 0.5f;
        lastNameRequestTarget = localPlayer;
        lastRequestedPlayerName = pendingPlayerName;
        localPlayer.RequestDisplayName(pendingPlayerName);
    }

    void RefreshLobbyList()
    {
        if (lobbyPanel == null || !lobbyPanel.activeInHierarchy)
            return;

        List<string> redPlayers = new List<string>();
        List<string> bluePlayers = new List<string>();
        bool allPlayersReady = true;
        int playerCount = 0;

        PlayerWaitController localPlayer = null;
        foreach (PlayerWaitController player in FindObjectsOfType<PlayerWaitController>())
        {
            if (player == null)
                continue;

            playerCount++;
            allPlayersReady &= player.isReady;

            string label = player.GetDisplayName();
            WeaponLoadout displayedLoadout = player.loadout;
            if (player.isLocalPlayer)
            {
                label += " *";
                localPlayer = player;
                if (pendingLocalLoadout.HasValue)
                {
                    if (player.loadout == pendingLocalLoadout.Value)
                        pendingLocalLoadout = null;
                    else
                        displayedLoadout = pendingLocalLoadout.Value;
                }
            }

            label += $"  {WeaponLoadoutCatalog.GetDisplayName(displayedLoadout)}";
            label += player.isReady ? "  READY" : "  WAIT";

            if (player.team == PlayerTeam.Red)
                redPlayers.Add(label);
            else
                bluePlayers.Add(label);
        }

        redTeamText.text = redPlayers.Count > 0 ? string.Join("\n", redPlayers) : "Waiting...";
        blueTeamText.text = bluePlayers.Count > 0 ? string.Join("\n", bluePlayers) : "Waiting...";
        PlayerWaitController.LogLobbyPlayerCountIfChanged();

        if (joinRedButton != null)
            joinRedButton.interactable = localPlayer != null && localPlayer.team != PlayerTeam.Red;
        if (joinBlueButton != null)
            joinBlueButton.interactable = localPlayer != null && localPlayer.team != PlayerTeam.Blue;
        if (readyButton != null)
        {
            readyButton.interactable = localPlayer != null;
            SetButtonLabel(readyButton, localPlayer != null && localPlayer.isReady ? "Unready" : "Ready");
        }

        RefreshBotDifficultyLabel(localPlayer);
        RefreshMatchPresetLabel(localPlayer);
        RefreshLoadoutLabel(localPlayer);
        RefreshBotCountControls(localPlayer);

        if (localPlayer == null || playerCount == 0)
            return;

        TryApplyPendingPlayerName(localPlayer);

        GetDisplayedBotCounts(localPlayer, out int redBots, out int blueBots);
        bool redTeamAvailable = redPlayers.Count > 0 || redBots > 0;
        bool blueTeamAvailable = bluePlayers.Count > 0 || blueBots > 0;
        if (requireBothTeamsToStart && (!redTeamAvailable || !blueTeamAvailable))
            SetStatus("Need at least one player on each team.");
        else if (requireAllPlayersReady && !allPlayersReady)
            SetStatus("Waiting for all players to be ready.");
        else
            SetStatus(NetworkServer.active
                ? redBots + blueBots > 0
                    ? $"Ready. RED bots {redBots}, BLUE bots {blueBots}."
                    : "All players ready. Host can start."
                : "All players ready. Waiting for host.");
    }

    void ChangeBotCount(PlayerTeam team, int delta)
    {
        if (!NetworkServer.active || !(NetworkManager.singleton is GameNetworkManager gameManager))
        {
            SetStatus("Only the host can change bot counts.");
            return;
        }

        int count = gameManager.AdjustBotCount(team, delta);
        RefreshBotCountControls();
        SetStatus($"{(team == PlayerTeam.Red ? "RED" : "BLUE")} bots: {count}.");
    }

    void RefreshBotCountControls(PlayerWaitController lobbyPlayer = null)
    {
        GetDisplayedBotCounts(lobbyPlayer, out int redCount, out int blueCount);
        if (redBotCountText != null)
            redBotCountText.text = $"BOT {redCount}";
        if (blueBotCountText != null)
            blueBotCountText.text = $"BOT {blueCount}";

        bool isHost = NetworkServer.active && NetworkManager.singleton is GameNetworkManager;
        int redLimit = 0;
        int blueLimit = 0;
        if (isHost && NetworkManager.singleton is GameNetworkManager gameManager)
        {
            redLimit = Mathf.Min(gameManager.maxBotsPerTeam, Mathf.Max(0, gameManager.maxBots - blueCount));
            blueLimit = Mathf.Min(gameManager.maxBotsPerTeam, Mathf.Max(0, gameManager.maxBots - redCount));
        }

        if (redBotDecreaseButton != null)
            redBotDecreaseButton.interactable = isHost && redCount > 0;
        if (redBotIncreaseButton != null)
            redBotIncreaseButton.interactable = isHost && redCount < redLimit;
        if (blueBotDecreaseButton != null)
            blueBotDecreaseButton.interactable = isHost && blueCount > 0;
        if (blueBotIncreaseButton != null)
            blueBotIncreaseButton.interactable = isHost && blueCount < blueLimit;
    }

    void GetDisplayedBotCounts(PlayerWaitController lobbyPlayer, out int redCount, out int blueCount)
    {
        if (NetworkServer.active && NetworkManager.singleton is GameNetworkManager gameManager)
        {
            redCount = gameManager.redBotCount;
            blueCount = gameManager.blueBotCount;
            return;
        }

        if (lobbyPlayer == null)
        {
            foreach (PlayerWaitController player in FindObjectsOfType<PlayerWaitController>())
            {
                if (player == null)
                    continue;

                lobbyPlayer = player;
                if (player.isLocalPlayer)
                    break;
            }
        }

        redCount = lobbyPlayer != null ? lobbyPlayer.redBotCount : 0;
        blueCount = lobbyPlayer != null ? lobbyPlayer.blueBotCount : 0;
    }

    void ChooseTeam(PlayerTeam requestedTeam)
    {
        foreach (PlayerWaitController player in FindObjectsOfType<PlayerWaitController>())
        {
            if (player == null || !player.isLocalPlayer)
                continue;

            player.RequestTeam(requestedTeam);
            SetStatus($"Joined {(requestedTeam == PlayerTeam.Red ? "RED" : "BLUE")} team.");
            return;
        }

        SetStatus("Local player is not ready yet.");
    }

    void ToggleReady()
    {
        foreach (PlayerWaitController player in FindObjectsOfType<PlayerWaitController>())
        {
            if (player == null || !player.isLocalPlayer)
                continue;

            bool nextReadyState = !player.isReady;
            player.RequestReady(nextReadyState);
            SetStatus(nextReadyState ? "Ready." : "Not ready.");
            return;
        }

        SetStatus("Local player is not ready yet.");
    }

    void CycleLoadout()
    {
        foreach (PlayerWaitController player in FindObjectsOfType<PlayerWaitController>())
        {
            if (player == null || !player.isLocalPlayer)
                continue;

            WeaponLoadout currentLoadout = pendingLocalLoadout ?? player.loadout;
            WeaponLoadout nextLoadout = currentLoadout == WeaponLoadout.Rifle
                ? WeaponLoadout.SMG
                : currentLoadout == WeaponLoadout.SMG
                    ? WeaponLoadout.Marksman
                    : WeaponLoadout.Rifle;
            pendingLocalLoadout = nextLoadout;
            player.RequestLoadout(nextLoadout);
            RefreshLoadoutLabel(player, nextLoadout);
            SetStatus($"{WeaponLoadoutCatalog.GetDisplayName(nextLoadout)}: " +
                      WeaponLoadoutCatalog.GetDescription(nextLoadout));
            return;
        }

        SetStatus("Local player is not ready yet.");
    }

    void RefreshLoadoutLabel(PlayerWaitController localPlayer = null, WeaponLoadout? pendingLoadout = null)
    {
        if (loadoutButton == null)
            return;

        if (localPlayer == null)
        {
            foreach (PlayerWaitController player in FindObjectsOfType<PlayerWaitController>())
            {
                if (player != null && player.isLocalPlayer)
                {
                    localPlayer = player;
                    break;
                }
            }
        }

        WeaponLoadout loadout = pendingLoadout ?? pendingLocalLoadout ??
                                (localPlayer != null ? localPlayer.loadout : WeaponLoadout.Rifle);
        loadoutButton.interactable = localPlayer != null;
        SetButtonLabel(loadoutButton, WeaponLoadoutCatalog.GetDisplayName(loadout));
    }

    void CycleBotDifficulty()
    {
        if (!NetworkServer.active || !(NetworkManager.singleton is GameNetworkManager gameManager))
        {
            SetStatus("Only the host can change bot difficulty.");
            return;
        }

        ServerBotDifficulty nextDifficulty = gameManager.botDifficulty == ServerBotDifficulty.Easy
            ? ServerBotDifficulty.Normal
            : gameManager.botDifficulty == ServerBotDifficulty.Normal
                ? ServerBotDifficulty.Hard
                : ServerBotDifficulty.Easy;
        gameManager.SetBotDifficulty(nextDifficulty);
        RefreshBotDifficultyLabel();
        SetStatus($"Bot difficulty: {nextDifficulty}.");
    }

    void RefreshBotDifficultyLabel(PlayerWaitController localPlayer = null)
    {
        if (botDifficultyButton == null)
            return;

        ServerBotDifficulty difficulty = ServerBotDifficulty.Normal;
        if (NetworkServer.active && NetworkManager.singleton is GameNetworkManager gameManager)
            difficulty = gameManager.botDifficulty;
        else
        {
            if (localPlayer == null)
            {
                foreach (PlayerWaitController player in FindObjectsOfType<PlayerWaitController>())
                {
                    if (player != null)
                    {
                        localPlayer = player;
                        break;
                    }
                }
            }

            if (localPlayer != null)
                difficulty = localPlayer.botDifficulty;
        }

        botDifficultyButton.interactable = NetworkServer.active;
        SetButtonLabel(botDifficultyButton, $"Bots: {difficulty}");
    }

    void CycleMatchPreset()
    {
        if (!NetworkServer.active || !(NetworkManager.singleton is GameNetworkManager gameManager))
        {
            SetStatus("Only the host can change match rules.");
            return;
        }

        MatchLengthPreset nextPreset = gameManager.matchLengthPreset == MatchLengthPreset.Standard
            ? MatchLengthPreset.Quick
            : gameManager.matchLengthPreset == MatchLengthPreset.Quick
                ? MatchLengthPreset.Extended
                : MatchLengthPreset.Standard;
        gameManager.SetMatchLengthPreset(nextPreset);
        RefreshMatchPresetLabel();

        int scoreLimit = GameNetworkManager.GetScoreLimit(nextPreset);
        int minutes = Mathf.RoundToInt(GameNetworkManager.GetRoundTime(nextPreset) / 60f);
        SetStatus($"{nextPreset}: first to {scoreLimit}, {minutes} minute rounds.");
    }

    void RefreshMatchPresetLabel(PlayerWaitController localPlayer = null)
    {
        if (matchPresetButton == null)
            return;

        MatchLengthPreset preset = MatchLengthPreset.Standard;
        if (NetworkServer.active && NetworkManager.singleton is GameNetworkManager gameManager)
            preset = gameManager.matchLengthPreset;
        else
        {
            if (localPlayer == null)
            {
                foreach (PlayerWaitController player in FindObjectsOfType<PlayerWaitController>())
                {
                    if (player != null)
                    {
                        localPlayer = player;
                        break;
                    }
                }
            }

            if (localPlayer != null)
                preset = localPlayer.matchLengthPreset;
        }

        matchPresetButton.interactable = NetworkServer.active;
        SetButtonLabel(matchPresetButton, $"Match: {preset}");
    }

    bool HasParticipantsOnBothTeams()
    {
        bool hasRed = false;
        bool hasBlue = false;

        foreach (PlayerWaitController player in FindObjectsOfType<PlayerWaitController>())
        {
            if (player == null)
                continue;

            if (player.team == PlayerTeam.Red)
                hasRed = true;
            else
                hasBlue = true;
        }

        if (NetworkManager.singleton is GameNetworkManager gameManager)
        {
            hasRed |= gameManager.HasConfiguredParticipant(PlayerTeam.Red);
            hasBlue |= gameManager.HasConfiguredParticipant(PlayerTeam.Blue);
        }

        return hasRed && hasBlue;
    }

    bool AreAllLobbyPlayersReady()
    {
        bool foundPlayer = false;
        foreach (PlayerWaitController player in FindObjectsOfType<PlayerWaitController>())
        {
            if (player == null)
                continue;

            foundPlayer = true;
            if (!player.isReady)
                return false;
        }

        return foundPlayer;
    }

    readonly List<LobbyDiscoveryAddressResolver.LanRoute> discoveryRoutes = new List<LobbyDiscoveryAddressResolver.LanRoute>();
    readonly List<(UdpClient socket, IPEndPoint target, byte[] data)> announcements =
        new List<(UdpClient, IPEndPoint, byte[])>();

    void ReadLanRoutes()
    {
        discoveryRoutes.Clear();
        try { discoveryRoutes.AddRange(LobbyDiscoveryAddressResolver.GetLanRoutes()); }
        catch (Exception ex) { Debug.LogWarning($"[Lobby] LAN enumeration failed: {ex.Message}"); }
    }

    void AddAnnouncement(IPAddress source, IPAddress target)
    {
        UdpClient sender = null;
        try
        {
            sender = new UdpClient(new IPEndPoint(source, 0));
            sender.EnableBroadcast = true;
            var payload = Encoding.UTF8.GetBytes($"{DiscoveryPrefix}|{currentRoomCode}|{source}");
            announcements.Add((sender, new IPEndPoint(target, RoomDiscoveryPort), payload));
            Debug.Log($"[Lobby] Advertising room={currentRoomCode} source={source} target={target}:{RoomDiscoveryPort}");
        }
        catch (SocketException ex)
        {
            sender?.Close();
            Debug.LogWarning($"[Lobby] Cannot advertise on {source}: {ex.Message}");
        }
    }

    void StartBroadcast()
    {
        StopBroadcast();
        ReadLanRoutes();
        foreach (var route in discoveryRoutes)
            AddAnnouncement(route.Address, route.Broadcast);
        if (announcements.Count == 0)
            Debug.LogWarning("[Lobby] No usable LAN interface. Only same-device discovery is available.");
        AddAnnouncement(IPAddress.Loopback, IPAddress.Loopback);
        if (announcements.Count > 0)
            broadcastRoutine = StartCoroutine(BroadcastRoutine());
    }

    void StopBroadcast()
    {
        if (broadcastRoutine != null)
            StopCoroutine(broadcastRoutine);
        broadcastRoutine = null;
        foreach (var item in announcements)
            item.socket.Close();
        announcements.Clear();
    }

    IEnumerator BroadcastRoutine()
    {
        var wait = new WaitForSecondsRealtime(1f);
        while (NetworkServer.active)
        {
            foreach (var item in announcements)
            {
                try { item.socket.Send(item.data, item.data.Length, item.target); }
                catch (SocketException ex)
                {
                    Debug.LogWarning($"[Lobby] Broadcast to {item.target} failed: {ex.Message}");
                }
            }
            yield return wait;
        }
        broadcastRoutine = null;
        StopBroadcast();
    }

    void StartDiscovery(string roomCode)
    {
        StopDiscovery();
        ReadLanRoutes();
        SetButtonLabel(clientButton, "Cancel");
        discoveryRoutine = StartCoroutine(DiscoveryRoutine(roomCode));
    }

    void StopDiscovery()
    {
        if (clientButton != null && discoveryRoutine != null) SetButtonLabel(clientButton, "Enter Room");
        if (discoveryRoutine != null)
        {
            StopCoroutine(discoveryRoutine);
            discoveryRoutine = null;
        }

        if (discoveryUdp != null)
        {
            discoveryUdp.Close();
            discoveryUdp = null;
        }
    }

    IEnumerator DiscoveryRoutine(string roomCode)
    {
        yield return null; // Assign the coroutine handle before any failure can clean it up.
        SetStatus($"Searching {roomCode}...");
        float deadline = Time.realtimeSinceStartup + Mathf.Max(1f, roomDiscoveryTimeout);

        try
        {
            discoveryUdp = new UdpClient();
            discoveryUdp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
            discoveryUdp.Client.Bind(new IPEndPoint(IPAddress.Any, RoomDiscoveryPort));
            Debug.Log($"[Lobby] Discovery socket bound port={RoomDiscoveryPort} reuseAddress=true");
        }
        catch (SocketException exception)
        {
            Debug.LogWarning($"Room discovery could not start: {exception.Message}");
            Debug.LogWarning($"[Lobby] Discovery failed reason={exception.Message}");
            currentRoomCode = "";
            SetStatus("LAN room search is unavailable.");
            StopDiscovery();
            yield break;
        }

        while (Time.realtimeSinceStartup < deadline)
        {
            for (int packet = 0; packet < 32; ++packet)
            {
                IPEndPoint remote = new IPEndPoint(IPAddress.Any, 0);
                string message;
                try
                {
                    if (discoveryUdp.Available == 0) break;
                    message = Encoding.UTF8.GetString(discoveryUdp.Receive(ref remote));
                }
                catch (SocketException exception)
                {
                    Debug.LogWarning($"Room discovery receive failed: {exception.Message}");
                    Debug.LogWarning($"[Lobby] Discovery receive failed reason={exception.Message}");
                    currentRoomCode = "";
                    SetStatus("LAN room search was interrupted.");
                    StopDiscovery();
                    yield break;
                }
                catch (ObjectDisposedException)
                {
                    yield break;
                }

                if (TryParseBroadcast(message, roomCode, remote, out string address))
                {
                    Debug.Log($"[Lobby] Discovered room {roomCode} address={address}");
                    StopDiscovery();
                    if (!NetworkServer.active && !NetworkClient.active && !joining)
                        Connect(address);
                    yield break;
                }
            }

            yield return null;
        }

        currentRoomCode = "";
        SetStatus($"Room {roomCode} not found on LAN.");
        Debug.LogWarning($"[Lobby] Search timed out room={roomCode}.");
        StopDiscovery();
    }

    bool TryParseBroadcast(string message, string roomCode, IPEndPoint remote, out string address)
    {
        address = "";
        string[] parts = message.Split('|');
        if (parts.Length < 3 || parts[0] != DiscoveryPrefix || parts[1] != roomCode)
            return false;

        address = LobbyDiscoveryAddressResolver.ResolveLan(parts[2], remote, discoveryRoutes);
        return !string.IsNullOrWhiteSpace(address);
    }

    void Connect(string address)
    {
        NetworkManager manager = NetworkManager.singleton;
        if (manager == null)
        {
            SetStatus("No NetworkManager.");
            return;
        }

        manager.networkAddress = address;
        if (manager is GameNetworkManager gameManager)
            gameManager.SetSessionRoomCode(currentRoomCode);
        Debug.Log($"[Lobby] StartClient address={manager.networkAddress}");
        joining = true;
        serverButton.interactable = false;
        SetButtonLabel(clientButton, "Cancel");
        joinDeadline = Time.realtimeSinceStartup + 15f;
        SetStatus($"Connecting to {currentRoomCode}...");
        manager.StartClient();
    }

    string NormalizeRoomCode(string rawCode, string emptyFallback)
    {
        string digits = "";
        foreach (char c in rawCode ?? "")
        {
            if (char.IsDigit(c))
                digits += c;
        }

        if (digits.Length == 0)
            return emptyFallback;

        return digits.Length > 4 ? digits.Substring(0, 4) : digits;
    }

    bool IsFourDigitRoomCode(string roomCode)
    {
        return !string.IsNullOrWhiteSpace(roomCode) && roomCode.Length == 4;
    }

    bool IsParrelSyncClone()
    {
        try
        {
            string projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
            return File.Exists(Path.Combine(projectRoot, ".clone"));
        }
        catch
        {
            return false;
        }
    }

    void SetStatus(string status)
    {
        if (statusText != null)
            statusText.text = status;
        if (lobbyStatusText != null)
            lobbyStatusText.text = status;
    }

    void ConfigureTeamColumn(GameObject column)
    {
        LayoutElement columnLayout = column.GetComponent<LayoutElement>();
        if (columnLayout == null)
            columnLayout = column.AddComponent<LayoutElement>();
        columnLayout.minWidth = 0f;
        columnLayout.preferredWidth = 0f;
        columnLayout.flexibleWidth = 1f;

        VerticalLayoutGroup layout = column.GetComponent<VerticalLayoutGroup>();
        layout.padding = new RectOffset(12, 12, 12, 12);
        layout.spacing = 8f;
    }

    void ConfigureTeamActionRow(Button decrease, TMP_Text countText, Button increase, Button join)
    {
        ConfigureLocalSettingsChild(decrease.gameObject, 44f, 0f);
        ConfigureLocalSettingsChild(countText.gameObject, 76f, 0f);
        ConfigureLocalSettingsChild(increase.gameObject, 44f, 0f);
        ConfigureLocalSettingsChild(join.gameObject, 110f, 1f);
        ConfigureCompactButtonText(join);
        countText.enableAutoSizing = true;
        countText.fontSizeMin = 15f;
        countText.fontSizeMax = 20f;
    }

    void ConfigurePlayerListText(TMP_Text playerListText)
    {
        if (playerListText == null)
            return;

        playerListText.enableAutoSizing = true;
        playerListText.fontSizeMin = 16f;
        playerListText.fontSizeMax = 22f;
        playerListText.enableWordWrapping = false;
        playerListText.overflowMode = TextOverflowModes.Ellipsis;
    }

    void SetButtonLabel(Button button, string label)
    {
        TMP_Text buttonText = button != null ? button.GetComponentInChildren<TMP_Text>(true) : null;
        if (buttonText != null)
            buttonText.text = label;
    }

    void ConfigureCompactButtonText(Button button)
    {
        TMP_Text buttonText = button != null ? button.GetComponentInChildren<TMP_Text>(true) : null;
        if (buttonText == null)
            return;

        buttonText.enableAutoSizing = true;
        buttonText.fontSizeMin = 17f;
        buttonText.fontSizeMax = 27f;
        buttonText.enableWordWrapping = false;
        buttonText.overflowMode = TextOverflowModes.Ellipsis;
    }

    GameObject CreateKeypad(Transform parent)
    {
        GameObject keypad = CreateVerticalPanel("NumericKeypad", parent, new Vector2(680f, 220f), new Color(0.04f, 0.045f, 0.05f, 0.98f));
        for (int row = 0; row < 4; row++)
        {
            GameObject rowObject = CreateHorizontal($"KeypadRow{row}", keypad.transform, 630f, 44f, 10f);
            for (int column = 0; column < 3; column++)
            {
                int index = row * 3 + column + 1;
                if (row == 3)
                {
                    if (column == 0)
                    {
                        AddButton(rowObject.transform, "Clear", Color.gray).onClick.AddListener(() => roomInput.text = "");
                        continue;
                    }
                    if (column == 1)
                        index = 0;
                    else
                    {
                        AddButton(rowObject.transform, "Back", Color.gray).onClick.AddListener(BackspaceDigit);
                        continue;
                    }
                }

                string digit = index.ToString();
                AddButton(rowObject.transform, digit, new Color(0.12f, 0.14f, 0.16f, 1f)).onClick.AddListener(() => AppendDigit(digit));
            }
        }

        return keypad;
    }

    GameObject CreateNameKeyboard(Transform parent)
    {
        GameObject keyboard = CreateVerticalPanel(
            "NameKeyboard",
            parent,
            new Vector2(760f, 270f),
            new Color(0.025f, 0.03f, 0.035f, 1f));
        keyboard.GetComponent<RectTransform>().anchoredPosition = new Vector2(0f, -105f);

        string[] rows = { "QWERTYUIOP", "ASDFGHJKL", "ZXCVBNM" };
        for (int rowIndex = 0; rowIndex < rows.Length; rowIndex++)
        {
            string rowLetters = rows[rowIndex];
            GameObject row = CreateHorizontal($"NameRow{rowIndex}", keyboard.transform, 700f, 42f, 6f);
            foreach (char letterCharacter in rowLetters)
            {
                string letter = letterCharacter.ToString();
                Button key = AddButton(row.transform, letter, new Color(0.11f, 0.14f, 0.17f, 1f));
                key.GetComponent<RectTransform>().sizeDelta = new Vector2(0f, 42f);
                TMP_Text keyText = key.GetComponentInChildren<TMP_Text>(true);
                if (keyText != null)
                    keyText.fontSize = 23f;
                key.onClick.AddListener(() => AppendNameCharacter(letter));
            }
        }

        GameObject actionRow = CreateHorizontal("NameActions", keyboard.transform, 700f, 44f, 10f);
        AddButton(actionRow.transform, "Clear", new Color(0.25f, 0.27f, 0.3f, 1f)).onClick.AddListener(() => nameInput.SetTextWithoutNotify(""));
        AddButton(actionRow.transform, "Back", new Color(0.25f, 0.27f, 0.3f, 1f)).onClick.AddListener(BackspaceName);
        AddButton(actionRow.transform, "Done", new Color(0.08f, 0.42f, 0.36f, 1f)).onClick.AddListener(() =>
        {
            CommitPlayerName(nameInput.text);
            ShowNameKeyboard(false);
        });

        return keyboard;
    }

    GameObject CreatePanel(string name, Transform parent, Color color)
    {
        GameObject panel = new GameObject(name);
        panel.transform.SetParent(parent, false);
        Image image = panel.AddComponent<Image>();
        image.color = color;
        return panel;
    }

    GameObject CreateVerticalPanel(string name, Transform parent, Vector2 size, Color color)
    {
        GameObject panel = CreatePanel(name, parent, color);
        RectTransform rect = panel.GetComponent<RectTransform>();
        rect.sizeDelta = size;

        VerticalLayoutGroup layout = panel.AddComponent<VerticalLayoutGroup>();
        layout.padding = new RectOffset(24, 24, 24, 24);
        layout.spacing = 16f;
        layout.childControlWidth = true;
        layout.childControlHeight = false;
        layout.childForceExpandWidth = true;
        layout.childForceExpandHeight = false;
        return panel;
    }

    GameObject CreateHorizontal(string name, Transform parent, float width, float height, float spacing)
    {
        GameObject row = new GameObject(name);
        row.transform.SetParent(parent, false);
        RectTransform rect = row.AddComponent<RectTransform>();
        rect.sizeDelta = new Vector2(width, height);

        HorizontalLayoutGroup layout = row.AddComponent<HorizontalLayoutGroup>();
        layout.spacing = spacing;
        layout.childControlWidth = true;
        layout.childControlHeight = true;
        layout.childForceExpandWidth = true;
        layout.childForceExpandHeight = true;
        return row;
    }

    TMP_Text AddText(Transform parent, string text, int size, FontStyles style, TextAlignmentOptions alignment, Color? color = null)
    {
        GameObject textObject = new GameObject("Text");
        textObject.transform.SetParent(parent, false);
        TextMeshProUGUI label = textObject.AddComponent<TextMeshProUGUI>();
        label.text = text;
        label.fontSize = size;
        label.fontStyle = style;
        label.alignment = alignment;
        label.color = color ?? Color.white;
        label.raycastTarget = false;
        label.rectTransform.sizeDelta = new Vector2(0f, size * 2.2f);
        return label;
    }

    Button AddButton(Transform parent, string label, Color color)
    {
        GameObject buttonObject = CreatePanel(label + "Button", parent, color);
        buttonObject.GetComponent<RectTransform>().sizeDelta = new Vector2(0f, 56f);

        Button button = buttonObject.AddComponent<Button>();
        ColorBlock colors = button.colors;
        colors.normalColor = color;
        colors.highlightedColor = color * 1.35f;
        colors.pressedColor = color * 0.75f;
        colors.selectedColor = colors.highlightedColor;
        button.colors = colors;

        TMP_Text buttonText = AddText(buttonObject.transform, label, 30, FontStyles.Bold, TextAlignmentOptions.Center, Color.white);
        Stretch(buttonText.rectTransform);
        return button;
    }

    TMP_InputField AddInput(Transform parent, string placeholder, TMP_InputField.ContentType contentType, int characterLimit)
    {
        string objectName = contentType == TMP_InputField.ContentType.IntegerNumber
            ? "RoomCodeInput"
            : "PlayerNameInput";
        GameObject inputObject = CreatePanel(objectName, parent, Color.white);
        inputObject.GetComponent<RectTransform>().sizeDelta = new Vector2(0f, 62f);
        TMP_InputField input = inputObject.AddComponent<TMP_InputField>();

        TextMeshProUGUI text = AddInputText(inputObject.transform, "", Color.black);
        TextMeshProUGUI hint = AddInputText(inputObject.transform, placeholder, new Color(0.35f, 0.35f, 0.35f, 0.7f));
        input.textComponent = text;
        input.placeholder = hint;
        input.textViewport = inputObject.GetComponent<RectTransform>();
        input.characterLimit = characterLimit;
        input.contentType = contentType;
        return input;
    }

    TextMeshProUGUI AddInputText(Transform parent, string text, Color color)
    {
        GameObject textObject = new GameObject("InputText");
        textObject.transform.SetParent(parent, false);
        TextMeshProUGUI label = textObject.AddComponent<TextMeshProUGUI>();
        label.text = text;
        label.fontSize = 36;
        label.fontStyle = FontStyles.Bold;
        label.alignment = TextAlignmentOptions.MidlineLeft;
        label.color = color;
        Stretch(label.rectTransform);
        label.rectTransform.offsetMin = new Vector2(18f, 0f);
        label.rectTransform.offsetMax = new Vector2(-18f, 0f);
        return label;
    }

    void Stretch(RectTransform rect)
    {
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;
    }

    void EnsureEventSystem()
    {
        EventSystem[] systems = FindObjectsOfType<EventSystem>(true);
        EventSystem system = null;
        foreach (EventSystem candidate in systems)
        {
            if (candidate == null)
                continue;

            if (system == null)
            {
                system = candidate;
                system.enabled = true;
                continue;
            }

            candidate.enabled = false;
            foreach (BaseInputModule duplicateModule in candidate.GetComponents<BaseInputModule>())
                duplicateModule.enabled = false;
        }

        if (system == null)
            system = new GameObject("EventSystem").AddComponent<EventSystem>();

        foreach (StandaloneInputModule oldModule in system.GetComponents<StandaloneInputModule>())
        {
            oldModule.enabled = false;
            Destroy(oldModule);
        }

        InputSystemUIInputModule inputModule = system.GetComponent<InputSystemUIInputModule>();
        if (inputModule != null)
        {
            inputModule.enabled = false;
            Destroy(inputModule);
        }

        XRUIInputModule xrInputModule = system.GetComponent<XRUIInputModule>();
        if (xrInputModule == null)
            xrInputModule = system.gameObject.AddComponent<XRUIInputModule>();

        xrInputModule.enableXRInput = true;
        xrInputModule.enableMouseInput = PlayerWaitController.ShouldUseDesktopLobbyMode(LobbyLocalControlMode.Auto);
        xrInputModule.enableTouchInput = false;
        xrInputModule.enableGamepadInput = false;
        xrInputModule.enableJoystickInput = false;
        xrInputModule.enableBuiltinActionsAsFallback = false;
        xrInputModule.enabled = true;
    }

    void TryAddTrackedDeviceGraphicRaycaster(GameObject canvasObject)
    {
        System.Type type = System.Type.GetType("UnityEngine.XR.Interaction.Toolkit.UI.TrackedDeviceGraphicRaycaster, Unity.XR.Interaction.Toolkit");
        if (type != null && canvasObject.GetComponent(type) == null)
            canvasObject.AddComponent(type);
    }
}
