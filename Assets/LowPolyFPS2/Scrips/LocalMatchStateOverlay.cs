using Mirror;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;
using UnityEngine.XR.Interaction.Toolkit.UI;

public class LocalMatchStateOverlay : NetworkBehaviour
{
    public static bool IsLocalPauseMenuOpen { get; private set; }

    [Header("Layout")]
    public Vector3 canvasLocalPosition = new Vector3(0f, 0f, 0.7f);
    public Vector2 canvasSize = new Vector2(900f, 500f);
    public float canvasScale = 0.001f;
    public float messageOffsetY = 130f;

    [Header("Pause Menu")]
    public Vector3 pauseCanvasLocalPosition = new Vector3(0f, 0f, 0.82f);
    public Vector2 pauseCanvasSize = new Vector2(1160f, 720f);
    public float pauseCanvasScale = 0.00078f;

    [Header("Colors")]
    public Color normalTextColor = Color.white;
    public Color warningTextColor = new Color(1f, 0.85f, 0.2f, 1f);
    public Color deadTextColor = new Color(1f, 0.18f, 0.14f, 1f);
    public Color redFeedColor = new Color(1f, 0.32f, 0.28f, 1f);
    public Color blueFeedColor = new Color(0.3f, 0.68f, 1f, 1f);
    public Color shadowColor = new Color(0f, 0f, 0f, 0.72f);
    public float killFeedDuration = 4f;
    public int maxKillFeedEntries = 4;

    private PlayerHealth playerHealth;
    private VRNetworkPlayer networkPlayer;
    private TeamDeathmatchManager matchManager;
    private Canvas overlayCanvas;
    private TMP_Text messageText;
    private TMP_Text subText;
    private TMP_Text killFeedText;
    private Canvas pauseCanvas;
    private Button resumeButton;
    private Button returnToLobbyButton;
    private Button leaveMatchButton;
    private Button closeRoomButton;
    private Button smoothTurnButton;
    private GameObject exitConfirmationOverlay;
    private TMP_Text exitConfirmationText;
    private Button confirmExitButton;
    private Button cancelExitButton;
    private TMP_Text pauseTitleText;
    private TMP_Text pauseScoreText;
    private TMP_Text redRosterText;
    private TMP_Text blueRosterText;
    private TMP_Text volumeSettingText;
    private TMP_Text moveSpeedSettingText;
    private TMP_Text turnAmountSettingText;
    private GameObject pauseActionsPanel;
    private InputAction pauseAction;
    private InputAction scoreboardAction;
    private bool pauseMenuOpen;
    private bool scoreboardPreviewOpen;
    private bool matchResultsOpen;
    private bool pauseCanvasPinned;
    private bool exitConfirmationOpen;
    private bool confirmationClosesHostRoom;
    private float nextBindTime;
    private float nextCountdownRefreshTime;
    private float nextScoreboardRefreshTime;
    private string lastKillFeedMessage;
    private float lastKillFeedTime;
    private bool showingFightCue;
    private int lastCountdownSecond = int.MinValue;
    private bool fightAudioPlayed;
    private bool roundResultAudioPlayed;
    private bool matchResultAudioPlayed;
    private bool lastProtectionState;
    private readonly List<KillFeedEntry> killFeedEntries = new List<KillFeedEntry>();
    private readonly List<Canvas> hiddenHudCanvases = new List<Canvas>();

    private struct KillFeedEntry
    {
        public string message;
        public Color color;
        public float expiresAt;
    }

    public override void OnStartLocalPlayer()
    {
        base.OnStartLocalPlayer();
        BindLocalState();
        CreateOverlay();
        SetupPauseInput();
        CreatePauseMenu();
        Refresh();
    }

    public override void OnStopLocalPlayer()
    {
        base.OnStopLocalPlayer();
        DestroyPauseMenu();
        Unbind();
        DestroyOverlay();
    }

    void OnDestroy()
    {
        DestroyPauseMenu();
        Unbind();
        DestroyOverlay();
    }

    void Update()
    {
        if (!isLocalPlayer)
            return;

        UpdateMatchResultsState();

        if (pauseAction != null && pauseAction.WasPressedThisFrame())
        {
            if (exitConfirmationOpen)
                HideExitConfirmation();
            else if (!matchResultsOpen)
                SetPauseMenuOpen(!pauseMenuOpen);
        }

        bool scoreboardHeld = (scoreboardAction != null && scoreboardAction.IsPressed()) ||
                              XRControllerRuntimeSupport.ReadLeftSecondaryButton();
        bool previewOpen = !pauseMenuOpen && !matchResultsOpen && scoreboardHeld;
        if (previewOpen != scoreboardPreviewOpen)
        {
            scoreboardPreviewOpen = previewOpen;
            ApplyPauseCanvasState();
        }

        if (pauseCanvas == null)
            CreatePauseMenu();

        if (overlayCanvas == null)
        {
            messageText = null;
            subText = null;
            killFeedText = null;
            CreateOverlay();
            Refresh();
        }

        if ((playerHealth == null || matchManager == null) && Time.time >= nextBindTime)
        {
            nextBindTime = Time.time + 0.5f;
            BindLocalState();
            Refresh();
        }

        if (matchManager != null &&
            ((playerHealth != null && playerHealth.isDead) ||
             matchManager.matchEnded || matchManager.roundInTransition || matchManager.startInCountdown ||
             matchManager.IsFightCueActive() || showingFightCue) &&
            Time.time >= nextCountdownRefreshTime)
        {
            nextCountdownRefreshTime = Time.time + 0.2f;
            Refresh();
        }

        RefreshKillFeed();
        UpdateMatchAudioCues();

        bool protectionState = playerHealth != null && playerHealth.isRespawnProtected;
        if (protectionState != lastProtectionState)
        {
            lastProtectionState = protectionState;
            Refresh();
        }

        if ((pauseMenuOpen || scoreboardPreviewOpen || matchResultsOpen) &&
            Time.unscaledTime >= nextScoreboardRefreshTime)
        {
            nextScoreboardRefreshTime = Time.unscaledTime + 0.2f;
            RefreshPauseScoreboard();
        }

        Camera targetCamera = GetTargetCamera();
        if (overlayCanvas != null && targetCamera != null && overlayCanvas.worldCamera != targetCamera)
        {
            overlayCanvas.transform.SetParent(targetCamera.transform, false);
            overlayCanvas.transform.localPosition = canvasLocalPosition;
            overlayCanvas.transform.localRotation = Quaternion.identity;
            overlayCanvas.worldCamera = targetCamera;
        }

        bool scoreboardOnly = scoreboardPreviewOpen && !pauseMenuOpen && !matchResultsOpen;
        if (pauseCanvas != null && targetCamera != null && scoreboardOnly)
        {
            AttachHiddenPauseMenuToCamera(targetCamera);
        }
        else if (pauseCanvas != null && targetCamera != null && pauseCanvas.worldCamera != targetCamera)
        {
            if (pauseMenuOpen || matchResultsOpen)
                PinPauseMenuToView(targetCamera);
            else
                AttachHiddenPauseMenuToCamera(targetCamera);
        }
    }

