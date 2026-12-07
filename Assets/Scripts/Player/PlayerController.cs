using UnityEngine;
using UnityEngine.InputSystem;

[RequireComponent(typeof(Rigidbody), typeof(CapsuleCollider))]
public class PlayerController : MonoBehaviour
{
    private enum JumpMode { None, Normal, Long, Spring }

    [Header("Planetary Gravity Demo")]
    [SerializeField] private Planet planetGravity;
    [SerializeField, Min(0f)] private float gravityAlignmentSpeed = 720f;
    [SerializeField, Min(0f)] private float groundOrientationSpeed = 360f;
    [Header("Surface Orientation")]
    [SerializeField, Min(0f)] private float surfaceOrientationTransitionTime = 0.35f;
    [SerializeField, Min(0.5f)] private float platformAirGravityReach = 12f;
    [SerializeField] private LayerMask planetTerrainMask;
    [SerializeField] private bool findPlanetAutomatically = true;

    /// <summary>Radial up of the planet, independent of the active platform gravity.</summary>
    public Vector3 UpDirection { get; private set; } = Vector3.up;
    /// <summary>Physical gravity direction inverted: platform floor or planetary radial.</summary>
    public Vector3 GravityUpDirection => PlatformUp;
    /// <summary>Up used by player rotation and the orbit camera. Follows radial
    /// gravity on planet terrain and follows the platform normal while on or
    /// above its floor. Outside that area it returns to radial up.</summary>
    public Vector3 OrientationUp { get; private set; } = Vector3.up;
    /// <summary>True while platform orientation is active (also during a jump from a platform).</summary>
    public bool UsingPlatformOrientation => currentPlatformFloor != null;
    public Planet GravitySource => planetGravity;
    /// <summary>True while a PlanetTransfer owns this Rigidbody.</summary>
    public bool IsTransferring { get; private set; }
    public bool CanBeginPlanetTransfer => isActiveAndEnabled && rb != null &&
        sensor != null && motor != null && !IsTransferring &&
        !rb.isKinematic && Time.time >= nextTransferAllowedTime;
    public bool IsOnPlanetaryGround => sensor != null && sensor.CurrentGround.IsGrounded && !jumpConsumed;
    public bool IsGroundSnapping => sensor != null && sensor.CurrentGround.FromSnap && !jumpConsumed;
    public bool IsPlanetaryLongJumping => jumpMode == JumpMode.Long;
    /// <summary>True while a Spring owns the launch; its own boing covers the audio.</summary>
    public bool IsPlanetarySpringJumping => jumpMode == JumpMode.Spring;
    public Vector3 PlanetaryGroundNormal => sensor != null && sensor.CurrentGround.HasSupport ? sensor.CurrentGround.Normal : UpDirection;

    // Movement facts for visual systems. The controller does not know about Animator states.
    public bool IsCrouched => isCrouched;
    public bool IsJumpAnimationActive => jumpMode == JumpMode.Normal ||
        jumpMode == JumpMode.Long || (jumpMode == JumpMode.Spring && jumpConsumed);

    /// <summary>
    /// Vertical reference for visual ascent/fall detection. Matches the launch
    /// frame of normal jumps, long jumps and springs; gravity follows the floor
    /// only while its walkable top remains below the airborne player.
    /// </summary>
    public Vector3 AnimationUpDirection
    {
        get
        {
            Vector3 axis = jumpMode == JumpMode.Normal ? NormalJumpUp :
                jumpMode == JumpMode.Long && motor != null ? motor.LongJumpUp :
                jumpMode == JumpMode.Spring && motor != null ? motor.SpringUp : OrientationUp;
            return axis.sqrMagnitude > 0.0001f ? axis.normalized : UpDirection;
        }
    }

    /// <summary>
    /// Ground movement speed relative to the supporting platform. Used only by
    /// visual animation so a stationary passenger does not play Walk.
    /// </summary>
    public float GroundRelativeSpeed
    {
        get
        {
            if (rb == null) return 0f;
            Vector3 supportVelocity = IsOnPlanetaryGround && motor != null
                ? motor.CurrentPlatformVelocity : Vector3.zero;
            return Vector3.ProjectOnPlane(rb.linearVelocity - supportVelocity,
                OrientationUp).magnitude;
        }
    }

    public event System.Action PlanetaryMovementStateChanged;
    public event System.Action PlanetaryJumpStarted;
    public event System.Action PlanetaryLanded;
    internal event System.Action<Pose, Pose> SpringTeleported;
    /// <summary>Raised after the player's active Planet changes.</summary>
    public event System.Action<Planet> PlanetChanged;

    [Header("Input")]
    [SerializeField] private InputActionReference moveAction;
    [SerializeField] private InputActionReference jumpAction;
    [SerializeField] private InputActionReference crouchAction;

    [Header("Movement")]
    [SerializeField] private Transform cameraTransform;
    [SerializeField, Min(0f)] private float rotationSpeed = 720f;
    [SerializeField, Min(0f)] private float moveSpeed = 6f;
    [SerializeField, Min(0f)] private float groundAcceleration = 35f;
    [SerializeField, Min(0f)] private float groundDeceleration = 45f;
    [SerializeField, Min(0f)] private float groundTurnAcceleration = 55f;
    [SerializeField, Min(0f)] private float airAcceleration = 15f;
    [SerializeField, Min(0f)] private float airDeceleration = 5f;
    [SerializeField, Min(0f)] private float airTurnAcceleration = 20f;

    [Header("Crouch")]
    [SerializeField, Min(0f)] private float crouchSpeed = 2.5f;
    [SerializeField, Min(0f)] private float crouchAcceleration = 25f;
    [SerializeField, Min(0f)] private float crouchDeceleration = 30f;
    [SerializeField, Min(0f)] private float crouchTurnAcceleration = 35f;
    [SerializeField] private Vector3 crouchSize = new(1f, 0.6f, 1f);
    [SerializeField] private Vector3 crouchCenterOffset;
    [SerializeField] private LayerMask ceilingMask = ~0;
    [SerializeField, Min(0f)] private float standClearanceSkin = 0.02f;

    [Header("Ground Detection")]
    [SerializeField] private LayerMask groundMask;

    [Header("Ground Geometry - Experimental Stage 1")]
    [SerializeField, Range(0.01f, 0.5f)] private float minimumSupportUpDot = 0.10f;
    [SerializeField, Min(0.001f)] private float groundContactGap = 0.06f;
    [SerializeField, Min(0.01f)] private float groundCastStart = 0.12f;
    [SerializeField, Min(0f)] private float groundProbeReach = 0.20f;
    [SerializeField, Min(0f)] private float maxGroundGravityCompensation = 35f;
#if UNITY_EDITOR
    [SerializeField] private bool debugGroundGeometry = true;
#endif

    [Header("Ground Geometry - Experimental Stage 2")]
    [SerializeField] private bool enableGroundSnapping = true;
    [SerializeField, Range(0.05f, 1.5f)] private float snapRadiusFraction = 0.60f;
    [SerializeField, Min(0.05f)] private float snapVelocityFactor = 1.25f;
    [SerializeField, Min(0f)] private float movementNormalBlendSpeed = 18f;

    [Header("Planetary Physics Diagnostics - Jump Hotfix")]
    [SerializeField] private bool useContinuousCollisionForStaticMesh = true;
    [SerializeField] private bool warnUnexpectedPhysicsDisplacement = true;

    [Header("Moving Platforms")]
    [SerializeField, Min(0f)] private float platformFollowGap = 0.10f;

