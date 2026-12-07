using System;
using UnityEngine;
using UnityEngine.Serialization;

/// <summary>
/// Bidirectional rocket transfer between two planet docks along one cubic Bezier path.
/// Attach this component to the persistent rocket root; its trigger is the interaction point.
/// The player follows a Seat Point inside the visual model, including its rotation,
/// without changing Rigidbody parentage during flight.
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(Collider))]
public sealed class PlanetTransfer : MonoBehaviour
{
    public enum DockSide { A, B }
    public enum ArrivalOrientationMode { Planet, Platform }

    [Serializable]
    private sealed class DockSettings
    {
        public Transform rocketPoint;
        public Transform playerArrivalPoint;
        public Planet gravity;
        public ArrivalOrientationMode arrivalOrientation = ArrivalOrientationMode.Planet;
        public PlatformOrientationSurface arrivalPlatform;

        public bool IsReady => rocketPoint != null && playerArrivalPoint != null &&
            gravity != null && gravity.isActiveAndEnabled &&
            (arrivalOrientation == ArrivalOrientationMode.Planet ||
             (arrivalPlatform != null && arrivalPlatform.isActiveAndEnabled));

        public PlatformOrientationSurface ActivePlatform =>
            arrivalOrientation == ArrivalOrientationMode.Platform ? arrivalPlatform : null;
    }

    [Header("Rocket")]
    [SerializeField] private Transform seatPoint;
    [SerializeField] private DockSide initialDock = DockSide.A;
    [SerializeField, Tooltip("Núcleo que se debe recoger para usar este cohete.")]
    private Nucleo requiredNucleo;

    [Header("Rocket Particles")]
    [SerializeField] ParticleSystem redFire;
    [SerializeField] ParticleSystem orangeFire;

    [Header("Rocket Visual Model")]
    [SerializeField] private Transform rocketModel;
    [SerializeField] private Vector3 dockModelRotation;
    [SerializeField] private Vector3 flightModelRotation;
    [FormerlySerializedAs("modelRotationMargin")]
    [SerializeField, Min(0f)] private float modelStartRotationMargin = 0.5f;
    [SerializeField, Min(0f)] private float modelEndRotationMargin = 0.5f;

    [Header("Dock A")]
    [SerializeField] private DockSettings dockA = new DockSettings();

    [Header("Dock B")]
    [SerializeField] private DockSettings dockB = new DockSettings();

    [Header("Bezier Path")]
    [SerializeField] private Transform controlPointA;
    [SerializeField] private Transform controlPointB;
    [SerializeField, Min(0.05f)] private float travelDuration = 3f;
    [SerializeField] private bool easeInOut = true;
    [SerializeField, Range(0.05f, 0.5f)] private float dockingRotationBlend = 0.25f;
    [SerializeField, Min(0f)] private float rotationSpeed = 360f;
    [SerializeField] private Vector3 rocketRotationOffset;
    [SerializeField, Min(0f)] private float arrivalCooldown = 1f;

    [Header("Music")]
    [SerializeField, Range(0f, 1f)] private float musicSwitchProgress = 0.5f;

    [Header("Rocket Audio")]
    [SerializeField] private AudioClip takeoffClip;
    [SerializeField] private AudioClip loopClip;
    [SerializeField] private AudioClip landingClip;
    [SerializeField, Range(0f, 1f)] private float rocketVolume = 1f;
    [SerializeField, Min(0f)] private float loopStartSeconds = 2.4f;
    [SerializeField, Min(0.1f)] private float landingDuration = 1.4f;

#if UNITY_EDITOR
    [Header("Scene View")]
    [SerializeField] private bool drawPathGizmos = true;
    private const int GizmoSegments = 48;
#endif

    private const float MinimumDirectionSqr = 0.000001f;

    private static PlanetTransfer lastUsedTransfer;

