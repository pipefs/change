using System;
using UnityEngine;

/// <summary>Single active challenge per scene, with GameManager-driven cancellation.</summary>
[DisallowMultipleComponent]
public sealed class ChallengeController : MonoBehaviour
{
    public static ChallengeController Instance { get; private set; }

    [SerializeField] private GameManager gameManager;

    public ChallengeBase ActiveChallenge { get; private set; }
    public bool HasActiveChallenge => ActiveChallenge != null;

    public event Action<ChallengeBase> ChallengeStarted;
    public event Action<ChallengeBase> ChallengeCompleted;
    public event Action<ChallengeBase> ChallengeFailed;
    public event Action<ChallengeBase> ChallengeCancelled;

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Debug.LogError("Only one ChallengeController may be active at a time.", this);
            enabled = false;
            return;
        }
        Instance = this;
        if (gameManager == null) gameManager = FindFirstObjectByType<GameManager>();
    }

    private void OnEnable()
    {
        if (Instance != this) return;
        if (gameManager == null) gameManager = GameManager.Instance;
        if (gameManager != null)
        {
            gameManager.PlayerDied += CancelActiveChallenge;
            gameManager.BeforeRespawn += CancelActiveChallenge;
        }
        else
            Debug.LogWarning("ChallengeController: GameManager not found. Death cancellation cannot be subscribed.", this);
    }

    private void Start()
    {
        // GameManager may not have been initialized yet during OnEnable.
        if (gameManager == null && GameManager.Instance != null)
        {
            gameManager = GameManager.Instance;
            gameManager.PlayerDied += CancelActiveChallenge;
            gameManager.BeforeRespawn += CancelActiveChallenge;
        }
    }

    private void OnDisable()
    {
        if (gameManager != null)
        {
            gameManager.PlayerDied -= CancelActiveChallenge;
            gameManager.BeforeRespawn -= CancelActiveChallenge;
        }
        CancelActiveChallenge();
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

    public bool TryStartChallenge(ChallengeBase challenge, bool allowReplay = false)
    {
        if (!isActiveAndEnabled || challenge == null || HasActiveChallenge ||
            gameManager == null || gameManager.State != GameManager.GameState.Playing)
            return false;

        if (challenge.State != ChallengeBase.ChallengeState.Inactive)
        {
            if (!allowReplay || !challenge.ResetForReplay()) return false;
        }

        ActiveChallenge = challenge;
        if (!challenge.Begin())
        {
            ActiveChallenge = null;
            return false;
        }
        ChallengeStarted?.Invoke(challenge);
        return true;
    }

    public bool CompleteChallenge(ChallengeBase challenge)
    {
        if (challenge == null || ActiveChallenge != challenge || !challenge.IsRunning) return false;
        challenge.FinishSuccessfully();
        ActiveChallenge = null;
        ChallengeCompleted?.Invoke(challenge);
        return true;
    }

    public bool FailChallenge(ChallengeBase challenge)
    {
        if (challenge == null || ActiveChallenge != challenge || !challenge.IsRunning) return false;
        challenge.FinishWithFailure();
        ActiveChallenge = null;
        ChallengeFailed?.Invoke(challenge);
        return true;
    }

    public void CancelActiveChallenge()
    {
        ChallengeBase challenge = ActiveChallenge;
        if (challenge == null) return;
        ActiveChallenge = null;
        challenge.Cancel();
        ChallengeCancelled?.Invoke(challenge);
    }
}
