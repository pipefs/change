using System.Globalization;
using PrimeTween;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Serialization;

public sealed class GameplayUI : MonoBehaviour
{
    [Header("Objective Notification")]
    [SerializeField] private TMP_Text objectiveText;
    [SerializeField] private CanvasGroup objectiveCanvasGroup;
    [SerializeField] private RectTransform objectiveIcon;

    [Header("Objective Transitions")]
    [SerializeField, Min(0f)] private float fadeInDuration = 0.35f;
    [SerializeField, Min(0f)] private float fadeOutDuration = 0.4f;
    [SerializeField, Min(0.01f)] private float objectiveCharactersPerSecond = 55f;

    [Header("Nucleos")]
    [SerializeField] private GameManager gameManager;
    [SerializeField] private NucleoCelebrationNotice celebrationNotice;
    [SerializeField] private TMP_Text nucleosCounterText;
    [SerializeField] private string finalObjectiveText = "Regresa al planeta 1 y encuentra tu nave";
    [SerializeField, Min(0f)] private float finalObjectiveDuration = 4f;

    [Header("Monedas")]
    [SerializeField] private TMP_Text coinsCounterText;
    [SerializeField, Min(1f)] private float coinPunchScale = 1.15f;
    [SerializeField, Min(0.01f)] private float coinPunchDuration = 0.2f;

    [Header("Speedrun")]
    [SerializeField] private TMP_Text speedrunTimerText;
    [FormerlySerializedAs("timerMillisecondsFontSize")]
    [SerializeField, Min(1)] private int timerCentisecondsFontSize = 30;
    [SerializeField] private TMP_Text countdownText;

    [Header("Dimension Indicator")]
    [SerializeField] private CanvasGroup dimensionCanvasGroup;
    [SerializeField] private CanvasGroup switchHintCanvasGroup;
    [SerializeField, Min(0f)] private float dimensionFadeInDuration = 0.4f;

    [Header("Dimension Switch Hint")]
    [SerializeField, Min(0f)] private float hintFadeInDuration = 0.25f;
    [SerializeField, Min(0.05f)] private float hintPulseSpeed = 0.7f;
    [SerializeField, Range(0f, 1f)] private float hintMinimumAlpha = 0.35f;
    [SerializeField, Min(0f)] private float hintFadeOutDuration = 0.4f;

    [Header("Current Dimension (Optional)")]
    [SerializeField] private DimensionManager dimensionManager;
    [SerializeField] private TMP_Text dimensionText;

    private Sequence objectiveSequence;
    private Vector3 objectiveIconScale;
    private Sequence dimensionFadeSequence;
    private Sequence switchHintSequence;
    private Tween switchHintPulseTween;
    private Sequence coinPunchSequence;
    private Tween nucleoCounterPunch;
    private Vector3 nucleoCounterOriginalScale;
    private Sequence countdownSequence;
    private Vector3 countdownOriginalScale;
    private float countdownOriginalAlpha;
    private int lastCoinsCollected;
    private long displayedRunCentiseconds = -1;
    private bool dimensionIndicatorUnlocked;
    private bool switchHintActive;
    private bool finalObjectiveShown;
    private GameManager subscribedGameManager;

    private void Awake()
    {
        if (nucleosCounterText != null)
            nucleoCounterOriginalScale = nucleosCounterText.transform.localScale;

        if (countdownText != null)
        {
            countdownOriginalScale = countdownText.transform.localScale;
            countdownOriginalAlpha = countdownText.alpha;
            HandleCountdownChanged(-1);
        }

        if (objectiveText == null || objectiveCanvasGroup == null)
        {
            Debug.LogError("GameplayUI: assign Objective Text and Objective Canvas Group.", this);
            enabled = false;
            return;
        }

        objectiveCanvasGroup.alpha = 0f;
        objectiveCanvasGroup.interactable = false;
        objectiveCanvasGroup.blocksRaycasts = false;
        if (objectiveIcon != null)
            objectiveIconScale = objectiveIcon.localScale;

        if (dimensionCanvasGroup != null)
        {
            dimensionCanvasGroup.alpha = 0f;
            dimensionCanvasGroup.interactable = false;
            dimensionCanvasGroup.blocksRaycasts = false;
        }

        if (switchHintCanvasGroup != null)
        {
            switchHintCanvasGroup.alpha = 0f;
            switchHintCanvasGroup.interactable = false;
            switchHintCanvasGroup.blocksRaycasts = false;
        }
    }

