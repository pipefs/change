using UnityEngine;

/// <summary>
/// Planet identity: radial gravity source and the music that plays on it.
/// This component does not apply forces: the planetary controller does.
/// </summary>
public sealed class Planet : MonoBehaviour
{
    [Header("Gravity")]
    [SerializeField, Min(0.01f)] private float gravityStrength = 20f;
    [SerializeField] private Collider planetCollider;
    [SerializeField] private float proximityOffset;

    [Header("Music")]
    [SerializeField] private AudioClip musicIntro;
    [SerializeField] private AudioClip musicLoop;

    private PlayerController player;

    public float GravityStrength => gravityStrength;
    /// <summary>Played once when this planet's music starts; may be null.</summary>
    public AudioClip MusicIntro => musicIntro;
    /// <summary>Main looping track. If no loop is assigned, only the intro plays.</summary>
    public AudioClip MusicLoop => musicLoop;

    private void Awake()
    {
        if (planetCollider is SphereCollider || planetCollider is MeshCollider)
            return;

        planetCollider = null;
        float largestRadiusSqr = -1f;
        foreach (Collider candidate in GetComponentsInChildren<Collider>())
        {
            if (!(candidate is SphereCollider) && !(candidate is MeshCollider) ||
                !candidate.enabled || !candidate.gameObject.activeInHierarchy)
                continue;

            float radiusSqr = candidate.bounds.extents.sqrMagnitude;
            if (radiusSqr <= largestRadiusSqr)
                continue;

            largestRadiusSqr = radiusSqr;
            planetCollider = candidate;
        }

        if (planetCollider == null)
            Debug.LogWarning("Planet: assign a SphereCollider or MeshCollider for proximity detection.", this);
    }

    private void LateUpdate()
    {
        if (Time.frameCount % 5 != 0 || planetCollider == null || !planetCollider.enabled ||
            !planetCollider.gameObject.activeInHierarchy)
            return;

        if (player == null)
            player = FindFirstObjectByType<PlayerController>();
        if (player == null || !player.isActiveAndEnabled || player.IsTransferring ||
            player.UsingPlatformOrientation || player.GravitySource == this)
            return;

        Vector3 playerPosition = player.transform.position;
        if (!TryGetProximitySphere(out Vector3 center, out float radius))
            return;

        float distanceSqr = (playerPosition - center).sqrMagnitude;
        float reach = Mathf.Max(0f, radius + proximityOffset);
        if (distanceSqr > reach * reach)
            return;

        Planet current = player.GravitySource;
        if (current != null && current.isActiveAndEnabled &&
            current.DistanceToCenterSqr(playerPosition) <= distanceSqr)
            return;

        player.SetGravitySource(this);
    }

    private float DistanceToCenterSqr(Vector3 position)
    {
        Vector3 center = planetCollider != null && planetCollider.enabled &&
            planetCollider.gameObject.activeInHierarchy &&
            TryGetProximitySphere(out Vector3 colliderCenter, out _)
            ? colliderCenter : transform.position;
        return (position - center).sqrMagnitude;
    }

    private bool TryGetProximitySphere(out Vector3 center, out float radius)
    {
        center = transform.position;
        radius = 0f;

        if (planetCollider is SphereCollider sphere)
        {
            center = sphere.transform.TransformPoint(sphere.center);
            Vector3 scale = sphere.transform.lossyScale;
            radius = sphere.radius * Mathf.Max(Mathf.Abs(scale.x),
                Mathf.Max(Mathf.Abs(scale.y), Mathf.Abs(scale.z)));
            return true;
        }

        if (planetCollider is MeshCollider mesh)
        {
            Bounds bounds = mesh.bounds;
            center = bounds.center;
            radius = bounds.extents.magnitude;
            return true;
        }

        return false;
    }

    public Vector3 GetUpDirection(Vector3 worldPosition)
    {
        Vector3 radial = worldPosition - transform.position;
        return radial.sqrMagnitude > 0.000001f ? radial.normalized : transform.up;
    }

    public Vector3 GetGravity(Vector3 worldPosition)
    {
        return -GetUpDirection(worldPosition) * gravityStrength;
    }
}
