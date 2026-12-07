using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Serialization;

[RequireComponent(typeof(Camera))]
public class OrbitCamera : MonoBehaviour
{
    private const float MaxMouseTurnPerFrame = 12f;

    [Header("References")]
    [SerializeField] private Transform cameraTarget;
    [FormerlySerializedAs("planetaryPlayer")]
    [SerializeField] private PlayerController playerController;
    [SerializeField] private Planet planetGravity;
    [SerializeField] private InputActionReference lookAction;
    [SerializeField] private InputActionReference zoomAction;

    [Header("Main Menu")]
    [SerializeField] private Vector3 menuPosition = new Vector3(-50.181232f, 23.643354f, -80.639946f);
    [SerializeField] private Vector3 menuRotation = new Vector3(50.762f, 19.244f, 167.712f);

    [Header("Initial Framing")]
    [SerializeField, Range(-89f, 89f)] private float initialPitch = 12f;

    [Header("Orbit")]
    [SerializeField, Min(0f)] private float horizontalSensitivity = 0.12f;
    [SerializeField, Min(0f)] private float verticalSensitivity = 0.12f;
    [SerializeField] private bool invertY;
    [SerializeField, Range(-89f, 89f)] private float minPitch = -30f;
    [SerializeField, Range(-89f, 89f)] private float maxPitch = 70f;

    [Header("Orientation")]
    [SerializeField, Min(0f)] private float orientationFollowSpeed = 10f;

    [Header("Follow")]
    [SerializeField, Min(0f)] private float horizontalSmoothTime = 0.08f;
    [SerializeField, Min(0f)] private float verticalSmoothTime = 0.15f;
    [SerializeField, Min(0f), Tooltip("Seconds to blend after a Spring teleport. Zero disables the transition.")]
    private float springTeleportDuration = 0.12f;

    [Header("Distance & Zoom")]
    [SerializeField, Min(0.01f)] private float distance = 7f;
    [SerializeField, Min(0.01f)] private float minDistance = 1f;
    [SerializeField, Min(0.01f)] private float maxDistance = 7f;
    [SerializeField, Min(0f)] private float zoomSensitivity = 0.01f;

    [Header("Speed FOV")]
    [SerializeField] private Rigidbody playerRigidbody;
    [SerializeField, Min(0f)] private float maximumFovIncrease = 10f;
    [SerializeField, Min(0.01f)] private float speedForMaximumFov = 9f;
    [SerializeField, Min(0f)] private float fovSmoothTime = 0.2f;

    [Header("Collision")]
    [SerializeField] private LayerMask obstacleMask = ~0;
    [SerializeField, Min(0.01f)] private float collisionRadius = 0.25f;
    [SerializeField, Min(0f)] private float collisionSkin = 0.05f;
    [SerializeField, Min(0f)] private float collisionRecoveryTime = 0.25f;
    [SerializeField] private bool protectNearClipPlane = true;
    [FormerlySerializedAs("ignoreMovingPlatforms")]
    [SerializeField] private bool ignoreMarkedColliders = true;

    [Header("Cursor")]
    [SerializeField] private bool lockCursorOnStart = true;

    private Camera cameraComponent;
    private Vector3 smoothedFocus;
    private Vector3 displayedFocus;
    private Vector3 springFocusOffset;
    private float springTeleportElapsed;
    private GameManager respawnSource;
    private Vector3 tangentFollowVelocity;
    private float radialFollowVelocity;
    private Vector3 localUp = Vector3.up;
    private Vector3 orbitForward = Vector3.forward;
    private float yaw;
    private float pitch;
    private float currentDistance;
    private float distanceRecoveryVelocity;
    private float baseFieldOfView;
    private float fovSmoothVelocity;
    private bool initialized;
    private bool finalShotActive;
    private Vector3 finalShotPosition;
    private Vector3 finalShotUp;
    private int ignoreMouseThroughFrame = -1;
    private bool awaitingFirstMouseMovement = true;