    private DockSide currentDock;
    private DockSide departureDock;
    private bool tripInProgress;
    private PlayerController travellingPlayer;
    private PlayerController lastTravellingPlayer;
    private GameManager subscribedGameManager;
    private Rigidbody travellingBody;
    private Rigidbody rocketBody;
    private RigidbodyInterpolation previousRocketInterpolation;
    private Quaternion modelOriginalLocalRotation;

    // World-space snapshots: changing a control handle during travel does not alter the flight.
    private Vector3 pathA;
    private Vector3 pathHandleA;
    private Vector3 pathHandleB;
    private Vector3 pathB;
    private Vector3 flightFrameUp;
    private Vector3 previousFlightForward;
    private float elapsedTime;

    // Music switches at the middle of the flight; cancels restore the departure track.
    private Planet musicDeparturePlanet;
    private bool musicSwitchApplied;

    // Rocket audio is created at runtime and lives under this transfer, so each
    // rocket stays independent and no scene reference is required.
    private GameObject rocketAudioHost;
    private AudioSource takeoffSource;
    private AudioSource loopSource;
    private bool loopStarted;
    private bool landingStarted;
    private bool audioCleanupScheduled;
    private float loopStartTime;
    private float landingStartTime;

    public DockSide CurrentDock => currentDock;
    public bool IsTraveling => tripInProgress;

    private DockSettings GetDock(DockSide side) => side == DockSide.A ? dockA : dockB;
    private static DockSide Opposite(DockSide side) => side == DockSide.A ? DockSide.B : DockSide.A;

    private void Reset()
    {
        Collider trigger = GetComponent<Collider>();
        if (trigger != null) trigger.isTrigger = true;
    }

    private void Awake()
    {
        Collider trigger = GetComponent<Collider>();
        if (trigger == null || !trigger.isTrigger)
        {
            Debug.LogError("PlanetTransfer: the rocket root requires a trigger Collider.", this);
            enabled = false;
            return;
        }

        rocketBody = GetComponent<Rigidbody>();
        if (rocketBody != null && !rocketBody.isKinematic)
        {
            Debug.LogError("PlanetTransfer: rocket Rigidbody must be kinematic (or absent).", this);
            enabled = false;
            return;
        }

        if (seatPoint == null || !seatPoint.IsChildOf(transform))
        {
            Debug.LogError("PlanetTransfer: Seat Point must be assigned and be a child of this rocket.", this);
            enabled = false;
            return;
        }

        if (rocketModel == null || rocketModel == transform || !rocketModel.IsChildOf(transform))
        {
            Debug.LogError("PlanetTransfer: Rocket Model must be assigned to a child of the rocket pivot.", this);
            enabled = false;
            return;
        }

        if (!seatPoint.IsChildOf(rocketModel))
        {
            Debug.LogError("PlanetTransfer: Seat Point must be a child of Rocket Model. Reparent it in the scene.", this);
            enabled = false;
            return;
        }

        modelOriginalLocalRotation = rocketModel.localRotation;

        // These references must remain stationary while the rocket moves.
        if (HasMovingRouteReference())
        {
            Debug.LogError("PlanetTransfer: dock, arrival and curve points must NOT be children of the rocket.", this);
            enabled = false;
            return;
        }

        currentDock = initialDock;
        DockSettings initial = GetDock(currentDock);
        if (initial != null && initial.rocketPoint != null)
            ParkAt(initial);
        else
            Debug.LogWarning("PlanetTransfer: the initial Rocket Point is missing.", this);
    }

    private void OnEnable()
    {
        BindGameManager();
    }

    private void Start()
    {
        // GameManager's Awake may run after this component's OnEnable.
        BindGameManager();
    }

