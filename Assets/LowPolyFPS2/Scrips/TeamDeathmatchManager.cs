using System;
using System.Collections;
using Mirror;
using UnityEngine;

[DisallowMultipleComponent]
public class TeamDeathmatchManager : MonoBehaviour
{
    public static TeamDeathmatchManager Instance { get; private set; }

    [Header("Match Rules")]
    public int scoreLimit = 50;
    public bool eliminationRounds = true;
    public float matchStartCountdown = 3f;
    public float roundStartCountdown = 3f;
    public float roundTimeLimit = 180f;
    public float fightCueDuration = 0.8f;
    public float roundRestartDelay = 4f;
    public bool autoRestartMatch = true;
    public bool returnToLobbyAfterMatch = true;
    public float matchRestartDelay = 8f;

    public int redScore;
    public int blueScore;
    public int redAlive;
    public int redTotal;
    public int blueAlive;
    public int blueTotal;
    public bool gameStarted;
    public bool startInCountdown;
    public bool matchEnded;
    public bool matchEndedByForfeit;
    public bool roundInTransition;
    public bool roundWasDraw;
    public int roundNumber;
    public PlayerTeam winningTeam;
    [NonSerialized] public double gameplayStartsAt;
    [NonSerialized] public double fightCueEndsAt;
    [NonSerialized] public double roundRestartAt;
    [NonSerialized] public double matchRestartAt;
    [NonSerialized] public double roundEndsAt;

    public event Action<int, int> ScoreChanged;
    public event Action<PlayerTeam> MatchEnded;
    public event Action<string, PlayerTeam> KillFeedReceived;

    private Coroutine matchRestartRoutine;
    private Coroutine startCountdownRoutine;
    private Coroutine disconnectEvaluationRoutine;

    struct TeamScoreMessage : NetworkMessage
    {
        public int redScore;
        public int blueScore;
        public int redAlive;
        public int redTotal;
        public int blueAlive;
        public int blueTotal;
        public bool gameStarted;
        public bool startInCountdown;
        public bool matchEnded;
        public bool matchEndedByForfeit;
        public bool roundInTransition;
        public bool roundWasDraw;
        public int roundNumber;
        public PlayerTeam winningTeam;
        public double gameplayStartsAt;
        public double fightCueEndsAt;
        public double roundRestartAt;
        public double matchRestartAt;
        public double roundEndsAt;
    }

    struct KillFeedMessage : NetworkMessage
    {
        public string message;
        public PlayerTeam sourceTeam;
    }

    void Awake()
    {
        if (Instance != null && Instance != this)
            Debug.LogWarning("Multiple TeamDeathmatchManager instances found. Using the latest one.");

        Instance = this;

        if (GetComponent<MatchWorldBoundary>() == null)
            gameObject.AddComponent<MatchWorldBoundary>();
    }

    void OnEnable()
    {
        NetworkClient.RegisterHandler<TeamScoreMessage>(OnTeamScoreMessage, false);
        NetworkClient.RegisterHandler<KillFeedMessage>(OnKillFeedMessage, false);
    }

    void OnDestroy()
    {
        if (Instance == this)
            Instance = null;

        if (NetworkClient.active)
        {
            NetworkClient.UnregisterHandler<TeamScoreMessage>();
            NetworkClient.UnregisterHandler<KillFeedMessage>();
        }
    }

    void Start()
    {
        if (NetworkServer.active)
            ResetMatch();
    }

    void Update()
    {
        if (!NetworkServer.active || !eliminationRounds || !IsGameplayActive() || roundEndsAt <= 0d)
            return;

        if (NetworkTime.time < roundEndsAt)
            return;

        roundEndsAt = 0d;
        ResolveRoundTimeout();
    }

    [Server]
    public void ResetMatch()
    {
        CancelMatchRestart();
        CancelStartCountdown();
        redScore = 0;
        blueScore = 0;
        gameStarted = false;
        startInCountdown = false;
        matchEnded = false;
        matchEndedByForfeit = false;
        roundInTransition = false;
        roundWasDraw = false;
        roundNumber = 0;
        winningTeam = PlayerTeam.Red;
        gameplayStartsAt = 0d;
        fightCueEndsAt = 0d;
        roundRestartAt = 0d;
        matchRestartAt = 0d;
        roundEndsAt = 0d;
        BroadcastScore();
    }