    // Reused for camera collision queries. Buffers grow only if a query fills them.
    private Collider[] originOverlapResults = new Collider[32];
    private RaycastHit[] obstructionHitResults = new RaycastHit[32];
    private SphereCollider originOverlapProbe;

    private bool wasCursorLocked;

    private void Awake()
    {
        cameraComponent = GetComponent<Camera>();
        baseFieldOfView = cameraComponent.fieldOfView;

        if (cameraTarget == null)
        {
            Debug.LogError("OrbitCamera: Assign Camera Target in the Inspector.", this);
            enabled = false;
            return;
        }

        if (playerController == null)
            playerController = cameraTarget.GetComponentInParent<PlayerController>();

        if (planetGravity == null && playerController != null)
            planetGravity = playerController.GravitySource;

        if (playerRigidbody == null)
            playerRigidbody = cameraTarget.GetComponentInParent<Rigidbody>();
    }

    private void OnEnable()
    {
        if (lookAction != null && lookAction.action != null) lookAction.action.Enable();
        if (zoomAction != null && zoomAction.action != null) zoomAction.action.Enable();
        if (playerController != null) playerController.SpringTeleported += HandleSpringTeleport;
        SubscribeToRespawn();
    }

    private void Start()
    {
#if UNITY_WEBGL && !UNITY_EDITOR
        if (lockCursorOnStart) WebGLInput.stickyCursorLock = false;
#endif
        SubscribeToRespawn();
        if (GameManager.IsInMainMenu)
        {
            transform.SetPositionAndRotation(menuPosition, Quaternion.Euler(menuRotation));
            return;
        }

        InitializePlayerOrbit();
    }

    private void InitializePlayerOrbit()
    {
        displayedFocus = smoothedFocus = cameraTarget.position;
        ClearSpringTransition();
        localUp = ReadUpDirection();
        Vector3 playerForward = playerController != null ? playerController.transform.forward : cameraTarget.forward;
        orbitForward = FindTangentForward(playerForward, localUp, cameraTarget.forward);
        pitch = Mathf.Clamp(initialPitch, minPitch, maxPitch);
        distance = Mathf.Clamp(distance, minDistance, maxDistance);

        Quaternion rotation = GetOrbitRotation();
        Vector3 backward = rotation * Vector3.back;
        currentDistance = GetSafeDistance(smoothedFocus, backward, distance, out _);
        transform.SetPositionAndRotation(smoothedFocus + backward * currentDistance, rotation);
        initialized = true;

#if !UNITY_WEBGL || UNITY_EDITOR
        if (lockCursorOnStart) SetCursorLocked(true);
#endif
    }

    private void OnDisable()
    {
        if (lookAction != null && lookAction.action != null) lookAction.action.Disable();
        if (zoomAction != null && zoomAction.action != null) zoomAction.action.Disable();
        if (playerController != null) playerController.SpringTeleported -= HandleSpringTeleport;
        if (respawnSource != null) respawnSource.BeforeRespawn -= ClearSpringTransition;
        respawnSource = null;
        ClearSpringTransition();

        if (lockCursorOnStart && Cursor.lockState == CursorLockMode.Locked)
            SetCursorLocked(false);
    }

    private void OnDestroy()
    {
        if (originOverlapProbe != null) Destroy(originOverlapProbe.gameObject);
    }

    private void SubscribeToRespawn()
    {
        if (respawnSource != null || GameManager.Instance == null) return;
        respawnSource = GameManager.Instance;
        respawnSource.BeforeRespawn += ClearSpringTransition;
    }

    private void OnApplicationFocus(bool hasFocus)
    {
        if (hasFocus) ResetMouseCapture();
    }