    private void BindGameManager()
    {
        GameManager manager = GameManager.Instance;
        if (subscribedGameManager == manager)
            return;

        if (subscribedGameManager != null)
        {
            subscribedGameManager.BeforeRespawn -= HandleBeforeRespawn;
            subscribedGameManager.PlayerRespawned -= HandlePlayerRespawned;
        }

        subscribedGameManager = manager;
        if (subscribedGameManager != null)
        {
            subscribedGameManager.BeforeRespawn += HandleBeforeRespawn;
            subscribedGameManager.PlayerRespawned += HandlePlayerRespawned;
        }
    }

    internal bool IsLocked => requiredNucleo != null && !requiredNucleo.IsCollected;

    public bool CanInteract(PlayerController player) => !IsLocked && CanShowPrompt(player);

    internal bool CanShowPrompt(PlayerController player)
    {
        if (!isActiveAndEnabled || tripInProgress || player == null ||
            !player.CanBeginPlanetTransfer || seatPoint == null ||
            rocketModel == null || !seatPoint.IsChildOf(rocketModel) || travelDuration <= 0f)
            return false;

        DockSettings from = GetDock(currentDock);
        DockSettings to = GetDock(Opposite(currentDock));
        return from != null && to != null && from.IsReady && to.IsReady;
    }

    /// <summary>Called by PlayerInteraction when the player presses Interact near the rocket.</summary>
    public bool TryInteract(PlayerController player)
    {
        if (!CanInteract(player)) return false;

        Rigidbody body = player.GetComponent<Rigidbody>();
        if (body == null || !player.BeginPlanetTransfer()) return false;

        BindGameManager();
        lastUsedTransfer = this;
        lastTravellingPlayer = player;
        departureDock = currentDock;
        tripInProgress = true;
        DockSettings from = GetDock(departureDock);
        DockSettings to = GetDock(Opposite(departureDock));
        musicDeparturePlanet = from != null ? from.gravity : null;
        musicSwitchApplied = false;
        MusicManager.PrepareTransfer(to != null ? to.gravity : null);

        redFire.Play();
        orangeFire.Play();
        StartRocketAudio();

        travellingPlayer = player;
        travellingBody = body;
        elapsedTime = 0f;

        pathA = dockA.rocketPoint.position;
        pathB = dockB.rocketPoint.position;
        pathHandleA = controlPointA != null ? controlPointA.position : Vector3.Lerp(pathA, pathB, 1f / 3f);
        pathHandleB = controlPointB != null ? controlPointB.position : Vector3.Lerp(pathA, pathB, 2f / 3f);

        // Unity Rigidbody interpolation can overwrite a Transform driven from Update.
        // The rocket and passenger render together on every frame during the flight.
        if (rocketBody != null)
        {
            previousRocketInterpolation = rocketBody.interpolation;
            rocketBody.interpolation = RigidbodyInterpolation.None;
        }

        // Begin at the dock, not at the edge of a potentially wide interaction trigger.
        ParkAt(from);
        InitializeFlightFrame();
        // Seat Point defines the passenger's position and facing, even when
        // the model is rotated independently from the flight pivot.
        travellingBody.position = seatPoint.position;
        travellingBody.rotation = seatPoint.rotation;
        travellingBody.transform.SetPositionAndRotation(seatPoint.position, seatPoint.rotation);
        return true;
    }