    [Header("Normal Jump")]
    [SerializeField, Min(0f)] private float jumpHeight = 1.5f;
    [SerializeField, Min(0f)] private float coyoteTime = 0.1f;
    [SerializeField, Min(0f)] private float jumpBufferTime = 0.12f;
    [SerializeField, Range(0f, 1f)] private float jumpCutMultiplier = 0.5f;
    [SerializeField, Min(1f)] private float fallGravityMultiplier = 1.6f;
    [SerializeField, Range(0f, 1f)] private float apexGravityMultiplier = 0.6f;
    [SerializeField, Min(0f)] private float apexVelocityThreshold = 1f;

    [Header("Long Jump - Planetary Experimental Stage 3")]
    [SerializeField] private bool enablePlanetaryLongJump = true;
    [SerializeField, Range(0f, 1f)] private float longJumpMinMoveInput = 0.1f;
    [SerializeField, Min(0f)] private float longJumpLaunchSpeed = 9f;
    [SerializeField, Min(0f)] private float longJumpHeight = 0.9f;
    [SerializeField, Min(1f)] private float longJumpFallGravityMultiplier = 1.3f;
    [SerializeField, Min(0f)] private float longJumpLateralAcceleration = 8f;
    [SerializeField, Min(0f)] private float longJumpMaxLateralSpeed = 2.5f;
    [SerializeField, Min(0f)] private float longJumpLateralDeceleration = 12f;
    [SerializeField, Min(0f)] private float longJumpBrakeDeceleration = 8f;

    [Header("Dimensional Spring")]
    [SerializeField, Min(0f)] private float springGroundDeceleration = 3f;
    [SerializeField, Min(0f)] private float springBrakeDeceleration = 8f;
    [SerializeField, Min(0f)] private float springSteeringAcceleration = 5f;
    [SerializeField, Min(0f)] private float springMaxLateralSpeed = 2.5f;
    [SerializeField, Min(0f)] private float springExitSpeed = 6f;
    [SerializeField, Min(0f)] private float springMinimumDuration = 0.15f;

    [Header("Dimensional Spring - Vertical Launch Only")]
    [SerializeField, Range(0f, 20f)] private float springVerticalAngleTolerance = 5f;
    [SerializeField, Min(0f)] private float springVerticalAirAcceleration = 14f;
    [SerializeField, Min(0f)] private float springVerticalAirControlSpeed = 5f;

    private const float GroundedVerticalTolerance = 0.05f;
    private const float SpringUpwardTakeoffThreshold = 0.2f;
    private const float TakeoffFallbackDuration = 0.15f;
    private const float PlatformAirGravityExitDelay = 0.12f;
    private const int MinimumAirborneStepsForLandingPulse = 3;
    private const float MinDirectionSqr = 0.0001f;

    private readonly Collider[] standHits = new Collider[32];
    private Spring pendingSpring, conflictingSpring;
    private Rigidbody rb;
    private Vector2 moveInput;

    private bool crouchHeld;
    private bool isCrouched;
    private bool jumpHeld;
    private bool jumpReleased;
    private bool jumpCutDone;
    private bool jumpConsumed;
    private bool leftGroundSinceJump;
    private bool wasGrounded;
    private bool bufferedLongJump;

    private float coyoteTimer;
    private float jumpBufferTimer;
    private float takeoffElapsed;
    private Vector3 bufferedLongJumpDirection;
    private JumpMode jumpMode;
    // Only normal jumps launched from platforms use a fixed takeoff axis.
    // Planet-terrain jumps continue using the changing radial UpDirection.
    private Vector3 normalJumpPlatformUp;
    private Vector3 NormalJumpUp => jumpMode == JumpMode.Normal &&
        normalJumpPlatformUp.sqrMagnitude > MinDirectionSqr
        ? normalJumpPlatformUp : UpDirection;
    private CapsuleCollider capsuleCollider;
    private Vector3 standingCapsuleCenter;
    private float standingCapsuleHeight;
    private float standingCapsuleRadius;
    private Vector3 lastPhysicsPosition, lastPhysicsVelocity;
    private bool hasPreviousPhysicsSample;
    private float nextDisplacementWarningTime;
    private int airborneFixedSteps;
    private bool hadConfirmedAirborneDisplacement;

    // One Unity behaviour owns the fixed-step order and all Inspector values.
    // Sensor and motor are ordinary C# objects, without their own Update loops.
    private PlayerGround sensor;
    private PlayerSafeRespawn safeRespawn;
    private PlayerMovement motor;

    // One surface reference governs gravity, orientation and airborne takeoff.
    // Cache its colliders once so air checks are independent of dimension masks.
    private PlatformOrientationSurface currentPlatformFloor;
    private Collider[] platformFloorColliders;
    private float timeWithoutPlatformFloor;
    private Vector3 PlatformUp => currentPlatformFloor != null
        ? currentPlatformFloor.FloorUp : UpDirection;
    // Blend only when the SURFACE TYPE changes; normal radial movement and
    // movement along a platform keep their original angular-speed behavior.
    private bool transitioningSurfaceOrientation;
    private float surfaceOrientationTransitionElapsed;
    private Vector3 surfaceOrientationTransitionStart = Vector3.up;

    // These values are only modified by the transfer lifecycle, never by normal movement.
    private bool previousTransferKinematic;
    private bool previousTransferCollisions;
    private RigidbodyInterpolation previousTransferInterpolation;
    private RigidbodyConstraints previousTransferConstraints;
    private bool restoreDimensionSwitcher;
    private DimensionSwitcher dimensionSwitcher;
    private Vector3 transferDeparturePosition;
    private Quaternion transferDepartureRotation;
    private float nextTransferAllowedTime;

    private void Awake()
    {
        rb = GetComponent<Rigidbody>();
        dimensionSwitcher = GetComponent<DimensionSwitcher>();
        capsuleCollider = GetComponent<CapsuleCollider>();
        if (capsuleCollider == null || !capsuleCollider.enabled)
        {
            Debug.LogError("PlayerController requires an enabled CapsuleCollider.", this);
            enabled = false;
            return;
        }
        if (capsuleCollider.direction != 1)
        {
            Debug.LogError("The planetary CapsuleCollider must have Direction = Y to match the player's local up axis.", this);
            enabled = false;
            return;
        }
        standingCapsuleHeight = capsuleCollider.height;
        standingCapsuleRadius = capsuleCollider.radius;
        standingCapsuleCenter = capsuleCollider.center;
        if (planetGravity == null && findPlanetAutomatically)
            planetGravity = FindFirstObjectByType<Planet>();
        if (planetGravity != null)
            OrientationUp = UpDirection = planetGravity.GetUpDirection(rb.position);
        ResetSurfaceFrame();
        rb.useGravity = false;
        rb.constraints |= RigidbodyConstraints.FreezeRotation;
        rb.angularVelocity = Vector3.zero;
        // The planet is a static non-convex MeshCollider. CCD reduces the chance
        // of passing through its triangles during airborne physics integration.
        // Do not silently override ContinuousSpeculative / ContinuousDynamic.
        if (useContinuousCollisionForStaticMesh &&
            rb.collisionDetectionMode == CollisionDetectionMode.Discrete)
            rb.collisionDetectionMode = CollisionDetectionMode.Continuous;

        if (cameraTransform == null && Camera.main != null)
            cameraTransform = Camera.main.transform;
        if (planetGravity == null)
            Debug.LogWarning("PlayerController needs a Planet reference.", this);
        sensor = new PlayerGround(rb, capsuleCollider, planetGravity);
        safeRespawn = new PlayerSafeRespawn(capsuleCollider, sensor, standingCapsuleHeight, standingCapsuleCenter);
        motor = new PlayerMovement(rb, sensor);
        ApplyRuntimeSettings();
    }

    private void Start()
    {
        if (GameManager.Instance != null)
            GameManager.Instance.SetStartingPoint(rb.position, rb.rotation);
    }

