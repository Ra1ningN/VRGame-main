using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR;

public static class VRHapticFeedback
{
    static readonly List<InputDevice> Devices = new List<InputDevice>();

    public static void Pulse(XRNode node, float amplitude, float duration)
    {
        Devices.Clear();
        InputDevices.GetDevicesAtXRNode(node, Devices);

        foreach (InputDevice device in Devices)
        {
            if (!device.isValid || !device.TryGetHapticCapabilities(out HapticCapabilities capabilities))
                continue;

            if (!capabilities.supportsImpulse || capabilities.numChannels == 0)
                continue;

            device.SendHapticImpulse(0, Mathf.Clamp01(amplitude), Mathf.Max(0.01f, duration));
        }
    }

    public static void PulseBoth(float amplitude, float duration)
    {
        Pulse(XRNode.LeftHand, amplitude, duration);
        Pulse(XRNode.RightHand, amplitude, duration);
    }
}
