using UnityEngine;

/// <summary>
/// Kinematic platform that travels between two fixed world-space points,
/// optionally pausing at each endpoint before reversing direction.
/// Both point Transforms MUST live outside the platform's hierarchy.
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(Rigidbody))]
[DefaultExecutionOrder(-200)]
public sealed class MovingPlatform : MonoBehaviour
{
    [Header("Path (world-space markers, not children of this platform)")]
    [SerializeField] private Transform pointA;
    [SerializeField] private Transform pointB;
    [SerializeField, Min(0f)] private float speed = 2f;
    [SerializeField, Min(0f)] private float delayAtEndpoints = 1f;

    /// <summary>Requested displacement for the current physics step, divided by fixed delta time.</summary>
    public Vector3 Velocity { get; private set; }

    private Rigidbody body;
    private Vector3 startPosition;
    private Vector3 endPosition;
    private float distance;
    private float travel;
    private float delayRemaining;
    private int direction = 1;

    private void Awake()
    {
        body = GetComponent<Rigidbody>();
        body.isKinematic = true;
        body.useGravity = false;
        body.interpolation = RigidbodyInterpolation.Interpolate;

        if (pointA == null || pointB == null ||
            pointA.IsChildOf(transform) || pointB.IsChildOf(transform))
        {
            Debug.LogError("MovingPlatform: Assign two markers OUTSIDE the moving platform's hierarchy.", this);
            enabled = false;
            return;
        }

        if (GetComponentInChildren<Collider>() == null)
            Debug.LogWarning("MovingPlatform: No Collider found on this object or its children.", this);

        // Cache endpoints. Moving markers during Play Mode is not supported in this simple version.
        startPosition = pointA.position;
        endPosition = pointB.position;
        distance = Vector3.Distance(startPosition, endPosition);
        body.position = startPosition;
    }

    private void FixedUpdate()
    {
        if (distance <= 0.0001f || speed <= 0f)
        {
            Velocity = Vector3.zero;
            return;
        }

        float dt = Time.fixedDeltaTime;

        if (delayRemaining > 0f)
        {
            delayRemaining = Mathf.Max(0f, delayRemaining - dt);
            Velocity = Vector3.zero;
            return;
        }

        // Stop at the marker instead of overshooting, so the waiting period
        // always begins exactly at A or B.
        float remainingDistance = direction > 0 ? distance - travel : travel;
        float step = Mathf.Min(speed * dt, remainingDistance);
        travel += direction * step;

        Vector3 target = Vector3.LerpUnclamped(startPosition, endPosition, travel / distance);

        // Explicit velocity for PlayerController, including on the arrival step.
        Velocity = (target - body.position) / dt;
        body.MovePosition(target);

        if (step >= remainingDistance)
        {
            travel = direction > 0 ? distance : 0f;
            direction = -direction;
            delayRemaining = delayAtEndpoints;
        }
    }

    private void OnDisable()
    {
        Velocity = Vector3.zero;
    }

    private void OnDrawGizmosSelected()
    {
        if (pointA == null || pointB == null) return;
        Gizmos.color = Color.cyan;
        Gizmos.DrawLine(pointA.position, pointB.position);
        Gizmos.DrawWireSphere(pointA.position, 0.12f);
        Gizmos.DrawWireSphere(pointB.position, 0.12f);
    }
}