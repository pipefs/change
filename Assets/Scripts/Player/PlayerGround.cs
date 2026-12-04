using UnityEngine;

/// <summary>
/// Non-MonoBehaviour contact and cast sensor for the player's CapsuleCollider.
/// It only reports support and computes snap delta; it never applies forces.
/// </summary>
public sealed class PlayerGround
{
    public struct GroundInfo
    {
        public bool HasSupport;
        public bool IsGrounded;
        public bool FromContact;
        public bool FromSnap;
        public Vector3 Normal;
        public Vector3 Point;
        public float Gap;
        public Collider Collider;
    }

    public struct Settings
    {
        public LayerMask GroundMask;
        public float MinimumSupportUpDot, GroundContactGap, GroundCastStart, GroundProbeReach;
        public bool EnableGroundSnapping;
        public float SnapRadiusFraction, SnapVelocityFactor;
#if UNITY_EDITOR
        public bool DebugGroundGeometry;
#endif
    }

    /// <summary>Refresh the configurable thresholds without replacing contact history.</summary>
    public void Configure(Settings settings) => config = settings;
    public GroundInfo CurrentGround => currentGround;
    public GroundInfo LastStableGround => lastStableGround;
    public Vector3 StableGroundPosition => stableGroundPosition;
    public bool HasFreshPhysicalContact => currentGround.FromContact &&
        lastContactTime > float.NegativeInfinity &&
        Time.fixedTime - lastContactTime <= Time.fixedDeltaTime * GroundContactAgeSteps;

    private const float GroundContactAgeSteps = 1.25f;
    private readonly Rigidbody rb;
    private readonly CapsuleCollider capsuleCollider;
    private Planet planetGravity;
    private readonly ContactPoint[] groundContactBuffer = new ContactPoint[24];
    private readonly RaycastHit[] groundProbeHits = new RaycastHit[32];
    private Settings config;
    private GroundInfo currentGround, lastContactGround, lastStableGround;
    private float lastContactTime = float.NegativeInfinity;
    private float lastStableGroundTime = float.NegativeInfinity;
    private Vector3 stableGroundPosition;
#if UNITY_EDITOR
    private float debugSnapGap;
#endif

    public PlayerGround(Rigidbody rb, CapsuleCollider capsuleCollider, Planet planetGravity)
    {
        this.rb = rb;
        this.capsuleCollider = capsuleCollider;
        this.planetGravity = planetGravity;
    }

    /// <summary>Update the gravity source and invalidate every cached contact.</summary>
    public void SetGravitySource(Planet newGravity)
    {
        if (newGravity == null) return;
        planetGravity = newGravity;
        Reset();
    }

    /// <summary>Forget contacts and support cached before a jump, teleport or dimension change.</summary>
    public void Reset()
    {
        currentGround = default;
        lastContactGround = default;
        lastStableGround = default;
        lastContactTime = float.NegativeInfinity;
        lastStableGroundTime = float.NegativeInfinity;
#if UNITY_EDITOR
        debugSnapGap = 0f;
#endif
    }

    public void RememberStableGround()
    {
        lastStableGround = currentGround;
        lastStableGroundTime = Time.fixedTime;
        stableGroundPosition = rb.position;
    }

    public void OverrideGround(GroundInfo ground) => currentGround = ground;

    public bool IsPlayerCollider(Collider other)
    {
        return other == null || other == capsuleCollider ||
            other.attachedRigidbody == rb || other.transform == rb.transform ||
            other.transform.IsChildOf(rb.transform);
    }