    private void OnEnable()
    {
        BindGameManager();
        RefreshNucleosCounter();
        RefreshCoinsCounter();
        displayedRunCentiseconds = -1;
        RefreshRunTimer();
        if (dimensionManager != null)
            dimensionManager.DimensionChanged += HandleDimensionChanged;

        RefreshDimensionText();

        // A disabled and re-enabled HUD must not replay the introductory hint.
        if (dimensionIndicatorUnlocked)
        {
            if (dimensionCanvasGroup != null)
                dimensionCanvasGroup.alpha = 1f;
            if (switchHintCanvasGroup != null)
                switchHintCanvasGroup.alpha = 0f;
        }
    }

    private void Start()
    {
        // All scene managers have completed Awake by the time Start runs.
        RefreshDimensionText();
        BindGameManager();
        RefreshNucleosCounter();
        RefreshCoinsCounter();
    }

    private void Update()
    {
        RefreshRunTimer();
        if (!GameManager.GameplayControlsBlocked && switchHintActive &&
            Keyboard.current?.eKey.wasPressedThisFrame == true)
            DismissSwitchHint();
    }

    private void HandleCountdownChanged(int step)
    {
        if (countdownSequence.isAlive) countdownSequence.Stop();
        if (countdownText == null) return;

        Transform target = countdownText.transform;
        target.localScale = countdownOriginalScale;
        if (step < 0)
        {
            countdownText.text = string.Empty;
            countdownText.alpha = 0f;
            return;
        }

        bool go = step == 0;
        float duration = go ? GameManager.CountdownGoDuration : GameManager.CountdownStepDuration;
        float fadeDuration = go ? 0.24f : 0.18f;
        countdownText.text = go ? "YA!!" : step.ToString(CultureInfo.InvariantCulture);
        countdownText.alpha = countdownOriginalAlpha;
        countdownSequence = Sequence.Create(useUnscaledTime: true)
            .Group(Tween.PunchScale(target, countdownOriginalScale * (go ? 0.26f : 0.14f),
                go ? 0.3f : 0.22f, useUnscaledTime: true))
            .Group(Tween.Custom(countdownOriginalAlpha, 0f, fadeDuration, SetCountdownAlpha,
                Ease.InOutSine, startDelay: duration - fadeDuration, useUnscaledTime: true));
    }

    private void SetCountdownAlpha(float alpha)
    {
        if (countdownText != null) countdownText.alpha = alpha;
    }

    private void RefreshRunTimer()
    {
        if (speedrunTimerText == null) return;

        long centiseconds = gameManager != null ? gameManager.RunElapsedCentiseconds : 0L;
        if (centiseconds == displayedRunCentiseconds) return;
        displayedRunCentiseconds = centiseconds;
        speedrunTimerText.text = string.Format(CultureInfo.InvariantCulture,
            "{0:00}:{1:00}.<size={3}>{2:00}</size>",
            centiseconds / 6000, centiseconds / 100 % 60, centiseconds % 100, timerCentisecondsFontSize);
    }

