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

    private readonly CapsuleCollider capsule;
    private readonly PlayerGround ground;
    private readonly float standingHeight;
    private readonly Vector3 standingCenter;
    private readonly RaycastHit[] supportHits = new RaycastHit[24];
    private readonly Collider[] clearanceHits = new Collider[32];

    private Collider confirmedSupport;
    private int contactSteps;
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

    internal void Observe(Pose pose, Planet planet, Collider support, int worldMask)
    {
        if (!IsFixedFloor(support))
        {
            ResetContact();
            return;
        }

        if (support != confirmedSupport)
        {
            confirmedSupport = support;
            contactSteps = 0;
        }
        if (contactSteps < RequiredContactSteps && ++contactSteps < RequiredContactSteps)
            return;

        PlatformOrientationSurface surface = support.GetComponentInParent<PlatformOrientationSurface>();
        Vector3 up = surface != null ? surface.FloorUp : planet.GetUpDirection(pose.position);
        var candidate = new Pose(pose.position + up * SpawnLift, pose.rotation);
        if (!IsSafe(candidate, up, worldMask, support)) return;

        savedPose = candidate;
        savedUp = up;
        savedPlanet = planet;
    }

    internal bool TryGetPose(Planet planet, int worldMask, out Pose pose)
    {
        pose = savedPose;
        return savedPlanet != null && savedPlanet == planet && IsSafe(pose, savedUp, worldMask);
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
    }

    private bool IsSafe(Pose pose, Vector3 up, int worldMask, Collider requiredSupport = null)
    {
        Vector3 axis = pose.rotation * Vector3.up;
        if (Vector3.Dot(axis, up) < MinimumUprightDot) return false;

        Vector3 centerOffset = Vector3.Scale(standingCenter, capsule.transform.lossyScale);
        PlayerGround.CapsuleGeometry body = PlayerGround.CapsuleGeometry
            .FromCollider(capsule, standingHeight, standingCenter)
            .AtPose(pose.position + pose.rotation * centerOffset, axis);
        return HasFixedSupport(body, up, worldMask, requiredSupport) && HasClearance(body, up);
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

        Collider support = nearest.collider;
        if (!IsFixedFloor(support) || (requiredSupport != null && support != requiredSupport))
            return false;

        PlatformOrientationSurface surface = support.GetComponentInParent<PlatformOrientationSurface>();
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

    private static bool IsFixedFloor(Collider support) => support != null && support.enabled &&
        support.gameObject.activeInHierarchy && !support.isTrigger && support.attachedRigidbody == null &&
        support.GetComponentInParent<MovingPlatform>() == null &&
        support.GetComponentInParent<TemporaryPlatform>() == null && !IsHazard(support);

    private static bool IsHazard(Collider collider) =>
        collider.GetComponentInParent<Defeat>() != null || collider.GetComponentInParent<Spring>() != null;
}
