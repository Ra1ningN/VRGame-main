using UnityEngine;

public static class VRPerformanceBootstrap
{
    public const int AndroidTargetFrameRate = 72;
    public const int DesktopTargetFrameRate = 120;
    public const int AndroidMsaaSamples = 4;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void ApplyPlatformBaseline()
    {
        QualitySettings.vSyncCount = 0;

#if UNITY_ANDROID && !UNITY_EDITOR
        Application.targetFrameRate = AndroidTargetFrameRate;
        QualitySettings.antiAliasing = AndroidMsaaSamples;
        QualitySettings.shadows = ShadowQuality.Disable;
        QualitySettings.shadowDistance = 0f;
        Screen.sleepTimeout = SleepTimeout.NeverSleep;
#else
        Application.targetFrameRate = DesktopTargetFrameRate;
#endif

        Application.backgroundLoadingPriority = ThreadPriority.Low;
    }

    public static void ConfigureXrCamera(Camera targetCamera)
    {
        if (targetCamera == null)
            return;

        // Both also renders normally when no XR display is active, while None leaves a headset black.
        targetCamera.stereoTargetEye = StereoTargetEyeMask.Both;
        targetCamera.allowMSAA = true;
    }
}