    private void OnEnable()
    {
        // A respawn can move the player while this component is disabled.
        if (planetGravity != null && rb != null)
            OrientationUp = UpDirection = planetGravity.GetUpDirection(rb.position);
        ResetSurfaceFrame();
        if (moveAction != null) moveAction.action.Enable();
        if (jumpAction != null) jumpAction.action.Enable();
        if (crouchAction != null) crouchAction.action.Enable();
        PlanetaryMovementStateChanged?.Invoke();
    }

    private void OnDisable()
    {
        safeRespawn?.ResetContact();
        // A respawn or external disable must cancel an in-progress trip first.
        // GameManager owns DimensionSwitcher while respawning, so do not re-enable it here.
        if (IsTransferring)
            CancelPlanetTransfer(false);
        if (moveAction != null) moveAction.action.Disable();
        if (jumpAction != null) jumpAction.action.Disable();
        if (crouchAction != null) crouchAction.action.Disable();
        moveInput = Vector2.zero;
        crouchHeld = jumpHeld = jumpReleased = false;
        // Restore standing dimensions before a disable/respawn.
        if (isCrouched && capsuleCollider != null)
        {
            capsuleCollider.height = standingCapsuleHeight;
            capsuleCollider.radius = standingCapsuleRadius;
            capsuleCollider.center = standingCapsuleCenter;
            isCrouched = false;
        }
        jumpCutDone = jumpConsumed = leftGroundSinceJump = false;
        wasGrounded = bufferedLongJump = false;
        coyoteTimer = jumpBufferTimer = takeoffElapsed = 0f;
        bufferedLongJumpDirection = Vector3.zero;
        jumpMode = JumpMode.None;
        normalJumpPlatformUp = Vector3.zero;
        ResetSurfaceFrame();
        airborneFixedSteps = 0;
        hadConfirmedAirborneDisplacement = false;
        hasPreviousPhysicsSample = false;
        transitioningSurfaceOrientation = false;
        surfaceOrientationTransitionElapsed = 0f;
        pendingSpring = conflictingSpring = null;
        motor?.ResetAll();
        sensor?.Reset();
    }

    private void Update()
    {
        if (GameManager.GameplayControlsBlocked || IsTransferring || moveAction == null || jumpAction == null) return;

        moveInput = Vector2.ClampMagnitude(moveAction.action.ReadValue<Vector2>(), 1f);
        bool crouchNow = crouchAction != null && crouchAction.action.IsPressed();

        crouchHeld = crouchNow;
        jumpHeld = jumpAction.action.IsPressed();

        if (jumpMode != JumpMode.Spring && jumpAction.action.WasPressedThisFrame())
        {
            jumpBufferTimer = Mathf.Max(jumpBufferTime, Time.fixedDeltaTime);
            // Match PlayerController's Long Jump input contract: crouch + jump
            // while MOVING, regardless of existing Rigidbody speed. Capture
            // input at press time so jump buffering does not alter direction.
            Vector3 requestedLongJump = CameraMoveDirection();
            bufferedLongJump = enablePlanetaryLongJump && crouchNow &&
                (isCrouched || wasGrounded) &&
                requestedLongJump.sqrMagnitude >=
                    longJumpMinMoveInput * longJumpMinMoveInput;
            bufferedLongJumpDirection = bufferedLongJump
                ? requestedLongJump : Vector3.zero;
        }
        if (jumpAction.action.WasReleasedThisFrame())
            jumpReleased = true;
    }

    // Runtime configuration is copied from the existing serialized fields. No
    // prefab/scene migration is needed; live Inspector edits still take effect.
    private void ApplyRuntimeSettings()
    {
        if (sensor == null || motor == null) return;
        sensor.Configure(new PlayerGround.Settings
        {
            GroundMask = groundMask,
            MinimumSupportUpDot = minimumSupportUpDot,
            GroundContactGap = groundContactGap,
            GroundCastStart = groundCastStart,
            GroundProbeReach = groundProbeReach,
            EnableGroundSnapping = enableGroundSnapping,
            SnapRadiusFraction = snapRadiusFraction,
            SnapVelocityFactor = snapVelocityFactor,
#if UNITY_EDITOR
            DebugGroundGeometry = debugGroundGeometry,
#endif
        });
        motor.Config = new PlayerMovement.Settings
        {
            GravityAlignmentSpeed = gravityAlignmentSpeed,
            RotationSpeed = rotationSpeed,
            MoveSpeed = moveSpeed,
            GroundAcceleration = groundAcceleration,
            GroundDeceleration = groundDeceleration,
            GroundTurnAcceleration = groundTurnAcceleration,
            AirAcceleration = airAcceleration,
            AirDeceleration = airDeceleration,
            AirTurnAcceleration = airTurnAcceleration,
            CrouchSpeed = crouchSpeed,
            CrouchAcceleration = crouchAcceleration,
            CrouchDeceleration = crouchDeceleration,
            CrouchTurnAcceleration = crouchTurnAcceleration,
            MovementNormalBlendSpeed = movementNormalBlendSpeed,
            MaxGroundGravityCompensation = maxGroundGravityCompensation,
            LongJumpLateralAcceleration = longJumpLateralAcceleration,
            LongJumpMaxLateralSpeed = longJumpMaxLateralSpeed,
            LongJumpLateralDeceleration = longJumpLateralDeceleration,
            LongJumpBrakeDeceleration = longJumpBrakeDeceleration,
            SpringGroundDeceleration = springGroundDeceleration,
            SpringBrakeDeceleration = springBrakeDeceleration,
            SpringSteeringAcceleration = springSteeringAcceleration,
            SpringMaxLateralSpeed = springMaxLateralSpeed,
            SpringExitSpeed = springExitSpeed,
            SpringMinimumDuration = springMinimumDuration,
            SpringVerticalAngleTolerance = springVerticalAngleTolerance,
            SpringVerticalAirAcceleration = springVerticalAirAcceleration,
            SpringVerticalAirControlSpeed = springVerticalAirControlSpeed,
            GroundMask = groundMask,
            GroundContactGap = groundContactGap,
            GroundCastStart = groundCastStart,
            MinimumSupportUpDot = minimumSupportUpDot,
            PlatformFollowGap = platformFollowGap
        };
    }

