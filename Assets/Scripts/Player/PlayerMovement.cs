using UnityEngine;

/// <summary>
/// Stateful physics motor; does not read inputs or decide the controller JumpMode.
/// All Rigidbody motion and platform carrying is applied here in the order
/// specified by PlayerController.FixedUpdate.
/// </summary>
public sealed class PlayerMovement
{
    public struct Settings
    {
        public float GravityAlignmentSpeed, RotationSpeed, MoveSpeed;
        public float GroundAcceleration, GroundDeceleration, GroundTurnAcceleration;
        public float AirAcceleration, AirDeceleration, AirTurnAcceleration;
        public float CrouchSpeed, CrouchAcceleration, CrouchDeceleration, CrouchTurnAcceleration;
        public float MovementNormalBlendSpeed, MaxGroundGravityCompensation;
        public float LongJumpLateralAcceleration, LongJumpMaxLateralSpeed;
        public float LongJumpLateralDeceleration, LongJumpBrakeDeceleration;
        public float SpringGroundDeceleration, SpringBrakeDeceleration;
        public float SpringSteeringAcceleration, SpringMaxLateralSpeed;
        public float SpringExitSpeed, SpringMinimumDuration;
        public float SpringVerticalAngleTolerance;
        public float SpringVerticalAirAcceleration, SpringVerticalAirControlSpeed;
        public LayerMask GroundMask;
        public float GroundContactGap, GroundCastStart, MinimumSupportUpDot, PlatformFollowGap;
    }

    public Settings Config { get => config; set => config = value; }
    public MovingPlatform CurrentPlatform => currentPlatform;
    public Vector3 CurrentPlatformVelocity => currentPlatformVelocity;
#if UNITY_EDITOR
    public Vector3 DebugGroundTravelDirection => debugGroundTravelDirection;
#endif
    public Vector3 LongFacingForward => longFacingForward;
    // Long jumps launched from platforms keep the floor up while it remains below.
    public Vector3 LongJumpUp => longFrameUp;
    public Vector3 SpringUp => springFrameUp;

    private const float MinDirectionSqr = 0.0001f;
    private readonly Rigidbody rb;
    private readonly PlayerGround sensor;
    private readonly RaycastHit[] supportHits = new RaycastHit[24];
    private Settings config;
    private MovingPlatform currentPlatform;
    private Vector3 currentPlatformVelocity, previousPlatformVelocity;
    private Vector3 movementGroundNormal;
#if UNITY_EDITOR
    private Vector3 debugGroundTravelDirection;
#endif
    private Vector3 longForward, longRight, longFrameUp, longFacingForward;
    private Vector3 springHorizontalAxis, springFrameUp;
    private bool springVerticalLaunch;
    private bool longFrameTracksRadial;
    private float springElapsed;

    public PlayerMovement(Rigidbody rb, PlayerGround sensor)
    {
        this.rb = rb;
        this.sensor = sensor;
    }

    public void ResetAll()
    {
        ClearPlatformSupport();
        ResetGroundNormal();
        longForward = longRight = longFrameUp = longFacingForward = Vector3.zero;
        springHorizontalAxis = springFrameUp = Vector3.zero;
        springVerticalLaunch = false;
        longFrameTracksRadial = false;
        springElapsed = 0f;
    }

    public void ClearPlatformSupport()
    {
        currentPlatform = null;
        currentPlatformVelocity = previousPlatformVelocity = Vector3.zero;
    }

    public void ResetGroundNormal()
    {
        movementGroundNormal = Vector3.zero;
#if UNITY_EDITOR
        debugGroundTravelDirection = Vector3.zero;
#endif
    }

    public void ApplyGroundSnap(Vector3 correction)
    {
        if (correction.sqrMagnitude > 0f)
            rb.AddForce(correction, ForceMode.VelocityChange);
    }

    public void ApplyGravity(Vector3 acceleration) =>
        rb.AddForce(acceleration, ForceMode.Acceleration);

    public void ApplyJumpCut(float verticalSpeed, Vector3 up, float jumpCutMultiplier)
    {
        rb.AddForce(-up * verticalSpeed * (1f - jumpCutMultiplier),
            ForceMode.VelocityChange);
    }

