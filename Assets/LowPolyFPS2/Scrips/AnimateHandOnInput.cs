using UnityEngine;
using UnityEngine.InputSystem;

public class AnimateHandOnInput : MonoBehaviour
{
    public InputActionProperty triggerValue;
    public InputActionProperty gripValue;
    public Animator handAnimator;

    [Header("Fixed Pose")]
    public bool lockToFixedPose;
    [Range(0f, 1f)] public float fixedTriggerValue = 0.35f;
    [Range(0f, 1f)] public float fixedGripValue = 1f;

    void OnEnable()
    {
        ApplyHandPose();
    }

    void Update()
    {
        ApplyHandPose();
    }

    void ApplyHandPose()
    {
        if (handAnimator == null)
            return;

        float trigger = lockToFixedPose
            ? fixedTriggerValue
            : triggerValue.action != null ? triggerValue.action.ReadValue<float>() : 0f;
        float grip = lockToFixedPose
            ? fixedGripValue
            : gripValue.action != null ? gripValue.action.ReadValue<float>() : 0f;

        handAnimator.SetFloat("Trigger", trigger);
        handAnimator.SetFloat("Grip", grip);
    }
}
