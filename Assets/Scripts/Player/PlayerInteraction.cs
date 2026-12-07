using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// Attach to the player. Detects nearby challenge crystals, rockets and the escape ship; the
/// persistent InteractionPromptUI renders the current target when available.
/// </summary>
[DisallowMultipleComponent]
public sealed class PlayerInteraction : MonoBehaviour
{
    [SerializeField] private InputActionReference interactAction;
    [SerializeField, Min(0.1f)] private float interactionRadius = 2.0f;
    [SerializeField] private LayerMask interactionLayers = ~0;
    [SerializeField] private Transform interactionOrigin;
    [SerializeField] private GameManager gameManager;
    [SerializeField] private PlayerController playerController;

    [Header("Contextual UI")]
    [SerializeField] private string crystalActionLabel = "INTERACTUAR";
    [SerializeField] private string transferActionLabel = "VIAJAR";
    [SerializeField] private string escapeActionLabel = "IRSE";

    private readonly Collider[] nearby = new Collider[48];
    private MonoBehaviour displayedTarget;
    private string displayedLabel;
    private InteractionUI promptUI;

    public ChallengeCrystal NearbyCrystal { get; private set; }
    public PlanetTransfer NearbyTransfer { get; private set; }
    public EscapeShip NearbyEscapeShip { get; private set; }

    private void Awake()
    {
        if (interactionOrigin == null) interactionOrigin = transform;
        if (playerController == null) playerController = GetComponent<PlayerController>();
        if (gameManager == null) gameManager = GameManager.Instance;
        if (gameManager == null) gameManager = FindFirstObjectByType<GameManager>();
    }

    private void OnEnable()
    {
        if (interactAction != null && interactAction.action != null)
            interactAction.action.Enable();
    }

    private void OnDisable()
    {
        if (interactAction != null && interactAction.action != null)
            interactAction.action.Disable();
        NearbyCrystal = null;
        NearbyTransfer = null;
        NearbyEscapeShip = null;
        ClearPrompt();
    }

    private void Update()
    {
        NearbyCrystal = null;
        NearbyTransfer = null;
        NearbyEscapeShip = null;

        if (!GameManager.GameplayControlsBlocked && (playerController == null || !playerController.IsTransferring))
        {
            if (gameManager == null) gameManager = GameManager.Instance;
            // A standalone planetary test scene need not have a GameManager.
            if (gameManager == null || gameManager.State == GameManager.GameState.Playing)
                FindClosestInteractable();
        }

        RefreshPrompt();

        if (interactAction == null || interactAction.action == null ||
            !interactAction.action.WasPressedThisFrame()) return;

        bool success = NearbyEscapeShip != null
            ? NearbyEscapeShip.TryInteract()
            : NearbyTransfer != null
                ? NearbyTransfer.TryInteract(playerController)
                : NearbyCrystal != null && NearbyCrystal.TryInteract();

        if (!success) return;
        if (promptUI != null) promptUI.Consume();
        // The next Update will show another prompt only if a target is valid.
        displayedTarget = null;
        displayedLabel = null;
    }

    private void FindClosestInteractable()
    {
        Vector3 origin = interactionOrigin != null ? interactionOrigin.position : transform.position;
        int count = Physics.OverlapSphereNonAlloc(origin, interactionRadius, nearby,
            interactionLayers, QueryTriggerInteraction.Collide);
        float closestSqr = float.PositiveInfinity;
        for (int i = 0; i < count; i++)
        {
            Collider candidate = nearby[i];
            if (candidate == null) continue;

            ChallengeCrystal crystal = candidate.GetComponentInParent<ChallengeCrystal>();
            PlanetTransfer transfer = candidate.GetComponentInParent<PlanetTransfer>();
            EscapeShip escapeShip = candidate.GetComponentInParent<EscapeShip>();
            bool crystalAvailable = crystal != null && crystal.CanInteract;
            bool transferAvailable = transfer != null && playerController != null &&
                transfer.CanShowPrompt(playerController);
            bool escapeAvailable = escapeShip != null && escapeShip.CanInteract;
            if (!crystalAvailable && !transferAvailable && !escapeAvailable) continue;

            float distance = (candidate.ClosestPoint(origin) - origin).sqrMagnitude;
            if (distance >= closestSqr) continue;
            closestSqr = distance;
            // One target per keypress. EscapeShip > PlanetTransfer > ChallengeCrystal
            // when different interactions share a collider.
            NearbyEscapeShip = escapeAvailable ? escapeShip : null;
            NearbyTransfer = !escapeAvailable && transferAvailable ? transfer : null;
            NearbyCrystal = !escapeAvailable && !transferAvailable && crystalAvailable ? crystal : null;
        }
    }

    private void RefreshPrompt()
    {
        InteractionUI ui = InteractionUI.Instance;
        if (ui != promptUI)
        {
            if (promptUI != null) promptUI.Hide();
            promptUI = ui;
            displayedTarget = null;
            displayedLabel = null;
        }

        MonoBehaviour candidate = NearbyEscapeShip != null
            ? (MonoBehaviour)NearbyEscapeShip
            : NearbyTransfer != null
                ? (MonoBehaviour)NearbyTransfer
                : NearbyCrystal;
        string label = candidate == null ? null
            : NearbyEscapeShip != null ? escapeActionLabel
            : NearbyTransfer != null ? (NearbyTransfer.IsLocked ? "BLOQUEADO" : transferActionLabel)
            : crystalActionLabel;
        if (candidate == displayedTarget && label == displayedLabel) return;
        displayedTarget = candidate;
        displayedLabel = label;

        if (promptUI == null) return;
        if (candidate == null) promptUI.Hide();
        else promptUI.Show(candidate, label);
    }

    private void ClearPrompt()
    {
        if (promptUI != null) promptUI.Hide();
        displayedTarget = null;
        displayedLabel = null;
    }
}