    private void FixedUpdate()
    {
        // PlanetTransfer is the only Rigidbody writer during travel.
        // Keep this component enabled so OrbitCamera can read the held OrientationUp.
        if (GameManager.GameplayControlsBlocked || IsTransferring)
        {
            safeRespawn?.ResetContact();
            pendingSpring = conflictingSpring = null;
            return;
        }
        if (planetGravity == null || capsuleCollider == null || cameraTransform == null ||
            moveAction == null || jumpAction == null || sensor == null || motor == null)
            return;

        ApplyRuntimeSettings();
        float dt = Time.fixedDeltaTime;
        bool springStarted = TryStartPendingSpring();
        if (!springStarted) UpDirection = planetGravity.GetUpDirection(rb.position);
        if (jumpMode == JumpMode.Spring)
            motor.AdvanceSpring(dt, UpDirection);

        Vector3 velocity = rb.linearVelocity;
        float verticalSpeed = Vector3.Dot(velocity, GravityUpDirection);
        CheckPhysicsDisplacement(dt);

        // A platform declares its own walkable TOP. Physical contact with
        // that TOP is authoritative even if the capsule is still radial and
        // touches it with its side. Casts only maintain support after acquisition;
        // they never acquire a 90-degree floor merely by proximity.
        // Contact wins. If airborne from a platform, the sensor can also check
        // radial support in ONE evaluation to reacquire the planet on landing.
        sensor.Evaluate(PlatformUp, UpDirection, jumpConsumed, GroundedVerticalTolerance);

        Vector3 supportUp = GravityUpDirection;
        Vector3 snapCorrection = sensor.TryComputeGroundSnap(velocity, dt, supportUp,
            planetGravity.GravityStrength, !jumpConsumed && jumpMode == JumpMode.None);
        motor.ApplyGroundSnap(snapCorrection);

        MovingPlatform detectedPlatform = motor.FindPlatformUnderFeet(supportUp,
            jumpConsumed, wasGrounded, out PlayerGround.GroundInfo platformSupport);
        bool samePlatform = detectedPlatform != null && detectedPlatform == motor.CurrentPlatform;
        Vector3 detectedVelocity = detectedPlatform != null
            ? detectedPlatform.Velocity : Vector3.zero;
        PlayerGround.GroundInfo ground = sensor.CurrentGround;

        // Follow only a descending moving platform that was already carrying us.
        if (!ground.IsGrounded && !jumpConsumed && wasGrounded && samePlatform &&
            platformSupport.HasSupport && platformSupport.Gap >= -groundContactGap &&
            platformSupport.Gap <= platformFollowGap)
        {
            platformSupport.IsGrounded = true;
            sensor.OverrideGround(platformSupport);
            ground = platformSupport;
        }
        bool touchingGround = ground.IsGrounded;
        if (touchingGround && !jumpConsumed)
            sensor.RememberStableGround();

        Vector3 relativeVelocity = velocity -
            (touchingGround ? detectedVelocity : Vector3.zero);
        float relativeVerticalSpeed = Vector3.Dot(relativeVelocity, GravityUpDirection);
        float normalSpeed = ground.HasSupport
            ? Vector3.Dot(relativeVelocity, ground.Normal)
            : relativeVerticalSpeed;
        if (jumpConsumed)
        {
            takeoffElapsed += dt;
            if (!touchingGround) leftGroundSinceJump = true;
        }

        bool shallowJumpFallback = !leftGroundSinceJump &&
            sensor.HasFreshPhysicalContact &&
            takeoffElapsed >= TakeoffFallbackDuration &&
            (jumpMode == JumpMode.Spring || relativeVerticalSpeed < -GroundedVerticalTolerance);
        bool landed = jumpConsumed && touchingGround &&
            normalSpeed <= GroundedVerticalTolerance &&
            (leftGroundSinceJump || shallowJumpFallback);
        if (landed)
        {
            jumpConsumed = false;
            // Spring keeps its momentum even after the physical landing.
            if (jumpMode != JumpMode.Spring) jumpMode = JumpMode.None;
            normalJumpPlatformUp = Vector3.zero;
            jumpCutDone = false;
            leftGroundSinceJump = false;
            takeoffElapsed = 0f;
            PlanetaryMovementStateChanged?.Invoke();
        }

        // Ground contact is defined by the capsule sensor, not by radial speed.
        // Going uphill produces positive velocity along UpDirection even when
        // the player remains supported by the slope. The previous radial-speed
        // gate incorrectly switched to airborne movement and blocked crouch.
        // jumpConsumed still prevents a takeoff from counting as grounded.
        bool grounded = touchingGround && !jumpConsumed;
        if (!grounded && !jumpConsumed && sensor.LastStableGround.HasSupport &&
            Vector3.Dot(rb.position - sensor.StableGroundPosition, GravityUpDirection) <
            -sensor.GetCapsuleGeometry().Radius * 0.45f)
            hadConfirmedAirborneDisplacement = true;
        if (grounded)
        {
            if (airborneFixedSteps >= MinimumAirborneStepsForLandingPulse &&
                (landed || hadConfirmedAirborneDisplacement) &&
                (ground.FromContact || ground.Gap <= groundContactGap))
                PlanetaryLanded?.Invoke();
            airborneFixedSteps = 0;
            hadConfirmedAirborneDisplacement = false;
        }
        else if (airborneFixedSteps < 10000)
            airborneFixedSteps++;

        // Correct the current platform frame before applying movement forces.
        velocity = motor.UpdatePlatformSupport(grounded, samePlatform,
            detectedPlatform, detectedVelocity, velocity, GravityUpDirection);
        verticalSpeed = Vector3.Dot(velocity, GravityUpDirection);
        wasGrounded = grounded;
        coyoteTimer = grounded ? coyoteTime : Mathf.Max(0f, coyoteTimer - dt);

        UpdateOrientation(grounded, ground, dt);
        // The surface mode chosen above also controls the physical gravity.
        // Keep that direction after taking off until a different floor is
        // confirmed, provided the departing platform floor is still beneath us.
        Vector3 gravity = UsingPlatformOrientation
            ? -GravityUpDirection * planetGravity.GravityStrength
            : planetGravity.GetGravity(rb.position);
        // Long Jump retains its launch heading. The actor's orientation follows
        // the most recently supported surface type, independent of jump physics.
        if (jumpMode == JumpMode.Long)
            motor.TransportLongJumpFrame(UpDirection);
        Vector3 desiredMove = CameraMoveDirection();
        if (!springStarted)
            motor.UpdateFacing(OrientationUp, desiredMove, cameraTransform,
                jumpMode == JumpMode.Long, dt);

        // Manual crouch only. No automatic crouch, crushing or Step Assist.
        if (jumpMode != JumpMode.Long)
        {
            if (grounded && crouchHeld && !isCrouched)
                SetCrouched(true);
            else if (isCrouched && !crouchHeld && CanStandUp())
                SetCrouched(false);
        }

        bool jumped = false;
        bool canJump = jumpMode != JumpMode.Spring && !springStarted &&
            jumpBufferTimer > 0f && !jumpConsumed &&
            (grounded || coyoteTimer > 0f);
        if (canJump && (!isCrouched || CanStandUp()))
        {
            bool doLongJump = enablePlanetaryLongJump && bufferedLongJump &&
                longJumpLaunchSpeed > 0f && longJumpHeight > 0f;
            if (isCrouched) SetCrouched(false);
            if (doLongJump)
            {
                Vector3 launchUp = GravityUpDirection;
                jumped = motor.TryStartLongJump(bufferedLongJumpDirection,
                    launchUp, !UsingPlatformOrientation, cameraTransform.forward,
                    planetGravity.GravityStrength, longJumpHeight, longJumpLaunchSpeed);
                if (jumped)
                {
                    RegisterJump(JumpMode.Long);
                    jumpCutDone = true;
                }
            }
            else
            {
                // Use the declared floor normal of a platform, not the smoothed
                // visual orientation, so the takeoff impulse is independent of
                // movement along +/-Z. Planet terrain keeps radial takeoff.
                Vector3 launchUp = GravityUpDirection;
                float takeoffSpeed = Vector3.Dot(velocity, launchUp);
                jumped = motor.TryStartNormalJump(takeoffSpeed, launchUp,
                    planetGravity.GravityStrength, jumpHeight, jumpHeld,
                    jumpCutMultiplier, out bool cutDone);
                if (jumped)
                {
                    jumpCutDone = cutDone;
                    RegisterJump(JumpMode.Normal);
                    normalJumpPlatformUp = UsingPlatformOrientation ? launchUp : Vector3.zero;
                }
            }
        }
        if (jumped) motor.ClearPlatformSupport();

        GameManager manager = GameManager.Instance;
        if (manager != null && manager.State == GameManager.GameState.Playing)
        {
            PlayerGround.GroundInfo contact = grounded && !jumped && sensor.HasFreshPhysicalContact ? ground : default;
            safeRespawn.Observe(new Pose(rb.position, rb.rotation), planetGravity, contact, groundMask, manager.Dimensions);
        }

        if (jumpMode == JumpMode.Long)
        {
            if (!jumped) motor.ApplyLongJumpMovement(velocity, dt, desiredMove);
        }
        else if (jumpMode == JumpMode.Spring)
        {
            if (!springStarted && motor.ApplySpringMovement(velocity, grounded, dt,
                motor.CurrentPlatformVelocity, desiredMove))
            {
                jumpMode = JumpMode.None;
                PlanetaryMovementStateChanged?.Invoke();
            }
        }
        else if (!jumped)
        {
            // After leaving a platform, air steering stays tangent to its
            // last valid floor, matching the camera's retained platform frame.
            // Walking and jumping on a planet still use radial air control.
            Vector3 airControlUp = GravityUpDirection;
            motor.ApplyNormalMovement(velocity, grounded, dt,
                motor.CurrentPlatformVelocity, desiredMove, airControlUp, isCrouched,
                gravity);
        }

        // Fall/apex detection uses the active launch frame for every jump type.
        // On a platform this remains fixed while airborne, preventing +/-Z
        // from being classified differently just because radial up is tilted.
        Vector3 jumpAxis = jumpMode == JumpMode.Normal ? NormalJumpUp :
            jumpMode == JumpMode.Long ? motor.LongJumpUp :
            jumpMode == JumpMode.Spring ? motor.SpringUp : GravityUpDirection;
        float jumpAxisSpeed = Vector3.Dot(velocity, jumpAxis);
        // Long Jump writes an absolute launch velocity this step. Avoid using
        // the pre-launch velocity when selecting the first gravity multiplier.
        if (jumped && jumpMode == JumpMode.Long)
            jumpAxisSpeed = Vector3.Dot(rb.linearVelocity, jumpAxis);
        if (!jumped && jumpMode == JumpMode.Normal && jumpReleased &&
            !jumpCutDone && jumpAxisSpeed > 0f)
        {
            motor.ApplyJumpCut(jumpAxisSpeed, NormalJumpUp, jumpCutMultiplier);
            jumpCutDone = true;
        }
        jumpReleased = false;
        motor.ApplyGravity(gravity * GetGravityMultiplier(jumpAxisSpeed, grounded));

        jumpBufferTimer = Mathf.Max(0f, jumpBufferTimer - dt);
        if (jumpBufferTimer <= 0f)
        {
            bufferedLongJump = false;
            bufferedLongJumpDirection = Vector3.zero;
        }
    }