    void BindLocalState()
    {
        if (playerHealth == null)
        {
            playerHealth = GetComponent<PlayerHealth>();
            networkPlayer = GetComponent<VRNetworkPlayer>();
            if (playerHealth != null)
            {
                playerHealth.HealthChanged += HandleHealthChanged;
                playerHealth.DeadStateChanged += HandleDeadStateChanged;
            }
        }

        TeamDeathmatchManager foundManager = TeamDeathmatchManager.Instance;
        if (foundManager == null)
            foundManager = FindObjectOfType<TeamDeathmatchManager>();

        if (foundManager != matchManager)
        {
            UnbindMatchManager();
            matchManager = foundManager;

            if (matchManager != null)
            {
                matchManager.ScoreChanged += HandleScoreChanged;
                matchManager.MatchEnded += HandleMatchEnded;
                matchManager.KillFeedReceived += HandleKillFeed;
            }
        }
    }

    void Unbind()
    {
        if (playerHealth != null)
        {
            playerHealth.HealthChanged -= HandleHealthChanged;
            playerHealth.DeadStateChanged -= HandleDeadStateChanged;
            playerHealth = null;
            networkPlayer = null;
        }

        UnbindMatchManager();
    }

    void UnbindMatchManager()
    {
        if (matchManager == null)
            return;

        matchManager.ScoreChanged -= HandleScoreChanged;
        matchManager.MatchEnded -= HandleMatchEnded;
        matchManager.KillFeedReceived -= HandleKillFeed;
        matchManager = null;
    }

    void SetupPauseInput()
    {
        if (pauseAction != null)
            return;

        pauseAction = new InputAction("PauseMenu", InputActionType.Button);
        pauseAction.AddBinding("<XRController>{LeftHand}/menuButton");
        pauseAction.AddBinding("<XRController>{RightHand}/menuButton");
        pauseAction.AddBinding("<XRController>{RightHand}/secondaryButton");
        pauseAction.Enable();

        scoreboardAction = new InputAction("Scoreboard", InputActionType.Button);
        // Pico/Quest left secondary button is Y. Hold it to preview the scoreboard.
        scoreboardAction.AddBinding("<XRController>{LeftHand}/secondaryButton");
        scoreboardAction.Enable();
    }

    void CreatePauseMenu()
    {
        if (pauseCanvas != null)
            return;

        Camera targetCamera = GetTargetCamera();
        if (targetCamera == null)
            return;

        EnsurePauseEventSystem();

        GameObject canvasObject = new GameObject("LocalPauseMenu");
        canvasObject.transform.SetParent(targetCamera.transform, false);
        canvasObject.transform.localPosition = pauseCanvasLocalPosition;
        canvasObject.transform.localRotation = Quaternion.identity;

        pauseCanvas = canvasObject.AddComponent<Canvas>();
        pauseCanvas.renderMode = RenderMode.WorldSpace;
        pauseCanvas.worldCamera = targetCamera;
        pauseCanvas.overrideSorting = true;
        pauseCanvas.sortingOrder = 5000;

        RectTransform canvasRect = pauseCanvas.GetComponent<RectTransform>();
        canvasRect.sizeDelta = pauseCanvasSize;
        canvasRect.localScale = Vector3.one * pauseCanvasScale;

        canvasObject.AddComponent<GraphicRaycaster>();
        TryAddTrackedDeviceGraphicRaycaster(canvasObject);

        GameObject panel = new GameObject("PausePanel");
        panel.transform.SetParent(canvasObject.transform, false);
        RectTransform panelRect = panel.AddComponent<RectTransform>();
        panelRect.anchorMin = Vector2.zero;
        panelRect.anchorMax = Vector2.one;
        panelRect.offsetMin = new Vector2(40f, 30f);
        panelRect.offsetMax = new Vector2(-40f, -30f);

        Image panelImage = panel.AddComponent<Image>();
        panelImage.color = new Color(0.015f, 0.025f, 0.035f, 0.92f);

        VerticalLayoutGroup layout = panel.AddComponent<VerticalLayoutGroup>();
        layout.padding = new RectOffset(34, 34, 24, 24);
        layout.spacing = 12f;
        layout.childAlignment = TextAnchor.MiddleCenter;
        layout.childControlWidth = true;
        layout.childControlHeight = false;
        layout.childForceExpandWidth = true;
        layout.childForceExpandHeight = false;

        pauseTitleText = CreatePauseText(panel.transform, "MATCH MENU", 50f, 64f, new Color(1f, 0.88f, 0.18f, 1f));
        pauseScoreText = CreatePauseText(panel.transform, "ROUND SCORE", 31f, 44f, Color.white);
        pauseScoreText.enableAutoSizing = true;
        pauseScoreText.fontSizeMin = 18f;
        pauseScoreText.fontSizeMax = 31f;
        pauseScoreText.enableWordWrapping = false;

        GameObject body = new GameObject("MenuBody");
        body.transform.SetParent(panel.transform, false);
        body.AddComponent<RectTransform>().sizeDelta = new Vector2(0f, 480f);
        HorizontalLayoutGroup bodyLayout = body.AddComponent<HorizontalLayoutGroup>();
        bodyLayout.spacing = 20f;
        bodyLayout.childControlWidth = true;
        bodyLayout.childControlHeight = true;
        bodyLayout.childForceExpandWidth = false;
        bodyLayout.childForceExpandHeight = true;

        GameObject scoreboardPanel = new GameObject("ScoreboardPanel");
        scoreboardPanel.transform.SetParent(body.transform, false);
        Image scoreboardImage = scoreboardPanel.AddComponent<Image>();
        scoreboardImage.color = new Color(0.035f, 0.05f, 0.065f, 0.9f);
        LayoutElement scoreboardLayout = scoreboardPanel.AddComponent<LayoutElement>();
        scoreboardLayout.preferredWidth = 730f;
        scoreboardLayout.flexibleWidth = 1f;
        HorizontalLayoutGroup teamsLayout = scoreboardPanel.AddComponent<HorizontalLayoutGroup>();
        teamsLayout.padding = new RectOffset(14, 14, 14, 14);
        teamsLayout.spacing = 14f;
        teamsLayout.childControlWidth = true;
        teamsLayout.childControlHeight = true;
        teamsLayout.childForceExpandWidth = true;
        teamsLayout.childForceExpandHeight = true;

        CreateScoreboardColumn(scoreboardPanel.transform, "RED TEAM", redFeedColor, out redRosterText);
        CreateScoreboardColumn(scoreboardPanel.transform, "BLUE TEAM", blueFeedColor, out blueRosterText);

        pauseActionsPanel = new GameObject("ActionsPanel");
        pauseActionsPanel.transform.SetParent(body.transform, false);
        pauseActionsPanel.AddComponent<RectTransform>();
        LayoutElement actionsLayout = pauseActionsPanel.AddComponent<LayoutElement>();
        actionsLayout.preferredWidth = 340f;
        actionsLayout.flexibleWidth = 0f;
        VerticalLayoutGroup actions = pauseActionsPanel.AddComponent<VerticalLayoutGroup>();
        actions.padding = new RectOffset(0, 0, 12, 12);
        actions.spacing = 8f;
        actions.childAlignment = TextAnchor.MiddleCenter;
        actions.childControlWidth = true;
        actions.childControlHeight = false;
        actions.childForceExpandWidth = true;
        actions.childForceExpandHeight = false;

        CreatePauseText(pauseActionsPanel.transform, "SETTINGS", 25f, 34f, new Color(0.82f, 0.86f, 0.9f, 1f));
        CreateSettingsStepper(
            pauseActionsPanel.transform,
            "VOLUME",
            () => ChangeMasterVolume(-1),
            () => ChangeMasterVolume(1),
            out volumeSettingText);
        CreateSettingsStepper(
            pauseActionsPanel.transform,
            "MOVE",
            () => ChangeMoveSpeed(-1),
            () => ChangeMoveSpeed(1),
            out moveSpeedSettingText);
        CreateTurnModeRow(pauseActionsPanel.transform);
        CreateSettingsStepper(
            pauseActionsPanel.transform,
            "TURN",
            () => ChangeTurnAmount(-1),
            () => ChangeTurnAmount(1),
            out turnAmountSettingText);

        resumeButton = CreatePauseButton(pauseActionsPanel.transform, "Resume", new Color(0.08f, 0.42f, 0.36f, 1f), 54f, 25f);
        returnToLobbyButton = CreatePauseButton(pauseActionsPanel.transform, "Return to Lobby", new Color(0.5f, 0.36f, 0.06f, 1f), 54f, 24f);
        leaveMatchButton = CreatePauseButton(pauseActionsPanel.transform, "Exit Room", new Color(0.5f, 0.18f, 0.12f, 1f), 54f, 24f);
        closeRoomButton = CreatePauseButton(pauseActionsPanel.transform, "Close Room", new Color(0.55f, 0.08f, 0.08f, 1f), 54f, 24f);

        resumeButton.onClick.AddListener(() => SetPauseMenuOpen(false));
        returnToLobbyButton.onClick.AddListener(ReturnHostToLobby);
        leaveMatchButton.onClick.AddListener(() => ShowExitConfirmation(false));
        closeRoomButton.onClick.AddListener(() => ShowExitConfirmation(true));

        CreateExitConfirmation(canvasObject.transform);

        RefreshPauseScoreboard();
        RefreshPauseSettings();
        ApplyPauseCanvasState();
    }