    /// <summary>
    /// Replaces the current notification. Visible duration starts when the message is fully revealed.
    /// </summary>
    public void ShowObjective(string message, float visibleDuration)
    {
        if (!isActiveAndEnabled || objectiveText == null || objectiveCanvasGroup == null ||
            GameManager.IsCelebratingNucleo)
            return;

        ResetObjectiveAnimation();
        objectiveText.text = message ?? string.Empty;
        objectiveText.ForceMeshUpdate();
        int characterCount = objectiveText.textInfo.characterCount;
        objectiveText.maxVisibleCharacters = 0;

        float hold = Mathf.Max(0f, visibleDuration);
        float fadeIn = Mathf.Max(0f, fadeInDuration);
        float fadeOut = Mathf.Max(0f, fadeOutDuration);
        float reveal = characterCount > 0 ? characterCount / objectiveCharactersPerSecond : 0f;

        objectiveCanvasGroup.alpha = fadeIn <= 0f ? 1f : 0f;
        if (fadeIn <= 0f && reveal <= 0f && hold <= 0f && fadeOut <= 0f)
        {
            objectiveCanvasGroup.alpha = 0f;
            return;
        }

        objectiveSequence = Sequence.Create();

        if (fadeIn > 0f)
            objectiveSequence.Group(Tween.Alpha(objectiveCanvasGroup, 1f, fadeIn, Ease.InOutSine));
        if (reveal > 0f)
            objectiveSequence.Group(Tween.Custom(objectiveText, 0f, characterCount, reveal,
                (target, value) => target.maxVisibleCharacters = Mathf.FloorToInt(value), Ease.Linear));
        if (objectiveIcon != null)
            objectiveSequence.Group(Tween.PunchScale(objectiveIcon, objectiveIconScale * 0.21f, 0.45f));

        if (hold > 0f)
            objectiveSequence.ChainDelay(hold);

        if (fadeOut > 0f)
            objectiveSequence.Chain(Tween.Alpha(objectiveCanvasGroup, 0f, fadeOut, Ease.InOutSine));
        else
            objectiveSequence.ChainCallback(() => objectiveCanvasGroup.alpha = 0f);
    }

    private void ResetObjectiveAnimation()
    {
        if (objectiveSequence.isAlive)
            objectiveSequence.Stop();
        if (objectiveIcon != null)
            objectiveIcon.localScale = objectiveIconScale;
        if (objectiveText != null)
            objectiveText.maxVisibleCharacters = int.MaxValue;
    }

    /// <summary>
    /// Reveals the dimension indicator once and pulses the hint until E is pressed.
    /// Further calls are intentionally ignored for this GameplayUI lifetime.
    /// </summary>
    public void UnlockDimensionIndicator()
    {
        if (!isActiveAndEnabled || dimensionIndicatorUnlocked)
            return;

        if (dimensionCanvasGroup == null || switchHintCanvasGroup == null)
        {
            Debug.LogWarning("GameplayUI: assign Dimension Canvas Group and Switch Hint Canvas Group.", this);
            return;
        }

        if (dimensionCanvasGroup == switchHintCanvasGroup)
        {
            Debug.LogWarning("GameplayUI: dimension indicator and switch hint must use different CanvasGroups.", this);
            return;
        }

        dimensionIndicatorUnlocked = true;
        switchHintActive = true;
        RefreshDimensionText();

        float indicatorFade = Mathf.Max(0f, dimensionFadeInDuration);
        if (indicatorFade > 0f)
            dimensionFadeSequence = Sequence.Create()
                .Chain(Tween.Alpha(dimensionCanvasGroup, 1f, indicatorFade, Ease.InOutSine));
        else
            dimensionCanvasGroup.alpha = 1f;

        float hintFadeIn = Mathf.Max(0f, hintFadeInDuration);

        if (hintFadeIn <= 0f)
        {
            switchHintCanvasGroup.alpha = 1f;
            StartHintPulse();
        }
        else
        {
            switchHintSequence = Sequence.Create()
                .Chain(Tween.Alpha(switchHintCanvasGroup, 1f, hintFadeIn, Ease.InOutSine))
                .ChainCallback(StartHintPulse);
        }
    }

    private void StartHintPulse()
    {
        if (!switchHintActive)
            return;

        switchHintPulseTween = CreateHintPulse(hintPulseSpeed, hintMinimumAlpha, SetSwitchHintAlpha);
    }

    private void DismissSwitchHint()
    {
        switchHintActive = false;

        if (switchHintSequence.isAlive)
            switchHintSequence.Stop();
        if (switchHintPulseTween.isAlive)
            switchHintPulseTween.Stop();

        float hintFadeOut = Mathf.Max(0f, hintFadeOutDuration);
        if (hintFadeOut > 0f)
            switchHintSequence = Sequence.Create()
                .Chain(Tween.Alpha(switchHintCanvasGroup, 0f, hintFadeOut, Ease.InOutSine));
        else
            switchHintCanvasGroup.alpha = 0f;
    }

