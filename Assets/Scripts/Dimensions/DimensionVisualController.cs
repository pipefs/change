using UnityEngine;

/// <summary>
/// Controls the two shared palettes used by Custom/DimensionalLit.
/// DimensionManager calls SetDimension only when a physical switch succeeds.
/// Geometry/colliders switch immediately; only the global color blend is animated.
/// Place one active controller per scene.
/// </summary>
[ExecuteAlways]
[DisallowMultipleComponent]
public sealed class DimensionVisualController : MonoBehaviour
{
    public enum Dimension { A = 0, B = 1 }

    [Header("Dimension (managed by DimensionManager at runtime)")]
    [SerializeField] private Dimension currentDimension = Dimension.A;

    [Header("Shared Palette")]
    [SerializeField] private bool useGlobalPalette = true;

    [Header("Dimension A")]
    [SerializeField, ColorUsage(false, false)] private Color aDark = new Color(0.10f, 0.36f, 0.41f);
    [SerializeField, ColorUsage(false, false)] private Color aMid = new Color(0.29f, 0.72f, 0.65f);
    [SerializeField, ColorUsage(false, false)] private Color aLight = new Color(0.70f, 0.93f, 0.83f);

    [Header("Dimension B")]
    [SerializeField, ColorUsage(false, false)] private Color bDark = new Color(0.26f, 0.19f, 0.45f);
    [SerializeField, ColorUsage(false, false)] private Color bMid = new Color(0.57f, 0.42f, 0.77f);
    [SerializeField, ColorUsage(false, false)] private Color bLight = new Color(0.89f, 0.69f, 0.87f);

    [Header("Color Transition (Stage 5)")]
    [SerializeField] private bool enableTransition = true;
    [SerializeField, Min(0f)] private float transitionDuration = 0.15f;
    [SerializeField] private bool useUnscaledTime = false;

    private static readonly int UseGlobalDimensionId = Shader.PropertyToID("_UseGlobalDimension");
    private static readonly int DimensionBlendId = Shader.PropertyToID("_DimensionBlend");
    private static readonly int UseGlobalPaletteId = Shader.PropertyToID("_UseGlobalPalette");
    private static readonly int PaletteAShadowId = Shader.PropertyToID("_GlobalPaletteAShadow");
    private static readonly int PaletteAMidId = Shader.PropertyToID("_GlobalPaletteAMid");
    private static readonly int PaletteALightId = Shader.PropertyToID("_GlobalPaletteALight");
    private static readonly int PaletteBShadowId = Shader.PropertyToID("_GlobalPaletteBShadow");
    private static readonly int PaletteBMidId = Shader.PropertyToID("_GlobalPaletteBMid");
    private static readonly int PaletteBLightId = Shader.PropertyToID("_GlobalPaletteBLight");

    private bool dirty = true;
    private bool receivedManagerState;
    private bool transitioning;
    private float currentBlend;
    private float startBlend;
    private float targetBlend;
    private float elapsed;

    public Dimension CurrentDimension => currentDimension;

    private void OnEnable()
    {
        // Initialization and re-enabling must match the actual selected dimension
        // without briefly rendering the opposite palette.
        currentBlend = (float)currentDimension;
        startBlend = currentBlend;
        targetBlend = currentBlend;
        elapsed = 0f;
        transitioning = false;
        receivedManagerState = false;
        dirty = true;
        ApplyGlobals();
    }

    private void Update()
    {
        if (!Application.isPlaying)
        {
            // Manual dimension preview in edit mode stays immediate.
            if (dirty || !Mathf.Approximately(currentBlend, (float)currentDimension))
            {
                currentBlend = (float)currentDimension;
                targetBlend = currentBlend;
                transitioning = false;
                ApplyGlobals();
            }
            return;
        }

        if (dirty)
            ApplyGlobals(); // Update palette edits without interrupting an active blend.

        if (!transitioning)
            return;

        if (!enableTransition || transitionDuration <= 0f)
        {
            FinishTransition();
            return;
        }

        elapsed += useUnscaledTime ? Time.unscaledDeltaTime : Time.deltaTime;
        float t = Mathf.Clamp01(elapsed / transitionDuration);
        float eased = t * t * (3f - 2f * t); // SmoothStep
        currentBlend = Mathf.Lerp(startBlend, targetBlend, eased);
        Shader.SetGlobalFloat(DimensionBlendId, currentBlend);

        if (t >= 1f)
            FinishTransition();
    }

    private void OnDisable()
    {
        transitioning = false;
        // Restore independent material previews when no global controller is active.
        Shader.SetGlobalFloat(UseGlobalDimensionId, 0f);
        Shader.SetGlobalFloat(UseGlobalPaletteId, 0f);
    }

    /// <summary>Called by DimensionManager on startup and after successful switches.</summary>
    public void SetDimension(Dimension dimension)
    {
        bool firstSynchronization = !receivedManagerState;
        receivedManagerState = true;
        if (currentDimension == dimension && !dirty && !firstSynchronization)
            return;

        currentDimension = dimension;
        float desired = (float)dimension;

        if (firstSynchronization || !Application.isPlaying || !enableTransition || transitionDuration <= 0f)
        {
            targetBlend = desired;
            FinishTransition();
            ApplyGlobals();
            return;
        }

        // Reversals start at the currently rendered blend, not at 0 or 1.
        startBlend = currentBlend;
        targetBlend = desired;
        elapsed = 0f;
        transitioning = !Mathf.Approximately(startBlend, targetBlend);

        // Apply immediately if palettes were edited or the controller was just enabled.
        if (dirty)
            ApplyGlobals();
    }

    private void FinishTransition()
    {
        transitioning = false;
        elapsed = 0f;
        currentBlend = targetBlend;
        startBlend = targetBlend;
        if (isActiveAndEnabled)
            Shader.SetGlobalFloat(DimensionBlendId, currentBlend);
    }

    private void ApplyGlobals()
    {
        if (!isActiveAndEnabled)
            return;

        Shader.SetGlobalColor(PaletteAShadowId, aDark);
        Shader.SetGlobalColor(PaletteAMidId, aMid);
        Shader.SetGlobalColor(PaletteALightId, aLight);
        Shader.SetGlobalColor(PaletteBShadowId, bDark);
        Shader.SetGlobalColor(PaletteBMidId, bMid);
        Shader.SetGlobalColor(PaletteBLightId, bLight);
        Shader.SetGlobalFloat(UseGlobalPaletteId, useGlobalPalette ? 1f : 0f);
        Shader.SetGlobalFloat(DimensionBlendId, currentBlend);
        Shader.SetGlobalFloat(UseGlobalDimensionId, 1f);
        dirty = false;
    }
}
