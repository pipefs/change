using UnityEngine;

/// <summary>Records a recent standing pose supported by fixed, safe ground.</summary>
internal sealed class PlayerSafeRespawn
{
    private const int RequiredContactSteps = 3;
    private const float SpawnLift = 0.04f;
    private const float SupportReach = 0.10f;
    private const float MinimumFloorDot = 0.5f;
    private const float MinimumUprightDot = 0.95f;
    private const float HazardMargin = 0.04f;
    private const float MaxEdgeShiftInRadii = 0.75f;
    private const int EdgeSearchSteps = 4;
    private const int EdgeSearchDirections = 8;
    private const int EdgeRefinementSteps = 3;

    private readonly CapsuleCollider capsule;
    private readonly PlayerGround ground;
    private readonly float standingHeight;
    private readonly Vector3 standingCenter;
    private readonly RaycastHit[] supportHits = new RaycastHit[24];
    private readonly Collider[] clearanceHits = new Collider[32];

    private Collider confirmedSupport;
    private int contactSteps;
    private Collider savedSupport;
    private Planet savedPlanet;
    private Pose savedPose;
    private Vector3 savedUp;

    internal PlayerSafeRespawn(CapsuleCollider capsule, PlayerGround ground,
        float standingHeight, Vector3 standingCenter)
    {
        this.capsule = capsule;
        this.ground = ground;
        this.standingHeight = standingHeight;
        this.standingCenter = standingCenter;
    }

    internal void Observe(Pose pose, Planet planet, PlayerGround.GroundInfo contact, int worldMask,
        DimensionManager dimensions)
    {
        Collider support = contact.Collider;
        if (!IsEligibleFloor(support, dimensions))
        {
            ResetContact();
            return;
        }

        if (support != confirmedSupport)
        {
            confirmedSupport = support;
            contactSteps = 0;
        }
        if (contactSteps < RequiredContactSteps) contactSteps++;
        if (contactSteps < RequiredContactSteps) return;

        PlatformOrientationSurface surface = support.GetComponentInParent<PlatformOrientationSurface>();
        Vector3 up = surface != null ? surface.FloorUp : planet.GetUpDirection(pose.position);
        if (Vector3.Dot(pose.rotation * Vector3.up, up) < MinimumUprightDot) return;

        var candidate = new Pose(pose.position + up * SpawnLift, pose.rotation);
        PlayerGround.CapsuleGeometry body = StandingCapsuleAt(candidate);
        if (HasFixedSupport(body, up, worldMask, support))
        {
            if (!HasClearance(body, up)) return;
        }
        else
        {
            Vector3 inward = Vector3.ProjectOnPlane(contact.Point - body.Center, up);
            if (inward.sqrMagnitude < 0.000001f)
                inward = Vector3.ProjectOnPlane(pose.rotation * Vector3.forward, up);
            if (!TryFindEdgeShift(body, up, inward.normalized, worldMask, support, out Vector3 shift))
                return;
            candidate.position += shift;
        }

        savedPose = candidate;
        savedUp = up;
        savedPlanet = planet;
        savedSupport = support;
    }

    internal bool TryGetPose(Planet planet, int worldMask, DimensionManager dimensions, out Pose pose)
    {
        pose = savedPose;
        if (savedPlanet == null || savedPlanet != planet || !IsEligibleFloor(savedSupport, dimensions))
            return false;

        PlayerGround.CapsuleGeometry body = StandingCapsuleAt(pose);
        return HasFixedSupport(body, savedUp, worldMask, savedSupport) && HasClearance(body, savedUp);
    }

    internal void ResetContact()
    {
        confirmedSupport = null;
        contactSteps = 0;
    }

    internal void Clear()
    {
        ResetContact();
        savedPlanet = null;
        savedSupport = null;
    }

    private PlayerGround.CapsuleGeometry StandingCapsuleAt(Pose pose)
    {
        Vector3 centerOffset = Vector3.Scale(standingCenter, capsule.transform.lossyScale);
        return PlayerGround.CapsuleGeometry
            .FromCollider(capsule, standingHeight, standingCenter)
            .AtPose(pose.position + pose.rotation * centerOffset, pose.rotation * Vector3.up);
    }