    /// <summary>
    /// Physical contacts select the surface; the marker defines its up axis.
    /// A departed platform keeps its frame only while its TOP is below us.
    /// </summary>
    private void UpdateOrientation(bool grounded, PlayerGround.GroundInfo ground, float dt)
    {
        if (grounded && ground.HasSupport && ground.Collider != null)
        {
            PlatformOrientationSurface surface =
                ground.Collider.GetComponentInParent<PlatformOrientationSurface>();
            if (surface != null)
            {
                // Moving-platform follow probes must obey the same declared
                // face test as physical contacts; walls cannot acquire support.
                if (surface.isActiveAndEnabled && surface.TryGetFloorUp(
                    ground.Normal, ground.Point, sensor.GetCapsuleGeometry().Center,
                    out _))
                    SetSurface(surface);
            }
            else if (IsPlanetTerrain(ground.Collider))
                SetSurface(null);
        }

        if (!grounded && UsingPlatformOrientation)
        {
            // Collider.Raycast ignores Physics.IgnoreLayerCollision, so the
            // same check works during a dimension switch with E. No E-specific
            // copy of the launch frame or alternate path is required.
            bool floorBelow = sensor.HasPlatformFloorBelow(
                currentPlatformFloor, platformFloorColliders, platformAirGravityReach);
            timeWithoutPlatformFloor = floorBelow
                ? 0f : timeWithoutPlatformFloor + dt;
            if (timeWithoutPlatformFloor >= PlatformAirGravityExitDelay)
            {
                SetSurface(null);
                normalJumpPlatformUp = Vector3.zero;
                motor.ResumeRadialLongJumpFrame(UpDirection);
            }
        }

        Vector3 targetUp = GravityUpDirection;
        if (OrientationUp.sqrMagnitude < MinDirectionSqr)
        {
            OrientationUp = targetUp;
            transitioningSurfaceOrientation = false;
            return;
        }

        if (transitioningSurfaceOrientation)
        {
            if (surfaceOrientationTransitionTime <= 0f)
            {
                OrientationUp = targetUp;
                transitioningSurfaceOrientation = false;
                return;
            }

            surfaceOrientationTransitionElapsed += dt;
            float progress = Mathf.Clamp01(surfaceOrientationTransitionElapsed /
                surfaceOrientationTransitionTime);
            OrientationUp = Vector3.Slerp(surfaceOrientationTransitionStart,
                targetUp, Mathf.SmoothStep(0f, 1f, progress)).normalized;
            if (progress >= 1f)
                transitioningSurfaceOrientation = false;
            return;
        }

        float angularSpeed = UsingPlatformOrientation
            ? groundOrientationSpeed : gravityAlignmentSpeed;
        OrientationUp = Vector3.RotateTowards(OrientationUp, targetUp,
            angularSpeed * Mathf.Deg2Rad * dt, 0f).normalized;
    }

    /// <summary>One authoritative surface reference, shared by gravity,
    /// camera orientation and airborne launch. Cache colliders only on change.</summary>
    private void SetSurface(PlatformOrientationSurface surface)
    {
        bool wasOnPlatform = UsingPlatformOrientation;
        if (currentPlatformFloor != surface)
        {
            currentPlatformFloor = surface;
            platformFloorColliders = surface != null
                ? surface.GetComponentsInChildren<Collider>() : null;
        }
        timeWithoutPlatformFloor = 0f;
        if (wasOnPlatform == UsingPlatformOrientation) return;

        transitioningSurfaceOrientation = surfaceOrientationTransitionTime > 0f;
        surfaceOrientationTransitionElapsed = 0f;
        surfaceOrientationTransitionStart = OrientationUp.sqrMagnitude > MinDirectionSqr
            ? OrientationUp.normalized : UpDirection;
        if (!transitioningSurfaceOrientation)
            OrientationUp = GravityUpDirection;
    }

    /// <summary>Immediate reset for teleport, respawn and new gravity sources.</summary>
    private void ResetSurfaceFrame()
    {
        currentPlatformFloor = null;
        platformFloorColliders = null;
        timeWithoutPlatformFloor = 0f;
        OrientationUp = UpDirection;
        transitioningSurfaceOrientation = false;
        surfaceOrientationTransitionElapsed = 0f;
        surfaceOrientationTransitionStart = UpDirection;
    }

    /// <summary>
    /// The terrain mask has priority over the hierarchy fallback. This method
    /// is called only on colliders WITHOUT a PlatformOrientationSurface marker;
    /// a platform side cannot be mistaken for planetary terrain.
    /// </summary>
    private bool IsPlanetTerrain(Collider support)
    {
        if (support == null) return false;
        if (planetTerrainMask.value != 0)
            return (planetTerrainMask.value & (1 << support.gameObject.layer)) != 0;
        if (planetGravity == null) return false;
        Transform terrain = support.transform;
        Transform planet = planetGravity.transform;
        return terrain == planet || terrain.IsChildOf(planet);
    }

