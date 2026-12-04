using PrimeTween;
using UnityEngine;

/// <summary>Proximity-interactable crystal; does not contain challenge-specific rules.</summary>
[RequireComponent(typeof(Collider))]
[DisallowMultipleComponent]
public sealed class ChallengeCrystal : MonoBehaviour
{
    [Header("Challenge")]
    [SerializeField] private ChallengeBase challenge;
    [SerializeField] private ChallengeController controller;
    [SerializeField] private bool allowReplay;

    [Header("Visual feedback")]
    [SerializeField] private Transform visualRoot;
    [SerializeField, Min(0f)] private float activationDuration = 0.18f;
    [SerializeField, Min(1f)] private float activationScale = 1.25f;

    private Sequence animation;
    private Vector3 originalScale;

    public bool CanInteract
    {
        get
        {
            if (!isActiveAndEnabled || challenge == null || !challenge.isActiveAndEnabled)
                return false;
            ChallengeController c = controller != null ? controller : ChallengeController.Instance;
            if (c == null || !c.isActiveAndEnabled || c.HasActiveChallenge)
                return false;
            return challenge.State == ChallengeBase.ChallengeState.Inactive ||
                (allowReplay && challenge.State != ChallengeBase.ChallengeState.Running);
        }
    }

    private void Awake()
    {
        if (visualRoot == transform)
        {
            Debug.LogError("ChallengeCrystal: VisualRoot must be a child to keep the interaction collider stable.", this);
            visualRoot = null;
        }
        if (visualRoot != null) originalScale = visualRoot.localScale;
        if (controller == null) controller = FindFirstObjectByType<ChallengeController>();
    }

    public bool TryInteract()
    {
        if (!CanInteract) return false;
        ChallengeController c = controller != null ? controller : ChallengeController.Instance;
        if (c == null || !c.TryStartChallenge(challenge, allowReplay)) return false;
        AnimateActivation();
        return true;
    }

    private void AnimateActivation()
    {
        if (visualRoot == null || activationDuration <= 0f) return;
        if (animation.isAlive) animation.Stop();
        visualRoot.localScale = originalScale;
        animation = Sequence.Create()
            .Chain(Tween.Scale(visualRoot, originalScale * activationScale, activationDuration * 0.5f, Ease.OutCubic))
            .Chain(Tween.Scale(visualRoot, originalScale, activationDuration * 0.5f, Ease.OutBack));
    }

    private void OnDisable()
    {
        if (animation.isAlive) animation.Stop();
        if (visualRoot != null) visualRoot.localScale = originalScale;
    }

}