using PrimeTween;
using TMPro;
using UnityEngine;

/// <summary>
/// One persistent, world-space interaction indicator. PlayerInteraction tells it
/// which interactable is selected; this component only handles presentation.
/// Keep this component on a root GameObject so DontDestroyOnLoad works.
/// </summary>
[DisallowMultipleComponent]
public sealed class InteractionUI : MonoBehaviour
{
    public static InteractionUI Instance { get; private set; }

    [Header("UI References")]
    [SerializeField] private Canvas worldCanvas;
    [SerializeField] private RectTransform promptRoot;
    [SerializeField] private CanvasGroup promptGroup;
    [SerializeField] private TMP_Text actionText;

    [Header("Billboard")]
    [SerializeField] private Camera worldCamera;
    [SerializeField, Min(0.1f)] private float referenceDistance = 5f;
    [SerializeField, Min(0.05f)] private float minimumScaleFactor = 0.6f;
    [SerializeField, Min(0.05f)] private float maximumScaleFactor = 2.5f;

    [Header("PrimeTween")]
    [SerializeField, Min(0f)] private float showDuration = 0.18f;
    [SerializeField, Min(0f)] private float hideDuration = 0.12f;
    [SerializeField, Range(0.1f, 1f)] private float appearingScale = 0.8f;
    [SerializeField, Range(0.1f, 1f)] private float disappearingScale = 0.9f;
    [SerializeField, Min(0f)] private float pressedDuration = 0.10f;

    private MonoBehaviour selectedTarget;
    private Transform targetTransform;
    private Transform customPoint;
    private Vector3 localBoundsCenter;
    private string selectedLabel;

