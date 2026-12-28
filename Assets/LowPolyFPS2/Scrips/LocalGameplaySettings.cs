using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit.Locomotion.Movement;
using UnityEngine.XR.Interaction.Toolkit.Locomotion.Turning;

public enum VRTurnMode
{
    Smooth,
    Snap
}

public static class LocalGameplaySettings
{
    const string MasterVolumeKey = "VG.Settings.MasterVolume";
    const string MoveSpeedKey = "VG.Settings.MoveSpeed";
    const string TurnModeKey = "VG.Settings.TurnMode";
    const string SmoothTurnSpeedKey = "VG.Settings.SmoothTurnSpeed";

    const float DefaultMasterVolume = 0.85f;
    const float DefaultMoveSpeed = 5.2f;
    const float DefaultSmoothTurnSpeed = 60f;

    public static float MasterVolume => Mathf.Clamp01(PlayerPrefs.GetFloat(MasterVolumeKey, DefaultMasterVolume));
    public static float MoveSpeed => Mathf.Clamp(PlayerPrefs.GetFloat(MoveSpeedKey, DefaultMoveSpeed), 2.5f, 8f);
    public static VRTurnMode TurnMode => VRTurnMode.Smooth;
    public static float SmoothTurnSpeed => NormalizeChoice(
        PlayerPrefs.GetFloat(SmoothTurnSpeedKey, DefaultSmoothTurnSpeed),
        45f,
        60f,
        90f);

    public static void ChangeMasterVolume(int direction)
    {
        SetMasterVolume(MasterVolume + Mathf.Sign(direction) * 0.1f);
    }

    public static void SetMasterVolume(float value)
    {
        float normalized = Mathf.Round(Mathf.Clamp01(value) * 10f) / 10f;
        PlayerPrefs.SetFloat(MasterVolumeKey, normalized);
        PlayerPrefs.Save();
        AudioListener.volume = normalized;
    }

    public static void ChangeMoveSpeed(int direction)
    {
        float nextValue = MoveSpeed + Mathf.Sign(direction) * 0.5f;
        PlayerPrefs.SetFloat(MoveSpeedKey, Mathf.Clamp(nextValue, 2.5f, 8f));
        PlayerPrefs.Save();
    }

    public static void SetTurnMode(VRTurnMode mode)
    {
        PlayerPrefs.SetInt(TurnModeKey, 0);
        PlayerPrefs.Save();
    }

    public static void ChangeTurnAmount(int direction)
    {
        float next = CycleChoice(SmoothTurnSpeed, direction, 45f, 60f, 90f);
        PlayerPrefs.SetFloat(SmoothTurnSpeedKey, next);

        PlayerPrefs.Save();
    }

    public static void ApplyToPlayer(GameObject playerRoot, bool applyTurnProviderState)
    {
        AudioListener.volume = MasterVolume;
        if (playerRoot == null)
            return;

        foreach (ContinuousMoveProvider provider in playerRoot.GetComponentsInChildren<ContinuousMoveProvider>(true))
            provider.moveSpeed = MoveSpeed;

        foreach (ContinuousTurnProvider smoothProvider in playerRoot.GetComponentsInChildren<ContinuousTurnProvider>(true))
        {
            smoothProvider.turnSpeed = SmoothTurnSpeed;
            if (applyTurnProviderState)
                smoothProvider.enabled = true;
        }

        if (applyTurnProviderState)
        {
            foreach (SnapTurnProvider snapProvider in playerRoot.GetComponentsInChildren<SnapTurnProvider>(true))
                snapProvider.enabled = false;
        }
    }

    static float CycleChoice(float current, int direction, params float[] choices)
    {
        int currentIndex = 0;
        float nearestDistance = float.MaxValue;
        for (int i = 0; i < choices.Length; i++)
        {
            float distance = Mathf.Abs(current - choices[i]);
            if (distance < nearestDistance)
            {
                nearestDistance = distance;
                currentIndex = i;
            }
        }

        int step = direction < 0 ? -1 : 1;
        return choices[(currentIndex + step + choices.Length) % choices.Length];
    }

    static float NormalizeChoice(float value, params float[] choices)
    {
        float result = choices[0];
        float nearestDistance = Mathf.Abs(value - result);
        for (int i = 1; i < choices.Length; i++)
        {
            float distance = Mathf.Abs(value - choices[i]);
            if (distance < nearestDistance)
            {
                nearestDistance = distance;
                result = choices[i];
            }
        }

        return result;
    }
}