    [Server]
    public void StartGame()
    {
        CancelMatchRestart();
        CancelStartCountdown();
        redScore = 0;
        blueScore = 0;
        gameStarted = true;
        startInCountdown = matchStartCountdown > 0f;
        matchEnded = false;
        matchEndedByForfeit = false;
        roundInTransition = false;
        roundWasDraw = false;
        roundNumber = 1;
        winningTeam = PlayerTeam.Red;
        gameplayStartsAt = startInCountdown
            ? NetworkTime.time + Mathf.Max(0f, matchStartCountdown)
            : 0d;
        fightCueEndsAt = 0d;
        roundRestartAt = 0d;
        matchRestartAt = 0d;
        roundEndsAt = 0d;
        Debug.Log(
            $"[MatchState] StartGame round={roundNumber} countdown={matchStartCountdown:0.##}s " +
            $"frame={Time.frameCount} gameplayActive={IsGameplayActive()}.");

        foreach (PlayerHealth player in FindObjectsOfType<PlayerHealth>())
        {
            if (player != null)
            {
                player.ResetMatchStats();
                player.PrepareForRound(false, !startInCountdown);
            }
        }

        if (!startInCountdown)
            StartRoundClock();

        BroadcastScore();

        if (startInCountdown)
            startCountdownRoutine = StartCoroutine(StartCountdownRoutine(matchStartCountdown));
    }

    [Server]
    IEnumerator StartCountdownRoutine(float countdownDuration)
    {
        yield return new WaitForSeconds(Mathf.Max(0f, countdownDuration));

        startCountdownRoutine = null;
        if (!NetworkServer.active || !gameStarted || matchEnded)
            yield break;

        startInCountdown = false;
        gameplayStartsAt = 0d;
        fightCueEndsAt = NetworkTime.time + Mathf.Max(0f, fightCueDuration);
        foreach (PlayerHealth player in FindObjectsOfType<PlayerHealth>())
        {
            if (player != null)
                player.BeginRoundProtection();
        }

        StartRoundClock();
        Debug.Log(
            $"[MatchState] BeginRound round={roundNumber} frame={Time.frameCount} " +
            $"roundEndsAt={roundEndsAt:0.##} gameplayActive={IsGameplayActive()}.");
        BroadcastScore();
    }

    [Server]
    void StartRoundClock()
    {
        roundEndsAt = eliminationRounds && roundTimeLimit > 0f
            ? NetworkTime.time + roundTimeLimit
            : 0d;
    }

    [Server]
    public void RegisterKill(PlayerHealth killer, PlayerHealth victim)
    {
        RegisterDeath(killer, victim);
    }

    [Server]
    public void RegisterDeath(PlayerHealth killer, PlayerHealth victim)
    {
        if (gameStarted && !matchEnded && victim != null)
        {
            victim.RecordDeath();
            if (killer != null && killer != victim && killer.team != victim.team)
                killer.RecordKill();

            BroadcastKillFeed(killer, victim);
        }

        if (!gameStarted || matchEnded || killer == null || victim == null || killer == victim)
        {
            if (eliminationRounds && victim != null)
                CheckForTeamWipe(killer);

            return;
        }

        if (killer.team == victim.team)
        {
            if (eliminationRounds)
                CheckForTeamWipe(killer);

            return;
        }

        if (eliminationRounds)
        {
            CheckForTeamWipe(killer);
            return;
        }

        if (killer.team == PlayerTeam.Red)
            redScore++;
        else
            blueScore++;

        int teamScore = killer.team == PlayerTeam.Red ? redScore : blueScore;
        if (teamScore >= Mathf.Max(1, scoreLimit))
            EndMatch(killer.team);
        else
            BroadcastScore();
    }