    private void Update()
    {
        if (GameManager.IsCelebratingNucleo) return;

        if (GameManager.IsMenuCursorVisible)
        {
            wasCursorLocked = false;
            return;
        }

        if (!initialized || finalShotActive || IsRestarting || !lockCursorOnStart) return;

        bool cursorLocked = Cursor.lockState == CursorLockMode.Locked;
        if (cursorLocked && !wasCursorLocked) ResetMouseCapture();
        wasCursorLocked = cursorLocked;

        GameManager manager = GameManager.Instance;
        bool escapeBelongsToPauseMenu = manager != null &&
            (manager.State == GameManager.GameState.ResumeCountdown ||
             (manager.State == GameManager.GameState.Playing && manager.PauseMenuAvailable));
        if (!escapeBelongsToPauseMenu && Keyboard.current?.escapeKey.wasPressedThisFrame == true)
            SetCursorLocked(false);
        else if (!cursorLocked &&
                 Mouse.current != null && Mouse.current.leftButton.wasPressedThisFrame)
            SetCursorLocked(true);
    }

    private void LateUpdate()
    {
        if (GameManager.IsInMainMenu || GameManager.IsPauseMenuOpen || GameManager.IsCelebratingNucleo) return;

        if (!initialized)
        {
            if (!IsRestarting) InitializePlayerOrbit();
            return;
        }

        if (finalShotActive)
        {
            // Keep the initial camera position, but track the ship as it takes off.
            if (cameraTarget != null)
            {
                Vector3 direction = cameraTarget.position - finalShotPosition;
                if (direction.sqrMagnitude > 0.000001f)
                {
                    Vector3 up = Vector3.ProjectOnPlane(finalShotUp, direction);
                    if (up.sqrMagnitude < 0.000001f)
                        up = Vector3.ProjectOnPlane(transform.right, direction);
                    if (up.sqrMagnitude > 0.000001f)
                        transform.SetPositionAndRotation(finalShotPosition,
                            Quaternion.LookRotation(direction, up.normalized));
                }
            }
            return;
        }

        if (IsRestarting)
        {
            ClearSpringTransition();
            return;
        }

        // Both countdowns pause the world while the camera remains interactive.
        float deltaTime = GameManager.GameplayControlsBlocked ? Time.unscaledDeltaTime : Time.deltaTime;
        if (deltaTime <= 0f) return;
        // Parallel-transport the orbit across the changing gravitational up axis.
        // This preserves heading through the poles and the underside of the sphere.
        Vector3 targetUp = ReadUpDirection();
        // Frame-rate-independent response; smooths seams and platform edges
        // without introducing a world-space horizon.
        float upBlend = orientationFollowSpeed <= 0f
            ? 1f : 1f - Mathf.Exp(-orientationFollowSpeed * deltaTime);
        Vector3 nextUp = Vector3.Slerp(localUp, targetUp, upBlend).normalized;
        Quaternion transport = Quaternion.FromToRotation(localUp, nextUp);
        orbitForward = FindTangentForward(transport * orbitForward, nextUp,
            transport * transform.forward);
        tangentFollowVelocity = transport * tangentFollowVelocity;
        localUp = nextUp;

        ReadInput();
        UpdateFocus(deltaTime);
        UpdateFieldOfView(deltaTime);

        Quaternion orbitRotation = GetOrbitRotation();
        Vector3 backward = orbitRotation * Vector3.back;
        // Read the serialized field every frame so Inspector edits take effect in Play Mode.
        distance = Mathf.Clamp(distance, minDistance, maxDistance);
        displayedFocus = UpdateSpringFocus(deltaTime);
        float safeDistance = GetSafeDistance(displayedFocus, backward, distance,
            out bool obstructed);

        // Collision constraints move inward immediately. User zoom changes use the
        // same smoothing as zooming outward.
        if (obstructed && safeDistance < currentDistance)
        {
            currentDistance = safeDistance;
            distanceRecoveryVelocity = 0f;
        }
        else if (collisionRecoveryTime <= 0f)
        {
            currentDistance = safeDistance;
        }
        else
        {
            bool movingOutward = safeDistance > currentDistance;
            if ((movingOutward && distanceRecoveryVelocity < 0f) ||
                (!movingOutward && distanceRecoveryVelocity > 0f))
                distanceRecoveryVelocity = 0f;

            currentDistance = Mathf.SmoothDamp(
                currentDistance,
                safeDistance,
                ref distanceRecoveryVelocity,
                collisionRecoveryTime,
                Mathf.Infinity,
                deltaTime
            );
            if (movingOutward)
                currentDistance = Mathf.Min(currentDistance, safeDistance);
        }

        transform.SetPositionAndRotation(displayedFocus + backward * currentDistance, orbitRotation);
    }