    /// <summary>Rotate the actor to a surface-aware up vector; this does not alter gravity.</summary>
    public void UpdateFacing(Vector3 orientationUp, Vector3 desiredMove, Transform cameraTransform,
        bool longJump, float dt)
    {
        Vector3 heading = longJump ? longFacingForward
            : desiredMove.sqrMagnitude > MinDirectionSqr ? desiredMove.normalized
            : Vector3.ProjectOnPlane(rb.rotation * Vector3.forward, orientationUp);
        if (heading.sqrMagnitude < MinDirectionSqr)
            heading = Vector3.ProjectOnPlane(cameraTransform.forward, orientationUp);
        if (heading.sqrMagnitude < MinDirectionSqr)
            heading = Vector3.Cross(orientationUp, cameraTransform.right);
        if (heading.sqrMagnitude >= MinDirectionSqr)
        {
            Quaternion target = Quaternion.LookRotation(heading.normalized, orientationUp);
            float speed = longJump || desiredMove.sqrMagnitude <= MinDirectionSqr
                ? config.GravityAlignmentSpeed : config.RotationSpeed;
            rb.MoveRotation(Quaternion.RotateTowards(rb.rotation, target, speed * dt));
        }
    }

    public Vector3 UpdatePlatformSupport(bool grounded, bool samePlatform,
        MovingPlatform detectedPlatform, Vector3 detectedVelocity,
        Vector3 velocity, Vector3 up)
    {
        currentPlatform = grounded ? detectedPlatform : null;
        currentPlatformVelocity = currentPlatform != null ? detectedVelocity : Vector3.zero;
        if (grounded && currentPlatform != null)
        {
            if (samePlatform)
                velocity += Vector3.ProjectOnPlane(
                    currentPlatformVelocity - previousPlatformVelocity, up);
            float radialSpeed = Vector3.Dot(currentPlatformVelocity, up);
            velocity += up * (radialSpeed - Vector3.Dot(velocity, up));
            rb.linearVelocity = velocity;
        }
        previousPlatformVelocity = currentPlatformVelocity;
        return velocity;
    }

    public void StartSpringLaunch(Vector3 launch, Vector3 launchUp)
    {
        springFrameUp = launchUp;
        springVerticalLaunch = Vector3.Dot(launch.normalized, springFrameUp) >=
            Mathf.Cos(config.SpringVerticalAngleTolerance * Mathf.Deg2Rad);
        rb.linearVelocity = launch;
        rb.angularVelocity = Vector3.zero;
        springHorizontalAxis = springVerticalLaunch
            ? Vector3.zero : Vector3.ProjectOnPlane(launch, springFrameUp);
        if (springHorizontalAxis.sqrMagnitude > MinDirectionSqr)
            springHorizontalAxis.Normalize();
        else
            springHorizontalAxis = Vector3.zero;
        springElapsed = 0f;
    }

    public void AdvanceSpring(float dt, Vector3 up)
    {
        TransportSpringFrame(up);
        springElapsed += dt;
    }

    internal static float JumpTakeoffSpeed(float gravityStrength, float jumpHeight) =>
        Mathf.Sqrt(2f * gravityStrength * jumpHeight);

    /// <summary>
    /// Launch along the selected surface up. The supplied speed must be the
    /// current velocity projected onto that same axis, not radial velocity.
    /// </summary>
    public bool TryStartNormalJump(float speedAlongLaunchUp, Vector3 launchUp,
        float gravityStrength, float jumpHeight, bool jumpHeld,
        float jumpCutMultiplier, out bool jumpCutDone)
    {
        jumpCutDone = false;
        if (gravityStrength <= 0f || jumpHeight <= 0f) return false;
        float speed = JumpTakeoffSpeed(gravityStrength, jumpHeight);
        jumpCutDone = !jumpHeld;
        if (jumpCutDone) speed *= jumpCutMultiplier;
        rb.AddForce(launchUp * (speed - speedAlongLaunchUp), ForceMode.VelocityChange);
        return true;
    }