    public void CacheGroundContacts(Collision collision)
    {
        if (rb == null || capsuleCollider == null || planetGravity == null) return;
        if ((config.GroundMask.value & (1 << collision.gameObject.layer)) == 0) return;

        int count = collision.GetContacts(groundContactBuffer);
        Vector3 radialUp = planetGravity.GetUpDirection(rb.position);
        CapsuleGeometry body = GetCapsuleGeometry();
        float timestamp = Time.fixedTime;
        if (timestamp > lastContactTime + Time.fixedDeltaTime * 0.5f)
            lastContactGround = default;
        lastContactTime = timestamp;

        for (int i = 0; i < count; i++)
        {
            ContactPoint contact = groundContactBuffer[i];
            Collider candidate = contact.thisCollider == capsuleCollider
                ? contact.otherCollider : contact.thisCollider;
            if (IsPlayerCollider(candidate))
                candidate = contact.otherCollider == capsuleCollider
                    ? contact.thisCollider : contact.otherCollider;
            if (IsPlayerCollider(candidate) || candidate.isTrigger ||
                (config.GroundMask.value & (1 << candidate.gameObject.layer)) == 0)
                continue;

            Vector3 normal = contact.normal;
            if (Vector3.Dot(normal, body.Center - contact.point) < 0f)
                normal = -normal;

            PlatformOrientationSurface declaredFloor =
                candidate.GetComponentInParent<PlatformOrientationSurface>();
            bool isDeclaredFloor = declaredFloor != null;
            if (!IsValidSurface(candidate, normal, contact.point, body,
                radialUp, true))
                continue;

            // A declared floor wins over ordinary radial contacts in the same
            // physics step. Otherwise standing at a platform/terrain seam can
            // mask the floor that is trying to acquire the player.
            bool previousIsDeclared = lastContactGround.Collider != null &&
                lastContactGround.Collider.GetComponentInParent<PlatformOrientationSurface>() != null;
            if (lastContactGround.HasSupport && previousIsDeclared && !isDeclaredFloor)
                continue;

            Vector3 supportUp = isDeclaredFloor ? declaredFloor.FloorUp : radialUp;
            float depth = Vector3.Dot(body.Center - contact.point, supportUp);
            float previousDepth = lastContactGround.HasSupport
                ? Vector3.Dot(body.Center - lastContactGround.Point, supportUp)
                : float.NegativeInfinity;
            if (!lastContactGround.HasSupport ||
                (isDeclaredFloor && !previousIsDeclared) || depth > previousDepth)
            {
                lastContactGround = new GroundInfo
                {
                    HasSupport = true, IsGrounded = true, FromContact = true,
                    Normal = normal.normalized, Point = contact.point,
                    Gap = 0f, Collider = candidate
                };
            }
        }
    }

    /// <summary>
    /// World-space representation of a Y-axis capsule. Every ground, snap,
    /// platform and standing-clearance query uses the same geometry model.
    /// </summary>
    public readonly struct CapsuleGeometry
    {
        public readonly Vector3 Center;
        public readonly Vector3 AxisUp;
        public readonly Vector3 Foot;
        public readonly Vector3 BottomCap;
        public readonly Vector3 TopCap;
        public readonly float HalfHeight;
        public readonly float Radius;

        private CapsuleGeometry(Vector3 center, Vector3 up, float halfHeight, float radius)
        {
            Center = center;
            AxisUp = up;
            HalfHeight = halfHeight;
            Radius = radius;
            float axialHalf = Mathf.Max(0f, halfHeight - radius);
            BottomCap = center - up * axialHalf;
            TopCap = center + up * axialHalf;
            Foot = center - up * halfHeight;
        }

        // Extent of the rotated capsule along any gravity axis. This works
        // even before the player aligns with a newly contacted surface.
        public float ExtentAlong(Vector3 up) => Radius +
            Mathf.Max(0f, HalfHeight - Radius) * Mathf.Abs(Vector3.Dot(AxisUp, up));
        public Vector3 FootAlong(Vector3 up) => Center - up * ExtentAlong(up);

        public CapsuleGeometry AtPose(Vector3 center, Vector3 up) =>
            new CapsuleGeometry(center, up, HalfHeight, Radius);

        /// <summary>
        /// Calculate the standing shape without temporarily resizing the
        /// physical CapsuleCollider (which would alter collision state).
        /// </summary>
        public static CapsuleGeometry FromCollider(CapsuleCollider collider,
            float localHeight, Vector3 localCenter)
        {
            Transform t = collider.transform;
            Vector3 scale = t.lossyScale;
            float radialScale = Mathf.Max(Mathf.Abs(scale.x), Mathf.Abs(scale.z));
            float radius = Mathf.Max(0.001f, collider.radius * radialScale);
            float halfHeight = Mathf.Max(radius,
                localHeight * Mathf.Abs(scale.y) * 0.5f);
            Vector3 center = t.TransformPoint(localCenter);
            Vector3 up = t.TransformDirection(Vector3.up).normalized;
            return new CapsuleGeometry(center, up, halfHeight, radius);
        }
    }