    private void Update()
    {
        if (!tripInProgress || GameManager.IsRunPaused) return;
        if (travellingPlayer == null || travellingBody == null ||
            !travellingPlayer.isActiveAndEnabled || !travellingPlayer.IsTransferring ||
            seatPoint == null)
        {
            AbortTrip();
            return;
        }

        // Visual flight runs at render frequency; PlayerController suspends its
        // physics while travelling and disables Rigidbody interpolation.
        float deltaTime = Time.deltaTime;
        elapsedTime = Mathf.Min(travelDuration, elapsedTime + deltaTime);
        float progress = Mathf.Clamp01(elapsedTime / travelDuration);
        if (!musicSwitchApplied && progress >= musicSwitchProgress)
        {
            musicSwitchApplied = true;
            MusicManager.ApplyTransfer();
        }
        float curveProgress = easeInOut ? Mathf.SmoothStep(0f, 1f, progress) : progress;
        float t = departureDock == DockSide.A ? curveProgress : 1f - curveProgress;

        Vector3 position = EvaluateCurve(pathA, pathHandleA, pathHandleB, pathB, t);
        Vector3 direction = GetTravelDirection(t);

        Quaternion flightRotation = GetRocketRotation(direction, deltaTime);
        DockSettings destination = GetDock(Opposite(departureDock));
        if (destination == null || destination.rocketPoint == null)
        {
            AbortTrip();
            return;
        }

        // Blend toward the parked rotation before arrival rather than snapping
        // from the curve's tangent to the dock rotation on the final frame.
        float dockBlend = Mathf.InverseLerp(1f - dockingRotationBlend, 1f, progress);
        dockBlend = Mathf.SmoothStep(0f, 1f, dockBlend);
        Quaternion rotation = Quaternion.Slerp(flightRotation,
            destination.rocketPoint.rotation, dockBlend);
        transform.SetPositionAndRotation(position, rotation);
        ApplyModelRotation(elapsedTime);
        UpdateRocketAudio();

        // Sync the passenger in the same rendered frame as the rocket. A pending
        // MovePosition could otherwise be applied after disembarking.
        travellingBody.transform.SetPositionAndRotation(seatPoint.position, seatPoint.rotation);

        if (progress >= 1f)
            FinishTrip();
    }

    private void InitializeFlightFrame()
    {
        float startT = departureDock == DockSide.A ? 0f : 1f;
        previousFlightForward = GetTravelDirection(startT);

        // Remove the model-axis correction before choosing the flight-frame up.
        // This makes the initial orientation consistent with the dock rotation.
        Quaternion frameRotation = transform.rotation *
            Quaternion.Inverse(Quaternion.Euler(rocketRotationOffset));
        flightFrameUp = ChoosePerpendicularUp(previousFlightForward,
            frameRotation * Vector3.up, frameRotation * Vector3.right);
    }

    private Vector3 GetTravelDirection(float t)
    {
        float sign = departureDock == DockSide.A ? 1f : -1f;
        Vector3 direction = EvaluateTangent(pathA, pathHandleA, pathHandleB, pathB, t) * sign;

        // A handle placed exactly on an endpoint can make the derivative zero.
        // Sampling nearby points avoids an unstable LookRotation at that instant.
        if (direction.sqrMagnitude < MinimumDirectionSqr)
        {
            float before = Mathf.Max(0f, t - 0.005f);
            float after = Mathf.Min(1f, t + 0.005f);
            direction = (EvaluateCurve(pathA, pathHandleA, pathHandleB, pathB, after) -
                EvaluateCurve(pathA, pathHandleA, pathHandleB, pathB, before)) * sign;
        }
        if (direction.sqrMagnitude < MinimumDirectionSqr)
            direction = (pathB - pathA) * sign;
        if (direction.sqrMagnitude < MinimumDirectionSqr)
            return previousFlightForward.sqrMagnitude >= MinimumDirectionSqr
                ? previousFlightForward : transform.forward;
        return direction.normalized;
    }

    private static Vector3 ChoosePerpendicularUp(Vector3 forward, Vector3 preferredUp, Vector3 alternateUp)
    {
        Vector3 up = Vector3.ProjectOnPlane(preferredUp, forward);
        if (up.sqrMagnitude < MinimumDirectionSqr)
            up = Vector3.ProjectOnPlane(alternateUp, forward);
        if (up.sqrMagnitude < MinimumDirectionSqr)
            up = Vector3.ProjectOnPlane(Vector3.up, forward);
        if (up.sqrMagnitude < MinimumDirectionSqr)
            up = Vector3.ProjectOnPlane(Vector3.right, forward);
        return up.normalized;
    }