    [Server]
    void CheckForTeamWipe(PlayerHealth lastKiller)
    {
        if (!gameStarted || matchEnded || roundInTransition)
            return;

        int redTotal = 0;
        int redAlive = 0;
        int blueTotal = 0;
        int blueAlive = 0;

        foreach (PlayerHealth player in FindObjectsOfType<PlayerHealth>())
        {
            if (player == null)
                continue;

            if (player.team == PlayerTeam.Red)
            {
                redTotal++;
                if (!player.isDead)
                    redAlive++;
            }
            else
            {
                blueTotal++;
                if (!player.isDead)
                    blueAlive++;
            }
        }

        if (redTotal == 0 || blueTotal == 0)
            return;

        bool redWiped = redAlive == 0;
        bool blueWiped = blueAlive == 0;
        if (!redWiped && !blueWiped)
        {
            BroadcastScore();
            return;
        }

        PlayerTeam roundWinner;
        if (redWiped && blueWiped && lastKiller != null)
            roundWinner = lastKiller.team;
        else
            roundWinner = blueWiped ? PlayerTeam.Red : PlayerTeam.Blue;

        AwardRound(roundWinner);
    }

    [Server]
    void AwardRound(PlayerTeam winner)
    {
        if (roundInTransition || matchEnded)
            return;

        if (winner == PlayerTeam.Red)
            redScore++;
        else
            blueScore++;

        int teamScore = winner == PlayerTeam.Red ? redScore : blueScore;
        if (teamScore >= Mathf.Max(1, scoreLimit))
        {
            matchEndedByForfeit = false;
            EndMatch(winner);
            return;
        }

        roundInTransition = true;
        roundWasDraw = false;
        winningTeam = winner;
        roundEndsAt = 0d;
        roundRestartAt = NetworkTime.time + Mathf.Max(0f, roundRestartDelay);
        Debug.Log(
            $"[MatchState] AwardRound winner={winner} score={redScore}-{blueScore} " +
            $"round={roundNumber} frame={Time.frameCount} restartDelay={roundRestartDelay:0.##}s.");
        BroadcastScore();
        StartCoroutine(RestartRoundRoutine());
    }

    [Server]
    void ResolveRoundTimeout()
    {
        if (!gameStarted || matchEnded || roundInTransition)
            return;

        int redTotal = 0;
        int redAlive = 0;
        int redHealth = 0;
        int blueTotal = 0;
        int blueAlive = 0;
        int blueHealth = 0;

        foreach (PlayerHealth player in FindObjectsOfType<PlayerHealth>())
        {
            if (player == null)
                continue;

            bool alive = !player.isDead && player.currentHealth > 0;
            if (player.team == PlayerTeam.Red)
            {
                redTotal++;
                if (alive)
                {
                    redAlive++;
                    redHealth += player.currentHealth;
                }
            }
            else
            {
                blueTotal++;
                if (alive)
                {
                    blueAlive++;
                    blueHealth += player.currentHealth;
                }
            }
        }

        if (redTotal == 0 && blueTotal == 0)
            return;

        if (redTotal == 0)
        {
            EndMatchByForfeit(PlayerTeam.Blue);
            return;
        }

        if (blueTotal == 0)
        {
            EndMatchByForfeit(PlayerTeam.Red);
            return;
        }

        if (redAlive != blueAlive)
        {
            AwardRound(redAlive > blueAlive ? PlayerTeam.Red : PlayerTeam.Blue);
            return;
        }

        if (redHealth != blueHealth)
        {
            AwardRound(redHealth > blueHealth ? PlayerTeam.Red : PlayerTeam.Blue);
            return;
        }

        EndRoundDraw();
    }

    [Server]
    void EndRoundDraw()
    {
        if (roundInTransition || matchEnded)
            return;

        roundInTransition = true;
        roundWasDraw = true;
        roundEndsAt = 0d;
        roundRestartAt = NetworkTime.time + Mathf.Max(0f, roundRestartDelay);
        BroadcastScore();
        StartCoroutine(RestartRoundRoutine());
    }

