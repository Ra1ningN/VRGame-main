using TMPro;
using UnityEngine;
using UnityEngine.UI;

[DisallowMultipleComponent]
[RequireComponent(typeof(PlayerHealth))]
public class PlayerTeamVisuals : MonoBehaviour
{
    [Header("Team Colors")]
    public Color redTeamColor = new Color(0.82f, 0.08f, 0.055f, 1f);
    public Color blueTeamColor = new Color(0.055f, 0.24f, 0.88f, 1f);

    [Header("Teammate Marker")]
    public bool showTeammateMarker = false;
    public float minTeammateMarkerDistance = 1.5f;
    public float maxTeammateMarkerDistance = 40f;
    public float markerHeightAboveHead = 0.18f;
    public Vector3 fallbackMarkerOffset = new Vector3(0f, 2.05f, 0f);
    public Vector2 markerCanvasSize = new Vector2(360f, 72f);
    public float markerCanvasScale = 0.0016f;
    public float markerScaleReferenceDistance = 5f;
    public float maxMarkerScaleMultiplier = 8f;

    private static readonly int ColorProperty = Shader.PropertyToID("_Color");
    private static readonly int BaseColorProperty = Shader.PropertyToID("_BaseColor");

    private PlayerHealth playerHealth;
    private Renderer bodyRenderer;
    private Renderer headRenderer;
    private PlayerTeam appliedTeam;
    private bool hasAppliedTeam;
    private PlayerHealth localPlayerHealth;
    private Camera viewCamera;
    private Canvas teammateMarkerCanvas;
    private TMP_Text teammateMarkerText;
    private float nextLocalPlayerSearchTime;
    private string lastMarkerLabel;
    private Color lastMarkerColor;

    void Awake()
    {
        playerHealth = GetComponent<PlayerHealth>();
        FindTeamRenderers();
    }

    void OnEnable()
    {
        hasAppliedTeam = false;
        ApplyCurrentTeam();
    }

    void LateUpdate()
    {
        if (playerHealth == null)
            playerHealth = GetComponent<PlayerHealth>();

        if (bodyRenderer == null || headRenderer == null)
            FindTeamRenderers();

        if (!hasAppliedTeam || appliedTeam != playerHealth.team)
            ApplyCurrentTeam();

        UpdateTeammateMarker();
    }

    void OnDisable()
    {
        SetTeammateMarkerVisible(false);
    }

    void OnDestroy()
    {
        if (teammateMarkerCanvas != null)
            Destroy(teammateMarkerCanvas.gameObject);

        teammateMarkerCanvas = null;
        teammateMarkerText = null;
    }

    void FindTeamRenderers()
    {
        foreach (Renderer candidate in GetComponentsInChildren<Renderer>(true))
        {
            if (candidate == null)
                continue;

            if (candidate.gameObject.name == "Body")
                bodyRenderer = candidate;
            else if (candidate.gameObject.name == "Head")
                headRenderer = candidate;
        }
    }

    void ApplyCurrentTeam()
    {
        if (playerHealth == null)
            return;

        Color teamColor = playerHealth.team == PlayerTeam.Red ? redTeamColor : blueTeamColor;
        ApplyColor(bodyRenderer, teamColor);
        ApplyColor(headRenderer, teamColor);
        appliedTeam = playerHealth.team;
        hasAppliedTeam = true;
    }

    static void ApplyColor(Renderer targetRenderer, Color color)
    {
        if (targetRenderer == null)
            return;

        MaterialPropertyBlock properties = new MaterialPropertyBlock();
        targetRenderer.GetPropertyBlock(properties);
        properties.SetColor(ColorProperty, color);
        properties.SetColor(BaseColorProperty, color);
        targetRenderer.SetPropertyBlock(properties);
    }

    void UpdateTeammateMarker()
    {
        if (!showTeammateMarker || playerHealth == null)
        {
            SetTeammateMarkerVisible(false);
            return;
        }

        FindLocalPlayerAndCamera();
        bool isRemoteTeammate = localPlayerHealth != null &&
                                localPlayerHealth != playerHealth &&
                                localPlayerHealth.team == playerHealth.team &&
                                !playerHealth.isDead;
        if (!isRemoteTeammate || viewCamera == null)
        {
            SetTeammateMarkerVisible(false);
            return;
        }

        Vector3 markerPosition = GetMarkerWorldPosition();
        float markerDistanceSquared = (viewCamera.transform.position - markerPosition).sqrMagnitude;
        float minDistance = Mathf.Max(0f, minTeammateMarkerDistance);
        float maxDistance = Mathf.Max(minDistance + 0.1f, maxTeammateMarkerDistance);
        if (markerDistanceSquared < minDistance * minDistance ||
            markerDistanceSquared > maxDistance * maxDistance)
        {
            SetTeammateMarkerVisible(false);
            return;
        }

        EnsureTeammateMarker();
        if (teammateMarkerCanvas == null || teammateMarkerText == null)
            return;

        teammateMarkerCanvas.enabled = true;
        teammateMarkerCanvas.gameObject.SetActive(true);
        teammateMarkerCanvas.worldCamera = viewCamera;
        teammateMarkerCanvas.transform.SetPositionAndRotation(markerPosition, viewCamera.transform.rotation);
        float scaleMultiplier = Mathf.Clamp(
            Mathf.Sqrt(markerDistanceSquared) / Mathf.Max(0.1f, markerScaleReferenceDistance),
            1f,
            Mathf.Max(1f, maxMarkerScaleMultiplier));
        teammateMarkerCanvas.transform.localScale =
            Vector3.one * Mathf.Max(0.0001f, markerCanvasScale) * scaleMultiplier;

        Color teamColor = playerHealth.team == PlayerTeam.Red ? redTeamColor : blueTeamColor;
        string markerLabel = $"{playerHealth.GetDisplayName()}  {Mathf.Max(0, playerHealth.currentHealth)}";
        if (markerLabel == lastMarkerLabel && teamColor == lastMarkerColor)
            return;

        teammateMarkerText.text = markerLabel;
        teammateMarkerText.color = teamColor;
        lastMarkerLabel = markerLabel;
        lastMarkerColor = teamColor;
    }