    private Quaternion GetRocketRotation(Vector3 forward, float deltaTime)
    {
        if (forward.sqrMagnitude < MinimumDirectionSqr) return transform.rotation;
        forward.Normalize();

        // Parallel transport carries the previous up axis through the smallest
        // forward-direction change. Re-projecting a fixed/world up axis each
        // frame can flip the rocket by 180/360 degrees at near-vertical tangents.
        float dot = Vector3.Dot(previousFlightForward, forward);
        Quaternion transport = dot < -0.9995f
            ? Quaternion.AngleAxis(180f, flightFrameUp)
            : Quaternion.FromToRotation(previousFlightForward, forward);
        Vector3 transportedUp = transport * flightFrameUp;
        flightFrameUp = ChoosePerpendicularUp(forward, transportedUp, transform.right);
        previousFlightForward = forward;

        Quaternion target = Quaternion.LookRotation(forward, flightFrameUp) *
            Quaternion.Euler(rocketRotationOffset);
        return rotationSpeed <= 0f ? target :
            Quaternion.RotateTowards(transform.rotation, target, rotationSpeed * deltaTime);
    }

    private void FinishTrip()
    {
        PlayerController player = travellingPlayer;
        DockSide destinationSide = Opposite(departureDock);
        DockSettings destination = GetDock(destinationSide);

        if (player == null || destination == null || !destination.IsReady)
        {
            AbortTrip();
            return;
        }

        // The final Update frame has already reached the destination position
        // and rotation, so ParkAt does not introduce a visible jump.
        ParkAt(destination);
        if (!player.CompletePlanetTransfer(destination.gravity,
                destination.playerArrivalPoint.position, arrivalCooldown,
                destination.ActivePlatform))
        {
            AbortTrip();
            return;
        }

        BindGameManager();
        if (subscribedGameManager != null)
            subscribedGameManager.SetRespawnPoint(destination.playerArrivalPoint);

        ReleaseRocketAudioOnArrival();
        currentDock = destinationSide;
        ClearTripReferences();
    }

    private void AbortTrip(bool restoreSwitcher = true)
    {
        if (travellingPlayer != null && travellingPlayer.IsTransferring)
            travellingPlayer.CancelPlanetTransfer(restoreSwitcher);

        DockSettings departure = GetDock(departureDock);
        if (departure != null && departure.rocketPoint != null)
            ParkAt(departure);
        MusicManager.CancelTransfer(musicDeparturePlanet);
        StopRocketAudio();
        ClearTripReferences();
    }

    private void ClearTripReferences()
    {
        if (rocketBody != null)
            rocketBody.interpolation = previousRocketInterpolation;

        redFire.Stop();
        orangeFire.Stop();
        
        tripInProgress = false;
        travellingPlayer = null;
        travellingBody = null;
        elapsedTime = 0f;
        flightFrameUp = Vector3.zero;
        previousFlightForward = Vector3.zero;
        musicDeparturePlanet = null;
        musicSwitchApplied = false;
    }

    private void ParkAt(DockSettings dock)
    {
        if (dock?.rocketPoint == null) return;
        transform.SetPositionAndRotation(dock.rocketPoint.position, dock.rocketPoint.rotation);
        ApplyModelRotation(0f);
    }

    private void ApplyModelRotation(float flightTime)
    {
        if (rocketModel == null) return;

        // Each end has an independent transition duration. Both timings apply
        // to either travel direction; a zero margin makes that end instantaneous.
        // If margins overlap, Min keeps the model between dock and flight
        // rotations without introducing an abrupt change.
        float startBlend = modelStartRotationMargin <= Mathf.Epsilon
            ? (flightTime > 0f ? 1f : 0f)
            : Mathf.Clamp01(flightTime / modelStartRotationMargin);
        float endBlend = modelEndRotationMargin <= Mathf.Epsilon
            ? (flightTime < travelDuration ? 1f : 0f)
            : Mathf.Clamp01((travelDuration - flightTime) / modelEndRotationMargin);
        float flightWeight = Mathf.SmoothStep(0f, 1f, Mathf.Min(startBlend, endBlend));

        Quaternion dockRotation = modelOriginalLocalRotation * Quaternion.Euler(dockModelRotation);
        Quaternion cruiseRotation = modelOriginalLocalRotation * Quaternion.Euler(flightModelRotation);
        rocketModel.localRotation = Quaternion.Slerp(dockRotation, cruiseRotation, flightWeight);
    }

