using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Short UI color pulse when DimensionManager accepts a dimension switch.
/// Requires a full-screen UI Image and CanvasGroup. No animator or shaders.
/// Does not pulse on scene initialization or rejected switches.
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(CanvasGroup))]
public sealed class DimensionPulse : MonoBehaviour
{
    [Header("References")]
    [SerializeField] private DimensionManager dimensionManager;
    [SerializeField] private Image pulseImage;
    [SerializeField] private CanvasGroup canvasGroup;

    [Header("Colors")]
    [SerializeField] private Color colorA = new Color(0.34f, 0.88f, 0.79f, 1f);
    [SerializeField] private Color colorB = new Color(0.72f, 0.54f, 0.93f, 1f);

    [Header("Pulse")]
    [SerializeField, Min(0f)] private float duration = 0.15f;
    [SerializeField, Range(0f, 1f)] private float maxOpacity = 0.22f;
    [SerializeField, Min(0f)] private float peakTime = 0.03f;
    [SerializeField] private bool useUnscaledTime;

    private bool playing;
    private float elapsed;
    private float initialOpacity;
    private float opacity;
    private Color initialColor;
    private Color targetColor;

    private void Awake()
    {
        if (canvasGroup == null)
            canvasGroup = GetComponent<CanvasGroup>();
        if (pulseImage == null)
            pulseImage = GetComponentInChildren<Image>(true);
        if (dimensionManager == null)
            dimensionManager = FindFirstObjectByType<DimensionManager>();

        if (pulseImage == null || canvasGroup == null || dimensionManager == null)
        {
            Debug.LogError("DimensionPulse: Assign a DimensionManager, a full-screen Image, and a CanvasGroup.", this);
            enabled = false;
            return;
        }

        pulseImage.raycastTarget = false;
        canvasGroup.interactable = false;
        canvasGroup.blocksRaycasts = false;
        opacity = 0f;
        canvasGroup.alpha = 0f;
    }

    private void OnEnable()
    {
        if (dimensionManager == null)
            return;

        dimensionManager.DimensionChanged += OnDimensionChanged;
    }

    private void OnDisable()
    {
        if (dimensionManager != null)
            dimensionManager.DimensionChanged -= OnDimensionChanged;

        playing = false;
        opacity = 0f;
        if (canvasGroup != null)
            canvasGroup.alpha = 0f;
    }

    private void OnDimensionChanged(DimensionManager.Dimension dimension)
    {
        Color color = dimension == DimensionManager.Dimension.A ? colorA : colorB;
        PlayPulse(color);
    }

    /// <summary>Start/restart a pulse without stacking multiple animations.</summary>
    public void PlayPulse(Color color)
    {
        if (!isActiveAndEnabled || pulseImage == null || canvasGroup == null)
            return;

        // A rapid switch continues from the current opacity and color.
        initialOpacity = opacity;
        initialColor = pulseImage.color;
        targetColor = color;
        elapsed = 0f;
        playing = duration > 0f && maxOpacity > 0f;
        if (!playing)
        {
            opacity = 0f;
            canvasGroup.alpha = 0f;
            return;
        }
    }

    private void Update()
    {
        if (!playing)
            return;

        elapsed += useUnscaledTime ? Time.unscaledDeltaTime : Time.deltaTime;
        float rise = Mathf.Clamp(peakTime, 0f, duration);

        // Color moves to the destination during the rising portion.
        if (rise > 0f && elapsed < rise)
        {
            float t = Mathf.Clamp01(elapsed / rise);
            opacity = Mathf.Lerp(initialOpacity, maxOpacity, t);
            pulseImage.color = Color.Lerp(initialColor, targetColor, t);
        }
        else
        {
            pulseImage.color = targetColor;
            float fadeDuration = duration - rise;
            opacity = fadeDuration > 0f
                ? maxOpacity * (1f - Mathf.Clamp01((elapsed - rise) / fadeDuration))
                : 0f;
        }

        canvasGroup.alpha = opacity;
        if (elapsed >= duration)
        {
            playing = false;
            opacity = 0f;
            canvasGroup.alpha = 0f;
        }
    }

}
