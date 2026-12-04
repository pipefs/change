using UnityEngine;

/// <summary>
/// Marks the top face of a platform as an orientation surface for PlayerController.
/// Attach to the platform root (or a parent of its colliders). Its up axis,
/// optionally supplied by Floor Reference, defines the platform's floor normal.
/// Side walls and undersides are NEVER allowed to reorient the player/camera.
/// This component does not modify physics, collisions or gravity.
/// </summary>
[DisallowMultipleComponent]
public sealed class PlatformOrientationSurface : MonoBehaviour
{
    [Header("Declared Floor")]
    [SerializeField] private Transform floorReference;

    [SerializeField, Range(0.1f, 1f)] private float minimumFloorNormalDot = 0.85f;

    /// <summary>Declared world-space floor up (including an optional Floor Reference).</summary>
    public Vector3 FloorUp => (floorReference != null ? floorReference.up : transform.up).normalized;

    /// <summary>Returns the platform up only if this contact belongs to its
    /// upper, walkable face. A collision with a side or underside is rejected.
    /// </summary>
    public bool TryGetFloorUp(Vector3 contactNormal, Vector3 contactPoint,
        Vector3 playerCenter, out Vector3 floorUp)
    {
        floorUp = floorReference != null ? floorReference.up : transform.up;
        if (floorUp.sqrMagnitude < 0.0001f ||
            contactNormal.sqrMagnitude < 0.0001f)
            return false;

        floorUp.Normalize();
        if (Vector3.Dot(contactNormal.normalized, floorUp) < minimumFloorNormalDot)
            return false;

        // The center of the actor has to be on the floor-facing side of the
        // contact. This also rejects a false upward normal from an underside.
        return Vector3.Dot(playerCenter - contactPoint, floorUp) > 0f;
    }

#if UNITY_EDITOR
    private void OnDrawGizmosSelected()
    {
        Transform source = floorReference != null ? floorReference : transform;
        Gizmos.color = Color.cyan;
        Gizmos.DrawRay(source.position, source.up);
    }
#endif
}