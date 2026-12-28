using TMPro;
using UnityEngine;
using UnityEngine.UI;

public class ReloadProgressUI : MonoBehaviour
{
    public static ReloadProgressUI Instance { get; private set; }

    [Header("UI Components")]
    public Slider progressSlider;
    public TMP_Text countdownText;
    public GameObject panel;

    private float reloadDuration = 2f;
    private float timer;
    private bool isReloading;

    void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }

        Instance = this;
        SetVisible(false);
    }

    void OnDestroy()
    {
        if (Instance == this)
            Instance = null;
    }

    public void StartReload(float duration)
    {
        reloadDuration = Mathf.Max(0.01f, duration);
        timer = reloadDuration;
        isReloading = true;
        SetVisible(true);
        Refresh();
    }

    void Update()
    {
        if (!isReloading)
            return;

        timer -= Time.deltaTime;
        Refresh();

        if (timer <= 0f)
            CancelReload();
    }

    public void CancelReload()
    {
        isReloading = false;
        SetVisible(false);
    }

    void Refresh()
    {
        float remaining = Mathf.Max(0f, timer);
        float progress = Mathf.Clamp01(remaining / reloadDuration);

        if (progressSlider != null)
            progressSlider.value = progress;

        if (countdownText != null)
            countdownText.text = remaining.ToString("F1");
    }

    void SetVisible(bool visible)
    {
        if (panel != null)
            panel.SetActive(visible);
    }
}