    private void SetSwitchHintAlpha(float alpha)
    {
        if (switchHintCanvasGroup != null) switchHintCanvasGroup.alpha = alpha;
    }

    internal static Tween CreateHintPulse(float duration, float minimumAlpha, System.Action<float> setAlpha,
        bool useUnscaledTime = false)
    {
        float cycleDuration = Mathf.Max(0.05f, duration);
        float minAlpha = Mathf.Clamp01(minimumAlpha);
        return Tween.Custom(0f, 2f * Mathf.PI, cycleDuration,
            phase => setAlpha(Mathf.Lerp(minAlpha, 1f, 0.5f * (1f + Mathf.Cos(phase)))),
            Ease.Linear, cycles: -1, useUnscaledTime: useUnscaledTime);
    }

    private void BindGameManager()
    {
        if (gameManager == null)
            gameManager = GameManager.Instance;
        if (gameManager == null)
            gameManager = FindFirstObjectByType<GameManager>();

        if (subscribedGameManager == gameManager)
            return;

        if (subscribedGameManager != null)
        {
            subscribedGameManager.NucleosChanged -= HandleNucleosChanged;
            subscribedGameManager.NucleoCelebrationStarted -= HandleNucleoCelebrationStarted;
            subscribedGameManager.NucleoCelebrationEnded -= HandleNucleoCelebrationEnded;
            subscribedGameManager.CoinsChanged -= HandleCoinsChanged;
            subscribedGameManager.CountdownChanged -= HandleCountdownChanged;
        }

        subscribedGameManager = gameManager;
        if (subscribedGameManager != null)
        {
            subscribedGameManager.NucleosChanged += HandleNucleosChanged;
            subscribedGameManager.NucleoCelebrationStarted += HandleNucleoCelebrationStarted;
            subscribedGameManager.NucleoCelebrationEnded += HandleNucleoCelebrationEnded;
            subscribedGameManager.CoinsChanged += HandleCoinsChanged;
            subscribedGameManager.CountdownChanged += HandleCountdownChanged;
        }
        HandleCountdownChanged(subscribedGameManager != null ? subscribedGameManager.CountdownStep : -1);
    }

    private void RefreshNucleosCounter()
    {
        if (gameManager != null)
            UpdateNucleosCounter(gameManager.CollectedNucleos);
    }

    private void UpdateNucleosCounter(int collected)
    {
        if (nucleosCounterText != null)
            nucleosCounterText.text = collected.ToString();
    }

    private void HandleNucleosChanged(int collected, int total)
    {
        if (GameManager.IsCelebratingNucleo) return;
        UpdateNucleosCounter(collected);

        if (collected >= total)
            ShowFinalObjective();
    }

    private void HandleNucleoCelebrationStarted(Nucleo nucleo)
    {
        ResetObjectiveAnimation();
        objectiveCanvasGroup.alpha = 0f;
        if (celebrationNotice != null)
            celebrationNotice.Show(nucleo.AccentColor,
                nucleosCounterText != null ? nucleosCounterText.rectTransform : null, AnimateNucleoCounter);
        else
            RefreshNucleosCounter();
    }

    private void HandleNucleoCelebrationEnded(Nucleo next)
    {
        RefreshNucleosCounter();
        if (celebrationNotice != null)
            celebrationNotice.Hide();
        if (gameManager.AllNucleosCollected)
            ShowFinalObjective();
        else
            ShowObjective(next != null ? $"Busca el siguiente núcleo: {next.ObjectiveName}" :
                "Busca el siguiente núcleo", finalObjectiveDuration);
    }

    private void AnimateNucleoCounter()
    {
        RefreshNucleosCounter();
        if (nucleosCounterText == null) return;

        ResetNucleoCounterScale();
        nucleoCounterPunch = Tween.PunchScale(nucleosCounterText.transform, nucleoCounterOriginalScale * 0.3f,
            0.35f, useUnscaledTime: true);
    }