    public bool TryStartLongJump(Vector3 requested, Vector3 launchUp,
        bool followRadialUp, Vector3 cameraForward, float gravityStrength,
        float jumpHeight, float launchSpeed)
    {
        // Unlike terrain jumps, launches from a declared platform floor use
        // its normal for BOTH the vertical impulse and the tangent frame.
        Vector3 launchDirection = Vector3.ProjectOnPlane(requested, launchUp);
        if (gravityStrength <= 0f || jumpHeight <= 0f || launchSpeed <= 0f ||
            launchDirection.sqrMagnitude < MinDirectionSqr) return false;
        longForward = launchDirection.normalized;
        longFrameUp = launchUp.normalized;
        longFrameTracksRadial = followRadialUp;
        longRight = Vector3.Cross(longFrameUp, longForward).normalized;
        float takeoffSpeed = JumpTakeoffSpeed(gravityStrength, jumpHeight);
        Vector3 facing = Vector3.ProjectOnPlane(cameraForward, longFrameUp);
        longFacingForward = facing.sqrMagnitude > MinDirectionSqr
            ? facing.normalized : longForward;
        rb.linearVelocity = longForward * launchSpeed + longFrameUp * takeoffSpeed;
        return true;
    }
    public MovingPlatform FindPlatformUnderFeet(Vector3 up, bool jumpConsumed,
        bool wasGrounded, out PlayerGround.GroundInfo support)
    {
        support = default;
        if (sensor.CurrentGround.HasSupport && sensor.CurrentGround.Collider != null &&
            sensor.CurrentGround.Collider.enabled &&
            (config.GroundMask.value & (1 << sensor.CurrentGround.Collider.gameObject.layer)) != 0)
        {
            MovingPlatform platform = sensor.CurrentGround.Collider.GetComponentInParent<MovingPlatform>();
            if (platform != null && platform.isActiveAndEnabled)
            {
                support = sensor.CurrentGround;
                return platform;
            }
        }

        if (currentPlatform == null || !currentPlatform.isActiveAndEnabled ||
            jumpConsumed || !wasGrounded)
            return null;

        PlayerGround.CapsuleGeometry body = sensor.GetCapsuleGeometry();
        Vector3 foot = body.FootAlong(up);
        float radius = body.Radius;
        float lift = radius + config.GroundCastStart + config.PlatformFollowGap;
        float queryRadius = Mathf.Max(0.001f, radius * 0.20f);
        int count = Physics.SphereCastNonAlloc(
            foot + up * lift, queryRadius, -up, supportHits,
            lift + config.PlatformFollowGap + config.GroundContactGap, config.GroundMask,
            QueryTriggerInteraction.Ignore);
        float nearest = float.PositiveInfinity;
        for (int i = 0; i < count; i++)
        {
            RaycastHit hit = supportHits[i];
            if (sensor.IsPlayerCollider(hit.collider) || hit.collider.isTrigger ||
                Vector3.Dot(hit.normal, up) < config.MinimumSupportUpDot)
                continue;
            MovingPlatform platform = hit.collider.GetComponentInParent<MovingPlatform>();
            if (platform != currentPlatform || !platform.isActiveAndEnabled) continue;
            float gap = Vector3.Dot(foot - hit.point, up);
            if (gap < -config.GroundContactGap || gap > config.PlatformFollowGap + config.GroundContactGap ||
                gap >= nearest) continue;
            nearest = gap;
            support = new PlayerGround.GroundInfo
            {
                HasSupport = true, IsGrounded = gap <= config.GroundContactGap,
                FromContact = false, FromSnap = false, Point = hit.point,
                Normal = hit.normal.normalized, Gap = gap, Collider = hit.collider
            };
        }
        return support.HasSupport ? currentPlatform : null;
    }

    public void ApplyNormalMovement(Vector3 velocity, bool grounded, float dt,
        Vector3 platformVelocity, Vector3 input, Vector3 airControlUp, bool isCrouched,
        Vector3 gravity)
    {
        // Supported movement follows contact normals. While airborne, use
        // the same up reference as camera-relative input: radial on terrain,
        // or the last declared platform floor normal after leaving a platform.
        // Gravity direction is supplied by PlayerController.
        Vector3 planeNormal = airControlUp;
        if (grounded && sensor.CurrentGround.HasSupport)
        {
            Vector3 normal = sensor.CurrentGround.Normal;
            if (movementGroundNormal.sqrMagnitude > MinDirectionSqr &&
                Vector3.Dot(movementGroundNormal, normal) > 0.5f &&
                config.MovementNormalBlendSpeed > 0f)
                movementGroundNormal = Vector3.Slerp(movementGroundNormal,
                    normal, Mathf.Clamp01(config.MovementNormalBlendSpeed * dt));
            else
                movementGroundNormal = normal;
            planeNormal = movementGroundNormal;
        }
        else movementGroundNormal = Vector3.zero;
        Vector3 current = Vector3.ProjectOnPlane(velocity - platformVelocity, planeNormal);
        Vector3 direction = Vector3.ProjectOnPlane(input, planeNormal);
        if (direction.sqrMagnitude > MinDirectionSqr)
            direction = direction.normalized * Mathf.Clamp01(input.magnitude);
        else
            direction = Vector3.zero;
#if UNITY_EDITOR
        debugGroundTravelDirection = direction;
#endif

        Vector3 target = direction * (isCrouched && grounded ? config.CrouchSpeed : config.MoveSpeed);
        bool braking = target.sqrMagnitude < MinDirectionSqr;
        bool reversing = !braking && current.sqrMagnitude > 0.01f &&
                         Vector3.Dot(current, target) < 0f;
        float accel;
        if (!grounded)
            accel = braking ? config.AirDeceleration : reversing ? config.AirTurnAcceleration : config.AirAcceleration;
        else if (isCrouched)
            accel = braking ? config.CrouchDeceleration :
                    reversing ? config.CrouchTurnAcceleration : config.CrouchAcceleration;
        else
            accel = braking ? config.GroundDeceleration :
                    reversing ? config.GroundTurnAcceleration : config.GroundAcceleration;

        rb.AddForce(Vector3.ClampMagnitude(target - current, accel * dt),
            ForceMode.VelocityChange);

        if (grounded)
        {
            // In a supported state, gravity's tangential component would slide
            // the idle player down the slope. Cancel it only up to a finite
            // traction budget. No teleport, snap or positive normal force.
            Vector3 tangentGravity = Vector3.ProjectOnPlane(gravity, planeNormal);
            rb.AddForce(-Vector3.ClampMagnitude(tangentGravity,
                config.MaxGroundGravityCompensation), ForceMode.Acceleration);
        }
    }