    private Vector3 authoredCanvasScale;
    private Vector3 authoredPromptScale;
    private Camera cachedCamera;
    private Tween alphaTween;
    private Tween scaleTween;
    private bool showing;
    private int visibilityRevision;

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }

        if (transform.parent != null)
        {
            Debug.LogError("InteractionPromptUI must be on a root GameObject for DontDestroyOnLoad.", this);
            enabled = false;
            return;
        }

        if (worldCanvas == null || promptRoot == null || promptGroup == null || actionText == null ||
            worldCanvas.renderMode != RenderMode.WorldSpace ||
            promptRoot == worldCanvas.transform)
        {
            Debug.LogError("InteractionPromptUI: assign a World Space Canvas, Prompt Root, CanvasGroup and TMP Action Text.", this);
            enabled = false;
            return;
        }

        Instance = this;
        DontDestroyOnLoad(gameObject);
        authoredCanvasScale = worldCanvas.transform.localScale;
        authoredPromptScale = promptRoot.localScale;
        cachedCamera = worldCamera;

        promptGroup.alpha = 0f;
        promptGroup.interactable = false;
        promptGroup.blocksRaycasts = false;
        promptRoot.localScale = authoredPromptScale * appearingScale;
        worldCanvas.enabled = false;
    }

    /// <summary>Show the currently selectable interaction target. No physics searches.</summary>
    public void Show(MonoBehaviour target, string label)
    {
        if (!isActiveAndEnabled || target == null || !target.isActiveAndEnabled)
        {
            Hide();
            return;
        }

        bool changed = selectedTarget != target;
        if (changed)
        {
            selectedTarget = target;
            targetTransform = target.transform;
            ResolvePlacement(target);
        }

        if (changed || selectedLabel != label)
        {
            selectedLabel = label;
            actionText.text = label;
        }

        // LateUpdate positions the panel and chooses its visibility based on the camera.
        // Update it immediately too, so switching targets never shows an old location.
        UpdatePresentation();
    }

    public void Hide()
    {
        selectedTarget = null;
        targetTransform = null;
        customPoint = null;
        selectedLabel = null;
        SetVisible(false);
    }

    /// <summary>Brief compression/fade when the interaction is successfully used.</summary>
    public void Consume()
    {
        selectedTarget = null;
        targetTransform = null;
        customPoint = null;
        selectedLabel = null;

        if (!showing || !worldCanvas.enabled || pressedDuration <= 0f)
        {
            SetVisible(false);
            return;
        }

        showing = false;
        int revision = ++visibilityRevision;
        if (alphaTween.isAlive) alphaTween.Stop();
        if (scaleTween.isAlive) scaleTween.Stop();

        alphaTween = Tween.Alpha(promptGroup, 0f, pressedDuration, Ease.InQuad)
            .OnComplete(() =>
            {
                if (visibilityRevision == revision && !showing && worldCanvas != null)
                    worldCanvas.enabled = false;
            });
        scaleTween = Tween.Scale(promptRoot,
            authoredPromptScale * 0.85f, pressedDuration, Ease.OutCubic);
    }

    private void LateUpdate()
    {
        if (selectedTarget == null || !selectedTarget.isActiveAndEnabled)
        {
            if (selectedTarget != null || showing)
                Hide();
            return;
        }

        UpdatePresentation();
    }

    private void UpdatePresentation()
    {
        if (selectedTarget == null || targetTransform == null) return;

        Camera camera = GetPresentationCamera();
        if (camera == null)
        {
            SetVisible(false);
            return;
        }

        Vector3 position = customPoint != null
            ? customPoint.position
            : targetTransform.TransformPoint(localBoundsCenter);
        Transform cameraTransform = camera.transform;
        Vector3 toTarget = position - cameraTransform.position;

        if (Vector3.Dot(cameraTransform.forward, toTarget) <= 0f)
        {
            SetVisible(false);
            return;
        }

        Transform canvasTransform = worldCanvas.transform;
        canvasTransform.position = position;
        canvasTransform.rotation = cameraTransform.rotation;

        // Perspective scaling keeps approximately the same on-screen size.
        float factor = camera.orthographic ? 1f :
            Mathf.Clamp(toTarget.magnitude / referenceDistance,
                minimumScaleFactor, maximumScaleFactor);
        canvasTransform.localScale = authoredCanvasScale * factor;
        SetVisible(true);
    }

    private Camera GetPresentationCamera()
    {
        if (worldCamera != null) return worldCamera;
        if (cachedCamera == null) cachedCamera = Camera.main;
        return cachedCamera;
    }

    private void ResolvePlacement(MonoBehaviour target)
    {
        customPoint = null;
        PromptAnchor anchor = target.GetComponent<PromptAnchor>();
        if (anchor == null) anchor = target.GetComponentInParent<PromptAnchor>();
        if (anchor != null && anchor.PromptPoint != null)
        {
            customPoint = anchor.PromptPoint;
            return;
        }

        bool found = false;
        Bounds bounds = default;
        Renderer[] renderers = target.GetComponentsInChildren<Renderer>();
        for (int i = 0; i < renderers.Length; i++)
        {
            Renderer renderer = renderers[i];
            if (!renderer.enabled) continue;
            if (!found) { bounds = renderer.bounds; found = true; }
            else bounds.Encapsulate(renderer.bounds);
        }

        if (!found)
        {
            Collider[] colliders = target.GetComponentsInChildren<Collider>();
            for (int i = 0; i < colliders.Length; i++)
            {
                if (!colliders[i].enabled) continue;
                if (!found) { bounds = colliders[i].bounds; found = true; }
                else bounds.Encapsulate(colliders[i].bounds);
            }
        }

        Vector3 worldCenter = found ? bounds.center : target.transform.position;
        localBoundsCenter = targetTransform.InverseTransformPoint(worldCenter);
    }

    private void SetVisible(bool visible)
    {
        if (showing == visible) return;
        showing = visible;
        int revision = ++visibilityRevision;
        if (alphaTween.isAlive) alphaTween.Stop();
        if (scaleTween.isAlive) scaleTween.Stop();

        if (visible)
        {
            worldCanvas.enabled = true;
            if (showDuration <= 0f)
            {
                promptGroup.alpha = 1f;
                promptRoot.localScale = authoredPromptScale;
            }
            else
            {
                if (promptGroup.alpha <= 0.001f)
                    promptRoot.localScale = authoredPromptScale * appearingScale;
                alphaTween = Tween.Alpha(promptGroup, 1f, showDuration, Ease.OutCubic);
                scaleTween = Tween.Scale(promptRoot, authoredPromptScale,
                    showDuration, Ease.OutBack);
            }
        }
        else if (hideDuration <= 0f || !worldCanvas.enabled)
        {
            promptGroup.alpha = 0f;
            promptRoot.localScale = authoredPromptScale * disappearingScale;
            worldCanvas.enabled = false;
        }
        else
        {
            alphaTween = Tween.Alpha(promptGroup, 0f, hideDuration, Ease.InQuad)
                .OnComplete(() =>
                {
                    if (visibilityRevision == revision && !showing && worldCanvas != null)
                        worldCanvas.enabled = false;
                });
            scaleTween = Tween.Scale(promptRoot,
                authoredPromptScale * disappearingScale, hideDuration, Ease.InQuad);
        }
    }

    private void OnDisable()
    {
        StopTweens();
        if (worldCanvas != null) worldCanvas.enabled = false;
        if (promptGroup != null) promptGroup.alpha = 0f;
        showing = false;
    }

    private void OnDestroy()
    {
        StopTweens();
        if (Instance == this) Instance = null;
    }

    private void StopTweens()
    {
        if (alphaTween.isAlive) alphaTween.Stop();
        if (scaleTween.isAlive) scaleTween.Stop();
    }

}
