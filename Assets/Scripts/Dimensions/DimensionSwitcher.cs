using UnityEngine;
using UnityEngine.InputSystem;

[DisallowMultipleComponent]
public sealed class DimensionSwitcher : MonoBehaviour
{
    [SerializeField] private DimensionManager dimensionManager;
    [SerializeField] private InputActionReference switchAction;
    [SerializeField] private InputActionReference previewAction;

    private bool switchRequested;
    private bool previewHeld;

    /// <summary>Blocks only player-requested switches. Preview and forced switches remain available.</summary>
    public bool ManualSwitchLocked { get; private set; }

    public void SetManualSwitchLocked(bool locked)
    {
        ManualSwitchLocked = locked;
        // Do not replay a buffered button press after a challenge releases the lock.
        switchRequested = false;
    }

    private void Awake()
    {
        if (dimensionManager == null)
            dimensionManager = FindFirstObjectByType<DimensionManager>();
    }

    private void OnEnable()
    {
        if (switchAction != null && switchAction.action != null)
            switchAction.action.Enable();
        if (previewAction != null && previewAction.action != null)
            previewAction.action.Enable();
    }

    private void OnDisable()
    {
        if (dimensionManager != null)
            dimensionManager.SetGhostPreview(false);

        // Preserve the previous input lifecycle; these actions belong to this component.
        if (switchAction != null && switchAction.action != null)
            switchAction.action.Disable();
        if (previewAction != null && previewAction.action != null &&
            (switchAction == null || previewAction.action != switchAction.action))
            previewAction.action.Disable();

        switchRequested = false;
        previewHeld = false;
    }

    private void Update()
    {
        if (GameManager.GameplayControlsBlocked) return;

        if (switchAction != null && switchAction.action != null &&
            switchAction.action.WasPressedThisFrame())
            switchRequested = !ManualSwitchLocked;

        bool held = previewAction != null && previewAction.action != null &&
                    previewAction.action.IsPressed();
        if (held != previewHeld)
        {
            previewHeld = held;
            if (dimensionManager != null)
                dimensionManager.SetGhostPreview(held);
        }
    }

    private void FixedUpdate()
    {
        if (!switchRequested || ManualSwitchLocked)
        {
            switchRequested = false;
            return;
        }
        switchRequested = false;
        if (dimensionManager != null)
            dimensionManager.TrySwitch();
    }
}