    public CapsuleGeometry GetCapsuleGeometry() =>
        CapsuleGeometry.FromCollider(capsuleCollider, capsuleCollider.height, capsuleCollider.center);

    private bool IsFootSideSupport(Vector3 point, Vector3 normal,
        CapsuleGeometry body, Vector3 up)
    {
        float alignment = Vector3.Dot(normal, up);
        if (alignment < config.MinimumSupportUpDot) return false;
        float footCapThreshold = body.ExtentAlong(up) - body.Radius -
            config.GroundContactGap;
        if (Vector3.Dot(body.Center - point, up) < footCapThreshold)
            return false;
        // While the capsule is still sideways after leaving a platform,
        // require an unambiguous radial floor normal rather than a wall.
        return Vector3.Dot(body.AxisUp, up) >= 0.5f || alignment >= 0.7f;
    }

    // All physical contacts and probes share the same declared floor rule.
    // Unlike radial ground, a platform TOP need not touch the old capsule foot
    // before the capsule has rotated towards its FloorUp.
    private bool IsValidSurface(Collider collider, Vector3 normal, Vector3 point,
        CapsuleGeometry body, Vector3 radialUp, bool physicalContact)
    {
        if (collider == null || !collider.enabled || collider.isTrigger)
            return false;
        PlatformOrientationSurface platform =
            collider.GetComponentInParent<PlatformOrientationSurface>();
        if (platform != null)
            return platform.isActiveAndEnabled &&
                platform.TryGetFloorUp(normal, point, body.Center, out _);
        return physicalContact
            ? IsFootSideSupport(point, normal, body, radialUp)
            : Vector3.Dot(normal, radialUp) >= config.MinimumSupportUpDot;
    }

    /// <summary>
    /// Evaluate support ONCE per physics step: actual contacts take priority.
    /// If the player was using a platform frame, radial probes also allow
    /// landing on the planet without waiting to rotate the capsule.
    /// </summary>
    public GroundInfo Evaluate(Vector3 preferredUp, Vector3 radialUp,
        bool jumpConsumed, float groundedVerticalTolerance)
    {
        CapsuleGeometry body = GetCapsuleGeometry();
        float age = Time.fixedTime - lastContactTime;
        if (lastContactGround.HasSupport && age >= 0f &&
            age <= Time.fixedDeltaTime * GroundContactAgeSteps &&
            IsValidSurface(lastContactGround.Collider, lastContactGround.Normal,
                lastContactGround.Point, body, radialUp, true))
            return currentGround = lastContactGround;

        GroundInfo probe = ProbeAxis(preferredUp, radialUp, body);
        if (!probe.IsGrounded && Vector3.Dot(preferredUp, radialUp) < 0.999f)
        {
            GroundInfo radial = ProbeAxis(radialUp, radialUp, body);
            if (!probe.HasSupport || radial.IsGrounded)
                probe = radial;
        }
        if (probe.IsGrounded && jumpConsumed &&
            Vector3.Dot(rb.linearVelocity, probe.Normal) > groundedVerticalTolerance)
            probe.IsGrounded = false;
        return currentGround = probe;
    }