    private bool TryFindEdgeShift(PlayerGround.CapsuleGeometry body, Vector3 up, Vector3 inward,
        int worldMask, Collider support, out Vector3 shift)
    {
        float step = body.Radius * MaxEdgeShiftInRadii / EdgeSearchSteps;
        Quaternion turn = Quaternion.AngleAxis(360f / EdgeSearchDirections, up);
        shift = default;
        for (int ring = 1; ring <= EdgeSearchSteps; ring++)
        {
            float distance = ring * step;
            float shortest = float.PositiveInfinity;
            Vector3 direction = inward;
            for (int i = 0; i < EdgeSearchDirections; i++, direction = turn * direction)
            {
                if (!IsEdgeShiftSafe(body, up, direction * distance, worldMask, support))
                    continue;

                // Keep the shortest confirmed shift along this direction.
                float low = distance - step;
                float high = distance;
                for (int attempt = 0; attempt < EdgeRefinementSteps; attempt++)
                {
                    float half = (low + high) * 0.5f;
                    if (IsEdgeShiftSafe(body, up, direction * half, worldMask, support)) high = half;
                    else low = half;
                }

                if (high >= shortest) continue;
                shortest = high;
                shift = direction * high;
            }
            if (shift != Vector3.zero) return true;
        }
        return false;
    }

    private bool IsEdgeShiftSafe(PlayerGround.CapsuleGeometry body, Vector3 up, Vector3 shift,
        int worldMask, Collider support)
    {
        PlayerGround.CapsuleGeometry shifted = body.AtPose(body.Center + shift, body.AxisUp);
        return HasFixedSupport(shifted, up, worldMask, support) && HasClearance(shifted, up);
    }

    private bool HasFixedSupport(PlayerGround.CapsuleGeometry body, Vector3 up,
        int worldMask, Collider requiredSupport)
    {
        float distance = body.ExtentAlong(up) + SupportReach;
        int count = Physics.RaycastNonAlloc(body.Center, -up, supportHits, distance,
            worldMask, QueryTriggerInteraction.Ignore);
        if (count == supportHits.Length) return false;

        RaycastHit nearest = default;
        float nearestDistance = float.PositiveInfinity;
        for (int i = 0; i < count; i++)
        {
            RaycastHit hit = supportHits[i];
            if (hit.distance >= nearestDistance || !CanTouchPlayer(hit.collider)) continue;
            nearest = hit;
            nearestDistance = hit.distance;
        }

        if (nearest.collider != requiredSupport) return false;

        PlatformOrientationSurface surface = requiredSupport.GetComponentInParent<PlatformOrientationSurface>();
        return surface == null
            ? Vector3.Dot(nearest.normal, up) >= MinimumFloorDot
            : surface.isActiveAndEnabled &&
              surface.TryGetFloorUp(nearest.normal, nearest.point, body.Center, out Vector3 floorUp) &&
              Vector3.Dot(floorUp, up) >= MinimumUprightDot;
    }

    private bool HasClearance(PlayerGround.CapsuleGeometry body, Vector3 up)
    {
        int count = Physics.OverlapCapsuleNonAlloc(body.BottomCap, body.TopCap, body.Radius,
            clearanceHits, Physics.AllLayers, QueryTriggerInteraction.Ignore);
        if (count == clearanceHits.Length) return false;
        for (int i = 0; i < count; i++)
            if (CanTouchPlayer(clearanceHits[i])) return false;

        // Check the space below the spawned capsule as it settles onto the floor.
        count = Physics.OverlapCapsuleNonAlloc(body.BottomCap - up * SupportReach, body.TopCap, body.Radius + HazardMargin,
            clearanceHits, Physics.AllLayers, QueryTriggerInteraction.Collide);
        if (count == clearanceHits.Length) return false;
        for (int i = 0; i < count; i++)
        {
            Collider other = clearanceHits[i];
            if (CanTouchPlayer(other) && other.isTrigger && IsHazard(other)) return false;
        }
        return true;
    }

    private bool CanTouchPlayer(Collider other) => !ground.IsPlayerCollider(other) &&
        !Physics.GetIgnoreLayerCollision(capsule.gameObject.layer, other.gameObject.layer) &&
        !Physics.GetIgnoreCollision(capsule, other);

    private static bool IsEligibleFloor(Collider support, DimensionManager dimensions) => support != null && support.enabled &&
        support.gameObject.activeInHierarchy && !support.isTrigger && support.attachedRigidbody == null &&
        (dimensions == null || !dimensions.IsInDimensionHierarchy(support.transform)) &&
        support.GetComponentInParent<MovingPlatform>() == null &&
        support.GetComponentInParent<TemporaryPlatform>() == null && !IsHazard(support);

    private static bool IsHazard(Collider collider) =>
        collider.GetComponentInParent<Defeat>() != null || collider.GetComponentInParent<Spring>() != null;
}
