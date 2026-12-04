using System.Collections.Generic;
using PrimeTween;
using UnityEngine;

/// <summary>
/// Owns all visual animation for the player: locomotion, jump phases,
/// long jump, travel and PrimeTween scale pulses. Physics stays in PlayerController.
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(PlayerController))]
public sealed class PlayerAnimator : MonoBehaviour
{
    [Header("References")]
    [SerializeField] private PlayerController controller;
    [SerializeField] private Animator animator;
    [SerializeField] private Transform pivot;

    [Header("Locomotion Animations")]
    [SerializeField, Min(0f)] private float walkSpeedThreshold = 0.15f;
    [SerializeField, Min(0f)] private float walkOffFallDelay = 0.08f;
    [SerializeField, Min(0f)] private float fallingSpeedThreshold = 0.05f;

    [Header("Footsteps")]
    [SerializeField] private AudioClip[] stepClips;
    [SerializeField, Min(0.1f)] private float stepDistance = 2f;
    [SerializeField, Min(0f)] private float minStepSpeed = 0.5f;
    [SerializeField, Range(0f, 1f)] private float stepVolume = 1f;
    [SerializeField] private bool shuffleSteps = true;

    [Header("Jump and Landing Audio")]
    [SerializeField] private AudioClip jumpClip;
    [SerializeField, Range(0f, 1f)] private float jumpVolume = 1f;
    [SerializeField] private AudioClip landClip;
    [SerializeField, Range(0f, 1f)] private float landVolume = 1f;

    [Header("Jump Scale")]
    [SerializeField] private Vector3 jumpScaleMultiplier = new(0.9f, 1.15f, 0.9f);
    [SerializeField, Min(0.01f)] private float jumpScaleDuration = 0.12f;
    [SerializeField, Min(0.01f)] private float jumpScaleRecoveryDuration = 0.18f;

    [Header("Landing Scale")]
    [SerializeField] private Vector3 landingScaleMultiplier = new(1.15f, 0.8f, 1.15f);
    [SerializeField, Min(0.01f)] private float landingScaleDuration = 0.1f;
    [SerializeField, Min(0.01f)] private float landingScaleRecoveryDuration = 0.16f;

    private static readonly int IdleState = Animator.StringToHash("Base Layer.Idle");
    private static readonly int WalkState = Animator.StringToHash("Base Layer.Walk");
    private static readonly int CrouchState = Animator.StringToHash("Base Layer.Crouch");
    private static readonly int JumpState = Animator.StringToHash("Base Layer.Jump");
    private static readonly int JumpFallingState = Animator.StringToHash("Base Layer.JumpFalling");
    private static readonly int LongJumpState = Animator.StringToHash("Base Layer.LongJump");
    private static readonly int TravelState = Animator.StringToHash("Base Layer.Travel");

    private readonly HashSet<int> warnedMissingStates = new();
    private Rigidbody rb;
    private Vector3 baseScale;
    private Tween scaleTween;
    private int playingState;
    private float timeWithoutGround;
    private float stepTravel;
    private int lastStepIndex = -1;

    private void Awake()
    {
        if (controller == null)
            controller = GetComponent<PlayerController>();
        if (pivot == null || controller == null)
        {
            Debug.LogError("PlayerAnimator requires a PlayerController and a visual Pivot.", this);
            enabled = false;
            return;
        }
        if (animator == null)
            animator = GetComponentInChildren<Animator>(true);
        if (animator != null)
            animator.applyRootMotion = false;
        rb = GetComponent<Rigidbody>();
        baseScale = pivot.localScale;
    }

    private void OnEnable()
    {
        if (controller == null) return;
        controller.PlanetaryMovementStateChanged += UpdateAnimatorState;
        controller.PlanetaryJumpStarted += HandleJump;
        controller.PlanetaryLanded += HandleLanding;
        playingState = 0;
        timeWithoutGround = 0f;
        stepTravel = 0f;
        lastStepIndex = -1;
        UpdateAnimatorState();
    }

    // Velocity and ground contact change every physics step, not just when
    // the controller sends a jump/posture event. Re-evaluate each rendered frame
    // but never restart an animation unless its state actually changes.
    private void LateUpdate()
    {
        if (controller == null) return;

        if (controller.IsTransferring || controller.IsOnPlanetaryGround ||
            controller.IsJumpAnimationActive)
            timeWithoutGround = 0f;
        else
            timeWithoutGround += Time.deltaTime;

        UpdateAnimatorState();
        UpdateFootsteps();
    }

    /// <summary>
    /// Emits one footstep per travelled distance while actually walking, so
    /// cadence follows acceleration and moving platforms instead of a timer.
    /// </summary>
    private void UpdateFootsteps()
    {
        if (controller == null || stepClips == null || stepClips.Length == 0) return;

        bool walking = controller.IsOnPlanetaryGround &&
                       !controller.IsCrouched &&
                       !controller.IsTransferring &&
                       !controller.IsJumpAnimationActive &&
                       controller.GroundRelativeSpeed >= minStepSpeed;
        if (!walking)
        {
            stepTravel = 0f;
            return;
        }

        stepTravel += controller.GroundRelativeSpeed * Time.deltaTime;
        if (stepTravel < stepDistance) return;

        stepTravel -= stepDistance;
        PlayStep();
    }