    private Quaternion GetOrbitRotation()
    {
        Vector3 right = Vector3.Cross(localUp, orbitForward).normalized;
        Vector3 lookForward = Quaternion.AngleAxis(pitch, right) * orbitForward;
        return Quaternion.LookRotation(lookForward, localUp);
    }

    private static bool IsRestarting => GameManager.Instance != null &&
        GameManager.Instance.State == GameManager.GameState.Restarting;

    private void ReadInput()
    {
        bool canLook = !lockCursorOnStart || Cursor.lockState == CursorLockMode.Locked;

        InputAction lookInput = lookAction != null ? lookAction.action : null;
        bool canReadLook = canLook;
#if UNITY_WEBGL && !UNITY_EDITOR
        canReadLook |= lookInput?.activeControl?.device is Gamepad or Joystick;
#endif
        if (canReadLook && lookInput != null)
        {
            Vector2 look = lookInput.ReadValue<Vector2>();
            if (look.sqrMagnitude > 0.0001f)
            {
                Vector2 turn = new Vector2(look.x * horizontalSensitivity,
                    look.y * verticalSensitivity * (invertY ? 1f : -1f));
                if (lookInput.activeControl?.device is Mouse)
                    turn = FilterMouseTurn(turn, Time.frameCount);

                if (turn != Vector2.zero)
                {
                    yaw += turn.x;
                    orbitForward = (Quaternion.AngleAxis(turn.x, localUp) * orbitForward).normalized;
                    pitch = Mathf.Clamp(pitch + turn.y, minPitch, maxPitch);
                }
            }
        }

        if (canLook && zoomAction != null && zoomAction.action != null)
        {
            float wheelY = zoomAction.action.ReadValue<Vector2>().y;
            if (Mathf.Abs(wheelY) > 0f)
                distance = Mathf.Clamp(
                    distance - wheelY * zoomSensitivity,
                    minDistance,
                    maxDistance
                );
        }
    }

    private Vector2 FilterMouseTurn(Vector2 turn, int frame)
    {
        if (frame <= ignoreMouseThroughFrame || turn == Vector2.zero) return Vector2.zero;

        if (awaitingFirstMouseMovement)
        {
            awaitingFirstMouseMovement = false;
            // Some platforms report a recentering delta only on the first pointer movement.
            if (turn.sqrMagnitude > MaxMouseTurnPerFrame * MaxMouseTurnPerFrame) return Vector2.zero;
        }

        return Vector2.ClampMagnitude(turn, MaxMouseTurnPerFrame);
    }

    private Vector3 ReadUpDirection()
    {
        // The controller owns the surface mode: terrain = radial; platform =
        // surface normal, retained during flight until landing on terrain.
        if (playerController != null && playerController.OrientationUp.sqrMagnitude > 0.5f)
            return playerController.OrientationUp.normalized;
        if (planetGravity == null && playerController != null)
            planetGravity = playerController.GravitySource;
        if (planetGravity != null)
            return planetGravity.GetUpDirection(cameraTarget.position);
        return cameraTarget.up;
    }

    private static Vector3 FindTangentForward(Vector3 preferred, Vector3 up,
        Vector3 fallback)
    {
        Vector3 tangent = Vector3.ProjectOnPlane(preferred, up);
        if (tangent.sqrMagnitude < 0.000001f)
            tangent = Vector3.ProjectOnPlane(fallback, up);
        if (tangent.sqrMagnitude < 0.000001f)
            tangent = Vector3.ProjectOnPlane(Vector3.forward, up);
        if (tangent.sqrMagnitude < 0.000001f)
            tangent = Vector3.ProjectOnPlane(Vector3.right, up);
        return tangent.normalized;
    }