    private GroundInfo ProbeAxis(Vector3 up, Vector3 radialUp, CapsuleGeometry body)
    {
        float lift = config.GroundCastStart;
        float skin = Mathf.Min(config.GroundContactGap * 0.25f, body.Radius * 0.07f);
        float queryRadius = Mathf.Max(0.001f, body.Radius - skin);
        float distance = lift + config.GroundProbeReach + skin;
        int hits = Physics.CapsuleCastNonAlloc(body.BottomCap + up * lift,
            body.TopCap + up * lift, queryRadius, -up, groundProbeHits,
            distance, config.GroundMask, QueryTriggerInteraction.Ignore);
        GroundInfo best = default;
        for (int i = 0; i < hits; i++)
        {
            RaycastHit hit = groundProbeHits[i];
            if (IsPlayerCollider(hit.collider) || hit.collider.isTrigger) continue;
            Vector3 normal = hit.normal;
            if (hit.collider is MeshCollider &&
                (Vector3.Dot(normal, up) < 0.65f ||
                 (lastStableGround.HasSupport &&
                  Vector3.Dot(normal, lastStableGround.Normal) < 0.8f)))
            {
                float rayLift = lift + body.Radius * 0.3f + config.GroundContactGap;
                if (Physics.Raycast(hit.point + up * rayLift, -up,
                    out RaycastHit face, rayLift * 2.25f,
                    config.GroundMask, QueryTriggerInteraction.Ignore) &&
                    face.collider == hit.collider &&
                    (face.point - hit.point).sqrMagnitude <= body.Radius * body.Radius * 1.5f)
                    normal = face.normal;
            }
            if (Vector3.Dot(normal, up) < config.MinimumSupportUpDot ||
                !IsValidSurface(hit.collider, normal, hit.point, body, radialUp, false))
                continue;

            float gap = hit.distance - lift - skin;
            if (gap < -config.GroundContactGap * 2f || gap > config.GroundProbeReach)
                continue;
            bool closer = !best.HasSupport || gap < best.Gap - config.GroundContactGap * 0.25f;
            bool coherent = best.HasSupport &&
                Mathf.Abs(gap - best.Gap) <= config.GroundContactGap * 0.25f &&
                lastStableGround.HasSupport &&
                Vector3.Dot(normal, lastStableGround.Normal) >
                    Vector3.Dot(best.Normal, lastStableGround.Normal);
            if (closer || coherent)
                best = new GroundInfo
                {
                    HasSupport = true, IsGrounded = gap <= config.GroundContactGap,
                    Normal = normal.normalized, Point = hit.point,
                    Gap = gap, Collider = hit.collider
                };
        }

        // Capsule casts cannot detect an overlap at their starting point.
        // One foot-axis ray serves as the fallback, not a second ground system.
        float rayStartHeight = body.Radius + config.GroundCastStart;
        Vector3 rayOrigin = body.FootAlong(up) + up * rayStartHeight;
        if (Physics.Raycast(rayOrigin, -up, out RaycastHit footHit,
            rayStartHeight + config.GroundProbeReach, config.GroundMask,
            QueryTriggerInteraction.Ignore) &&
            !IsPlayerCollider(footHit.collider) &&
            Vector3.Dot(footHit.normal, up) >= config.MinimumSupportUpDot &&
            IsValidSurface(footHit.collider, footHit.normal, footHit.point,
                body, radialUp, false))
        {
            float gap = Vector3.Dot(body.FootAlong(up) - footHit.point, up);
            if (gap >= -config.GroundContactGap * 2f &&
                gap <= config.GroundProbeReach &&
                (!best.HasSupport || gap < best.Gap - config.GroundContactGap * 0.1f))
                best = new GroundInfo
                {
                    HasSupport = true, IsGrounded = gap <= config.GroundContactGap,
                    Normal = footHit.normal.normalized, Point = footHit.point,
                    Gap = gap, Collider = footHit.collider
                };
        }
        return best;
    }

    /// <summary>
    /// Is this specific platform TOP still below the airborne player?
    /// Query its cached colliders directly, independently of dimension masks.
    /// This reports only presence: it never changes grounded state.
    /// </summary>
    public bool HasPlatformFloorBelow(PlatformOrientationSurface platform,
        Collider[] platformColliders, float maximumHeight)
    {
        CapsuleGeometry body = GetCapsuleGeometry();
        return HasPlatformFloorBelow(platform, platformColliders, body.Center,
            body.HalfHeight + config.GroundCastStart, maximumHeight);
    }

    internal static bool HasPlatformFloorBelow(PlatformOrientationSurface platform,
        Collider[] platformColliders, Vector3 center, float lift, float maximumHeight)
    {
        if (platform == null || !platform.isActiveAndEnabled ||
            platformColliders == null) return false;
        Vector3 up = platform.FloorUp;
        Ray ray = new Ray(center + up * lift, -up);
        float length = lift + Mathf.Max(0f, maximumHeight);
        for (int i = 0; i < platformColliders.Length; i++)
        {
            Collider candidate = platformColliders[i];
            if (candidate == null || !candidate.enabled || candidate.isTrigger ||
                candidate.GetComponentInParent<PlatformOrientationSurface>() != platform)
                continue;
            if (candidate.Raycast(ray, out RaycastHit hit, length) &&
                platform.TryGetFloorUp(hit.normal, hit.point, center, out _))
                return true;
        }
        return false;
    }

