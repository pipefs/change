using UnityEngine;
using UnityEngine.UI;
using TMPro;

/// <summary>
/// Optional Canvas overlay for DimensionalBeatChallenge. Uses its existing warning and switch events;
/// does not affect physics, timing, global dimension, or the player's input.
/// </summary>
[DisallowMultipleComponent]
public sealed class BeatChallengePresentation : MonoBehaviour
{
    [Header("References")]
    [SerializeField] private DimensionalBeatChallenge beatChallenge;
    [SerializeField] private CanvasGroup warningGroup;
    [SerializeField] private Image warningImage;
    [SerializeField] private Image countdownFill;
    [SerializeField] private TMP_Text countdownText;

    [Header("Warning")]
    [SerializeField] private Color warningColor = new Color(1f, 0.68f, 0.15f, 1f);
    [SerializeField, Range(0f, 1f)] private float maximumWarningAlpha = 0.65f;
    [SerializeField, Min(0f)] private float blinkFrequency = 7f;
    [SerializeField] private bool useUnscaledTimeForVisuals;

    private float warningClock;
    private bool subscribed;

    private void Awake()
    {
        if (beatChallenge == null) beatChallenge = FindFirstObjectByType<DimensionalBeatChallenge>();
        if (warningImage != null)
        {
            warningImage.color = warningColor;
            warningImage.raycastTarget = false;
        }
        if (countdownFill != null) countdownFill.raycastTarget = false;
        if (warningGroup != null)
        {
            warningGroup.alpha = 0f;
            warningGroup.interactable = false;
            warningGroup.blocksRaycasts = false;
        }
    }

    private void OnEnable()
    {
        if (beatChallenge == null) beatChallenge = FindFirstObjectByType<DimensionalBeatChallenge>();
        if (beatChallenge == null)
        {
            Debug.LogWarning("BeatChallengePresentation: assign a DimensionalBeatChallenge.", this);
            return;
        }
        beatChallenge.WarningStarted += OnWarningStarted;
        beatChallenge.DimensionSwitched += OnDimensionSwitched;
        subscribed = true;
    }

    private void OnDisable()
    {
        if (subscribed && beatChallenge != null)
        {
            beatChallenge.WarningStarted -= OnWarningStarted;
            beatChallenge.DimensionSwitched -= OnDimensionSwitched;
        }
        subscribed = false;
        HideVisuals();
    }

    private void OnWarningStarted()
    {
        warningClock = 0f;
    }

    private void OnDimensionSwitched()
    {
        warningClock = 0f;
        if (warningGroup != null) warningGroup.alpha = 0f;
    }

    private void Update()
    {
        bool running = beatChallenge != null && beatChallenge.IsRunning;
        if (!running)
        {
            HideVisuals();
            return;
        }

        float remaining = Mathf.Max(0f, beatChallenge.TimeUntilNextSwitch);
        if (countdownText != null)
            countdownText.text = remaining.ToString("F1") + " s";

        // A fill Image set to Filled/Radial360 or Filled/Horizontal can show the countdown.
        // No access to private timing fields is necessary: use a configured display window.
        if (countdownFill != null)
            countdownFill.fillAmount = Mathf.Clamp01(remaining / Mathf.Max(0.01f, countdownDisplaySeconds));

        if (warningGroup == null) return;
        if (!beatChallenge.IsWarning)
        {
            warningGroup.alpha = 0f;
            warningClock = 0f;
            return;
        }

        warningClock += useUnscaledTimeForVisuals ? Time.unscaledDeltaTime : Time.deltaTime;
        float pulse = blinkFrequency <= 0f ? 1f :
            0.5f + 0.5f * Mathf.Sin(warningClock * blinkFrequency * Mathf.PI * 2f);
        warningGroup.alpha = maximumWarningAlpha * pulse;
    }

    [Header("Countdown display")]
    [SerializeField, Min(0.01f)] private float countdownDisplaySeconds = 1.5f;

    private void HideVisuals()
    {
        if (warningGroup != null) warningGroup.alpha = 0f;
        if (countdownFill != null) countdownFill.fillAmount = 0f;
        if (countdownText != null) countdownText.text = string.Empty;
        warningClock = 0f;
    }

}
