using UnityEngine;

/// <summary>
/// A reusable platform intended to live under Shared. Requires a transparent fade
/// material (URP Lit / Surface Type Transparent, for example). No mesh edits.
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(Rigidbody))]
public sealed class TemporaryPlatform : MonoBehaviour
{
    public enum PlatformState { Idle, Warning, Disappearing, Inactive }

    [Header("References")]
    [SerializeField] private Collider solidCollider;
    [SerializeField] private Transform visualRoot;
    [SerializeField] private Renderer visualRenderer;
    [SerializeField] private Material transparentFadeMaterial;
    [SerializeField] private PlayerController player;

    [Header("Timing")]
    [SerializeField, Min(0f)] private float warningDuration = 0.75f;
    [SerializeField, Min(0f)] private float fadeOutDuration = 0.4f;
    [SerializeField, Min(0f)] private float inactiveDuration = 2f;

    [Header("Warning Shake (visual only)")]
    [SerializeField, Min(0f)] private float shakeIntensity = 0.025f;
    [SerializeField, Min(0f)] private float shakeFrequency = 25f;

    [Header("Respawn")]
    [SerializeField] private bool checkPlayerOverlap = true;
    [SerializeField, Min(0f)] private float reappearRetryInterval = 0.1f;

    public PlatformState State { get; private set; } = PlatformState.Idle;

    private Rigidbody platformBody;
    private Collider playerCollider;
    private Vector3 visualInitialLocalPosition;
    private Renderer cachedRenderer;
    private Material[] originalMaterials;
    private Material[] fadeMaterials;
    private MaterialPropertyBlock propertyBlock;
    private int fadeColorId;
    private Color fadeColor;
    private float elapsed;
    private float nextOverlapCheck;
    private bool fadeMaterialApplied;
    private bool initialized;

    private void Awake()
    {
        platformBody = GetComponent<Rigidbody>();
        platformBody.isKinematic = true;
        platformBody.useGravity = false;

        if (solidCollider == null) solidCollider = GetComponentInChildren<Collider>();
        if (visualRoot == null)
        {
            Debug.LogError("TemporaryPlatform: Assign Visual Root (a child that contains only render geometry).", this);
            enabled = false;
            return;
        }
        if (solidCollider == null || solidCollider.isTrigger)
        {
            Debug.LogError("TemporaryPlatform: Assign a non-trigger solid Collider.", this);
            enabled = false;
            return;
        }
        if (!visualRoot.IsChildOf(transform) || visualRoot == transform || solidCollider.transform.IsChildOf(visualRoot))
        {
            Debug.LogError("TemporaryPlatform: Visual Root must be separate from the solid Collider.", this);
            enabled = false;
            return;
        }

        cachedRenderer = visualRenderer != null ? visualRenderer : visualRoot.GetComponentInChildren<Renderer>(true);
        if (cachedRenderer == null)
        {
            Debug.LogError("TemporaryPlatform: Visual Root has no Renderer.", this);
            enabled = false;
            return;
        }
        if (!cachedRenderer.transform.IsChildOf(visualRoot))
        {
            Debug.LogError("TemporaryPlatform: Visual Renderer must be inside Visual Root.", this);
            enabled = false;
            return;
        }

        if (transparentFadeMaterial == null)
        {
            Debug.LogError("TemporaryPlatform: Assign a transparent fade material (URP Lit/Transparent).", this);
            enabled = false;
            return;
        }

        fadeColorId = transparentFadeMaterial.HasProperty("_BaseColor")
            ? Shader.PropertyToID("_BaseColor") : Shader.PropertyToID("_Color");
        if (!transparentFadeMaterial.HasProperty(fadeColorId))
        {
            Debug.LogError("TemporaryPlatform: Fade material needs _BaseColor or _Color alpha property.", this);
            enabled = false;
            return;
        }
        fadeColor = transparentFadeMaterial.GetColor(fadeColorId);
        if (transparentFadeMaterial.renderQueue < (int)UnityEngine.Rendering.RenderQueue.Transparent)
            Debug.LogWarning("TemporaryPlatform: Fade material appears opaque. Use Surface Type Transparent.", this);

        visualInitialLocalPosition = visualRoot.localPosition;
        originalMaterials = cachedRenderer.sharedMaterials;
        fadeMaterials = new Material[originalMaterials.Length];
        for (int i = 0; i < fadeMaterials.Length; i++)
            fadeMaterials[i] = transparentFadeMaterial;
        propertyBlock = new MaterialPropertyBlock();
        if (player == null) player = FindFirstObjectByType<PlayerController>();
        if (player != null) playerCollider = player.GetComponent<Collider>();
        initialized = true;
    }

