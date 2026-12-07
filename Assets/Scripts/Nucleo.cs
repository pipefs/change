using UnityEngine;

[RequireComponent(typeof(Collider))]
public sealed class Nucleo : MonoBehaviour
{
    internal const float CelebrationDuration = 1.6f;

    [SerializeField] private GameManager gameManager;
    [SerializeField, Tooltip("Nombre para el Objetivo. Si está vacío, se usa el nombre del objeto.")]
    private string objectiveName;

    [Header("Paleta")]
    [SerializeField, ColorUsage(false, true)] private Color energyColor = new Color(0.22f, 0.48f, 1.25f);
    [SerializeField, ColorUsage(false, true)] private Color accentColor = new Color(0.78f, 0.24f, 1.15f);
    [SerializeField, ColorUsage(false, true)] private Color flashColor = new Color(0.78f, 1.1f, 1.3f);

    [Header("Baliza y energía")]
    [SerializeField, Tooltip("La baliza solo aparece para jugadores en este planeta.")]
    private Planet planet;
    [SerializeField, Min(1f)] private float beaconHeight = 58f;
    [SerializeField, Min(1f)] private float beaconWidth = 15f;
    [SerializeField, Min(0.1f)] private float nearDistance = 10f;
    [SerializeField, Min(0.1f)] private float proximityTransition = 4f;
    [SerializeField, Min(0f)] private float hoverAmplitude = 0.45f;

    [Header("Onda expansiva")]
    [SerializeField, Tooltip("Anclaje opcional a ras del suelo. Su eje Y indica la normal de la onda.")]
    private Transform shockwaveAnchor;
    [SerializeField] private LayerMask shockwaveGroundLayers = ~0;

    [Header("Audio")]
    [SerializeField] private AudioClip collectClip;
    [SerializeField, Range(0f, 1f)] private float collectVolume = 1f;

    private Collider pickupTrigger;
    private NucleoVisuals visuals;
    internal bool IsCollected { get; private set; }
    internal string ObjectiveName => string.IsNullOrWhiteSpace(objectiveName) ? gameObject.name : objectiveName;
    internal Color AccentColor => accentColor;

    private void Reset()
    {
        Collider trigger = GetComponent<Collider>();
        if (trigger != null)
            trigger.isTrigger = true;
    }

    private void Awake()
    {
        if (gameManager == null)
            gameManager = GameManager.Instance;
        if (gameManager == null)
            gameManager = FindFirstObjectByType<GameManager>();
        if (planet == null)
            planet = GetComponentInParent<Planet>();

        pickupTrigger = GetComponent<Collider>();
        if (pickupTrigger == null || !pickupTrigger.isTrigger)
        {
            Debug.LogError("Nucleo: the Collider must have Is Trigger enabled.", this);
            enabled = false;
            return;
        }

        visuals = new NucleoVisuals(transform, transform.InverseTransformPoint(pickupTrigger.bounds.center),
            energyColor, accentColor, flashColor, hoverAmplitude, beaconHeight, beaconWidth);
    }

    private void OnEnable()
    {
        if (!IsCollected)
            visuals?.StartIdle();
    }

    private void LateUpdate()
    {
        PlayerController player = gameManager != null ? gameManager.Player : null;
        float distance = player != null
            ? Vector3.Distance(player.transform.position, transform.position) : float.PositiveInfinity;
        float close = 1f - Mathf.SmoothStep(0f, 1f, (distance - nearDistance) / proximityTransition);
        bool showBeacon = planet != null && player != null && !player.IsTransferring && player.GravitySource == planet;
        visuals?.Render(close, showBeacon, Camera.main);
    }

    private void OnTriggerEnter(Collider other)
    {
        if (!isActiveAndEnabled || IsCollected)
            return;

        if (gameManager == null)
            gameManager = GameManager.Instance;
        if (gameManager != null && gameManager.IsPlayer(other))
            gameManager.TryCollectNucleo(this);
    }

    internal void BeginCelebration()
    {
        IsCollected = true;
        Pose ground = FindShockwaveGround();
        pickupTrigger.enabled = false;
        visuals?.Celebrate(ground);
        if (collectClip != null)
            SfxPlayer.PlayAtPoint(collectClip, transform.position, collectVolume);
    }

    private Pose FindShockwaveGround()
    {
        Vector3 up = planet != null ? planet.GetUpDirection(transform.position) : transform.up;
        if (shockwaveAnchor != null)
            return MakeShockwavePose(shockwaveAnchor.position, shockwaveAnchor.up);

        Bounds bounds = pickupTrigger.bounds;
        Vector3 basePoint = pickupTrigger.ClosestPoint(bounds.center - up * (bounds.extents.magnitude + 1f));
        Vector3 rayStart = bounds.center + up * 0.1f;
        float distance = Vector3.Dot(rayStart - basePoint, up) + 2f;
        Vector3 position = basePoint;
        Vector3 normal = up;
        float nearestHit = distance;
        foreach (RaycastHit hit in Physics.RaycastAll(rayStart, -up, distance,
                     shockwaveGroundLayers, QueryTriggerInteraction.Ignore))
        {
            if (hit.distance >= nearestHit || Vector3.Dot(hit.normal, up) < 0.45f ||
                hit.collider.GetComponentInParent<PlayerController>() != null)
                continue;

            nearestHit = hit.distance;
            position = hit.point;
            normal = hit.normal;
        }

        return MakeShockwavePose(position, normal);
    }

    private static Pose MakeShockwavePose(Vector3 ground, Vector3 normal) =>
        new Pose(ground + normal * 0.035f, Quaternion.FromToRotation(Vector3.forward, normal));

    private void OnDisable() => visuals?.Hide(IsCollected);
    private void OnDestroy() => visuals?.Dispose();
}