    private void StartRocketAudio()
    {
        StopRocketAudio();
        if (takeoffClip == null && loopClip == null && landingClip == null) return;

        // Inspector values drive the sequence: the audible parts of the clips
        // are shorter than their file lengths, so explicit offsets are used.
        loopStartTime = Mathf.Max(0f, loopStartSeconds);
        landingStartTime = landingClip != null
            ? Mathf.Max(0f, travelDuration - landingDuration)
            : float.PositiveInfinity;

        rocketAudioHost = new GameObject("RocketAudio");
        rocketAudioHost.transform.SetParent(transform, false);
        takeoffSource = CreateRocketSource("Takeoff");
        loopSource = CreateRocketSource("Loop");

        if (takeoffClip != null)
        {
            takeoffSource.clip = takeoffClip;
            takeoffSource.Play();
        }
        if (loopClip != null)
        {
            loopSource.clip = loopClip;
            loopSource.loop = true;
        }
    }

    private AudioSource CreateRocketSource(string name)
    {
        GameObject child = new GameObject(name);
        child.transform.SetParent(rocketAudioHost.transform, false);

        AudioSource source = child.AddComponent<AudioSource>();
        source.playOnAwake = false;
        source.loop = false;
        source.spatialBlend = 1f;
        source.volume = rocketVolume;
        source.outputAudioMixerGroup = AudioRouting.SfxGroup;
        return source;
    }

    private void UpdateRocketAudio()
    {
        if (rocketAudioHost == null) return;

        if (!loopStarted && !landingStarted && elapsedTime >= loopStartTime)
        {
            loopStarted = true;
            if (loopSource != null && loopSource.clip != null)
            {
                if (takeoffSource != null) takeoffSource.Stop();
                loopSource.loop = true;
                loopSource.Play();
            }
        }

        // Starts when the remaining travel matches the configured audible
        // duration, so the landing sound ends as the rocket reaches its dock.
        if (!landingStarted && elapsedTime >= landingStartTime)
            StartLandingAudio();
    }

    private void StartLandingAudio()
    {
        landingStarted = true;

        if (takeoffSource != null) takeoffSource.Stop();
        if (loopSource != null) loopSource.Stop();

        if (landingClip == null || rocketAudioHost == null) return;
        if (takeoffSource == null) takeoffSource = CreateRocketSource("Landing");

        takeoffSource.loop = false;
        takeoffSource.clip = landingClip;
        takeoffSource.volume = rocketVolume;
        takeoffSource.Play();

        audioCleanupScheduled = true;
        UnityEngine.Object.Destroy(rocketAudioHost, landingDuration);
    }

    private void StopRocketAudio()
    {
        if (takeoffSource != null) takeoffSource.Stop();
        if (loopSource != null) loopSource.Stop();
        if (rocketAudioHost != null) UnityEngine.Object.Destroy(rocketAudioHost);

        rocketAudioHost = null;
        takeoffSource = null;
        loopSource = null;
        loopStarted = false;
        landingStarted = false;
        audioCleanupScheduled = false;
        loopStartTime = 0f;
        landingStartTime = float.PositiveInfinity;
    }

    private void ReleaseRocketAudioOnArrival()
    {
        if (rocketAudioHost == null || audioCleanupScheduled) return;
        audioCleanupScheduled = true;
        UnityEngine.Object.Destroy(rocketAudioHost);
    }