    [Server]
    IEnumerator RestartRoundRoutine()
    {
        yield return new WaitForSeconds(Mathf.Max(0f, roundRestartDelay));

        if (matchEnded)
            yield break;

        bool hasRoundCountdown = roundStartCountdown > 0f;
        foreach (PlayerHealth player in FindObjectsOfType<PlayerHealth>())
        {
            if (player != null)
                player.PrepareForRound(true, !hasRoundCountdown);
        }

        roundNumber = Mathf.Max(1, roundNumber + 1);
        roundInTransition = false;
        roundWasDraw = false;
        roundRestartAt = 0d;
        startInCountdown = hasRoundCountdown;
        gameplayStartsAt = startInCountdown
            ? NetworkTime.time + Mathf.Max(0f, roundStartCountdown)
            : 0d;
        fightCueEndsAt = 0d;
        roundEndsAt = 0d;

        if (!startInCountdown)
            StartRoundClock();

        Debug.Log(
            $"[MatchState] RestartRound round={roundNumber} countdown={roundStartCountdown:0.##}s " +
            $"frame={Time.frameCount} gameplayActive={IsGameplayActive()}.");
        BroadcastScore();

        if (startInCountdown)
            startCountdownRoutine = StartCoroutine(StartCountdownRoutine(roundStartCountdown));
    }

    [Server]
    void EndMatch(PlayerTeam winner)
    {
        if (matchEnded)
            return;

        matchEnded = true;
        gameStarted = false;
        CancelStartCountdown();
        startInCountdown = false;
        roundInTransition = false;
        roundWasDraw = false;
        winningTeam = winner;
        gameplayStartsAt = 0d;
        fightCueEndsAt = 0d;
        roundRestartAt = 0d;
        roundEndsAt = 0d;
        matchRestartAt = autoRestartMatch
            ? NetworkTime.time + Mathf.Max(0f, matchRestartDelay)
            : 0d;
        Debug.Log($"{winner} team wins. Final score Red {redScore} - Blue {blueScore}.");
        BroadcastScore();
        MatchEnded?.Invoke(winner);

        if (autoRestartMatch)
            matchRestartRoutine = StartCoroutine(RestartMatchRoutine());
    }

    [Server]
    IEnumerator RestartMatchRoutine()
    {
        yield return new WaitForSeconds(Mathf.Max(0f, matchRestartDelay));

        matchRestartRoutine = null;
        if (NetworkServer.active && matchEnded)
        {
            if (returnToLobbyAfterMatch && NetworkManager.singleton is GameNetworkManager gameManager)
                gameManager.ReturnToLobby();
            else
                StartGame();
        }
    }

    void CancelMatchRestart()
    {
        if (matchRestartRoutine == null)
            return;

        StopCoroutine(matchRestartRoutine);
        matchRestartRoutine = null;
    }

    void CancelStartCountdown()
    {
        if (startCountdownRoutine == null)
            return;

        StopCoroutine(startCountdownRoutine);
        startCountdownRoutine = null;
    }

    [Server]
    public void HandlePlayerDisconnected(PlayerTeam disconnectedTeam, string disconnectedName = "")
    {
        if (!gameStarted || matchEnded || disconnectEvaluationRoutine != null)
            return;

        string teamName = GetTeamName(disconnectedTeam);
        string playerName = PlayerIdentityUtility.SanitizeDisplayName(disconnectedName, "PLAYER");
        BroadcastSystemFeed($"{teamName} {playerName} LEFT THE MATCH", disconnectedTeam);
        disconnectEvaluationRoutine = StartCoroutine(EvaluateTeamsAfterDisconnect());
    }

    [Server]
    IEnumerator EvaluateTeamsAfterDisconnect()
    {
        yield return null;
        disconnectEvaluationRoutine = null;

        if (!NetworkServer.active || !gameStarted || matchEnded)
            yield break;

        int redTotal = 0;
        int blueTotal = 0;
        foreach (PlayerHealth player in FindObjectsOfType<PlayerHealth>())
        {
            if (player == null)
                continue;

            if (player.team == PlayerTeam.Red)
                redTotal++;
            else
                blueTotal++;
        }

        if (redTotal == 0 && blueTotal == 0)
            yield break;

        if (redTotal == 0)
        {
            EndMatchByForfeit(PlayerTeam.Blue);
            yield break;
        }

        if (blueTotal == 0)
        {
            EndMatchByForfeit(PlayerTeam.Red);
            yield break;
        }

        if (eliminationRounds)
            CheckForTeamWipe(null);
    }