    private void UpdateFocus(float deltaTime)
    {
        Vector3 offset = cameraTarget.position - smoothedFocus;
        float radialDelta = Vector3.Dot(offset, localUp);
        Vector3 tangentDelta = offset - localUp * radialDelta;

        // Preserve the two independent follow smoothing settings, but interpret
        // horizontal as tangent to the planet and vertical as local radial.
        Vector3 tangentTarget = smoothedFocus + tangentDelta;
        Vector3 tangential = horizontalSmoothTime <= 0f
            ? tangentTarget
            : Vector3.SmoothDamp(smoothedFocus, tangentTarget,
                ref tangentFollowVelocity, horizontalSmoothTime,
                Mathf.Infinity, deltaTime);

        float radialStep = verticalSmoothTime <= 0f
            ? radialDelta
            : Mathf.SmoothDamp(0f, radialDelta, ref radialFollowVelocity,
                verticalSmoothTime, Mathf.Infinity, deltaTime);

        smoothedFocus = tangential + localUp * radialStep;
    }

    private void HandleSpringTeleport(Pose previous, Pose current)
    {
        if (!initialized || finalShotActive || IsRestarting || GameManager.IsInMainMenu ||
            springTeleportDuration <= 0f || cameraTarget == null ||
            !cameraTarget.IsChildOf(playerController.transform))
            return;

        // Move the regular follow state with the target, then blend only the
        // visual displacement. Start from the last rendered focus on a chain.
        Vector3 target = cameraTarget.position;
        Vector3 relativeTarget = Quaternion.Inverse(current.rotation) * (target - current.position);
        Vector3 previousTarget = previous.position + previous.rotation * relativeTarget;
        smoothedFocus += target - previousTarget;
        springFocusOffset = displayedFocus - smoothedFocus;
        springTeleportElapsed = 0f;
    }

    private Vector3 UpdateSpringFocus(float deltaTime)
    {
        if (springFocusOffset == Vector3.zero) return smoothedFocus;
        if (springTeleportElapsed < springTeleportDuration)
        {
            float progress = springTeleportElapsed / springTeleportDuration;
            Vector3 offset = springFocusOffset * Mathf.SmoothStep(1f, 0f, progress);
            float length = offset.magnitude;
            // If a solid obstacle separates both focus points, use the usual
            // camera collision path at the destination for this Spring.
            if (length > 0.001f)
            {
                GetSafeDistance(smoothedFocus, offset / length, length, out bool obstructed);
                if (!obstructed)
                {
                    springTeleportElapsed += deltaTime;
                    return smoothedFocus + offset;
                }
            }
        }

        ClearSpringTransition();
        return smoothedFocus;
    }

    private void ClearSpringTransition()
    {
        springFocusOffset = Vector3.zero;
        springTeleportElapsed = 0f;
    }

    private void UpdateFieldOfView(float deltaTime)
    {
        if (cameraComponent.orthographic)
            return;

        float targetFieldOfView = baseFieldOfView;
        if (playerRigidbody != null)
        {
            Vector3 horizontalVelocity = Vector3.ProjectOnPlane(
                playerRigidbody.linearVelocity, localUp);
            float speedFactor = Mathf.Clamp01(horizontalVelocity.magnitude /
                                              Mathf.Max(0.01f, speedForMaximumFov));
            targetFieldOfView += maximumFovIncrease * speedFactor;
        }

        if (fovSmoothTime <= 0f)
            cameraComponent.fieldOfView = targetFieldOfView;
        else
            cameraComponent.fieldOfView = Mathf.SmoothDamp(
                cameraComponent.fieldOfView,
                targetFieldOfView,
                ref fovSmoothVelocity,
                fovSmoothTime,
                Mathf.Infinity,
                deltaTime
            );
    }