    private void CheckPhysicsDisplacement(float dt)
    {
        if (warnUnexpectedPhysicsDisplacement && hasPreviousPhysicsSample &&
            Time.fixedTime >= nextDisplacementWarningTime)
        {
            float actual = Vector3.Distance(lastPhysicsPosition, rb.position);
            float speedEstimate = Mathf.Max(lastPhysicsVelocity.magnitude, rb.linearVelocity.magnitude);
            float predicted = speedEstimate * dt +
                planetGravity.GravityStrength * dt * dt * 0.5f;
            float warningDistance = Mathf.Max(1f, predicted * 3f + sensor.GetCapsuleGeometry().HalfHeight);
            if (actual > warningDistance)
            {
                float oldRadius = Vector3.Distance(lastPhysicsPosition, planetGravity.transform.position);
                float newRadius = Vector3.Distance(rb.position, planetGravity.transform.position);
                Debug.LogWarning(
                    $"[Planetary Physics] Desplazamiento inesperado: {actual:F3} m en " +
                    $"{dt:F3} s (previsto ~{predicted:F3} m). " +
                    $"Distancia al centro {oldRadius:F3} -> {newRadius:F3}; " +
                    $"CCD={rb.collisionDetectionMode}, jumping={jumpConsumed}, " +
                    $"grounded={IsOnPlanetaryGround}. Comprueba MeshCollider y penetraciones.", this);
                nextDisplacementWarningTime = Time.fixedTime + 0.75f;
            }
        }
        lastPhysicsPosition = rb.position;
        lastPhysicsVelocity = rb.linearVelocity;
        hasPreviousPhysicsSample = true;
    }

    // verticalSpeed follows the current jump frame (or the active gravity up
    // in normal movement). Platform gravity follows the declared floor up.
    private float GetGravityMultiplier(float verticalSpeed, bool grounded) =>
        GetGravityMultiplier(verticalSpeed, grounded, jumpMode, jumpHeld);

    private float GetGravityMultiplier(float verticalSpeed, bool grounded, JumpMode mode, bool holdingJump)
    {
        if (grounded) return 1f;
        float multiplier = verticalSpeed < 0f
            ? (mode == JumpMode.Long
                ? longJumpFallGravityMultiplier : fallGravityMultiplier)
            : 1f;
        if (mode == JumpMode.Normal && holdingJump &&
            Mathf.Abs(verticalSpeed) < apexVelocityThreshold)
            multiplier = apexGravityMultiplier;
        return multiplier;
    }

#if UNITY_EDITOR
    public readonly struct JumpPreviewSettings
    {
        private readonly PlayerController player;
        private readonly JumpMode mode;

        internal JumpPreviewSettings(PlayerController player, bool longJump)
        {
            this.player = player;
            mode = longJump ? JumpMode.Long : JumpMode.Normal;
        }

        public bool IsLongJump => mode == JumpMode.Long;
        public bool CanJump => IsLongJump
            ? player.enablePlanetaryLongJump && player.longJumpHeight > 0f &&
                player.longJumpLaunchSpeed > 0f
            : player.jumpHeight > 0f && player.moveSpeed > 0f;
        public float ForwardSpeed => IsLongJump ? player.longJumpLaunchSpeed : player.moveSpeed;
        public float TakeoffSpeed(float gravity) => PlayerMovement.JumpTakeoffSpeed(
            gravity, IsLongJump ? player.longJumpHeight : player.jumpHeight);
        public float GravityMultiplier(float verticalSpeed, bool launching) =>
            player.GetGravityMultiplier(verticalSpeed, launching, mode, true);
        public float PlatformExitDelay => PlatformAirGravityExitDelay;

        public bool HasLaunchFloorBelow(PlatformOrientationSurface platform, Collider[] colliders,
            Vector3 center, float halfHeight) => PlayerGround.HasPlatformFloorBelow(
                platform, colliders, center, halfHeight + player.groundCastStart,
                player.platformAirGravityReach);

        public Vector3 ApplyAirControl(Vector3 velocity, Vector3 heading, Vector3 up, float dt)
        {
            Vector3 tangent = Vector3.ProjectOnPlane(velocity, up);
            if (IsLongJump)
            {
                Vector3 right = Vector3.Cross(up, heading).normalized;
                float lateral = Vector3.Dot(tangent, right);
                return velocity + right * (Mathf.MoveTowards(lateral, 0f,
                    player.longJumpLateralDeceleration * dt) - lateral);
            }

            Vector3 target = heading * player.moveSpeed;
            float acceleration = tangent.sqrMagnitude > 0.01f && Vector3.Dot(tangent, target) < 0f
                ? player.airTurnAcceleration : player.airAcceleration;
            return velocity + Vector3.ClampMagnitude(target - tangent, acceleration * dt);
        }
    }

    public JumpPreviewSettings GetJumpPreviewSettings(bool longJump) => new(this, longJump);
#endif

    private void SetCrouched(bool crouched)
    {
        if (isCrouched == crouched) return;
        isCrouched = crouched;

        // Keep the feet in place while adjusting only the active capsule.
        float newHeight = crouched
            ? Mathf.Clamp(crouchSize.y, standingCapsuleRadius * 2f,
                standingCapsuleHeight)
            : standingCapsuleHeight;
        capsuleCollider.height = newHeight;
        capsuleCollider.radius = standingCapsuleRadius;
        capsuleCollider.center = crouched
            ? standingCapsuleCenter + Vector3.down *
                ((standingCapsuleHeight - newHeight) * 0.5f) + crouchCenterOffset
            : standingCapsuleCenter;
        PlanetaryMovementStateChanged?.Invoke();
    }

    private bool CanStandUp()
    {
        float skin = Mathf.Max(0f, standClearanceSkin);
        // Use the same world-space capsule geometry as the ground sensor,
        // evaluated with standing dimensions WITHOUT resizing the collider.
        PlayerGround.CapsuleGeometry standing = PlayerGround.CapsuleGeometry.FromCollider(
            capsuleCollider, standingCapsuleHeight, standingCapsuleCenter);
        int hits = Physics.OverlapCapsuleNonAlloc(standing.BottomCap, standing.TopCap,
            Mathf.Max(0.001f, standing.Radius - skin), standHits,
            ceilingMask, QueryTriggerInteraction.Ignore);
        if (hits == standHits.Length) return false;
        for (int i = 0; i < hits; i++)
        {
            Collider other = standHits[i];
            if (sensor.IsPlayerCollider(other) || other.isTrigger) continue;
            // Ignore only small existing foot penetrations; the full standing
            // shape must otherwise be clear before extending the capsule.
            bool existingFootPenetration = Physics.ComputePenetration(
                capsuleCollider, capsuleCollider.transform.position,
                capsuleCollider.transform.rotation, other,
                other.transform.position, other.transform.rotation,
                out Vector3 direction, out float depth);
            if (existingFootPenetration &&
                Vector3.Dot(direction, UpDirection) > 0.85f &&
                depth <= Mathf.Max(skin, groundContactGap)) continue;
            return false;
        }
        return true;
    }

    private Vector3 CameraMoveDirection()
    {
        // Keep camera-relative input consistent with the orientation mode.
        // While airborne from a platform the horizontal reference stays locked
        // to its normal; after leaving terrain it continues to follow radial up.
        Vector3 up = GravityUpDirection;
        Vector3 forward = Vector3.ProjectOnPlane(cameraTransform.forward, up);
        if (forward.sqrMagnitude < MinDirectionSqr)
            forward = Vector3.ProjectOnPlane(cameraTransform.up, up);
        if (forward.sqrMagnitude < MinDirectionSqr)
            forward = Vector3.ProjectOnPlane(rb.rotation * Vector3.forward, up);
        if (forward.sqrMagnitude < MinDirectionSqr)
            forward = Vector3.Cross(cameraTransform.right, up);
        if (forward.sqrMagnitude < MinDirectionSqr) return Vector3.zero;
        forward.Normalize();
        Vector3 right = Vector3.Cross(up, forward).normalized;
        return right * moveInput.x + forward * moveInput.y;
    }

