using System.Collections.Generic;
using UnityEngine;

[DisallowMultipleComponent]
[RequireComponent(typeof(PlayerWaitController))]
public sealed class LobbyAvatarPresentation : MonoBehaviour
{
    public GameObject avatarPrefab;
    public Vector3 avatarLocalPosition = Vector3.zero;
    public Vector3 avatarLocalEulerAngles = Vector3.zero;
    public Vector3 avatarLocalScale = Vector3.one * 0.78f;
    public Color redTeamColor = new Color(0.82f, 0.08f, 0.055f, 1f);
    public Color blueTeamColor = new Color(0.055f, 0.24f, 0.88f, 1f);

    static readonly int ColorProperty = Shader.PropertyToID("_Color");
    static readonly int BaseColorProperty = Shader.PropertyToID("_BaseColor");

    readonly List<Renderer> avatarRenderers = new List<Renderer>();
    PlayerWaitController player;
    GameObject avatarInstance;
    Transform legacyBody;
    Transform legacyHead;
    Transform leftHand;
    Transform rightHand;
    PlayerTeam appliedTeam;
    bool hasAppliedTeam;

    void Awake()
    {
        player = GetComponent<PlayerWaitController>();
        legacyBody = transform.Find("Body");
        legacyHead = transform.Find("Camera Offset/MainCamera/Head");
        Transform trackingSpace = transform.Find("Camera Offset");
        leftHand = trackingSpace != null ? trackingSpace.Find("Left Hand") : null;
        rightHand = trackingSpace != null ? trackingSpace.Find("Right Hand") : null;
        if (leftHand == null && legacyBody != null)
            leftHand = legacyBody.Find("Left Hand");
        if (rightHand == null && legacyBody != null)
            rightHand = legacyBody.Find("Right Hand");
        BuildAvatar();
        RefreshVisibility();
    }

    void LateUpdate()
    {
        RefreshVisibility();
        if (avatarInstance != null && avatarInstance.activeSelf &&
            (!hasAppliedTeam || appliedTeam != player.team))
        {
            ApplyTeamColor();
        }
    }

    void BuildAvatar()
    {
        if (avatarPrefab == null)
            return;

        avatarInstance = Instantiate(avatarPrefab, transform);
        avatarInstance.name = "LobbyAvatarModel";
        avatarInstance.transform.localPosition = avatarLocalPosition;
        avatarInstance.transform.localRotation = Quaternion.Euler(avatarLocalEulerAngles);
        avatarInstance.transform.localScale = avatarLocalScale;
        SetLayerRecursively(avatarInstance.transform, gameObject.layer);

        foreach (Collider targetCollider in avatarInstance.GetComponentsInChildren<Collider>(true))
            Destroy(targetCollider);
        foreach (Rigidbody targetRigidbody in avatarInstance.GetComponentsInChildren<Rigidbody>(true))
            Destroy(targetRigidbody);
        avatarRenderers.AddRange(avatarInstance.GetComponentsInChildren<Renderer>(true));
    }

    void RefreshVisibility()
    {
        bool localView = player != null && player.isLocalPlayer;
        bool desktopVisualActive = DesktopLobbyTestController.ShouldUseDesktopPresentation(player);
        bool showAvatar = !localView && !desktopVisualActive;
        if (avatarInstance != null && avatarInstance.activeSelf != showAvatar)
            avatarInstance.SetActive(showAvatar);

        SetRenderersEnabled(legacyHead, false);
        if (legacyBody != null)
        {
            Renderer bodyRenderer = legacyBody.GetComponent<Renderer>();
            if (bodyRenderer != null)
                bodyRenderer.enabled = false;
        }

        SetRenderersEnabled(leftHand, localView && !desktopVisualActive);
        SetRenderersEnabled(rightHand, localView && !desktopVisualActive);
    }

    void ApplyTeamColor()
    {
        Color color = player.team == PlayerTeam.Red ? redTeamColor : blueTeamColor;
        MaterialPropertyBlock properties = new MaterialPropertyBlock();
        properties.SetColor(ColorProperty, color);
        properties.SetColor(BaseColorProperty, color);
        foreach (Renderer avatarRenderer in avatarRenderers)
        {
            if (avatarRenderer != null)
                avatarRenderer.SetPropertyBlock(properties);
        }

        appliedTeam = player.team;
        hasAppliedTeam = true;
    }

    static void SetRenderersEnabled(Transform root, bool enabledState)
    {
        if (root == null)
            return;

        foreach (Renderer targetRenderer in root.GetComponentsInChildren<Renderer>(true))
        {
            if (targetRenderer != null)
                targetRenderer.enabled = enabledState;
        }
    }

    static void SetLayerRecursively(Transform root, int layer)
    {
        root.gameObject.layer = layer;
        for (int i = 0; i < root.childCount; i++)
            SetLayerRecursively(root.GetChild(i), layer);
    }
}