    // Same thresholds and calculation as the validated monolithic version.
    // The motor applies the returned VelocityChange in the same physics step.
    public Vector3 TryComputeGroundSnap(Vector3 velocity, float dt,
        Vector3 up, float gravityStrength, bool allowSnap)
    {
#if UNITY_EDITOR
        debugSnapGap = 0f;
#endif
        if (!config.EnableGroundSnapping || !allowSnap || currentGround.IsGrounded ||
            !currentGround.HasSupport || !lastStableGround.HasSupport ||
            lastStableGround.Collider == null)
            return Vector3.zero;
        if (Time.fixedTime - lastStableGroundTime > dt * 2.25f)
            return Vector3.zero;
        CapsuleGeometry body = GetCapsuleGeometry();
        Vector3 foot = body.FootAlong(up);
        float radius = body.Radius;
        float tangentSpeed = Vector3.ProjectOnPlane(velocity, up).magnitude;
        float reach = Mathf.Min(config.GroundProbeReach,
            radius * config.SnapRadiusFraction + tangentSpeed * dt);
        float gap = currentGround.Gap;
        if (gap <= config.GroundContactGap || gap > reach)
            return Vector3.zero;
        float lateralGap = Vector3.ProjectOnPlane(currentGround.Point - foot,
            up).magnitude;
        if (lateralGap > radius * 0.90f) return Vector3.zero;
        float separatingSpeed = Vector3.Dot(velocity, currentGround.Normal);
        float allowedSeparationSpeed = Mathf.Sqrt(
            Mathf.Max(0f, 2f * gravityStrength * reach));
        if (separatingSpeed > allowedSeparationSpeed * 0.5f) return Vector3.zero;
        if (Vector3.Dot(velocity, up) > allowedSeparationSpeed * 0.25f)
            return Vector3.zero;
        float desiredDownward = Mathf.Min(
            Mathf.Max(radius * config.SnapVelocityFactor,
                tangentSpeed * gap / Mathf.Max(radius, 0.001f)),
            Mathf.Sqrt(Mathf.Max(0f, 2f * gravityStrength * gap)) +
                tangentSpeed * 0.25f);
        float currentDownward = -Vector3.Dot(velocity, up);
        float delta = Mathf.Clamp(desiredDownward - currentDownward, 0f,
            gravityStrength * dt + radius * config.SnapVelocityFactor * dt);
        currentGround.IsGrounded = true;
        currentGround.FromSnap = true;
#if UNITY_EDITOR
        debugSnapGap = gap;
#endif
        return delta > 0f ? -up * delta : Vector3.zero;
    }

#if UNITY_EDITOR
    public void DrawGizmos(Vector3 up, Vector3 travelDirection)
    {
        if (!config.DebugGroundGeometry) return;
        CapsuleGeometry body = GetCapsuleGeometry();
        Gizmos.color = Color.cyan;
        Gizmos.DrawRay(body.Center, up * body.Radius * 2f);
        Gizmos.color = Color.yellow;
        Gizmos.DrawWireSphere(body.BottomCap, body.Radius);
        Gizmos.DrawWireSphere(body.TopCap, body.Radius);
        Gizmos.DrawLine(body.BottomCap, body.TopCap);
        if (currentGround.HasSupport)
        {
            Gizmos.color = currentGround.FromSnap ? Color.magenta :
                currentGround.IsGrounded ? Color.green : Color.yellow;
            Gizmos.DrawSphere(currentGround.Point, Mathf.Max(0.01f, body.Radius * 0.10f));
            Gizmos.DrawRay(currentGround.Point, currentGround.Normal * body.Radius);
        }
        Gizmos.color = Color.blue;
        Gizmos.DrawRay(body.Foot, travelDirection * body.Radius * 2f);
        if (debugSnapGap > 0f)
        {
            Gizmos.color = Color.magenta;
            Gizmos.DrawRay(body.Foot, -up * debugSnapGap);
        }
    }
#endif
}