    private void PlayStep()
    {
        int count = stepClips.Length;
        int index;

        if (!shuffleSteps || count == 1)
        {
            index = lastStepIndex + 1;
            if (index >= count) index = 0;
        }
        else
        {
            index = Random.Range(0, count);
            if (index == lastStepIndex)
                index = (index + 1 + Random.Range(0, count - 1)) % count;
        }

        lastStepIndex = index;
        AudioClip clip = stepClips[index];
        if (clip != null)
            SfxPlayer.PlayAtPoint(clip, controller.transform.position, stepVolume);
    }

    private void UpdateAnimatorState()
    {
        if (controller == null) return;

        bool travelling = controller.IsTransferring;
        if (travelling && playingState != TravelState)
            StopScalePulseAndRestore();

        if (animator == null) return;
        int desired = SelectAnimationState();
        int resolved = ResolveAnimationState(desired);
        if (resolved == 0 || playingState == resolved) return;

        animator.Play(resolved, 0, 0f);
        playingState = resolved;
    }

    private int SelectAnimationState()
    {
        if (controller.IsTransferring) return TravelState;
        if (controller.IsPlanetaryLongJumping) return LongJumpState;

        if (controller.IsJumpAnimationActive)
        {
            float verticalSpeed = rb == null ? 0f :
                Vector3.Dot(rb.linearVelocity, controller.AnimationUpDirection);
            return verticalSpeed < -fallingSpeedThreshold ? JumpFallingState : JumpState;
        }

        if (!controller.IsOnPlanetaryGround && timeWithoutGround >= walkOffFallDelay)
            return JumpFallingState;

        if (controller.IsCrouched) return CrouchState;
        if (controller.IsOnPlanetaryGround &&
            controller.GroundRelativeSpeed > walkSpeedThreshold)
            return WalkState;
        return IdleState;
    }

    private int ResolveAnimationState(int desired)
    {
        if (animator.HasState(0, desired)) return desired;

        if (warnedMissingStates.Add(desired))
        {
            Debug.LogWarning("PlayerAnimator: Animator Base Layer is missing state '" +
                GetStateName(desired) + "'. Using a fallback where available.", this);
        }

        int fallback = desired == JumpFallingState || desired == LongJumpState
            ? JumpState : IdleState;
        return animator.HasState(0, fallback) ? fallback : 0;
    }

    private static string GetStateName(int state)
    {
        if (state == WalkState) return "Walk";
        if (state == CrouchState) return "Crouch";
        if (state == JumpState) return "Jump";
        if (state == JumpFallingState) return "JumpFalling";
        if (state == LongJumpState) return "LongJump";
        if (state == TravelState) return "Travel";
        return "Idle";
    }

    private void HandleJump()
    {
        if (controller != null && controller.IsTransferring) return;
        if (jumpClip != null && controller != null && !controller.IsPlanetarySpringJumping)
            SfxPlayer.PlayAtPoint(jumpClip, controller.transform.position, jumpVolume);
        PlayScalePulse(Vector3.Scale(baseScale, jumpScaleMultiplier),
            jumpScaleDuration, jumpScaleRecoveryDuration);
    }

    private void HandleLanding()
    {
        if (controller != null && controller.IsTransferring) return;
        if (landClip != null && controller != null)
            SfxPlayer.PlayAtPoint(landClip, controller.transform.position, landVolume);
        PlayScalePulse(Vector3.Scale(baseScale, landingScaleMultiplier),
            landingScaleDuration, landingScaleRecoveryDuration);
    }

    private void PlayScalePulse(Vector3 targetScale, float duration, float recoveryDuration)
    {
        if (pivot == null) return;
        if (scaleTween.isAlive) scaleTween.Stop();
        scaleTween = Tween.Scale(pivot, targetScale, duration, Ease.OutCubic)
            .OnComplete(() =>
            {
                if (this == null || !isActiveAndEnabled || pivot == null ||
                    (controller != null && controller.IsTransferring)) return;
                scaleTween = Tween.Scale(pivot, baseScale, recoveryDuration, Ease.OutBack);
            });
    }

    private void StopScalePulseAndRestore()
    {
        if (scaleTween.isAlive) scaleTween.Stop();
        if (pivot != null) pivot.localScale = baseScale;
    }

    private void OnDisable()
    {
        if (controller != null)
        {
            controller.PlanetaryMovementStateChanged -= UpdateAnimatorState;
            controller.PlanetaryJumpStarted -= HandleJump;
            controller.PlanetaryLanded -= HandleLanding;
        }
        StopScalePulseAndRestore();
        playingState = 0;
        timeWithoutGround = 0f;
        stepTravel = 0f;
        lastStepIndex = -1;
    }
}