    void SetPauseMenuOpen(bool open)
    {
        if (!isLocalPlayer)
            return;

        if (matchResultsOpen && !open)
            return;

        if (pauseCanvas == null)
            CreatePauseMenu();
        if (pauseCanvas == null)
            return;

        if (!open)
            HideExitConfirmation();

        pauseMenuOpen = open;
        IsLocalPauseMenuOpen = open || matchResultsOpen;
        scoreboardPreviewOpen = false;
        if (open || matchResultsOpen)
            PinPauseMenuToView(GetTargetCamera());
        ApplyPauseCanvasState();

        VRNetworkPlayer networkPlayer = GetComponent<VRNetworkPlayer>();
        if (networkPlayer != null)
            networkPlayer.SetPauseMenuOpen(open || matchResultsOpen);

    }

    void ReturnHostToLobby()
    {
        if (!NetworkServer.active || !(NetworkManager.singleton is GameNetworkManager gameManager))
            return;

        SetPauseMenuOpen(false);
        gameManager.ReturnToLobby();
    }

    void LeaveClientMatchConfirmed()
    {
        if (NetworkServer.active || NetworkManager.singleton == null)
            return;

        SetPauseMenuOpen(false);
        if (NetworkManager.singleton is GameNetworkManager gameManager)
            gameManager.LeaveCurrentSession();
        else
            NetworkManager.singleton.StopClient();
    }

    void CloseHostRoomConfirmed()
    {
        if (!NetworkServer.active || NetworkManager.singleton == null)
            return;

        SetPauseMenuOpen(false);
        NetworkManager.singleton.StopHost();
    }

    void CreateExitConfirmation(Transform parent)
    {
        exitConfirmationOverlay = new GameObject("ExitRoomConfirmation");
        exitConfirmationOverlay.transform.SetParent(parent, false);

        RectTransform overlayRect = exitConfirmationOverlay.AddComponent<RectTransform>();
        overlayRect.anchorMin = Vector2.zero;
        overlayRect.anchorMax = Vector2.one;
        overlayRect.offsetMin = Vector2.zero;
        overlayRect.offsetMax = Vector2.zero;

        Image backdrop = exitConfirmationOverlay.AddComponent<Image>();
        backdrop.color = new Color(0f, 0f, 0f, 0.78f);
        backdrop.raycastTarget = true;

        GameObject dialog = new GameObject("ConfirmationDialog");
        dialog.transform.SetParent(exitConfirmationOverlay.transform, false);
        RectTransform dialogRect = dialog.AddComponent<RectTransform>();
        dialogRect.anchorMin = new Vector2(0.5f, 0.5f);
        dialogRect.anchorMax = new Vector2(0.5f, 0.5f);
        dialogRect.pivot = new Vector2(0.5f, 0.5f);
        dialogRect.sizeDelta = new Vector2(650f, 300f);

        Image dialogImage = dialog.AddComponent<Image>();
        dialogImage.color = new Color(0.025f, 0.04f, 0.055f, 1f);

        VerticalLayoutGroup dialogLayout = dialog.AddComponent<VerticalLayoutGroup>();
        dialogLayout.padding = new RectOffset(36, 36, 28, 28);
        dialogLayout.spacing = 16f;
        dialogLayout.childAlignment = TextAnchor.MiddleCenter;
        dialogLayout.childControlWidth = true;
        dialogLayout.childControlHeight = false;
        dialogLayout.childForceExpandWidth = true;
        dialogLayout.childForceExpandHeight = false;

        CreatePauseText(dialog.transform, "EXIT ROOM?", 42f, 58f, deadTextColor);
        exitConfirmationText = CreatePauseText(dialog.transform, "", 25f, 92f, Color.white);
        exitConfirmationText.enableWordWrapping = true;

        GameObject buttonRow = new GameObject("ConfirmationButtons");
        buttonRow.transform.SetParent(dialog.transform, false);
        buttonRow.AddComponent<RectTransform>().sizeDelta = new Vector2(0f, 62f);
        HorizontalLayoutGroup buttonLayout = buttonRow.AddComponent<HorizontalLayoutGroup>();
        buttonLayout.spacing = 18f;
        buttonLayout.childAlignment = TextAnchor.MiddleCenter;
        buttonLayout.childControlWidth = true;
        buttonLayout.childControlHeight = true;
        buttonLayout.childForceExpandWidth = true;
        buttonLayout.childForceExpandHeight = true;

        cancelExitButton = CreatePauseButton(
            buttonRow.transform,
            "Cancel",
            new Color(0.16f, 0.24f, 0.3f, 1f),
            58f,
            25f);
        confirmExitButton = CreatePauseButton(
            buttonRow.transform,
            "Confirm Exit",
            new Color(0.62f, 0.08f, 0.06f, 1f),
            58f,
            25f);

        cancelExitButton.onClick.AddListener(HideExitConfirmation);
        confirmExitButton.onClick.AddListener(ConfirmExitRoom);
        exitConfirmationOverlay.SetActive(false);
    }