    [Server]
    void EndMatchByForfeit(PlayerTeam winner)
    {
        int targetScore = Mathf.Max(1, scoreLimit);
        if (winner == PlayerTeam.Red)
            redScore = Mathf.Max(redScore, targetScore);
        else
            blueScore = Mathf.Max(blueScore, targetScore);

        matchEndedByForfeit = true;
        EndMatch(winner);
    }

    [Server]
    void BroadcastScore()
    {
        RefreshTeamStatus();
        ScoreChanged?.Invoke(redScore, blueScore);

        if (!NetworkServer.active)
            return;

        NetworkServer.SendToAll(CreateScoreMessage());
    }

    [Server]
    public void SendCurrentState(NetworkConnectionToClient connection)
    {
        if (connection == null)
            return;

        RefreshTeamStatus();
        connection.Send(CreateScoreMessage());
    }

    [Server]
    public void NotifyPlayerRosterChanged()
    {
        BroadcastScore();
    }

    [Server]
    void RefreshTeamStatus()
    {
        redAlive = 0;
        redTotal = 0;
        blueAlive = 0;
        blueTotal = 0;

        foreach (PlayerHealth player in FindObjectsOfType<PlayerHealth>())
        {
            if (player == null)
                continue;

            bool alive = !player.isDead && player.currentHealth > 0;
            if (player.team == PlayerTeam.Red)
            {
                redTotal++;
                if (alive)
                    redAlive++;
            }
            else
            {
                blueTotal++;
                if (alive)
                    blueAlive++;
            }
        }
    }

    TeamScoreMessage CreateScoreMessage()
    {
        return new TeamScoreMessage
        {
            redScore = redScore,
            blueScore = blueScore,
            redAlive = redAlive,
            redTotal = redTotal,
            blueAlive = blueAlive,
            blueTotal = blueTotal,
            gameStarted = gameStarted,
            startInCountdown = startInCountdown,
            matchEnded = matchEnded,
            matchEndedByForfeit = matchEndedByForfeit,
            roundInTransition = roundInTransition,
            roundWasDraw = roundWasDraw,
            roundNumber = roundNumber,
            winningTeam = winningTeam,
            gameplayStartsAt = gameplayStartsAt,
            fightCueEndsAt = fightCueEndsAt,
            roundRestartAt = roundRestartAt,
            matchRestartAt = matchRestartAt,
            roundEndsAt = roundEndsAt
        };
    }

    [Server]
    void BroadcastKillFeed(PlayerHealth killer, PlayerHealth victim)
    {
        bool hasKiller = killer != null && killer != victim;
        PlayerTeam sourceTeam = hasKiller ? killer.team : victim.team;
        string victimLabel = $"{GetTeamName(victim.team)} {victim.GetDisplayName()}";
        string message = hasKiller
            ? $"{GetTeamName(killer.team)} {killer.GetDisplayName()}  >  {victimLabel}"
            : $"{victimLabel} ELIMINATED";

        KillFeedMessage feedMessage = new KillFeedMessage
        {
            message = message,
            sourceTeam = sourceTeam
        };

        if (NetworkClient.active)
            KillFeedReceived?.Invoke(feedMessage.message, feedMessage.sourceTeam);

        foreach (NetworkConnectionToClient connection in NetworkServer.connections.Values)
        {
            if (connection == null || !connection.isReady || connection is LocalConnectionToClient)
                continue;

            connection.Send(feedMessage);
        }
    }

