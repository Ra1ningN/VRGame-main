using System.Collections;
using System.Linq;
using Mirror;
using UnityEngine;

[DisallowMultipleComponent]
public class ServerBotManager : MonoBehaviour
{
    GameNetworkManager owner;
    Coroutine reconcileRoutine;
    bool botFillActive;
    int redBotSequence;
    int blueBotSequence;

    public void Begin(GameNetworkManager networkManager)
    {
        owner = networkManager;
        botFillActive = owner != null && owner.HasConfiguredBots;

        if (reconcileRoutine != null)
            StopCoroutine(reconcileRoutine);

        if (botFillActive)
            reconcileRoutine = StartCoroutine(ReconcileRoutine());
    }

    public void StopBotFill(bool destroyBots)
    {
        botFillActive = false;
        if (reconcileRoutine != null)
        {
            StopCoroutine(reconcileRoutine);
            reconcileRoutine = null;
        }

        if (!destroyBots || !NetworkServer.active)
            return;

        foreach (ServerCombatBot bot in FindObjectsOfType<ServerCombatBot>().ToArray())
        {
            if (bot != null)
                NetworkServer.Destroy(bot.gameObject);
        }

        StartCoroutine(NotifyRosterChangedNextFrame());
    }

    IEnumerator ReconcileRoutine()
    {
        yield return new WaitForSeconds(Mathf.Max(0f, owner.botFillDelay));

        while (botFillActive && NetworkServer.active)
        {
            if (TeamDeathmatchManager.Instance != null)
                ReconcileTeam(PlayerTeam.Red);
            if (TeamDeathmatchManager.Instance != null)
                ReconcileTeam(PlayerTeam.Blue);

            yield return new WaitForSeconds(Mathf.Max(0.25f, owner.botReconcileInterval));
        }

        reconcileRoutine = null;
    }

    void ReconcileTeam(PlayerTeam team)
    {
        ServerCombatBot[] teamBots = FindObjectsOfType<ServerCombatBot>()
            .Where(bot => bot != null && bot.Health != null && bot.Health.team == team)
            .ToArray();
        int targetSize = Mathf.Max(0, owner.GetBotCount(team));
        int totalBots = FindObjectsOfType<ServerCombatBot>().Length;

        if (teamBots.Length < targetSize && totalBots < Mathf.Max(0, owner.maxBots))
        {
            SpawnBot(team);
            return;
        }

        if (teamBots.Length <= targetSize)
            return;

        ServerCombatBot removableBot = teamBots
            .OrderByDescending(bot => bot.Health == null || bot.Health.isDead)
            .FirstOrDefault();
        if (removableBot != null)
        {
            NetworkServer.Destroy(removableBot.gameObject);
            StartCoroutine(NotifyRosterChangedNextFrame());
        }
    }

    void SpawnBot(PlayerTeam team)
    {
        if (owner == null || owner.gamePlayerPrefab == null || !NetworkServer.active)
            return;

        GameObject botObject = Instantiate(owner.gamePlayerPrefab);
        PlayerHealth health = botObject.GetComponent<PlayerHealth>();
        if (health == null)
        {
            Destroy(botObject);
            return;
        }

        int sequence = team == PlayerTeam.Red ? ++redBotSequence : ++blueBotSequence;
        string botName = team == PlayerTeam.Red ? $"BOT R{sequence}" : $"BOT B{sequence}";
        botObject.name = botName;
        health.autoAssignTeam = false;
        health.team = team;
        health.displayName = botName;
        int loadoutIndex = (sequence - 1 + (team == PlayerTeam.Blue ? 1 : 0)) % 3;
        health.loadout = (WeaponLoadout)loadoutIndex;

        bool hasSpawnPose = TeamSpawnPoint.TryGetSafeSpawnPose(
            team,
            health,
            out Vector3 spawnPosition,
            out Quaternion spawnRotation);
        if (hasSpawnPose)
        {
            botObject.transform.SetPositionAndRotation(spawnPosition, spawnRotation);
            health.ServerUseCurrentTransformAsInitialSpawn();
        }

        foreach (NetworkTransformBase networkTransform in botObject.GetComponents<NetworkTransformBase>())
        {
            networkTransform.syncDirection = SyncDirection.ServerToClient;
            networkTransform.target = botObject.transform;
        }

        ServerCombatBot bot = botObject.AddComponent<ServerCombatBot>();
        bot.ConfigureDifficulty(owner.botDifficulty);
        NetworkServer.Spawn(botObject);
        NotifyRosterChanged();
        Debug.Log($"ServerBotManager spawned {botName} for {team} team ({owner.botDifficulty}).");
    }

    void NotifyRosterChanged()
    {
        if (TeamDeathmatchManager.Instance != null)
            TeamDeathmatchManager.Instance.NotifyPlayerRosterChanged();
    }

    IEnumerator NotifyRosterChangedNextFrame()
    {
        yield return null;
        if (NetworkServer.active)
            NotifyRosterChanged();
    }
}
