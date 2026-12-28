using TMPro;
using UnityEngine;

public class TeamScoreUI : MonoBehaviour
{
    [Header("UI References")]
    public TMP_Text scoreText;
    public TMP_Text matchStateText;

    [Header("Display")]
    public string redTeamName = "RED";
    public string blueTeamName = "BLUE";
    public Color normalStateColor = Color.white;
    public Color matchEndedColor = Color.yellow;

    [Header("World Space HUD")]
    public Vector3 canvasLocalPosition = new Vector3(0f, 0.22f, 1.25f);
    public Vector2 canvasSize = new Vector2(900f, 240f);
    public float canvasScale = 0.001f;

    private TeamDeathmatchManager manager;
    private Canvas scoreCanvas;
    private float nextFindTime;
    private float nextRefreshTime;

    void Start()
    {
        scoreCanvas = GetComponentInParent<Canvas>();
        ConfigureWorldSpaceCanvas();

        TryBindManager();
        Refresh();
    }

    void OnDestroy()
    {
        UnbindManager();
    }

    void Update()
    {
        if (DisableForRemotePlayer())
            return;

        ConfigureWorldSpaceCanvas();

        if (manager != null)
        {
            if (Time.time >= nextRefreshTime)
            {
                nextRefreshTime = Time.time + 0.2f;
                Refresh();
            }

            return;
        }

        if (Time.time < nextFindTime)
            return;

        nextFindTime = Time.time + 0.5f;
        TryBindManager();
        Refresh();
    }

    void TryBindManager()
    {
        TeamDeathmatchManager foundManager = TeamDeathmatchManager.Instance;
        if (foundManager == null)
            foundManager = FindObjectOfType<TeamDeathmatchManager>();

        if (foundManager == manager)
            return;

        UnbindManager();
        manager = foundManager;

        if (manager == null)
            return;

        manager.ScoreChanged += HandleScoreChanged;
        manager.MatchEnded += HandleMatchEnded;
    }

    void UnbindManager()
    {
        if (manager == null)
            return;

        manager.ScoreChanged -= HandleScoreChanged;
        manager.MatchEnded -= HandleMatchEnded;
        manager = null;
    }

    void HandleScoreChanged(int redScore, int blueScore)
    {
        Refresh();
    }

    void HandleMatchEnded(PlayerTeam winningTeam)
    {
        Refresh();
    }