    /// <summary>
    /// Reconnect the long jump frame to the planet when the player leaves
    /// the departure platform's footprint. The current momentum is untouched.
    /// </summary>
    public void ResumeRadialLongJumpFrame(Vector3 radialUp)
    {
        if (longFrameUp.sqrMagnitude > MinDirectionSqr)
        {
            longFrameTracksRadial = true;
            TransportLongJumpFrame(radialUp);
        }
    }

    public void TransportLongJumpFrame(Vector3 up)
    {
        if (!longFrameTracksRadial) return;
        if (longFrameUp.sqrMagnitude < MinDirectionSqr ||
            longForward.sqrMagnitude < MinDirectionSqr)
            return;

        Quaternion transport = Quaternion.FromToRotation(longFrameUp, up);
        Vector3 nextForward = Vector3.ProjectOnPlane(
            transport * longForward, up);
        Vector3 nextFacing = Vector3.ProjectOnPlane(
            transport * longFacingForward, up);
        if (nextForward.sqrMagnitude > MinDirectionSqr)
            longForward = nextForward.normalized;
        if (nextFacing.sqrMagnitude > MinDirectionSqr)
            longFacingForward = nextFacing.normalized;
        else
            longFacingForward = longForward;
        longRight = Vector3.Cross(up, longForward).normalized;
        longFrameUp = up;
    }

    public void ApplyLongJumpMovement(Vector3 velocity, float dt, Vector3 requested)
    {
        // Keep the original forward braking and limited lateral steering, but
        // measure them in the launch tangent frame (transported only for
        // terrain jumps), never in global XZ.
        float forwardInput = Vector3.Dot(requested, longForward);
        float lateralInput = Vector3.Dot(requested, longRight);
        Vector3 tangent = Vector3.ProjectOnPlane(velocity, longFrameUp);
        float forwardSpeed = Vector3.Dot(tangent, longForward);
        float lateralSpeed = Vector3.Dot(tangent, longRight);

        float forwardDelta = forwardInput < 0f && forwardSpeed > 0f
            ? -Mathf.Min(forwardSpeed,
                -forwardInput * config.LongJumpBrakeDeceleration * dt) : 0f;
        float targetLateral = lateralInput * config.LongJumpMaxLateralSpeed;
        float lateralAccel = Mathf.Abs(lateralInput) > 0.001f
            ? config.LongJumpLateralAcceleration : config.LongJumpLateralDeceleration;
        float lateralDelta = Mathf.MoveTowards(lateralSpeed, targetLateral,
            lateralAccel * dt) - lateralSpeed;

        Vector3 change = longForward * forwardDelta + longRight * lateralDelta;
        if (change.sqrMagnitude > 0f)
            rb.AddForce(change, ForceMode.VelocityChange);
        // Rotation is handled by the shared planetary alignment block, which
        // uses longFacingForward instead of current input while Long Jumping.
    }

