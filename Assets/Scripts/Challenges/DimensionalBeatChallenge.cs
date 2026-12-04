using System;
using UnityEngine;

/// <summary>
/// Alternates the WHOLE world's dimension on a fixed schedule using DimensionManager.Switch().
/// Inherits the crystal/goal/death lifecycle from ChallengeBase and ChallengeController.
/// </summary>
[DisallowMultipleComponent]
public sealed class DimensionalBeatChallenge : ChallengeBase
{
    [Header("References")]
    [SerializeField] private DimensionManager dimensionManager;
    [SerializeField] private DimensionSwitcher dimensionSwitcher;

    [Header("Beat Timing (seconds)")]
    [SerializeField, Min(0.01f)] private float switchInterval = 1.5f;
    [SerializeField, Min(0f)] private float initialDelay = 1.5f;
    [SerializeField, Min(0f)] private float warningTime = 0.35f;

    [Header("On Challenge End")]
    [SerializeField] private bool restoreDimensionOnEnd = true;

    public float TimeUntilNextSwitch { get; private set; }
    public bool IsWarning { get; private set; }
    public event Action WarningStarted;
    public event Action DimensionSwitched;

    private DimensionManager.Dimension startingDimension;
    private bool hadManualLock;

    private void Awake()
    {
        if (dimensionManager == null)
            dimensionManager = FindFirstObjectByType<DimensionManager>();
        if (dimensionSwitcher == null)
            dimensionSwitcher = FindFirstObjectByType<DimensionSwitcher>();
    }

    protected override void OnStarted()
    {
        if (dimensionManager == null || !dimensionManager.isActiveAndEnabled)
        {
            Debug.LogError("DimensionalBeatChallenge requires an active DimensionManager.", this);
            Fail();
            return;
        }

        startingDimension = dimensionManager.CurrentDimension;
        hadManualLock = dimensionSwitcher != null && dimensionSwitcher.ManualSwitchLocked;
        if (dimensionSwitcher != null)
            dimensionSwitcher.SetManualSwitchLocked(true);
        else
            Debug.LogWarning("DimensionalBeatChallenge: DimensionSwitcher not assigned; manual changes are not locked.", this);

        TimeUntilNextSwitch = Mathf.Max(0f, initialDelay);
        IsWarning = false;
        if (TimeUntilNextSwitch <= 0f)
        {
            PerformSwitch();
            TimeUntilNextSwitch = Mathf.Max(0.01f, switchInterval);
            UpdateWarning();
        }
        else
            UpdateWarning();
    }

    private void FixedUpdate()
    {
        if (!IsRunning || dimensionManager == null) return;

        TimeUntilNextSwitch -= Time.fixedDeltaTime;
        if (TimeUntilNextSwitch > 0f)
        {
            UpdateWarning();
            return;
        }

        // Repeat on a fixed beat even if a physics frame runs late.
        // A small cap prevents runaway loops if a very short interval is configured.
        int switches = 0;
        float interval = Mathf.Max(0.01f, switchInterval);
        do
        {
            PerformSwitch();
            TimeUntilNextSwitch += interval;
            switches++;
        }
        while (TimeUntilNextSwitch <= 0f && switches < 32 && IsRunning);

        if (TimeUntilNextSwitch <= 0f)
            TimeUntilNextSwitch = interval;
        UpdateWarning();
    }

    private void PerformSwitch()
    {
        IsWarning = false;
        dimensionManager.Switch();
        DimensionSwitched?.Invoke();
    }

    private void UpdateWarning()
    {
        bool warning = warningTime > 0f && TimeUntilNextSwitch <= warningTime;
        bool enteringWarning = warning && !IsWarning;
        IsWarning = warning;
        if (enteringWarning)
            WarningStarted?.Invoke();
    }

    protected override void OnCompleted() => CleanUp();
    protected override void OnFailed() => CleanUp();
    protected override void OnCancelled() => CleanUp();
    protected override void OnReset() => ResetLocalState();

    private void CleanUp()
    {
        if (dimensionSwitcher != null)
            dimensionSwitcher.SetManualSwitchLocked(hadManualLock);

        if (restoreDimensionOnEnd && dimensionManager != null)
            dimensionManager.SetDimension(startingDimension);

        ResetLocalState();
    }

    private void ResetLocalState()
    {
        TimeUntilNextSwitch = 0f;
        IsWarning = false;
    }

    private void OnDisable()
    {
        // Avoid leaving input locked when a challenge component is disabled unexpectedly.
        if (!IsRunning) return;
        ChallengeController controller = ChallengeController.Instance;
        if (controller != null && controller.ActiveChallenge == this)
            controller.CancelActiveChallenge();
        else
            CleanUp();
    }

}