    private void ResetNucleoCounterScale()
    {
        if (nucleoCounterPunch.isAlive) nucleoCounterPunch.Stop();
        if (nucleosCounterText != null) nucleosCounterText.transform.localScale = nucleoCounterOriginalScale;
    }

    private void ShowFinalObjective()
    {
        if (!finalObjectiveShown)
        {
            finalObjectiveShown = true;
            ShowObjective(finalObjectiveText, finalObjectiveDuration);
        }
    }

    private void RefreshCoinsCounter()
    {
        if (gameManager != null)
            UpdateCoinsCounter(gameManager.CollectedCoins);
    }

    private void UpdateCoinsCounter(int collected)
    {
        lastCoinsCollected = collected;
        if (coinsCounterText != null)
            coinsCounterText.text = collected.ToString("D3");
    }

    private void HandleCoinsChanged(int collected, int _)
    {
        // Scene coins also report their presence to grow the total, so only a
        // real pickup (collected count went up) deserves the punch animation.
        bool pickedUp = collected > lastCoinsCollected;
        UpdateCoinsCounter(collected);
        if (pickedUp)
            AnimateCoinCounter();
    }

    /// <summary>Quick scale punch so a coin pickup is visible without extra UI.</summary>
    private void AnimateCoinCounter()
    {
        if (coinsCounterText == null)
            return;

        Transform target = coinsCounterText.transform;
        if (coinPunchSequence.isAlive)
            coinPunchSequence.Stop();

        target.localScale = Vector3.one;
        if (coinPunchDuration <= 0f || Mathf.Approximately(coinPunchScale, 1f))
            return;

        float half = coinPunchDuration * 0.5f;
        coinPunchSequence = Sequence.Create()
            .Chain(Tween.Scale(target, Vector3.one * coinPunchScale, half, Ease.OutQuad))
            .Chain(Tween.Scale(target, Vector3.one, half, Ease.InQuad));
    }

    private void HandleDimensionChanged(DimensionManager.Dimension dimension)
    {
        if (dimensionText != null)
            dimensionText.text = dimension == DimensionManager.Dimension.A ? "A" : "B";
    }

    private void RefreshDimensionText()
    {
        if (dimensionManager != null)
            HandleDimensionChanged(dimensionManager.CurrentDimension);
    }

    private void OnDisable()
    {
        switchHintActive = false;
        if (subscribedGameManager != null)
        {
            subscribedGameManager.NucleosChanged -= HandleNucleosChanged;
            subscribedGameManager.NucleoCelebrationStarted -= HandleNucleoCelebrationStarted;
            subscribedGameManager.NucleoCelebrationEnded -= HandleNucleoCelebrationEnded;
            subscribedGameManager.CoinsChanged -= HandleCoinsChanged;
            subscribedGameManager.CountdownChanged -= HandleCountdownChanged;
        }
        subscribedGameManager = null;
        HandleCountdownChanged(-1);
        if (dimensionManager != null)
            dimensionManager.DimensionChanged -= HandleDimensionChanged;

        ResetObjectiveAnimation();
        ResetNucleoCounterScale();
        if (celebrationNotice != null)
            celebrationNotice.Hide();
        if (dimensionFadeSequence.isAlive)
            dimensionFadeSequence.Stop();
        if (switchHintSequence.isAlive)
            switchHintSequence.Stop();
        if (switchHintPulseTween.isAlive)
            switchHintPulseTween.Stop();
        if (coinPunchSequence.isAlive)
            coinPunchSequence.Stop();
        if (coinsCounterText != null)
            coinsCounterText.transform.localScale = Vector3.one;

        if (objectiveCanvasGroup != null)
            objectiveCanvasGroup.alpha = 0f;
        if (dimensionCanvasGroup != null)
            dimensionCanvasGroup.alpha = dimensionIndicatorUnlocked ? 1f : 0f;
        if (switchHintCanvasGroup != null)
            switchHintCanvasGroup.alpha = 0f;
    }
}