    /// <summary>Clear cached support and return to radial orientation after respawn.</summary>
    public void ResetPlatformSupport()
    {
        motor?.ClearPlatformSupport();
        motor?.ResetGroundNormal();
        sensor?.Reset();
        if (rb != null && planetGravity != null)
            UpDirection = planetGravity.GetUpDirection(rb.position);
        ResetSurfaceFrame();
        hadConfirmedAirborneDisplacement = false;
    }

    /// <summary>Change planet and invalidate support from the previous world.</summary>
    public void SetGravitySource(Planet newGravity)
    {
        if (newGravity == null)
        {
            Debug.LogError("PlayerController: Cannot assign a null Planet.", this);
            return;
        }

        Planet previous = planetGravity;
        if (previous != newGravity) safeRespawn?.Clear();
        planetGravity = newGravity;
        UpDirection = newGravity.GetUpDirection(rb.position);
        sensor?.SetGravitySource(newGravity);
        pendingSpring = conflictingSpring = null;
        motor?.ResetAll();
        ResetSurfaceFrame();
        hadConfirmedAirborneDisplacement = false;
        hasPreviousPhysicsSample = false;
        if (previous != newGravity)
            PlanetChanged?.Invoke(newGravity);
    }

    /// <summary>Acquires the Rigidbody for collision-free travel along a planet transfer path.</summary>
    public bool BeginPlanetTransfer()
    {
        if (!CanBeginPlanetTransfer) return false;
        previousTransferKinematic = rb.isKinematic;
        previousTransferCollisions = rb.detectCollisions;
        previousTransferInterpolation = rb.interpolation;
        previousTransferConstraints = rb.constraints;
        restoreDimensionSwitcher = dimensionSwitcher != null && dimensionSwitcher.enabled;
        transferDeparturePosition = rb.position;
        transferDepartureRotation = rb.rotation;

        if (restoreDimensionSwitcher) dimensionSwitcher.enabled = false;
        if (isCrouched) SetCrouched(false);
        ResetTravelMovementState();
        rb.linearVelocity = Vector3.zero;
        rb.angularVelocity = Vector3.zero;
        rb.detectCollisions = false;
        rb.isKinematic = true;
        // PlanetTransfer drives Transform at render frequency. Physics interpolation
        // would otherwise write its cached fixed-step pose over that Transform.
        rb.interpolation = RigidbodyInterpolation.None;
        // The route owns the passenger's pose while the body is kinematic.
        rb.constraints = previousTransferConstraints & ~RigidbodyConstraints.FreezeRotation;
        IsTransferring = true;
        PlanetaryMovementStateChanged?.Invoke();
        return true;
    }

    /// <summary>Rotation for radial arrivals; retained for existing callers.</summary>
    public Quaternion GetPlanetTransferArrivalRotation(Planet destinationGravity,
        Vector3 destinationPosition)
    {
        if (destinationGravity == null) return rb.rotation;
        return GetPlanetTransferArrivalRotation(destinationGravity, destinationPosition,
            destinationGravity.GetUpDirection(destinationPosition));
    }

    /// <summary>Preview the capsule rotation using the SAME up direction as arrival.</summary>
    public Quaternion GetPlanetTransferArrivalRotation(Planet destinationGravity,
        Vector3 destinationPosition, Vector3 arrivalUp)
    {
        if (destinationGravity == null) return rb.rotation;
        Vector3 up = arrivalUp.sqrMagnitude > MinDirectionSqr
            ? arrivalUp.normalized : destinationGravity.GetUpDirection(destinationPosition);
        Vector3 forward = Vector3.ProjectOnPlane(rb.rotation * Vector3.forward, up);
        if (forward.sqrMagnitude < MinDirectionSqr)
            forward = Vector3.ProjectOnPlane(Vector3.forward, up);
        if (forward.sqrMagnitude < MinDirectionSqr)
            forward = Vector3.Cross(up, Vector3.right);
        return Quaternion.LookRotation(forward.normalized, up);
    }

    /// <summary>Radial arrival compatibility overload.</summary>
    public bool CompletePlanetTransfer(Planet destinationGravity,
        Vector3 destinationPosition, float arrivalCooldown)
    {
        if (destinationGravity == null) return false;
        return CompletePlanetTransfer(destinationGravity, destinationPosition,
            arrivalCooldown, null);
    }

    /// <summary>Finish travel, choosing the planetary radial up or a declared platform floor.</summary>
    public bool CompletePlanetTransfer(Planet destinationGravity,
        Vector3 destinationPosition, float arrivalCooldown,
        PlatformOrientationSurface arrivalPlatform)
    {
        if (!IsTransferring || destinationGravity == null) return false;
        if (arrivalPlatform != null && !arrivalPlatform.isActiveAndEnabled) return false;

        Vector3 arrivalUp = arrivalPlatform != null
            ? arrivalPlatform.FloorUp : destinationGravity.GetUpDirection(destinationPosition);
        Quaternion arrivalRotation = GetPlanetTransferArrivalRotation(
            destinationGravity, destinationPosition, arrivalUp);
        rb.position = destinationPosition;
        rb.rotation = arrivalRotation;
        transform.SetPositionAndRotation(destinationPosition, arrivalRotation);
        SetGravitySource(destinationGravity);
        safeRespawn?.Clear();

        if (arrivalPlatform != null)
        {
            // The arrival surface owns the up axis before physics resumes.
            SetSurface(arrivalPlatform);
            OrientationUp = arrivalUp;
            transitioningSurfaceOrientation = false;
            surfaceOrientationTransitionElapsed = 0f;
            surfaceOrientationTransitionStart = arrivalUp;
        }
        ResetTravelMovementState();
        RestoreRigidbodyAfterTransfer(true);
        nextTransferAllowedTime = Time.time + Mathf.Max(0f, arrivalCooldown);
        return true;
    }

    /// <summary>Return to the departure point if a trip is interrupted or unsafe.</summary>
    public void CancelPlanetTransfer(bool restoreSwitcher = true)
    {
        if (!IsTransferring) return;
        rb.position = transferDeparturePosition;
        rb.rotation = transferDepartureRotation;
        transform.SetPositionAndRotation(transferDeparturePosition, transferDepartureRotation);
        ResetTravelMovementState();
        RestoreRigidbodyAfterTransfer(restoreSwitcher);
        nextTransferAllowedTime = Time.time + 0.25f;
    }

    private void RestoreRigidbodyAfterTransfer(bool restoreSwitcher)
    {
        Physics.SyncTransforms();
        rb.isKinematic = previousTransferKinematic;
        rb.detectCollisions = previousTransferCollisions;
        rb.constraints = previousTransferConstraints;
        rb.interpolation = previousTransferInterpolation;
        if (!rb.isKinematic)
        {
            rb.linearVelocity = Vector3.zero;
            rb.angularVelocity = Vector3.zero;
            rb.WakeUp();
        }
        IsTransferring = false;
        if (restoreSwitcher && restoreDimensionSwitcher && dimensionSwitcher != null)
            dimensionSwitcher.enabled = true;
        restoreDimensionSwitcher = false;
        PlanetaryMovementStateChanged?.Invoke();
    }

    private void ResetTravelMovementState()
    {
        moveInput = Vector2.zero;
        crouchHeld = false;
        ResetJumpAndSupportState();
    }