    private void Update()
    {
        if (!initialized || State == PlatformState.Idle) return;
        float dt = Time.deltaTime;
        // Consume the current frame in at most one transition per step. Zero durations
        // are handled by immediate state transitions with a bounded loop.
        for (int iteration = 0; iteration < 4; iteration++)
        {
            if (State == PlatformState.Warning)
            {
                elapsed += dt;
                dt = 0f;
                float t = warningDuration <= 0f ? 1f : Mathf.Clamp01(elapsed / warningDuration);
                float phase = elapsed * shakeFrequency * (2f * Mathf.PI);
                float strength = shakeIntensity * t;
                visualRoot.localPosition = visualInitialLocalPosition +
                    new Vector3(Mathf.Sin(phase), 0f, Mathf.Sin(phase * 1.37f)) * strength;
                if (t < 1f) return;
                visualRoot.localPosition = visualInitialLocalPosition;
                SetState(PlatformState.Disappearing);
                continue;
            }
            if (State == PlatformState.Disappearing)
            {
                elapsed += dt;
                dt = 0f;
                float t = fadeOutDuration <= 0f ? 1f : Mathf.Clamp01(elapsed / fadeOutDuration);
                SetFadeAlpha(1f - t);
                if (t < 1f) return;
                solidCollider.enabled = false;
                // A stationary Rigidbody may be asleep. Without an explicit wake-up,
                // gravity sometimes does not resume until the player presses movement.
                WakePlayerAfterSupportRemoved();
                SetVisualVisible(false);
                SetState(PlatformState.Inactive);
                return;
            }
            if (State == PlatformState.Inactive)
            {
                elapsed += dt;
                dt = 0f;
                if (elapsed < inactiveDuration || Time.time < nextOverlapCheck) return;
                if (checkPlayerOverlap && IsPlayerIntersectingPlatform())
                {
                    nextOverlapCheck = Time.time + reappearRetryInterval;
                    return;
                }
                ResetPlatform();
                return;
            }
            return;
        }
    }

    /// <summary>External trigger option (switches, challenges, etc.).</summary>
    public void Activate()
    {
        if (!initialized || State != PlatformState.Idle) return;
        SetState(PlatformState.Warning);
    }

    private void OnCollisionStay(Collision collision)
    {
        if (!initialized || State != PlatformState.Idle) return;
        PlayerController touchingPlayer = collision.rigidbody != null
            ? collision.rigidbody.GetComponent<PlayerController>() : null;
        if (touchingPlayer == null) return;
        if (player != null && touchingPlayer != player) return;
        if (player == null)
        {
            player = touchingPlayer;
            playerCollider = player.GetComponent<Collider>();
        }

        // The feet must be above the contact. This rejects side and underside hits.
        // Contact normal signs depend on the receiver, hence abs(dot).
        float playerFoot = playerCollider != null ? playerCollider.bounds.min.y : collision.transform.position.y;
        int count = collision.contactCount;
        for (int i = 0; i < count; i++)
        {
            ContactPoint c = collision.GetContact(i);
            if (Mathf.Abs(Vector3.Dot(c.normal, Vector3.up)) < 0.55f) continue;
            if (Mathf.Abs(c.point.y - playerFoot) > 0.20f) continue;
            if (collision.rigidbody.position.y <= c.point.y + 0.02f) continue;
            Activate();
            return;
        }
    }

    private void SetState(PlatformState state)
    {
        State = state;
        elapsed = 0f;
        if (state == PlatformState.Disappearing)
        {
            ApplyFadeMaterial();
            SetFadeAlpha(1f);
        }
    }

    private void ApplyFadeMaterial()
    {
        if (fadeMaterialApplied) return;
        cachedRenderer.sharedMaterials = fadeMaterials;
        fadeMaterialApplied = true;
    }

    private void SetFadeAlpha(float alpha)
    {
        Color c = fadeColor;
        c.a *= Mathf.Clamp01(alpha);
        cachedRenderer.GetPropertyBlock(propertyBlock);
        propertyBlock.SetColor(fadeColorId, c);
        cachedRenderer.SetPropertyBlock(propertyBlock);
    }

    private void SetVisualVisible(bool visible)
    {
        cachedRenderer.enabled = visible;
    }

    private void WakePlayerAfterSupportRemoved()
    {
        if (player == null) return;
        Rigidbody playerBody = player.GetComponent<Rigidbody>();
        if (playerBody != null && !playerBody.isKinematic)
            playerBody.WakeUp();
    }

    private bool IsPlayerIntersectingPlatform()
    {
        if (playerCollider == null && player != null)
            playerCollider = player.GetComponent<Collider>();
        if (playerCollider == null || !playerCollider.enabled || !playerCollider.gameObject.activeInHierarchy)
            return false;
        // ComputePenetration accepts disabled colliders; unlike bounds, it works
        // with the original collider shape and orientation while inactive.
        return Physics.ComputePenetration(solidCollider, solidCollider.transform.position,
            solidCollider.transform.rotation, playerCollider, playerCollider.transform.position,
            playerCollider.transform.rotation, out _, out _);
    }

    private void ResetPlatform()
    {
        visualRoot.localPosition = visualInitialLocalPosition;
        cachedRenderer.SetPropertyBlock(null);
        if (fadeMaterialApplied) cachedRenderer.sharedMaterials = originalMaterials;
        cachedRenderer.enabled = true;
        fadeMaterialApplied = false;
        solidCollider.enabled = true;
        SetState(PlatformState.Idle);
    }

    private void OnDisable()
    {
        if (initialized) ResetPlatform();
    }
}