    void ShowExitConfirmation(bool closeHostRoom)
    {
        if (!pauseMenuOpen && !matchResultsOpen)
            return;

        confirmationClosesHostRoom = closeHostRoom;
        exitConfirmationOpen = true;
        if (exitConfirmationText != null)
        {
            exitConfirmationText.text = closeHostRoom
                ? "Close this room? All connected players will be disconnected."
                : "Leave this room and return to the lobby?";
        }

        if (exitConfirmationOverlay != null)
        {
            exitConfirmationOverlay.SetActive(true);
            exitConfirmationOverlay.transform.SetAsLastSibling();
        }
    }

    void HideExitConfirmation()
    {
        exitConfirmationOpen = false;
        confirmationClosesHostRoom = false;
        if (exitConfirmationOverlay != null)
            exitConfirmationOverlay.SetActive(false);
    }

    void ConfirmExitRoom()
    {
        bool closeHostRoom = confirmationClosesHostRoom;
        HideExitConfirmation();

        if (closeHostRoom)
            CloseHostRoomConfirmed();
        else
            LeaveClientMatchConfirmed();
    }

    void DestroyPauseMenu()
    {
        bool ownedPauseState = pauseAction != null || pauseCanvas != null || pauseMenuOpen;
        pauseMenuOpen = false;
        scoreboardPreviewOpen = false;
        matchResultsOpen = false;
        pauseCanvasPinned = false;
        exitConfirmationOpen = false;
        confirmationClosesHostRoom = false;
        if (ownedPauseState)
            IsLocalPauseMenuOpen = false;

        if (pauseAction != null)
        {
            pauseAction.Disable();
            pauseAction.Dispose();
            pauseAction = null;
        }

        if (scoreboardAction != null)
        {
            scoreboardAction.Disable();
            scoreboardAction.Dispose();
            scoreboardAction = null;
        }

        if (pauseCanvas != null)
            Destroy(pauseCanvas.gameObject);

        RestoreHiddenHudCanvases();

        pauseCanvas = null;
        resumeButton = null;
        returnToLobbyButton = null;
        leaveMatchButton = null;
        closeRoomButton = null;
        smoothTurnButton = null;
        exitConfirmationOverlay = null;
        exitConfirmationText = null;
        confirmExitButton = null;
        cancelExitButton = null;
        pauseTitleText = null;
        pauseScoreText = null;
        redRosterText = null;
        blueRosterText = null;
        volumeSettingText = null;
        moveSpeedSettingText = null;
        turnAmountSettingText = null;
        pauseActionsPanel = null;
    }

    void ApplyPauseCanvasState()
    {
        if (pauseCanvas == null)
            return;

        bool visible = pauseMenuOpen || scoreboardPreviewOpen || matchResultsOpen;
        Camera targetCamera = GetTargetCamera();
        if (scoreboardPreviewOpen && !pauseMenuOpen && !matchResultsOpen)
        {
            AttachHiddenPauseMenuToCamera(targetCamera);
        }
        else if (visible)
        {
            if (!pauseCanvasPinned || pauseCanvas.worldCamera != targetCamera)
                PinPauseMenuToView(targetCamera);
        }
        else
        {
            AttachHiddenPauseMenuToCamera(targetCamera);
        }

        pauseCanvas.gameObject.SetActive(visible);
        if (overlayCanvas != null)
            overlayCanvas.gameObject.SetActive(!visible);
        SetSceneHudVisible(!visible);

        if (pauseTitleText != null)
        {
            if (matchResultsOpen)
            {
                bool localWon = playerHealth != null && matchManager != null &&
                                playerHealth.team == matchManager.winningTeam;
                pauseTitleText.text = localWon ? "VICTORY" : "DEFEAT";
                pauseTitleText.color = localWon
                    ? new Color(0.2f, 1f, 0.56f, 1f)
                    : deadTextColor;
            }
            else
            {
                pauseTitleText.text = pauseMenuOpen ? "MATCH MENU" : "SCOREBOARD";
                pauseTitleText.color = new Color(1f, 0.88f, 0.18f, 1f);
            }
        }

        if (pauseActionsPanel != null)
            pauseActionsPanel.SetActive(pauseMenuOpen || matchResultsOpen);

        bool isHost = NetworkServer.active;
        bool showActions = pauseMenuOpen || matchResultsOpen;
        if (resumeButton != null)
            resumeButton.gameObject.SetActive(pauseMenuOpen && !matchResultsOpen);
        if (returnToLobbyButton != null)
            returnToLobbyButton.gameObject.SetActive(showActions && isHost);
        if (closeRoomButton != null)
            closeRoomButton.gameObject.SetActive(showActions && isHost);
        if (leaveMatchButton != null)
            leaveMatchButton.gameObject.SetActive(showActions && !isHost);

        if (visible)
        {
            RefreshPauseScoreboard();
            RefreshPauseSettings();
        }
    }