    [Server]
    void BroadcastSystemFeed(string message, PlayerTeam sourceTeam)
    {
        KillFeedMessage feedMessage = new KillFeedMessage
        {
            message = message,
            sourceTeam = sourceTeam
        };

        if (NetworkClient.active)
            KillFeedReceived?.Invoke(feedMessage.message, feedMessage.sourceTeam);

        foreach (NetworkConnectionToClient connection in NetworkServer.connections.Values)
        {
            if (connection == null || !connection.isReady || connection is LocalConnectionToClient)
                continue;

            connection.Send(feedMessage);
        }
    }

    void OnTeamScoreMessage(TeamScoreMessage message)
    {
        redScore = message.redScore;
        blueScore = message.blueScore;
        redAlive = message.redAlive;
        redTotal = message.redTotal;
        blueAlive = message.blueAlive;
        blueTotal = message.blueTotal;
        gameStarted = message.gameStarted;
        startInCountdown = message.startInCountdown;
        matchEnded = message.matchEnded;
        matchEndedByForfeit = message.matchEndedByForfeit;
        roundInTransition = message.roundInTransition;
        roundWasDraw = message.roundWasDraw;
        roundNumber = message.roundNumber;
        winningTeam = message.winningTeam;
        gameplayStartsAt = message.gameplayStartsAt;
        fightCueEndsAt = message.fightCueEndsAt;
        roundRestartAt = message.roundRestartAt;
        matchRestartAt = message.matchRestartAt;
        roundEndsAt = message.roundEndsAt;

        ScoreChanged?.Invoke(redScore, blueScore);

        if (matchEnded)
            MatchEnded?.Invoke(winningTeam);
    }

    void OnKillFeedMessage(KillFeedMessage message)
    {
        KillFeedReceived?.Invoke(message.message, message.sourceTeam);
    }

    static string GetTeamName(PlayerTeam team)
    {
        return team == PlayerTeam.Red ? "RED" : "BLUE";
    }

    public static void TryRegisterKill(PlayerHealth killer, PlayerHealth victim)
    {
        if (!NetworkServer.active || Instance == null)
            return;

        Instance.RegisterKill(killer, victim);
    }

    public static void TryRegisterDeath(PlayerHealth killer, PlayerHealth victim)
    {
        if (!NetworkServer.active || Instance == null)
            return;

        Instance.RegisterDeath(killer, victim);
    }

    public static bool IsMatchEnded()
    {
        return Instance != null &&
               (!Instance.gameStarted || Instance.startInCountdown || Instance.matchEnded || Instance.roundInTransition);
    }

    public static bool IsGameStarted()
    {
        return Instance == null || Instance.gameStarted;
    }

    public static bool IsGameplayActive()
    {
        return Instance == null ||
               (Instance.gameStarted && !Instance.startInCountdown && !Instance.matchEnded && !Instance.roundInTransition);
    }

    public static bool CanPlayersRespawn()
    {
        return Instance == null || (Instance.gameStarted && !Instance.matchEnded && !Instance.eliminationRounds);
    }

    public int GetMatchRestartSecondsRemaining()
    {
        if (!matchEnded || matchRestartAt <= 0d)
            return -1;

        return Mathf.Max(0, Mathf.CeilToInt((float)(matchRestartAt - NetworkTime.time)));
    }

    public int GetRoundRestartSecondsRemaining()
    {
        if (!roundInTransition || roundRestartAt <= 0d)
            return -1;

        return Mathf.Max(0, Mathf.CeilToInt((float)(roundRestartAt - NetworkTime.time)));
    }

    public int GetMatchStartSecondsRemaining()
    {
        if (!startInCountdown || gameplayStartsAt <= 0d)
            return -1;

        return Mathf.Max(0, Mathf.CeilToInt((float)(gameplayStartsAt - NetworkTime.time)));
    }

    public int GetRoundTimeSecondsRemaining()
    {
        if (!gameStarted || startInCountdown || matchEnded || roundInTransition || roundEndsAt <= 0d)
            return -1;

        return Mathf.Max(0, Mathf.CeilToInt((float)(roundEndsAt - NetworkTime.time)));
    }

    public bool IsFightCueActive()
    {
        return fightCueEndsAt > NetworkTime.time;
    }
}