    private void OnDisable()
    {
        if (subscribedGameManager != null)
        {
            subscribedGameManager.BeforeRespawn -= HandleBeforeRespawn;
            subscribedGameManager.PlayerRespawned -= HandlePlayerRespawned;
            subscribedGameManager = null;
        }

        if (tripInProgress)
            AbortTrip();
    }

    private void OnDestroy()
    {
        if (lastUsedTransfer == this)
            lastUsedTransfer = null;
    }

    private void HandleBeforeRespawn()
    {
        if (lastUsedTransfer == this && tripInProgress)
            AbortTrip(false);
    }

    private void HandlePlayerRespawned()
    {
        if (lastUsedTransfer != this || lastTravellingPlayer == null)
            return;

        Transform pointA = dockA?.rocketPoint;
        Transform pointB = dockB?.rocketPoint;
        if (pointA == null && pointB == null)
            return;

        Vector3 playerPosition = lastTravellingPlayer.transform.position;
        DockSide nearest = currentDock;
        if (pointA == null)
            nearest = DockSide.B;
        else if (pointB == null)
            nearest = DockSide.A;
        else
        {
            float distanceA = (pointA.position - playerPosition).sqrMagnitude;
            float distanceB = (pointB.position - playerPosition).sqrMagnitude;
            if (distanceA < distanceB)
                nearest = DockSide.A;
            else if (distanceB < distanceA)
                nearest = DockSide.B;
        }

        currentDock = nearest;
        ParkAt(GetDock(currentDock));
    }

    private bool HasMovingRouteReference()
    {
        return IsOnRocket(controlPointA) || IsOnRocket(controlPointB) ||
            IsOnRocket(dockA?.rocketPoint) || IsOnRocket(dockB?.rocketPoint) ||
            IsOnRocket(dockA?.playerArrivalPoint) || IsOnRocket(dockB?.playerArrivalPoint);
    }

    private bool IsOnRocket(Transform reference) =>
        reference != null && reference.IsChildOf(transform);

    private static Vector3 EvaluateCurve(Vector3 a, Vector3 h1, Vector3 h2, Vector3 b, float t)
    {
        float u = 1f - t;
        return (u * u * u) * a + (3f * u * u * t) * h1 +
               (3f * u * t * t) * h2 + (t * t * t) * b;
    }

    private static Vector3 EvaluateTangent(Vector3 a, Vector3 h1, Vector3 h2, Vector3 b, float t)
    {
        float u = 1f - t;
        return (3f * u * u) * (h1 - a) +
               (6f * u * t) * (h2 - h1) +
               (3f * t * t) * (b - h2);
    }

#if UNITY_EDITOR
    private void OnDrawGizmosSelected()
    {
        if (!drawPathGizmos || dockA?.rocketPoint == null || dockB?.rocketPoint == null)
            return;

        Vector3 a = dockA.rocketPoint.position;
        Vector3 b = dockB.rocketPoint.position;
        Vector3 h1 = controlPointA != null ? controlPointA.position : Vector3.Lerp(a, b, 1f / 3f);
        Vector3 h2 = controlPointB != null ? controlPointB.position : Vector3.Lerp(a, b, 2f / 3f);

        Gizmos.color = new Color(1f, 0.65f, 0.2f, 0.7f);
        Gizmos.DrawLine(a, h1);
        Gizmos.DrawLine(h2, b);
        Gizmos.DrawWireSphere(h1, 0.24f);
        Gizmos.DrawWireSphere(h2, 0.24f);

        Gizmos.color = Color.cyan;
        Vector3 previous = a;
        for (int i = 1; i <= GizmoSegments; i++)
        {
            Vector3 current = EvaluateCurve(a, h1, h2, b, (float)i / GizmoSegments);
            Gizmos.DrawLine(previous, current);
            previous = current;
        }
        Gizmos.DrawWireSphere(a, 0.3f);
        Gizmos.DrawWireSphere(b, 0.3f);
    }
#endif
}