    void Refresh()
    {
        int redScore = manager != null ? manager.redScore : 0;
        int blueScore = manager != null ? manager.blueScore : 0;
        bool gameStarted = manager != null && manager.gameStarted;
        bool startInCountdown = manager != null && manager.startInCountdown;
        bool fightCueActive = manager != null && manager.IsFightCueActive();
        bool roundInTransition = manager != null && manager.roundInTransition;
        bool matchEnded = manager != null && manager.matchEnded;
        PlayerTeam winner = manager != null ? manager.winningTeam : PlayerTeam.Red;

        if (scoreText != null)
        {
            int redAlive = manager != null ? manager.redAlive : 0;
            int redTotal = manager != null ? manager.redTotal : 0;
            int blueAlive = manager != null ? manager.blueAlive : 0;
            int blueTotal = manager != null ? manager.blueTotal : 0;
            scoreText.text = gameStarted || matchEnded
                ? $"{redTeamName} {redScore}  {redAlive}/{redTotal}  |  {blueAlive}/{blueTotal}  {blueScore} {blueTeamName}"
                : $"{redTeamName} {redScore} : {blueScore} {blueTeamName}";
        }

        if (matchStateText == null)
            return;

        if (!gameStarted && !matchEnded)
        {
            matchStateText.text = "WAITING ROOM";
            matchStateText.color = normalStateColor;
        }
        else if (roundInTransition)
        {
            int secondsRemaining = manager != null ? manager.GetRoundRestartSecondsRemaining() : -1;
            string roundResult = manager != null && manager.roundWasDraw
                ? "ROUND DRAW"
                : $"{(winner == PlayerTeam.Red ? redTeamName : blueTeamName)} ROUND";
            matchStateText.text = secondsRemaining >= 0
                ? $"{roundResult} - NEXT ROUND {secondsRemaining}"
                : roundResult;
            matchStateText.color = matchEndedColor;
        }
        else if (startInCountdown)
        {
            int secondsRemaining = manager != null ? manager.GetMatchStartSecondsRemaining() : -1;
            int roundNumber = manager != null ? Mathf.Max(1, manager.roundNumber) : 1;
            matchStateText.text = secondsRemaining > 0
                ? $"ROUND {roundNumber} - STARTING IN {secondsRemaining}"
                : $"ROUND {roundNumber} - FIGHT";
            matchStateText.color = matchEndedColor;
        }
        else if (fightCueActive)
        {
            int roundNumber = manager != null ? Mathf.Max(1, manager.roundNumber) : 1;
            matchStateText.text = $"ROUND {roundNumber} - FIGHT";
            matchStateText.color = matchEndedColor;
        }
        else if (matchEnded)
        {
            string winnerName = winner == PlayerTeam.Red ? redTeamName : blueTeamName;
            int secondsRemaining = manager != null ? manager.GetMatchRestartSecondsRemaining() : -1;
            string winLabel = manager != null && manager.matchEndedByForfeit
                ? $"{winnerName} WINS BY FORFEIT"
                : $"{winnerName} WINS";
            matchStateText.text = secondsRemaining >= 0
                ? manager != null && manager.returnToLobbyAfterMatch
                    ? $"{winLabel} - LOBBY {secondsRemaining}"
                    : $"{winLabel} - NEXT MATCH {secondsRemaining}"
                : winLabel;
            matchStateText.color = matchEndedColor;
        }
        else
        {
            int roundNumber = manager != null ? Mathf.Max(1, manager.roundNumber) : 1;
            int secondsRemaining = manager != null ? manager.GetRoundTimeSecondsRemaining() : -1;
            matchStateText.text = secondsRemaining >= 0
                ? $"ROUND {roundNumber}  {FormatTime(secondsRemaining)}"
                : $"ROUND {roundNumber}";
            matchStateText.color = secondsRemaining >= 0 && secondsRemaining <= 30
                ? matchEndedColor
                : normalStateColor;
        }
    }

    static string FormatTime(int totalSeconds)
    {
        int clampedSeconds = Mathf.Max(0, totalSeconds);
        return $"{clampedSeconds / 60}:{clampedSeconds % 60:00}";
    }

    void ConfigureWorldSpaceCanvas()
    {
        if (scoreCanvas == null)
            scoreCanvas = GetComponentInParent<Canvas>();

        Camera targetCamera = FindTargetCamera();
        if (scoreCanvas == null || targetCamera == null)
            return;

        scoreCanvas.renderMode = RenderMode.WorldSpace;
        scoreCanvas.worldCamera = targetCamera;
        scoreCanvas.overrideSorting = true;
        scoreCanvas.sortingOrder = 1100;

        RectTransform canvasRect = scoreCanvas.GetComponent<RectTransform>();
        canvasRect.sizeDelta = canvasSize;
        canvasRect.localScale = Vector3.one * canvasScale;
        canvasRect.position = targetCamera.transform.TransformPoint(canvasLocalPosition);
        canvasRect.rotation = targetCamera.transform.rotation;
    }

    Camera FindTargetCamera()
    {
        GameObject spectatorObject = GameObject.Find("LocalSpectatorCamera");
        if (spectatorObject != null)
        {
            Camera spectator = spectatorObject.GetComponent<Camera>();
            if (spectator != null && spectator.enabled)
                return spectator;
        }

        foreach (PlayerHealth player in FindObjectsOfType<PlayerHealth>())
        {
            if (player == null || !player.isLocalPlayer)
                continue;

            foreach (Camera playerCamera in player.GetComponentsInChildren<Camera>(true))
            {
                if (playerCamera != null && playerCamera.enabled)
                    return playerCamera;
            }
        }

        Camera mainCamera = Camera.main;
        return mainCamera != null && mainCamera.enabled ? mainCamera : null;
    }

    bool DisableForRemotePlayer()
    {
        PlayerHealth owner = GetComponentInParent<PlayerHealth>();
        if (owner == null || !owner.isClient || owner.isLocalPlayer)
            return false;

        if (scoreCanvas == null)
            scoreCanvas = GetComponentInParent<Canvas>();

        if (scoreCanvas != null)
            scoreCanvas.enabled = false;

        enabled = false;
        return true;
    }
}
