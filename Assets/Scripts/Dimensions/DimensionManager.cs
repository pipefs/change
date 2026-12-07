using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Serialization;

[DisallowMultipleComponent]
public sealed class DimensionManager : MonoBehaviour
{
    public enum Dimension { A, B }

    [Header("Hierarchy")]
    [SerializeField] private Transform dimensionA;
    [SerializeField] private Transform dimensionB;
    [SerializeField] private Transform shared;
    [SerializeField] private Dimension startingDimension = Dimension.A;

    [Header("Player")]
    [SerializeField] private BoxCollider playerCollider;
    [SerializeField] private Rigidbody playerRigidbody;

    [Header("Layers (create these in Project Settings > Tags and Layers)")]
    [SerializeField] private string playerLayerName = "Player";
    [SerializeField] private string dimensionALayerName = "DimensionA";
    [SerializeField] private string dimensionBLayerName = "DimensionB";
    [SerializeField] private string sharedLayerName = "Shared";

    [Header("Visuals (Stage 4)")]
    [SerializeField] private DimensionVisualController visualController;

    [Header("Inactive Dimension Preview")]
    [FormerlySerializedAs("showInactiveDimension")]
    [SerializeField] private bool enableGhostPreview = true;

    // Whether the player is currently holding the preview button.
    private bool previewHeld;
    [SerializeField] private Material ghostMaterialA;
    [SerializeField] private Material ghostMaterialB;

    [Header("Switch Validation")]
    [SerializeField, Min(0f)] private float penetrationTolerance = 0.005f;
    [SerializeField, Range(16, 512)] private int overlapCapacity = 128;
    [SerializeField] private bool logRejectedSwitches;

    private sealed class RendererEntry
    {
        public Renderer renderer;
        public bool originallyEnabled;
        public Material[] originalMaterials;
        public Material[] ghostMaterials;
        public bool isUsingGhostMaterial;
    }

    private readonly List<RendererEntry> renderersA = new();
    private readonly List<RendererEntry> renderersB = new();

    private Collider[] overlaps;
    private int playerLayer;
    private int layerA;
    private int layerB;
    private int layerShared;
    private bool previousCollisionA;
    private bool previousCollisionB;
    private bool previousCollisionAB;
    private bool previousCollisionShared;
    private bool initialized;

    /// <summary>Raised once after a successful runtime dimension switch (not on startup).</summary>
    public event Action<Dimension> DimensionChanged;

    public Dimension CurrentDimension { get; private set; }
    public int ActiveWorldMask => (1 << layerShared) |
        (1 << (CurrentDimension == Dimension.A ? layerA : layerB));

    internal bool IsInDimensionHierarchy(Transform target) =>
        (dimensionA != null && target.IsChildOf(dimensionA)) ||
        (dimensionB != null && target.IsChildOf(dimensionB));

    private void Awake()
    {
        if (dimensionA == null || dimensionB == null || shared == null ||
            playerCollider == null || playerRigidbody == null)
        {
            Debug.LogError("DimensionManager: Assign both parents, Shared, Player BoxCollider and Rigidbody.", this);
            enabled = false;
            return;
        }

        if (dimensionA == dimensionB || dimensionA == shared || dimensionB == shared ||
            dimensionA.IsChildOf(dimensionB) || dimensionB.IsChildOf(dimensionA))
        {
            Debug.LogError("DimensionManager: Dimension roots must be distinct and non-nested.", this);
            enabled = false;
            return;
        }

        playerLayer = LayerMask.NameToLayer(playerLayerName);
        layerA = LayerMask.NameToLayer(dimensionALayerName);
        layerB = LayerMask.NameToLayer(dimensionBLayerName);
        layerShared = LayerMask.NameToLayer(sharedLayerName);

        if (playerLayer < 0 || layerA < 0 || layerB < 0 || layerShared < 0 ||
            playerLayer == layerA || playerLayer == layerB || playerLayer == layerShared ||
            layerA == layerB || layerA == layerShared || layerB == layerShared)
        {
            Debug.LogError("DimensionManager: Create four DISTINCT layers: Player, DimensionA, DimensionB and Shared.", this);
            enabled = false;
            return;
        }

        overlaps = new Collider[overlapCapacity];

        // Assign every descendant's layer once, including inactive children.
        AssignLayerRecursively(dimensionA, layerA);
        AssignLayerRecursively(dimensionB, layerB);
        AssignLayerRecursively(shared, layerShared);
        playerCollider.gameObject.layer = playerLayer;

        CacheRenderers(dimensionA, renderersA, ghostMaterialA);
        CacheRenderers(dimensionB, renderersB, ghostMaterialB);

        if (enableGhostPreview && (ghostMaterialA == null || ghostMaterialB == null))
            Debug.LogWarning("DimensionManager: Assign both ghost materials for inactive dimension preview. Missing materials will fall back to hiding that dimension.", this);

        // Keep the original global collision settings for cleanup.
        previousCollisionA = Physics.GetIgnoreLayerCollision(playerLayer, layerA);
        previousCollisionB = Physics.GetIgnoreLayerCollision(playerLayer, layerB);
        previousCollisionAB = Physics.GetIgnoreLayerCollision(layerA, layerB);
        previousCollisionShared = Physics.GetIgnoreLayerCollision(playerLayer, layerShared);

        if (visualController == null)
            visualController = FindFirstObjectByType<DimensionVisualController>();

        if (visualController == null)
            Debug.LogWarning("DimensionManager: No DimensionVisualController found. Dimension switching will still work, but palettes will not follow it.", this);

        CurrentDimension = startingDimension;
        initialized = true;
        ApplyDimension();
    }