    void FindLocalPlayerAndCamera()
    {
        if (localPlayerHealth == null || !localPlayerHealth.isLocalPlayer)
        {
            if (Time.unscaledTime < nextLocalPlayerSearchTime)
                return;

            nextLocalPlayerSearchTime = Time.unscaledTime + 0.5f;
            localPlayerHealth = null;
            foreach (PlayerHealth candidate in FindObjectsOfType<PlayerHealth>())
            {
                if (candidate != null && candidate.isLocalPlayer)
                {
                    localPlayerHealth = candidate;
                    break;
                }
            }
        }

        GameObject spectatorObject = GameObject.Find("LocalSpectatorCamera");
        Camera spectatorCamera = spectatorObject != null ? spectatorObject.GetComponent<Camera>() : null;
        if (spectatorCamera != null && spectatorCamera.enabled)
        {
            viewCamera = spectatorCamera;
            return;
        }

        if (viewCamera != null && viewCamera.enabled)
            return;

        viewCamera = null;
        if (localPlayerHealth != null)
        {
            foreach (Camera candidate in localPlayerHealth.GetComponentsInChildren<Camera>(true))
            {
                if (candidate != null && candidate.enabled)
                {
                    viewCamera = candidate;
                    return;
                }
            }
        }

        if (Camera.main != null && Camera.main.enabled)
            viewCamera = Camera.main;
    }

    Vector3 GetMarkerWorldPosition()
    {
        if (headRenderer != null && headRenderer.enabled)
        {
            Bounds bounds = headRenderer.bounds;
            return new Vector3(bounds.center.x, bounds.max.y + markerHeightAboveHead, bounds.center.z);
        }

        VRRigReference rigReference = GetComponent<VRRigReference>();
        if (rigReference != null && rigReference.networkHead != null)
            return rigReference.networkHead.position + transform.up * markerHeightAboveHead;

        return transform.TransformPoint(fallbackMarkerOffset);
    }

    void EnsureTeammateMarker()
    {
        if (teammateMarkerCanvas != null && teammateMarkerText != null)
            return;

        GameObject markerObject = new GameObject(
            $"TeammateMarker_{playerHealth.netId}",
            typeof(RectTransform),
            typeof(Canvas),
            typeof(CanvasScaler));
        teammateMarkerCanvas = markerObject.GetComponent<Canvas>();
        teammateMarkerCanvas.renderMode = RenderMode.WorldSpace;
        teammateMarkerCanvas.overrideSorting = true;
        teammateMarkerCanvas.sortingOrder = 700;

        RectTransform markerRect = markerObject.GetComponent<RectTransform>();
        markerRect.sizeDelta = markerCanvasSize;
        markerRect.localScale = Vector3.one * Mathf.Max(0.0001f, markerCanvasScale);

        GameObject textObject = new GameObject("Label", typeof(RectTransform), typeof(TextMeshProUGUI));
        textObject.transform.SetParent(markerObject.transform, false);
        teammateMarkerText = textObject.GetComponent<TextMeshProUGUI>();
        teammateMarkerText.alignment = TextAlignmentOptions.Center;
        teammateMarkerText.fontStyle = FontStyles.Bold;
        teammateMarkerText.fontSize = 30f;
        teammateMarkerText.enableAutoSizing = true;
        teammateMarkerText.fontSizeMin = 18f;
        teammateMarkerText.fontSizeMax = 30f;
        teammateMarkerText.enableWordWrapping = false;
        teammateMarkerText.raycastTarget = false;
        teammateMarkerText.outlineWidth = 0.16f;
        teammateMarkerText.outlineColor = new Color(0f, 0f, 0f, 0.82f);

        RectTransform textRect = teammateMarkerText.rectTransform;
        textRect.anchorMin = Vector2.zero;
        textRect.anchorMax = Vector2.one;
        textRect.offsetMin = Vector2.zero;
        textRect.offsetMax = Vector2.zero;
    }

    void SetTeammateMarkerVisible(bool visible)
    {
        if (teammateMarkerCanvas == null)
            return;

        teammateMarkerCanvas.enabled = visible;
        teammateMarkerCanvas.gameObject.SetActive(visible);
    }
}