    void PinPauseMenuToView(Camera targetCamera)
    {
        if (pauseCanvas == null || targetCamera == null)
            return;

        RectTransform canvasRect = pauseCanvas.GetComponent<RectTransform>();
        Vector3 worldPosition = targetCamera.transform.TransformPoint(pauseCanvasLocalPosition);
        Quaternion worldRotation = targetCamera.transform.rotation;

        canvasRect.SetParent(null, true);
        canvasRect.SetPositionAndRotation(worldPosition, worldRotation);
        canvasRect.localScale = Vector3.one * pauseCanvasScale;
        pauseCanvas.worldCamera = targetCamera;
        pauseCanvasPinned = true;
    }

    void AttachHiddenPauseMenuToCamera(Camera targetCamera)
    {
        if (pauseCanvas == null || targetCamera == null ||
            (!pauseCanvasPinned && pauseCanvas.transform.parent == targetCamera.transform))
        {
            return;
        }

        RectTransform canvasRect = pauseCanvas.GetComponent<RectTransform>();
        canvasRect.SetParent(targetCamera.transform, false);
        canvasRect.localPosition = pauseCanvasLocalPosition;
        canvasRect.localRotation = Quaternion.identity;
        canvasRect.localScale = Vector3.one * pauseCanvasScale;
        pauseCanvas.worldCamera = targetCamera;
        pauseCanvasPinned = false;
    }

    void RefreshPauseScoreboard()
    {
        if (pauseScoreText != null)
        {
            int redScore = matchManager != null ? matchManager.redScore : 0;
            int blueScore = matchManager != null ? matchManager.blueScore : 0;
            int redAlive = matchManager != null ? matchManager.redAlive : 0;
            int redTotal = matchManager != null ? matchManager.redTotal : 0;
            int blueAlive = matchManager != null ? matchManager.blueAlive : 0;
            int blueTotal = matchManager != null ? matchManager.blueTotal : 0;
            string scoreLabel = matchResultsOpen ? "FINAL SCORE" : "ROUND SCORE";
            if (matchResultsOpen && matchManager != null && matchManager.matchEndedByForfeit)
                scoreLabel = "FORFEIT   FINAL SCORE";
            string countdown = "";
            if (matchResultsOpen && matchManager != null)
            {
                int secondsRemaining = matchManager.GetMatchRestartSecondsRemaining();
                if (secondsRemaining >= 0)
                {
                    string destination = matchManager.returnToLobbyAfterMatch ? "LOBBY" : "NEXT MATCH";
                    countdown = $"   {destination} IN {secondsRemaining}";
                }
            }

            string aliveStatus = matchManager != null && (matchManager.gameStarted || matchManager.matchEnded)
                ? $"   ALIVE  <color=#{ColorUtility.ToHtmlStringRGB(redFeedColor)}>RED {redAlive}/{redTotal}</color>" +
                  $"  |  <color=#{ColorUtility.ToHtmlStringRGB(blueFeedColor)}>BLUE {blueAlive}/{blueTotal}</color>"
                : "";
            pauseScoreText.text = $"{scoreLabel}   <color=#{ColorUtility.ToHtmlStringRGB(redFeedColor)}>RED {redScore}</color>  -  <color=#{ColorUtility.ToHtmlStringRGB(blueFeedColor)}>{blueScore} BLUE</color>{aliveStatus}{countdown}";
        }

        if (redRosterText != null)
            redRosterText.text = BuildTeamRoster(PlayerTeam.Red);
        if (blueRosterText != null)
            blueRosterText.text = BuildTeamRoster(PlayerTeam.Blue);
    }

    string BuildTeamRoster(PlayerTeam targetTeam)
    {
        List<PlayerHealth> players = new List<PlayerHealth>();
        foreach (PlayerHealth player in FindObjectsOfType<PlayerHealth>())
        {
            if (player != null && player.team == targetTeam)
                players.Add(player);
        }

        players.Sort((left, right) =>
        {
            int killOrder = right.kills.CompareTo(left.kills);
            if (killOrder != 0)
                return killOrder;

            int deathOrder = left.deaths.CompareTo(right.deaths);
            return deathOrder != 0 ? deathOrder : left.netId.CompareTo(right.netId);
        });

        bool finalResults = matchResultsOpen && matchManager != null;
        string result = finalResults
            ? "NAME          K  D  RESULT\n"
            : "NAME          K  D  STATE\n";
        if (players.Count == 0)
            return result + "\nWAITING FOR PLAYER";

        foreach (PlayerHealth player in players)
        {
            string playerLabel = player.GetDisplayName();
            if (player.isLocalPlayer)
                playerLabel += "*";
            if (playerLabel.Length > 12)
                playerLabel = playerLabel.Substring(0, 12);

            string status = finalResults
                ? player.team == matchManager.winningTeam ? "WIN" : "LOSS"
                : player.isDead ? "DOWN" : "ALIVE";
            Color rowColor = player.isLocalPlayer
                ? warningTextColor
                : !finalResults && player.isDead
                    ? new Color(0.62f, 0.65f, 0.68f, 1f)
                    : Color.white;
            string color = ColorUtility.ToHtmlStringRGB(rowColor);
            result += $"<color=#{color}>{playerLabel.PadRight(12)} {player.kills,2} {player.deaths,2}  {status}</color>\n";
        }

        return result.TrimEnd();
    }

    void UpdateMatchResultsState()
    {
        bool shouldOpen = matchManager != null && matchManager.matchEnded;
        if (shouldOpen == matchResultsOpen)
            return;

        matchResultsOpen = shouldOpen;
        pauseMenuOpen = false;
        scoreboardPreviewOpen = false;
        IsLocalPauseMenuOpen = shouldOpen;

        VRNetworkPlayer networkPlayer = GetComponent<VRNetworkPlayer>();
        if (networkPlayer != null)
            networkPlayer.SetPauseMenuOpen(shouldOpen);

        ApplyPauseCanvasState();

    }

    void CreateScoreboardColumn(Transform parent, string teamName, Color teamColor, out TMP_Text rosterText)
    {
        GameObject column = new GameObject(teamName.Replace(" ", "") + "Column");
        column.transform.SetParent(parent, false);
        Image image = column.AddComponent<Image>();
        image.color = new Color(teamColor.r * 0.16f, teamColor.g * 0.16f, teamColor.b * 0.16f, 1f);

        VerticalLayoutGroup layout = column.AddComponent<VerticalLayoutGroup>();
        layout.padding = new RectOffset(18, 18, 14, 14);
        layout.spacing = 8f;
        layout.childControlWidth = true;
        layout.childControlHeight = false;
        layout.childForceExpandWidth = true;
        layout.childForceExpandHeight = false;

        CreatePauseText(column.transform, teamName, 31f, 48f, teamColor);
        rosterText = CreatePauseText(column.transform, "", 20f, 380f, Color.white);
        rosterText.alignment = TextAlignmentOptions.TopLeft;
        rosterText.enableAutoSizing = true;
        rosterText.fontSizeMin = 15f;
        rosterText.fontSizeMax = 20f;
        rosterText.enableWordWrapping = false;
        rosterText.overflowMode = TextOverflowModes.Overflow;
    }