    /// <summary>Attempt a player-requested change, rejecting destination overlaps.</summary>
    public bool TrySwitch()
    {
        if (!initialized) return false;

        Dimension next = Opposite(CurrentDimension);
        int targetLayer = next == Dimension.A ? layerA : layerB;
        if (WouldOverlapDestination(targetLayer))
        {
            if (logRejectedSwitches)
                Debug.Log("Dimension shift blocked: player intersects destination geometry.", this);
            return false;
        }

        SetDimension(next);
        return true;
    }

    /// <summary>
    /// Force an A/B change regardless of collisions or the player's life state.
    /// Does nothing only if this manager failed initialization.
    /// </summary>
    public void Switch()
    {
        if (!initialized) return;
        SetDimension(Opposite(CurrentDimension));
    }

    /// <summary>
    /// Force a specific dimension without collision or life-state validation.
    /// Unlike Switch(), this is idempotent and is suitable for restoring checkpoints.
    /// </summary>
    public void SetDimension(Dimension dimension)
    {
        if (!initialized || CurrentDimension == dimension) return;
        CurrentDimension = dimension;
        ApplyDimension();
        DimensionChanged?.Invoke(CurrentDimension);
    }

    private static Dimension Opposite(Dimension value) =>
        value == Dimension.A ? Dimension.B : Dimension.A;

    /// <summary>Show inactive-world geometry while the preview input is held.</summary>
    public void SetGhostPreview(bool held)
    {
        if (!initialized || previewHeld == held) return;

        previewHeld = held;
        ApplyDimensionRenderers();
    }

    private bool WouldOverlapDestination(int targetLayer)
    {
        // The player's collider can change size/center while crouching.
        Vector3 center = playerCollider.transform.TransformPoint(playerCollider.center);
        Vector3 scale = playerCollider.transform.lossyScale;
        Vector3 halfExtents = Vector3.Scale(playerCollider.size * 0.5f,
            new Vector3(Mathf.Abs(scale.x), Mathf.Abs(scale.y), Mathf.Abs(scale.z)));
        Quaternion orientation = playerCollider.transform.rotation;

        // This query runs in FixedUpdate (see DimensionSwitcher), after physics sync.
        int count = Physics.OverlapBoxNonAlloc(center, halfExtents, overlaps,
            orientation, 1 << targetLayer, QueryTriggerInteraction.Ignore);

        // Fail safely rather than approve a shift with truncated results.
        if (count == overlaps.Length)
        {
            Debug.LogWarning("DimensionManager: Overlap buffer full; raise Overlap Capacity.", this);
            return true;
        }

        for (int i = 0; i < count; i++)
        {
            Collider other = overlaps[i];
            if (other == null || other == playerCollider ||
                other.transform.IsChildOf(playerCollider.transform))
                continue;

            if (Physics.ComputePenetration(
                    playerCollider, playerCollider.transform.position, playerCollider.transform.rotation,
                    other, other.transform.position, other.transform.rotation,
                    out _, out float penetration) && penetration > penetrationTolerance)
                return true;
        }
        return false;
    }