    private float GetSafeDistance(Vector3 origin, Vector3 direction, float maximumDistance,
        out bool obstructed)
    {
        float radius = GetEffectiveCollisionRadius();
        obstructed = false;

        // An obstacle in front of the player may overlap the focus sphere without
        // blocking the camera behind them. Only treat the camera-facing portion
        // of the origin sphere as an initial obstruction.
        if (HasBlockingOriginOverlap(origin, direction, radius))
        {
            obstructed = true;
            return 0f;
        }

        // Keep the single-hit fast path when marker filtering is disabled.
        if (!ignoreMarkedColliders)
        {
            if (Physics.SphereCast(origin, radius, direction, out RaycastHit hit,
                    maximumDistance, obstacleMask, QueryTriggerInteraction.Ignore))
            {
                obstructed = true;
                return Mathf.Clamp(hit.distance - collisionSkin, 0f, maximumDistance);
            }

            return maximumDistance;
        }

        // SphereCastNonAlloc hits are NOT ordered by distance. Examine all valid
        // hits rather than trusting the first one. Grow a full buffer and retry
        // so an ignored collider cannot hide a real wall from the query.
        int hitCount;
        while (true)
        {
            hitCount = Physics.SphereCastNonAlloc(origin, radius, direction,
                obstructionHitResults, maximumDistance, obstacleMask,
                QueryTriggerInteraction.Ignore);
            if (hitCount < obstructionHitResults.Length) break;

            System.Array.Resize(ref obstructionHitResults, obstructionHitResults.Length * 2);
        }

        float nearestDistance = maximumDistance;
        for (int i = 0; i < hitCount; i++)
        {
            RaycastHit hit = obstructionHitResults[i];
            if (hit.collider == null || IsCameraCollisionIgnored(hit.collider)) continue;

            obstructed = true;
            nearestDistance = Mathf.Min(nearestDistance, hit.distance);
        }

        return obstructed
            ? Mathf.Clamp(nearestDistance - collisionSkin, 0f, maximumDistance)
            : maximumDistance;
    }

    private bool HasBlockingOriginOverlap(Vector3 origin, Vector3 cameraDirection, float radius)
    {
        int overlapCount;
        while (true)
        {
            overlapCount = Physics.OverlapSphereNonAlloc(origin, radius,
                originOverlapResults, obstacleMask, QueryTriggerInteraction.Ignore);
            if (overlapCount < originOverlapResults.Length) break;

            System.Array.Resize(ref originOverlapResults, originOverlapResults.Length * 2);
        }

        // Query closest points from the CAMERA side, not the focus itself.
        // A front-facing wall has its nearest point ahead of the focus and is
        // therefore not an obstruction, even if the focus sphere touches it.
        Vector3 rearProbe = origin + cameraDirection * radius;
        for (int i = 0; i < overlapCount; i++)
        {
            Collider overlap = originOverlapResults[i];
            if (overlap == null || (ignoreMarkedColliders && IsCameraCollisionIgnored(overlap)))
                continue;

            if (overlap is BoxCollider or SphereCollider or CapsuleCollider or MeshCollider { convex: true })
            {
                Vector3 closestPoint = overlap.ClosestPoint(rearProbe);
                if (Vector3.Dot(closestPoint - origin, cameraDirection) > 0f)
                    return true;
                continue;
            }

            // Concave surfaces do not support ClosestPoint. If the focus sphere
            // must move away from the camera to separate, the surface is behind it.
            if (originOverlapProbe == null)
            {
                var host = new GameObject("Camera Overlap Probe")
                {
                    hideFlags = HideFlags.HideAndDontSave,
                    layer = LayerMask.NameToLayer("Ignore Raycast")
                };
                // ComputePenetration needs an enabled shape. Park the trigger
                // outside the level and exclude it from all collision layers.
                host.transform.position = Vector3.one * 10000f;
                originOverlapProbe = host.AddComponent<SphereCollider>();
                originOverlapProbe.isTrigger = true;
                originOverlapProbe.excludeLayers = ~0;
            }

            if (originOverlapProbe.radius != radius)
                originOverlapProbe.radius = radius;
            Transform obstacle = overlap.transform;
            if (Physics.ComputePenetration(originOverlapProbe, origin, Quaternion.identity,
                    overlap, obstacle.position, obstacle.rotation, out Vector3 separation, out _) &&
                Vector3.Dot(separation, cameraDirection) < -0.0001f)
                return true;
        }

        return false;
    }