    void SetSceneHudVisible(bool visible)
    {
        if (visible)
        {
            RestoreHiddenHudCanvases();
            return;
        }

        if (hiddenHudCanvases.Count == 0)
        {
            foreach (Canvas playerCanvas in GetComponentsInChildren<Canvas>(true))
                HideCanvasForMenu(playerCanvas);

            foreach (TeamScoreUI scoreUi in FindObjectsOfType<TeamScoreUI>(true))
            {
                Canvas scoreCanvas = scoreUi != null ? scoreUi.GetComponentInParent<Canvas>(true) : null;
                HideCanvasForMenu(scoreCanvas);
            }
        }

    }

    void HideCanvasForMenu(Canvas targetCanvas)
    {
        if (targetCanvas == null || targetCanvas == pauseCanvas || targetCanvas == overlayCanvas ||
            !targetCanvas.enabled || hiddenHudCanvases.Contains(targetCanvas))
            return;

        targetCanvas.enabled = false;
        hiddenHudCanvases.Add(targetCanvas);
    }

    void RestoreHiddenHudCanvases()
    {
        foreach (Canvas hiddenCanvas in hiddenHudCanvases)
        {
            if (hiddenCanvas != null)
                hiddenCanvas.enabled = true;
        }

        hiddenHudCanvases.Clear();
    }


    TMP_Text CreatePauseText(Transform parent, string text, float fontSize, float height, Color color)
    {
        GameObject textObject = new GameObject(text.Replace(" ", "") + "Text");
        textObject.transform.SetParent(parent, false);
        TextMeshProUGUI label = textObject.AddComponent<TextMeshProUGUI>();
        label.text = text;
        label.fontSize = fontSize;
        label.fontStyle = FontStyles.Bold;
        label.alignment = TextAlignmentOptions.Center;
        label.color = color;
        label.raycastTarget = false;
        label.rectTransform.sizeDelta = new Vector2(0f, height);
        return label;
    }

    void CreateSettingsStepper(
        Transform parent,
        string label,
        UnityEngine.Events.UnityAction decreaseAction,
        UnityEngine.Events.UnityAction increaseAction,
        out TMP_Text valueText)
    {
        GameObject row = CreateSettingsRow(parent, label);

        Button decreaseButton = CreatePauseButton(
            row.transform,
            "-",
            new Color(0.12f, 0.16f, 0.2f, 1f),
            44f,
            28f);
        ConfigureSettingsButtonLayout(decreaseButton, 46f);
        decreaseButton.onClick.AddListener(decreaseAction);

        valueText = CreatePauseText(row.transform, "", 22f, 44f, Color.white);
        LayoutElement valueLayout = valueText.gameObject.AddComponent<LayoutElement>();
        valueLayout.preferredWidth = 92f;
        valueLayout.flexibleWidth = 1f;

        Button increaseButton = CreatePauseButton(
            row.transform,
            "+",
            new Color(0.12f, 0.16f, 0.2f, 1f),
            44f,
            28f);
        ConfigureSettingsButtonLayout(increaseButton, 46f);
        increaseButton.onClick.AddListener(increaseAction);
    }

    void CreateTurnModeRow(Transform parent)
    {
        GameObject row = CreateSettingsRow(parent, "MODE");

        smoothTurnButton = CreatePauseButton(
            row.transform,
            "Smooth",
            new Color(0.08f, 0.42f, 0.36f, 1f),
            44f,
            20f);
        ConfigureSettingsButtonLayout(smoothTurnButton, 210f, 1f);
        smoothTurnButton.interactable = false;
    }

    GameObject CreateSettingsRow(Transform parent, string label)
    {
        GameObject row = new GameObject(label + "SettingRow");
        row.transform.SetParent(parent, false);
        row.AddComponent<RectTransform>().sizeDelta = new Vector2(0f, 44f);

        HorizontalLayoutGroup layout = row.AddComponent<HorizontalLayoutGroup>();
        layout.spacing = 8f;
        layout.childAlignment = TextAnchor.MiddleCenter;
        layout.childControlWidth = true;
        layout.childControlHeight = true;
        layout.childForceExpandWidth = false;
        layout.childForceExpandHeight = true;

        TMP_Text labelText = CreatePauseText(row.transform, label, 20f, 44f, new Color(0.72f, 0.76f, 0.8f, 1f));
        labelText.alignment = TextAlignmentOptions.Left;
        labelText.enableAutoSizing = true;
        labelText.fontSizeMin = 16f;
        labelText.fontSizeMax = 20f;
        labelText.enableWordWrapping = false;
        LayoutElement labelLayout = labelText.gameObject.AddComponent<LayoutElement>();
        labelLayout.preferredWidth = 78f;
        labelLayout.flexibleWidth = 0f;
        return row;
    }

    void ConfigureSettingsButtonLayout(Button button, float preferredWidth, float flexibleWidth = 0f)
    {
        if (button == null)
            return;

        LayoutElement layout = button.gameObject.AddComponent<LayoutElement>();
        layout.preferredWidth = preferredWidth;
        layout.flexibleWidth = flexibleWidth;
    }

    void ChangeMasterVolume(int direction)
    {
        LocalGameplaySettings.ChangeMasterVolume(direction);
        ApplyLocalSettingsFromMenu();
    }

    void ChangeMoveSpeed(int direction)
    {
        LocalGameplaySettings.ChangeMoveSpeed(direction);
        ApplyLocalSettingsFromMenu();
    }

    void ChangeTurnAmount(int direction)
    {
        LocalGameplaySettings.ChangeTurnAmount(direction);
        ApplyLocalSettingsFromMenu();
    }

    void ApplyLocalSettingsFromMenu()
    {
        LocalGameplaySettings.ApplyToPlayer(gameObject, false);
        RefreshPauseSettings();
    }

    void RefreshPauseSettings()
    {
        if (volumeSettingText != null)
            volumeSettingText.text = $"{Mathf.RoundToInt(LocalGameplaySettings.MasterVolume * 100f)}%";

        if (moveSpeedSettingText != null)
            moveSpeedSettingText.text = LocalGameplaySettings.MoveSpeed.ToString("0.0");

        if (turnAmountSettingText != null)
            turnAmountSettingText.text = $"{LocalGameplaySettings.SmoothTurnSpeed:0} DEG/S";

        SetPauseButtonColor(
            smoothTurnButton,
            new Color(0.08f, 0.42f, 0.36f, 1f));
    }

