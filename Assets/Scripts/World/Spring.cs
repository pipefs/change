using PrimeTween;
using UnityEngine;

[RequireComponent(typeof(BoxCollider))]
public sealed class Spring : MonoBehaviour
{
    private enum LaunchMode { Impulse, Teleport }

    [Header("Launch")]
    [SerializeField, Tooltip("Impulse launches from contact. Teleport moves the player to a fixed origin and enables the Spring camera transition.")]
    private LaunchMode launchMode = LaunchMode.Impulse;
    [SerializeField, Min(0f)] private float launchSpeed = 14f;
    [SerializeField, Min(0f)] private float activationCooldown = 0.15f;
    [SerializeField, Range(-2f, 2f), Tooltip("Teleport mode only. Distance in world units from the trigger's top center along the Spring's local up. Ignored in Impulse mode.")]
    private float launchOffset = 0.05f;

    [Header("Sound")]
    [SerializeField] private AudioClip boingSound;
    [SerializeField, Range(0f, 1f)] private float volumeTrim = 1f;

    [Header("Visual")]
    [SerializeField] private Transform visualRoot;
    [SerializeField, Range(0.05f, 1f)] private float compressionY = 0.7f;
    [SerializeField, Min(1f)] private float compressionXZ = 1.1f;
    [SerializeField, Min(1f)] private float reboundY = 1.15f;
    [SerializeField, Range(0.05f, 1f)] private float reboundXZ = 0.95f;
    [SerializeField, Min(0.01f)] private float compressionDuration = 0.09f;
    [SerializeField, Min(0.01f)] private float reboundDuration = 0.11f;
    [SerializeField, Min(0.01f)] private float recoveryDuration = 0.15f;

    private Vector3 originalVisualScale;
    private double nextActivationTime;
    private Sequence tweenAnimation;
    private BoxCollider trigger;
    private bool animateVisual;

    public float LaunchSpeed => launchSpeed;
    internal bool TeleportsPlayer => launchMode == LaunchMode.Teleport;
    internal Vector3 LaunchDirection => transform.up;
    internal Vector3 TeleportFoot => GetTeleportFoot(trigger);
    internal bool CanLaunch => isActiveAndEnabled && trigger != null && trigger.enabled && trigger.isTrigger &&
        launchSpeed > 0f && Time.fixedTimeAsDouble >= nextActivationTime;

    private void Reset()
    {
        GetComponent<BoxCollider>().isTrigger = true;
    }

    private void Awake()
    {
        trigger = GetComponent<BoxCollider>();
        if (trigger != null)
            trigger.isTrigger = true;

        if (visualRoot == null) return;
        // Keep the launch geometry independent of the compression animation.
        if (transform.IsChildOf(visualRoot) ||
            visualRoot.GetComponentInChildren<Collider>(true) != null)
        {
            Debug.LogWarning("Spring Visual Root must only contain visual objects and must not scale the Spring or its trigger.", this);
            return;
        }
        originalVisualScale = visualRoot.localScale;
        animateVisual = true;
    }

    private void OnTriggerEnter(Collider other)
    {
        if (!CanLaunch || other.attachedRigidbody == null ||
            !other.attachedRigidbody.TryGetComponent(out PlayerController player))
            return;

        player.QueueSpringLaunch(this, other);
    }

    internal void ConfirmLaunch()
    {
        nextActivationTime = Time.fixedTimeAsDouble + activationCooldown;
        if (boingSound != null)
            SfxPlayer.PlayAtPoint(boingSound, transform.position, volumeTrim);
        AnimateSpring();
    }

    private void AnimateSpring()
    {
        if (!animateVisual || visualRoot == null)
            return;

        if (tweenAnimation.isAlive)
            tweenAnimation.Stop();

        visualRoot.localScale = originalVisualScale;
        Vector3 compressed = Vector3.Scale(originalVisualScale, new Vector3(compressionXZ, compressionY, compressionXZ));
        Vector3 extended = Vector3.Scale(originalVisualScale, new Vector3(reboundXZ, reboundY, reboundXZ));

        tweenAnimation = Sequence.Create()
            .Chain(Tween.Scale(visualRoot, compressed, compressionDuration, Ease.InQuad))
            .Chain(Tween.Scale(visualRoot, extended, reboundDuration, Ease.OutQuad))
            .Chain(Tween.Scale(visualRoot, originalVisualScale, recoveryDuration, Ease.OutCubic));
    }

    private void OnDisable()
    {
        if (tweenAnimation.isAlive)
            tweenAnimation.Stop();

        if (animateVisual && visualRoot != null)
            visualRoot.localScale = originalVisualScale;
    }

    private Vector3 GetLaunchTop(BoxCollider box)
    {
        Vector3 top = box.center + Vector3.up * (box.size.y * 0.5f);
        return transform.TransformPoint(top);
    }

    private Vector3 GetTeleportFoot(BoxCollider box)
    {
        Vector3 origin = GetLaunchTop(box);
        // Launch Offset is a Teleport-only destination adjustment; Impulse
        // launches must always use the unshifted trigger top.
        return TeleportsPlayer ? origin + LaunchDirection * launchOffset : origin;
    }

    private void OnDrawGizmosSelected()
    {
        if (!TryGetComponent(out BoxCollider box)) return;
        Gizmos.color = Color.green;
        Vector3 origin = TeleportsPlayer ? GetTeleportFoot(box) : transform.TransformPoint(box.center);
        if (TeleportsPlayer) Gizmos.DrawSphere(origin, 0.06f);
        Gizmos.DrawRay(origin, LaunchDirection * 1.5f);
    }
}
