using UnityEngine;
using UnityEngine.UI;

/// <summary>Optional UI feedback for the shared challenge lifecycle. Never changes challenge state.</summary>
[DisallowMultipleComponent]
public sealed class ChallengeStatusPresentation : MonoBehaviour
{
    [SerializeField] private ChallengeController controller;
    [SerializeField] private Text statusText;
    [SerializeField] private CanvasGroup statusGroup;

    [Header("Messages")]
    [SerializeField] private string startedMessage = "Desafío iniciado";
    [SerializeField] private string completedMessage = "Desafío completado";
    [SerializeField] private string failedMessage = "Desafío fallido";
    [SerializeField] private string cancelledMessage = "Desafío cancelado";
    [SerializeField, Min(0f)] private float messageDuration = 1.7f;
    [SerializeField, Min(0f)] private float fadeDuration = 0.35f;
    [SerializeField] private bool useUnscaledTime;

    private float remaining;
    private bool subscribed;

    private void Awake()
    {
        if (controller == null) controller = FindFirstObjectByType<ChallengeController>();
        if (statusGroup != null)
        {
            statusGroup.alpha = 0f;
            statusGroup.interactable = false;
            statusGroup.blocksRaycasts = false;
        }
        if (statusText != null)
        {
            statusText.raycastTarget = false;
            statusText.text = string.Empty;
        }
    }

    private void OnEnable()
    {
        if (controller == null) controller = ChallengeController.Instance;
        if (controller == null)
        {
            Debug.LogWarning("ChallengeStatusPresentation: assign ChallengeController.", this);
            return;
        }
        controller.ChallengeStarted += OnStarted;
        controller.ChallengeCompleted += OnCompleted;
        controller.ChallengeFailed += OnFailed;
        controller.ChallengeCancelled += OnCancelled;
        subscribed = true;
    }

    private void OnDisable()
    {
        if (subscribed && controller != null)
        {
            controller.ChallengeStarted -= OnStarted;
            controller.ChallengeCompleted -= OnCompleted;
            controller.ChallengeFailed -= OnFailed;
            controller.ChallengeCancelled -= OnCancelled;
        }
        subscribed = false;
        remaining = 0f;
        if (statusGroup != null) statusGroup.alpha = 0f;
        if (statusText != null) statusText.text = string.Empty;
    }

    private void OnStarted(ChallengeBase challenge) => Show(startedMessage);
    private void OnCompleted(ChallengeBase challenge) => Show(completedMessage);
    private void OnFailed(ChallengeBase challenge) => Show(failedMessage);
    private void OnCancelled(ChallengeBase challenge) => Show(cancelledMessage);

    private void Show(string message)
    {
        if (statusText != null) statusText.text = message;
        remaining = messageDuration;
        if (statusGroup != null) statusGroup.alpha = messageDuration > 0f ? 1f : 0f;
    }

    private void Update()
    {
        if (remaining <= 0f) return;
        remaining = Mathf.Max(0f, remaining - (useUnscaledTime ? Time.unscaledDeltaTime : Time.deltaTime));
        if (statusGroup != null)
            statusGroup.alpha = fadeDuration > 0f ? Mathf.Clamp01(remaining / fadeDuration) : (remaining > 0f ? 1f : 0f);
        if (remaining <= 0f && statusText != null) statusText.text = string.Empty;
    }
}