    void SetPauseButtonColor(Button button, Color color)
    {
        if (button == null)
            return;

        Image image = button.GetComponent<Image>();
        if (image != null)
            image.color = color;

        ColorBlock colors = button.colors;
        colors.normalColor = color;
        colors.highlightedColor = color * 1.3f;
        colors.pressedColor = color * 0.72f;
        colors.selectedColor = colors.highlightedColor;
        button.colors = colors;
    }

    Button CreatePauseButton(
        Transform parent,
        string label,
        Color color,
        float height = 64f,
        float fontSize = 30f)
    {
        GameObject buttonObject = new GameObject(label.Replace(" ", "") + "Button");
        buttonObject.transform.SetParent(parent, false);
        RectTransform rect = buttonObject.AddComponent<RectTransform>();
        rect.sizeDelta = new Vector2(0f, height);

        Image image = buttonObject.AddComponent<Image>();
        image.color = color;

        Button button = buttonObject.AddComponent<Button>();
        ColorBlock colors = button.colors;
        colors.normalColor = color;
        colors.highlightedColor = color * 1.3f;
        colors.pressedColor = color * 0.72f;
        colors.selectedColor = colors.highlightedColor;
        button.colors = colors;

        TMP_Text buttonText = CreatePauseText(buttonObject.transform, label, fontSize, height, Color.white);
        RectTransform textRect = buttonText.rectTransform;
        textRect.anchorMin = Vector2.zero;
        textRect.anchorMax = Vector2.one;
        textRect.offsetMin = Vector2.zero;
        textRect.offsetMax = Vector2.zero;
        return button;
    }