    private void ApplyDimension()
    {
        bool inA = CurrentDimension == Dimension.A;
        ApplyDimensionRenderers();

        // Only the player switches worlds; A/B objects never collide with each other.
        Physics.IgnoreLayerCollision(playerLayer, layerA, !inA);
        Physics.IgnoreLayerCollision(playerLayer, layerB, inA);
        Physics.IgnoreLayerCollision(layerA, layerB, true);
        Physics.IgnoreLayerCollision(playerLayer, layerShared, false);

        // Explicit integration points; do not rely on inspector masks containing both worlds.
        int mask = ActiveWorldMask;
        PlayerController controller = playerRigidbody.GetComponent<PlayerController>();
        if (controller != null) controller.SetDimensionCollisionMasks(mask);

        OrbitCamera orbit = Camera.main != null ? Camera.main.GetComponent<OrbitCamera>() : null;
        if (orbit != null) orbit.SetDimensionObstacleMask(mask);

        // Keep visual state in sync with physical dimension, including on startup.
        // ApplyDimension is called at startup and after any successful safe or forced change.
        if (visualController != null)
            visualController.SetDimension(inA
                ? DimensionVisualController.Dimension.A
                : DimensionVisualController.Dimension.B);
    }

    private void ApplyDimensionRenderers()
    {
        bool inA = CurrentDimension == Dimension.A;
        bool showPreview = enableGhostPreview && previewHeld;

        ApplyRenderers(renderersA, inA, showPreview && ghostMaterialA != null);
        ApplyRenderers(renderersB, !inA, showPreview && ghostMaterialB != null);
    }

    private static void AssignLayerRecursively(Transform root, int layer)
    {
        root.gameObject.layer = layer;
        for (int i = 0; i < root.childCount; i++)
            AssignLayerRecursively(root.GetChild(i), layer);
    }

    private static void CacheRenderers(Transform root, List<RendererEntry> list, Material ghostMaterial)
    {
        foreach (Renderer r in root.GetComponentsInChildren<Renderer>(true))
        {
            Material[] originalMaterials = r.sharedMaterials;
            Material[] ghostMaterials = null;

            if (ghostMaterial != null)
            {
                // A single reused ghost material occupies each original submesh slot.
                ghostMaterials = new Material[originalMaterials.Length];
                for (int i = 0; i < ghostMaterials.Length; i++)
                    ghostMaterials[i] = ghostMaterial;
            }

            list.Add(new RendererEntry
            {
                renderer = r,
                originallyEnabled = r.enabled,
                originalMaterials = originalMaterials,
                ghostMaterials = ghostMaterials,
                isUsingGhostMaterial = false
            });
        }
    }

    private static void ApplyRenderers(List<RendererEntry> list, bool isActive, bool showGhost)
    {
        foreach (RendererEntry entry in list)
        {
            if (entry.renderer == null) continue;

            bool ghost = !isActive && showGhost && entry.ghostMaterials != null;
            if (entry.isUsingGhostMaterial != ghost)
            {
                entry.renderer.sharedMaterials = ghost ? entry.ghostMaterials : entry.originalMaterials;
                entry.isUsingGhostMaterial = ghost;
            }

            entry.renderer.enabled = entry.originallyEnabled && (isActive || ghost);
        }
    }

    private static void RestoreRenderers(List<RendererEntry> list)
    {
        foreach (RendererEntry entry in list)
        {
            if (entry.renderer == null) continue;
            entry.renderer.sharedMaterials = entry.originalMaterials;
            entry.renderer.enabled = entry.originallyEnabled;
        }
    }

    private void OnDestroy()
    {
        if (!initialized) return;
        RestoreRenderers(renderersA);
        RestoreRenderers(renderersB);
        Physics.IgnoreLayerCollision(playerLayer, layerA, previousCollisionA);
        Physics.IgnoreLayerCollision(playerLayer, layerB, previousCollisionB);
        Physics.IgnoreLayerCollision(layerA, layerB, previousCollisionAB);
        Physics.IgnoreLayerCollision(playerLayer, layerShared, previousCollisionShared);
    }
}