    private void TransportSpringFrame(Vector3 up)
    {
        if (springFrameUp.sqrMagnitude < MinDirectionSqr) return;
        Quaternion transport = Quaternion.FromToRotation(springFrameUp, up);
        if (springHorizontalAxis.sqrMagnitude > MinDirectionSqr)
        {
            Vector3 rotated = Vector3.ProjectOnPlane(transport * springHorizontalAxis,
                up);
            if (rotated.sqrMagnitude > MinDirectionSqr)
                springHorizontalAxis = rotated.normalized;
        }
        springFrameUp = up;
    }

    public bool ApplySpringMovement(Vector3 velocity, bool grounded, float dt,
        Vector3 supportVelocity, Vector3 input)
    {
        // Air control stays tangent to the Spring's radial frame.
        Vector3 relative = Vector3.ProjectOnPlane(velocity - supportVelocity, springFrameUp);
        input = Vector3.ProjectOnPlane(input, springFrameUp);
        Vector3 change = Vector3.zero;

        if (springVerticalLaunch)
        {
            if (!grounded)
            {
                // Vertical-only launch has full camera-relative air steering.
                // Releasing movement input preserves velocity acquired in flight.
                if (input.sqrMagnitude > MinDirectionSqr)
                {
                    Vector3 desired = Vector3.ClampMagnitude(
                        input * config.SpringVerticalAirControlSpeed, config.SpringVerticalAirControlSpeed);
                    change = Vector3.ClampMagnitude(desired - relative,
                        config.SpringVerticalAirAcceleration * dt);
                }
            }
            else
            {
                // If a purely vertical spring lands, return to the usual gentle
                // spring ground braking until normal movement takes over.
                Vector3 desired = Vector3.ClampMagnitude(
                    input * config.SpringVerticalAirControlSpeed, config.SpringVerticalAirControlSpeed);
                float accel = input.sqrMagnitude > MinDirectionSqr
                    ? config.SpringVerticalAirAcceleration : config.SpringGroundDeceleration;
                change = Vector3.ClampMagnitude(desired - relative, accel * dt);
            }
        }
        else if (springHorizontalAxis.sqrMagnitude > MinDirectionSqr)
        {
            // Forward speed is never overwritten by normal walking speed.
            float forwardSpeed = Vector3.Dot(relative, springHorizontalAxis);
            Vector3 lateral = relative - springHorizontalAxis * forwardSpeed;
            Vector3 requestedLateral = Vector3.ProjectOnPlane(input, springHorizontalAxis);
            requestedLateral = Vector3.ClampMagnitude(requestedLateral * config.SpringMaxLateralSpeed,
                config.SpringMaxLateralSpeed);
            change += Vector3.ClampMagnitude(requestedLateral - lateral,
                config.SpringSteeringAcceleration * dt);

            // Like Long Jump: holding the direction opposite to the launch
            // progressively brakes the forward component, including in mid-air.
            // No input does NOT cause mid-air braking. The original gentle ground
            // drag remains, so horizontal pads still slow naturally on the floor.
            float backwardInput = Mathf.Max(0f,
                -Vector3.Dot(input, springHorizontalAxis));
            if (forwardSpeed > 0f)
            {
                float braking = backwardInput > 0f
                    ? config.SpringBrakeDeceleration * backwardInput
                    : (grounded ? config.SpringGroundDeceleration : 0f);
                float nextForward = Mathf.MoveTowards(forwardSpeed, 0f, braking * dt);
                change += springHorizontalAxis * (nextForward - forwardSpeed);
            }
        }
        else
        {
            // Fallback for a degenerate launch axis; do not alter the normal
            // spring path for non-vertical angles.
            Vector3 desired = Vector3.ClampMagnitude(input * config.SpringMaxLateralSpeed,
                config.SpringMaxLateralSpeed);
            change = Vector3.ClampMagnitude(desired - relative,
                config.SpringSteeringAcceleration * dt);
        }

        if (change.sqrMagnitude > 0f)
            rb.AddForce(change, ForceMode.VelocityChange);

        // The shared radial alignment block already handles spring facing.

        // A horizontal launch remains active while gliding on a floor. An aerial
        // launch remains active until it has actually landed.
        if (!grounded || springElapsed < config.SpringMinimumDuration)
            return false;

        float afterChangeForward = springHorizontalAxis.sqrMagnitude > MinDirectionSqr
            ? Mathf.Max(0f, Vector3.Dot(relative + change, springHorizontalAxis))
            : 0f;
        if (afterChangeForward > config.SpringExitSpeed)
            return false;

        springHorizontalAxis = Vector3.zero;
        springFrameUp = Vector3.zero;
        springVerticalLaunch = false;
        springElapsed = 0f;
        return true;
    }
}