    // A marker on a parent covers all of its child colliders.
    // This changes camera obstruction checks only; it does not alter physics.
    private static bool IsCameraCollisionIgnored(Collider collider)
    {
        return collider != null && collider.GetComponentInParent<NoCollideWithCamera>() != null;
    }

    private float GetEffectiveCollisionRadius()
    {
        float radius = collisionRadius;
        if (!protectNearClipPlane || cameraComponent == null) return radius;

        float near = cameraComponent.nearClipPlane;
        float halfHeight = cameraComponent.orthographic
            ? cameraComponent.orthographicSize
            : Mathf.Tan(cameraComponent.fieldOfView * 0.5f * Mathf.Deg2Rad) * near;
        float halfWidth = halfHeight * cameraComponent.aspect;

        // Encloses the four near-plane corners relative to the camera position.
        return Mathf.Max(radius, Mathf.Sqrt(near * near + halfWidth * halfWidth + halfHeight * halfHeight));
    }

    private void SetCursorLocked(bool locked)
    {
        Cursor.lockState = locked ? CursorLockMode.Locked : CursorLockMode.None;
        if (GameManager.Instance == null) Cursor.visible = !locked;
        if (locked) ResetMouseCapture();
    }

    private void ResetMouseCapture()
    {
        ignoreMouseThroughFrame = Time.frameCount + 1;
        awaitingFirstMouseMovement = true;
    }

    /// <summary>
    /// Locks this camera to the escape ship for the victory shot. The camera pose
    /// supplies the position and up direction; the focus point defines the view.
    /// No player input, planet-up tracking or collision retraction occurs afterward.
    /// </summary>
    public bool BeginFinalShot(Transform focusTarget, Transform cameraPose)
    {
        if (!initialized || focusTarget == null || cameraPose == null)
            return false;

        Vector3 direction = focusTarget.position - cameraPose.position;
        if (direction.sqrMagnitude < 0.000001f)
        {
            Debug.LogWarning("OrbitCamera: Final Camera Pose must not overlap Camera Focus Point.", this);
            return false;
        }

        finalShotPosition = cameraPose.position;
        finalShotUp = cameraPose.up;
        finalShotActive = true;
        ClearSpringTransition();
        cameraTarget = focusTarget;
        displayedFocus = smoothedFocus = focusTarget.position;
        cameraComponent.fieldOfView = baseFieldOfView;
        Vector3 up = Vector3.ProjectOnPlane(cameraPose.up, direction);
        if (up.sqrMagnitude < 0.000001f)
            up = Vector3.ProjectOnPlane(cameraPose.right, direction);
        transform.SetPositionAndRotation(finalShotPosition,
            Quaternion.LookRotation(direction, up.normalized));
        return true;
    }

    public void SetDimensionObstacleMask(LayerMask mask)
    {
        obstacleMask = mask;
    }

#if UNITY_EDITOR
    private void OnDrawGizmosSelected()
    {
        if (cameraTarget == null) return;
        Gizmos.color = Color.cyan;
        Vector3 origin = Application.isPlaying && initialized ? displayedFocus : cameraTarget.position;
        Gizmos.DrawWireSphere(origin, 0.075f);
        Gizmos.DrawLine(origin, transform.position);
        Gizmos.color = Color.yellow;
        float r = Application.isPlaying ? GetEffectiveCollisionRadius() : collisionRadius;
        Gizmos.DrawWireSphere(transform.position, r);
    }
#endif
}