    void EnsurePauseEventSystem()
    {
        EventSystem system = EventSystem.current;
        if (system == null)
            system = FindObjectOfType<EventSystem>(true);
        if (system == null)
            system = new GameObject("EventSystem").AddComponent<EventSystem>();

        InputSystemUIInputModule inputModule = system.GetComponent<InputSystemUIInputModule>();
        if (inputModule != null)
            Destroy(inputModule);

        XRUIInputModule xrInputModule = system.GetComponent<XRUIInputModule>();
        if (xrInputModule == null)
            xrInputModule = system.gameObject.AddComponent<XRUIInputModule>();

        xrInputModule.enableXRInput = true;
        xrInputModule.enableMouseInput = false;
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

    void CreateOverlay()
    {
        if (overlayCanvas != null)
            return;

        Camera targetCamera = GetTargetCamera();
        if (targetCamera == null)
            return;

        GameObject canvasObject = new GameObject("LocalMatchStateOverlay");
        canvasObject.transform.SetParent(targetCamera.transform, false);
        canvasObject.transform.localPosition = canvasLocalPosition;
        canvasObject.transform.localRotation = Quaternion.identity;

        overlayCanvas = canvasObject.AddComponent<Canvas>();
        overlayCanvas.renderMode = RenderMode.WorldSpace;
        overlayCanvas.worldCamera = targetCamera;
        overlayCanvas.overrideSorting = true;
        overlayCanvas.sortingOrder = 1200;

        RectTransform canvasRect = overlayCanvas.GetComponent<RectTransform>();
        canvasRect.sizeDelta = canvasSize;
        canvasRect.localScale = Vector3.one * canvasScale;

        CreateText("Message", 64f, 170f, FontStyles.Bold, messageOffsetY, out messageText);
        CreateText("SubMessage", 32f, 90f, FontStyles.Bold, messageOffsetY - 80f, out subText);
        CreateKillFeedText();
        RefreshKillFeed(true);
    }

    void CreateKillFeedText()
    {
        GameObject textObject = new GameObject("KillFeed");
        textObject.transform.SetParent(overlayCanvas.transform, false);

        TextMeshProUGUI label = textObject.AddComponent<TextMeshProUGUI>();
        label.fontSize = 27f;
        label.fontStyle = FontStyles.Bold;
        label.alignment = TextAlignmentOptions.TopRight;
        label.raycastTarget = false;
        label.color = normalTextColor;
        label.outlineWidth = 0.16f;
        label.outlineColor = shadowColor;
        label.richText = true;

        RectTransform rect = label.rectTransform;
        rect.anchorMin = new Vector2(0.42f, 0.62f);
        rect.anchorMax = new Vector2(0.98f, 0.98f);
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;

        killFeedText = label;
    }

    void CreateText(string objectName, float fontSize, float height, FontStyles style, float y, out TMP_Text text)
    {
        GameObject textObject = new GameObject(objectName);
        textObject.transform.SetParent(overlayCanvas.transform, false);

        TextMeshProUGUI label = textObject.AddComponent<TextMeshProUGUI>();
        label.fontSize = fontSize;
        label.fontStyle = style;
        label.alignment = TextAlignmentOptions.Center;
        label.raycastTarget = false;
        label.color = normalTextColor;
        label.outlineWidth = 0.18f;
        label.outlineColor = shadowColor;

        RectTransform rect = label.rectTransform;
        rect.anchorMin = new Vector2(0.5f, 0.5f);
        rect.anchorMax = new Vector2(0.5f, 0.5f);
        rect.sizeDelta = new Vector2(canvasSize.x, height);
        rect.anchoredPosition = new Vector2(0f, y);

        text = label;
    }

    void Refresh()
    {
        if (!isLocalPlayer)
            return;

        CreateOverlay();
        if (messageText == null || subText == null)
            return;

        if (matchManager == null)
        {
            SetText("", "", normalTextColor);
            return;
        }

        if (matchManager.matchEnded)
        {
            string winnerName = GetTeamName(matchManager.winningTeam);
            int secondsRemaining = matchManager.GetMatchRestartSecondsRemaining();
            string restartMessage = secondsRemaining >= 0
                ? matchManager.returnToLobbyAfterMatch
                    ? $"returning to lobby in {secondsRemaining}"
                    : $"new match in {secondsRemaining}"
                : "match ended";
            if (matchManager.matchEndedByForfeit)
                restartMessage = $"opponent left  -  {restartMessage}";
            SetText($"{winnerName} WINS", restartMessage, warningTextColor);
            return;
        }

        if (matchManager.roundInTransition)
        {
            int secondsRemaining = matchManager.GetRoundRestartSecondsRemaining();
            string nextRoundMessage = secondsRemaining >= 0
                ? $"next round in {secondsRemaining}"
                : "next round starting";
            string resultMessage = matchManager.roundWasDraw
                ? "ROUND DRAW"
                : $"{GetTeamName(matchManager.winningTeam)} ROUND";
            SetText(resultMessage, nextRoundMessage, warningTextColor);
            return;
        }

        if (playerHealth != null && playerHealth.isDead)
        {
            PlayerHealth target = networkPlayer != null ? networkPlayer.SpectatorTargetHealth : null;
            if (networkPlayer != null && networkPlayer.IsSpectating && target != null && !target.isDead)
            {
                Color targetColor = target.team == PlayerTeam.Red ? redFeedColor : blueFeedColor;
                SetText("SPECTATING", $"{target.GetDisplayName()}  HP {target.currentHealth}", targetColor);
                return;
            }

            if (networkPlayer != null && networkPlayer.IsSpectating)
            {
                SetText("NO TEAMMATE ALIVE", "waiting for next round", deadTextColor);
                return;
            }

            int secondsRemaining = networkPlayer != null
                ? networkPlayer.GetSpectatorDelaySecondsRemaining()
                : 0;
            string spectatorMessage = secondsRemaining > 0
                ? $"spectating in {secondsRemaining}"
                : "finding teammate";
            SetText("YOU ARE DOWN", spectatorMessage, deadTextColor);
            return;
        }

        if (matchManager.startInCountdown)
        {
            showingFightCue = false;
            int secondsRemaining = matchManager.GetMatchStartSecondsRemaining();
            string countdownText = secondsRemaining > 0 ? secondsRemaining.ToString() : "FIGHT";
            SetText($"ROUND {Mathf.Max(1, matchManager.roundNumber)}", countdownText, warningTextColor);
            return;
        }

        if (matchManager.IsFightCueActive())
        {
            showingFightCue = true;
            SetText("FIGHT", "", normalTextColor);
            return;
        }

        showingFightCue = false;

        if (playerHealth != null && playerHealth.isRespawnProtected)
        {
            SetText("SPAWN PROTECTION", "ACTIVE", warningTextColor);
            return;
        }

        if (!matchManager.gameStarted)
        {
            SetText("WAITING", "match has not started", normalTextColor);
            return;
        }

        SetText("", "", normalTextColor);
    }

    void SetText(string message, string subMessage, Color color)
    {
        messageText.text = message;
        messageText.color = color;
        subText.text = subMessage;
        subText.color = color;
    }

    string GetTeamName(PlayerTeam team)
    {
        return team == PlayerTeam.Red ? "RED" : "BLUE";
    }

    Camera GetTargetCamera()
    {
        Camera spectatorCamera = FindSpectatorCamera();
        if (spectatorCamera != null)
            return spectatorCamera;

        Camera[] cameras = GetComponentsInChildren<Camera>(true);
        if (cameras.Length > 0)
            return cameras[0];

        return Camera.main;
    }

    Camera FindSpectatorCamera()
    {
        GameObject spectatorObject = GameObject.Find("LocalSpectatorCamera");
        return spectatorObject != null ? spectatorObject.GetComponent<Camera>() : null;
    }

    void DestroyOverlay()
    {
        if (overlayCanvas != null)
            Destroy(overlayCanvas.gameObject);

        overlayCanvas = null;
        messageText = null;
        subText = null;
        killFeedText = null;
        killFeedEntries.Clear();
    }

    void HandleHealthChanged(PlayerHealth health, int oldHealth, int newHealth)
    {
        Refresh();
    }

    void HandleDeadStateChanged(PlayerHealth health, bool dead)
    {
        Refresh();
    }

    void HandleScoreChanged(int redScore, int blueScore)
    {
        Refresh();
    }

    void HandleMatchEnded(PlayerTeam winningTeam)
    {
        Refresh();
    }

    void UpdateMatchAudioCues()
    {
        if (matchManager == null || playerHealth == null)
            return;

        if (matchManager.matchEnded)
        {
            if (!matchResultAudioPlayed)
            {
                GameplayAudioFeedback.Play(
                    matchManager.winningTeam == playerHealth.team
                        ? GameplayAudioCue.MatchWon
                        : GameplayAudioCue.MatchLost,
                    0.9f);
                matchResultAudioPlayed = true;
            }

            return;
        }

        matchResultAudioPlayed = false;

        if (matchManager.roundInTransition)
        {
            if (!roundResultAudioPlayed)
            {
                GameplayAudioCue cue = matchManager.roundWasDraw
                    ? GameplayAudioCue.RoundDraw
                    : matchManager.winningTeam == playerHealth.team
                        ? GameplayAudioCue.RoundWon
                        : GameplayAudioCue.RoundLost;
                GameplayAudioFeedback.Play(cue, 0.82f);
                roundResultAudioPlayed = true;
            }
        }
        else
        {
            roundResultAudioPlayed = false;
        }

        if (matchManager.startInCountdown)
        {
            int countdownSecond = matchManager.GetMatchStartSecondsRemaining();
            if (countdownSecond > 0 && countdownSecond != lastCountdownSecond)
            {
                GameplayAudioFeedback.Play(GameplayAudioCue.Countdown, 0.72f);
                lastCountdownSecond = countdownSecond;
            }

            fightAudioPlayed = false;
            return;
        }

        lastCountdownSecond = int.MinValue;
        if (matchManager.IsFightCueActive())
        {
            if (!fightAudioPlayed)
            {
                GameplayAudioFeedback.Play(GameplayAudioCue.Fight, 0.88f);
                fightAudioPlayed = true;
            }
        }
        else
        {
            fightAudioPlayed = false;
        }
    }

    void HandleKillFeed(string message, PlayerTeam sourceTeam)
    {
        if (string.IsNullOrWhiteSpace(message))
            return;

        if (message == lastKillFeedMessage && Time.unscaledTime - lastKillFeedTime < 0.25f)
            return;

        lastKillFeedMessage = message;
        lastKillFeedTime = Time.unscaledTime;

        killFeedEntries.Add(new KillFeedEntry
        {
            message = message,
            color = sourceTeam == PlayerTeam.Red ? redFeedColor : blueFeedColor,
            expiresAt = Time.unscaledTime + Mathf.Max(0.5f, killFeedDuration)
        });

        while (killFeedEntries.Count > Mathf.Max(1, maxKillFeedEntries))
            killFeedEntries.RemoveAt(0);

        RefreshKillFeed(true);
    }

    void RefreshKillFeed(bool force = false)
    {
        bool changed = false;
        for (int i = killFeedEntries.Count - 1; i >= 0; i--)
        {
            if (Time.unscaledTime < killFeedEntries[i].expiresAt)
                continue;

            killFeedEntries.RemoveAt(i);
            changed = true;
        }

        if (!force && !changed)
            return;

        if (killFeedText == null)
            return;

        string text = "";
        foreach (KillFeedEntry entry in killFeedEntries)
        {
            if (!string.IsNullOrEmpty(text))
                text += "\n";

            text += $"<color=#{ColorUtility.ToHtmlStringRGBA(entry.color)}>{entry.message}</color>";
        }

        killFeedText.text = text;
    }
}
