using UnityEngine;
using UnityEngine.UI;

[DisallowMultipleComponent]
public class LocalDamageDirectionFeedback : MonoBehaviour
{
    [Header("Presentation")]
    public float visibleDuration = 0.75f;
    public Color damageColor = new Color(1f, 0.04f, 0.02f, 0.82f);
    public Vector3 canvasLocalPosition = new Vector3(0f, 0f, 0.58f);
    public Vector2 canvasSize = new Vector2(1.8f, 1f);
    public float edgeThickness = 0.09f;

    public Vector2 LastDirection { get; private set; }
    public bool IsVisible => remainingTime > 0f;

    Canvas canvas;
    Image topEdge;
    Image bottomEdge;
    Image leftEdge;
    Image rightEdge;
    float topStrength;
    float bottomStrength;
    float leftStrength;
    float rightStrength;
    float remainingTime;

    void Update()
    {
        if (remainingTime <= 0f)
            return;

        remainingTime = Mathf.Max(0f, remainingTime - Time.unscaledDeltaTime);
        float fade = visibleDuration > 0f ? Mathf.Clamp01(remainingTime / visibleDuration) : 0f;
        fade = fade * fade;
        ApplyColors(fade);
    }

    public void ShowDamage(Vector3 attackerPosition, bool hasAttacker, float damageRatio)
    {
        Camera targetCamera = GetTargetCamera();
        if (targetCamera == null)
            return;

        EnsureCanvas(targetCamera);
        float intensity = Mathf.Lerp(0.45f, 1f, Mathf.Clamp01(damageRatio));

        if (!hasAttacker)
        {
            LastDirection = Vector2.zero;
            topStrength = bottomStrength = leftStrength = rightStrength = intensity * 0.55f;
        }
        else
        {
            Vector3 toAttacker = attackerPosition - targetCamera.transform.position;
            Vector3 localDirection = targetCamera.transform.InverseTransformDirection(toAttacker);
            Vector2 planar = new Vector2(localDirection.x, localDirection.z);
            if (planar.sqrMagnitude > 0.0001f)
                planar.Normalize();

            LastDirection = planar;
            topStrength = Mathf.Max(0f, planar.y) * intensity;
            bottomStrength = Mathf.Max(0f, -planar.y) * intensity;
            leftStrength = Mathf.Max(0f, -planar.x) * intensity;
            rightStrength = Mathf.Max(0f, planar.x) * intensity;
        }

        remainingTime = Mathf.Max(0.05f, visibleDuration);
        ApplyColors(1f);
    }

    public void HideImmediate()
    {
        remainingTime = 0f;
        ApplyColors(0f);
    }

    void EnsureCanvas(Camera targetCamera)
    {
        if (canvas != null)
        {
            if (canvas.worldCamera != targetCamera || canvas.transform.parent != targetCamera.transform)
            {
                canvas.transform.SetParent(targetCamera.transform, false);
                canvas.transform.localPosition = canvasLocalPosition;
                canvas.transform.localRotation = Quaternion.identity;
                canvas.worldCamera = targetCamera;
            }

            return;
        }

        GameObject canvasObject = new GameObject("LocalDamageDirection");
        canvasObject.transform.SetParent(targetCamera.transform, false);
        canvasObject.transform.localPosition = canvasLocalPosition;
        canvasObject.transform.localRotation = Quaternion.identity;

        canvas = canvasObject.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace;
        canvas.worldCamera = targetCamera;
        canvas.overrideSorting = true;
        canvas.sortingOrder = 900;

        RectTransform canvasRect = canvas.GetComponent<RectTransform>();
        canvasRect.sizeDelta = canvasSize;
        canvasRect.localScale = Vector3.one;

        topEdge = CreateEdge("DamageFront", canvasRect, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, -edgeThickness), Vector2.zero);
        bottomEdge = CreateEdge("DamageBack", canvasRect, new Vector2(0f, 0f), new Vector2(1f, 0f), Vector2.zero, new Vector2(0f, edgeThickness));
        leftEdge = CreateEdge("DamageLeft", canvasRect, new Vector2(0f, 0f), new Vector2(0f, 1f), Vector2.zero, new Vector2(edgeThickness, 0f));
        rightEdge = CreateEdge("DamageRight", canvasRect, new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-edgeThickness, 0f), Vector2.zero);
        ApplyColors(0f);
    }

    Image CreateEdge(
        string objectName,
        Transform parent,
        Vector2 anchorMin,
        Vector2 anchorMax,
        Vector2 offsetMin,
        Vector2 offsetMax)
    {
        GameObject edgeObject = new GameObject(objectName);
        edgeObject.transform.SetParent(parent, false);
        RectTransform rect = edgeObject.AddComponent<RectTransform>();
        rect.anchorMin = anchorMin;
        rect.anchorMax = anchorMax;
        rect.offsetMin = offsetMin;
        rect.offsetMax = offsetMax;

        Image image = edgeObject.AddComponent<Image>();
        image.raycastTarget = false;
        return image;
    }

    void ApplyColors(float fade)
    {
        SetAlpha(topEdge, topStrength * fade);
        SetAlpha(bottomEdge, bottomStrength * fade);
        SetAlpha(leftEdge, leftStrength * fade);
        SetAlpha(rightEdge, rightStrength * fade);
    }

    void SetAlpha(Image image, float strength)
    {
        if (image == null)
            return;

        Color color = damageColor;
        color.a *= Mathf.Clamp01(strength);
        image.color = color;
    }

    Camera GetTargetCamera()
    {
        Camera[] cameras = GetComponentsInChildren<Camera>(true);
        foreach (Camera playerCamera in cameras)
        {
            if (playerCamera != null && playerCamera.enabled)
                return playerCamera;
        }

        if (cameras.Length > 0)
            return cameras[0];

        return Camera.main;
    }

    void OnDestroy()
    {
        if (canvas != null)
            Destroy(canvas.gameObject);
    }
}