    private void ResetJumpAndSupportState()
    {
        timeWithoutPlatformFloor = 0f;
        pendingSpring = conflictingSpring = null;
        jumpHeld = jumpReleased = false;
        jumpCutDone = jumpConsumed = leftGroundSinceJump = false;
        wasGrounded = bufferedLongJump = false;
        coyoteTimer = jumpBufferTimer = takeoffElapsed = 0f;
        bufferedLongJumpDirection = Vector3.zero;
        jumpMode = JumpMode.None;
        normalJumpPlatformUp = Vector3.zero;
        airborneFixedSteps = 0;
        hadConfirmedAirborneDisplacement = false;
        hasPreviousPhysicsSample = false;
        sensor?.Reset();
        motor?.ResetAll();
    }

    // The locomotion capsule owns Spring entry, even if the player has other colliders.
    internal void QueueSpringLaunch(Spring spring, Collider entryCollider)
    {
        if (entryCollider != capsuleCollider || !isActiveAndEnabled || IsTransferring ||
            GameManager.GameplayControlsBlocked || rb.isKinematic)
            return;
        if (pendingSpring == null)
            pendingSpring = spring;
        else if (pendingSpring != spring && conflictingSpring == null)
            conflictingSpring = spring;
    }

    private bool TryStartPendingSpring()
    {
        Spring spring = pendingSpring;
        Spring conflict = conflictingSpring;
        pendingSpring = conflictingSpring = null;
        if (spring == null || !spring.CanLaunch || rb.isKinematic) return false;
        if (!ReferenceEquals(conflict, null))
        {
            string otherName = conflict != null ? conflict.name : "a removed Spring";
            Debug.LogWarning($"Spring launch canceled because '{spring.name}' and '{otherName}' were entered in the same physics step. Separate their triggers.", spring);
            return false;
        }

        bool teleports = spring.TeleportsPlayer;
        Pose destination = default;
        Pose previousPose = default;
        if (teleports)
        {
            // Impulse launches keep the player's current position, so launch
            // offset is only ever read through the Teleport destination path.
            if (!TryGetSpringDestination(spring, out destination)) return false;

            previousPose = new Pose(transform.position, transform.rotation);
            rb.position = destination.position;
            rb.rotation = destination.rotation;
            transform.SetPositionAndRotation(destination.position, destination.rotation);
        }

        bool startedGrounded = wasGrounded;
        ResetJumpAndSupportState();
        UpDirection = planetGravity.GetUpDirection(rb.position);
        if (teleports)
        {
            ResetSurfaceFrame();
            OrientationUp = destination.rotation * Vector3.up;
        }

        Vector3 launch = spring.LaunchDirection * spring.LaunchSpeed;
        motor.StartSpringLaunch(launch, UpDirection);
        jumpMode = JumpMode.Spring;
        jumpConsumed = teleports || !startedGrounded ||
            Vector3.Dot(launch, GravityUpDirection) > SpringUpwardTakeoffThreshold;
        jumpCutDone = true;
        bool stoodUp = isCrouched && (teleports || CanStandUp());
        if (stoodUp) SetCrouched(false);
        if (teleports)
        {
            Physics.SyncTransforms();
            SpringTeleported?.Invoke(previousPose, destination);
        }
        if (!stoodUp) PlanetaryMovementStateChanged?.Invoke();
        if (jumpConsumed) PlanetaryJumpStarted?.Invoke();
        spring.ConfirmLaunch();
        return true;
    }

    private bool TryGetSpringDestination(Spring spring, out Pose destination)
    {
        // Only Teleport springs reach this method; impulse launches never use
        // the Spring's Launch Offset.
        Vector3 teleportFoot = spring.TeleportFoot;
        Vector3 up = planetGravity.GetUpDirection(teleportFoot);
        Vector3 forward = Vector3.ProjectOnPlane(spring.transform.forward, up);
        if (forward.sqrMagnitude < MinDirectionSqr)
            forward = Vector3.ProjectOnPlane(spring.transform.right, up);
        Quaternion rotation = Quaternion.LookRotation(forward, up);

        PlayerGround.CapsuleGeometry standing = PlayerGround.CapsuleGeometry.FromCollider(
            capsuleCollider, standingCapsuleHeight, standingCapsuleCenter);
        Vector3 center = teleportFoot + up * standing.HalfHeight;
        if (!IsSpringLaunchClear(standing.AtPose(center, up)))
        {
            Debug.LogWarning($"Spring '{spring.name}' has a blocked launch point. Adjust Launch Offset until the standing player capsule fits.", spring);
            destination = default;
            return false;
        }

        Vector3 centerOffset = Vector3.Scale(standingCapsuleCenter, capsuleCollider.transform.lossyScale);
        destination = new Pose(center - rotation * centerOffset, rotation);
        return true;
    }

    private bool IsSpringLaunchClear(PlayerGround.CapsuleGeometry body)
    {
        int hits = Physics.OverlapCapsuleNonAlloc(body.BottomCap, body.TopCap, body.Radius,
            standHits, Physics.AllLayers, QueryTriggerInteraction.Ignore);
        if (hits == standHits.Length) return false;
        for (int i = 0; i < hits; i++)
        {
            Collider other = standHits[i];
            if (sensor.IsPlayerCollider(other) ||
                Physics.GetIgnoreLayerCollision(capsuleCollider.gameObject.layer, other.gameObject.layer) ||
                Physics.GetIgnoreCollision(capsuleCollider, other))
                continue;
            return false;
        }
        return true;
    }

    private void OnCollisionEnter(Collision collision) => sensor?.CacheGroundContacts(collision);
    private void OnCollisionStay(Collision collision) => sensor?.CacheGroundContacts(collision);

    private void RegisterJump(JumpMode mode)
    {
        jumpMode = mode;
        normalJumpPlatformUp = Vector3.zero;
        jumpConsumed = true;
        leftGroundSinceJump = false;
        takeoffElapsed = 0f;
        coyoteTimer = 0f;
        jumpBufferTimer = 0f;
        bufferedLongJump = false;
        bufferedLongJumpDirection = Vector3.zero;
        // Contacts from before takeoff are never valid landing evidence.
        sensor.Reset();
        motor.ResetGroundNormal();
        hadConfirmedAirborneDisplacement = false;
        PlanetaryMovementStateChanged?.Invoke();
        if (mode == JumpMode.Normal || mode == JumpMode.Long)
            PlanetaryJumpStarted?.Invoke();
    }

    public void SetDimensionCollisionMasks(LayerMask mask)
    {
        safeRespawn?.ResetContact();
        groundMask = mask;
        ceilingMask = mask;
        ApplyRuntimeSettings();
        motor?.ClearPlatformSupport();
        motor?.ResetGroundNormal();
        sensor?.Reset();
        hadConfirmedAirborneDisplacement = false;

        // Preserve the actual launch surface in air. A dimension change only
        // affects collision filtering, not the platform that owns the frame.
        if (UsingPlatformOrientation && !jumpConsumed && wasGrounded)
        {
            // If the previous floor is unavailable in the new dimension,
            // a standing player releases it. Shared floors stay selected.
            bool floorInNewDimension = false;
            if (platformFloorColliders != null)
                foreach (Collider collider in platformFloorColliders)
                    if (collider != null && collider.enabled &&
                        (mask.value & (1 << collider.gameObject.layer)) != 0)
                    {
                        floorInNewDimension = true;
                        break;
                    }
            if (!floorInNewDimension)
                SetSurface(null);
        }
    }

    internal bool TryGetSafeRespawnPose(out Pose pose)
    {
        pose = default;
        return safeRespawn != null &&
            safeRespawn.TryGetPose(planetGravity, groundMask, GameManager.Instance?.Dimensions, out pose);
    }

#if UNITY_EDITOR
    private void OnDrawGizmos()
    {
        if (!Application.isPlaying || !debugGroundGeometry || sensor == null) return;
        sensor.DrawGizmos(GravityUpDirection, motor != null
            ? motor.DebugGroundTravelDirection : Vector3.zero);
    }
#endif

}
