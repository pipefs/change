using System;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;

/// <summary>Single-level game state, immediate respawn and the latest checkpoint.</summary>
[DisallowMultipleComponent]
public sealed class GameManager : MonoBehaviour
{
    private const double RunClockBoundaryTolerance = 0.000001d;
    private const int CountdownLength = 3;
    internal const float CountdownStepDuration = 1f;
    internal const float CountdownGoDuration = 0.6f;

    public static GameManager Instance { get; private set; }
    public enum GameState { Playing, Defeat, Victory, Countdown, Restarting, MainMenu }

    internal static bool IsInMainMenu => Instance != null && Instance.State == GameState.MainMenu;
    internal static bool GameplayControlsBlocked => Instance != null &&
        (Instance.State == GameState.MainMenu || Instance.State == GameState.Countdown ||
            Instance.State == GameState.Restarting ||
            Instance.runStartFrame == Time.frameCount);

    [Header("Startup UI")]
    [SerializeField] private MainMenuUI mainMenuUI;
    [SerializeField] private CanvasGroup gameplayCanvasGroup;

    [Header("Player")]
    [SerializeField] private Rigidbody playerRigidbody;
    [SerializeField] private PlayerController playerController;
    [SerializeField] private DimensionSwitcher dimensionSwitcher;
    [SerializeField] private DimensionManager dimensionManager;

    [SerializeField, Tooltip("Pulsa F9 en la vista Game para añadir un núcleo durante la partida.")]
    private bool debug;

    [Header("Restart")]
    [SerializeField, Min(0.1f), Tooltip("Tiempo en segundos que debes mantener R para reiniciar la escena.")]
    private float restartHoldDuration = 0.75f;

    [Header("Death Audio")]
    [SerializeField] private AudioClip deathClip;
    [SerializeField, Range(0f, 1f)] private float deathVolume = 1f;

    [Header("Nucleos")]
    [SerializeField, Min(1)] private int totalNucleos = 1;

    public int TotalNucleos => Mathf.Max(1, totalNucleos);
    public int CollectedNucleos { get; private set; }
    public bool AllNucleosCollected => CollectedNucleos >= TotalNucleos;

    /// <summary>Raised after a Nucleo is collected: collected count, required count.</summary>
    public event Action<int, int> NucleosChanged;

    [Header("Monedas")]
    [SerializeField, Min(0), Tooltip("0 = sumar automáticamente el valor de las monedas presentes en la escena.")]
    private int totalCoins;

    private int registeredCoins;

    /// <summary>Serialized total, or the sum of the values of the detected coins when it is zero.</summary>
    public int TotalCoins => totalCoins > 0 ? totalCoins : registeredCoins;
    public int CollectedCoins { get; private set; }
    public bool AllCoinsCollected => TotalCoins > 0 && CollectedCoins >= TotalCoins;

    /// <summary>Raised after a coin is collected or detected: collected count, total count.</summary>
    public event Action<int, int> CoinsChanged;

    public GameState State { get; private set; } = GameState.MainMenu;
    public long RunElapsedCentiseconds => State == GameState.Victory || State == GameState.Restarting
        ? completedRunCentiseconds : ReadRunClock();
    internal bool RunUsesDebugLeaderboard { get; private set; }
    internal int CountdownStep { get; private set; } = -1;
    internal event Action<int> CountdownChanged;

    private static int? countdownOnReloadScene;
    private double countdownEndsAt;
    private double? runStartedAt;
    private long completedRunCentiseconds;
    private int runStartFrame = -1;
    private bool ownsWorldPause;
    private float timeScaleBeforePause;
    private double? restartKeyPressedAt;
    private bool respawnOnRestartKeyRelease;

    public Checkpoint CurrentCheckpoint { get; private set; }
    private Transform currentArrivalPoint;
    private Vector3 startingPointPosition;
    private Quaternion startingPointRotation;
    private bool hasStartingPoint;

    /// <summary>Emitted after entering Defeat, before the immediate respawn.</summary>
    public event Action PlayerDied;
    /// <summary>Emitted before controllers are disabled and the player is teleported.</summary>
    public event Action BeforeRespawn;
    /// <summary>Emitted once the player is restored to Playing.</summary>
    public event Action PlayerRespawned;

    private DimensionManager.Dimension initialDimension;
    private DimensionManager.Dimension checkpointDimension;
    private bool initialKinematic;
    private bool initialDetectCollisions;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStartupState() => countdownOnReloadScene = null;

    private void Awake()
    {
        if (playerRigidbody == null && playerController != null)
            playerRigidbody = playerController.GetComponent<Rigidbody>();

        if (playerRigidbody == null)
        {
            Debug.LogError("GameManager requires the Player Rigidbody.", this);
            enabled = false;
            return;
        }

        if (playerController == null)
            playerController = playerRigidbody.GetComponent<PlayerController>();
        
        if (dimensionSwitcher == null)
            dimensionSwitcher = playerRigidbody.GetComponent<DimensionSwitcher>();
        
        if (dimensionManager == null)
            dimensionManager = FindFirstObjectByType<DimensionManager>();

        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }

        Instance = this;

        initialKinematic = playerRigidbody.isKinematic;
        initialDetectCollisions = playerRigidbody.detectCollisions;
        SetGameplayHudVisible(false);
    }

    private void Start()
    {
        if (dimensionManager != null)
            initialDimension = dimensionManager.CurrentDimension;

        bool skipMenu = countdownOnReloadScene == gameObject.scene.buildIndex;
        countdownOnReloadScene = null;
        if (mainMenuUI != null && mainMenuUI.Initialize(this) && !skipMenu)
        {
            mainMenuUI.Show();
            return;
        }

        StartRun();
    }

    internal void StartRun()
    {
        if (!isActiveAndEnabled || State != GameState.MainMenu) return;

        State = GameState.Countdown;
        if (mainMenuUI != null) mainMenuUI.Hide();
        SetGameplayHudVisible(true);
        countdownEndsAt = Time.unscaledTimeAsDouble + CountdownLength * CountdownStepDuration;
        SetCountdownStep(CountdownLength);
    }

    private void SetGameplayHudVisible(bool visible)
    {
        if (gameplayCanvasGroup == null) return;
        gameplayCanvasGroup.alpha = visible ? 1f : 0f;
        gameplayCanvasGroup.interactable = false;
        gameplayCanvasGroup.blocksRaycasts = false;
    }

    private void OnEnable()
    {
        if (Instance == this && (State == GameState.MainMenu || State == GameState.Countdown ||
            State == GameState.Restarting))
            PauseWorld();
    }

    private void OnDisable()
    {
        restartKeyPressedAt = null;
        ResumeWorld();
    }

    private void OnApplicationFocus(bool hasFocus)
    {
        if (!hasFocus) restartKeyPressedAt = null;
    }

    private void Update()
    {
        Keyboard keyboard = Keyboard.current;
        double now = Time.unscaledTimeAsDouble;
        if (UpdateRestartInput(keyboard, now)) return;

        if (State == GameState.Countdown)
        {
            UpdateCountdown(now);
            return;
        }
        if (State != GameState.Playing) return;

        if (CountdownStep == 0 && now - runStartedAt.Value >= CountdownGoDuration)
            SetCountdownStep(-1);

        if (!debug) return;
        RunUsesDebugLeaderboard = true;
        if (keyboard?.f9Key.wasPressedThisFrame == true)
            TryCollectNucleo();
    }

    private bool UpdateRestartInput(Keyboard keyboard, double now)
    {
        if (keyboard == null || (State != GameState.Countdown && State != GameState.Playing))
        {
            restartKeyPressedAt = null;
            return false;
        }

        var restartKey = keyboard.rKey;
        if (restartKey.wasPressedThisFrame)
        {
            restartKeyPressedAt = now;
            respawnOnRestartKeyRelease = State == GameState.Playing;
        }

        if (!restartKeyPressedAt.HasValue) return false;
        if (!restartKey.isPressed && !restartKey.wasReleasedThisFrame)
        {
            restartKeyPressedAt = null;
            return false;
        }

        if (now - restartKeyPressedAt.Value >= Mathf.Max(0.1f, restartHoldDuration))
        {
            restartKeyPressedAt = null;
            return TryRestartScene();
        }

        if (!restartKey.isPressed)
        {
            restartKeyPressedAt = null;
            if (respawnOnRestartKeyRelease && State == GameState.Playing) Respawn();
        }

        return false;
    }

    private void UpdateCountdown(double now)
    {
        double remaining = countdownEndsAt - now;
        if (remaining > 0d)
        {
            SetCountdownStep(Math.Min(CountdownLength, (int)Math.Ceiling(remaining / CountdownStepDuration)));
            return;
        }

        runStartedAt = now;
        runStartFrame = Time.frameCount;
        RunUsesDebugLeaderboard = debug;
        State = GameState.Playing;
        ResumeWorld();
        SetCountdownStep(0);
    }

    private void SetCountdownStep(int step)
    {
        if (CountdownStep == step) return;
        CountdownStep = step;
        CountdownChanged?.Invoke(step);
    }

    private bool TryRestartScene()
    {
        Scene scene = SceneManager.GetActiveScene();
        if (scene.buildIndex < 0)
        {
            Debug.LogError($"GameManager could not restart '{scene.name}'. Add it to the build's scene list.", this);
            return false;
        }

        if (SceneManager.LoadSceneAsync(scene.buildIndex, LoadSceneMode.Single) == null)
            return false;

        countdownOnReloadScene = scene.buildIndex;
        completedRunCentiseconds = ReadRunClock();
        State = GameState.Restarting;
        PauseWorld();
        SetCountdownStep(-1);
        return true;
    }

    private void PauseWorld()
    {
        if (ownsWorldPause) return;
        timeScaleBeforePause = Time.timeScale;
        ownsWorldPause = true;
        Time.timeScale = 0f;
    }

    private void ResumeWorld()
    {
        if (!ownsWorldPause) return;
        Time.timeScale = timeScaleBeforePause;
        ownsWorldPause = false;
    }

    /// <summary>Counts a Nucleo once, only during play and while progress is incomplete.</summary>
    public bool TryCollectNucleo()
    {
        if (!isActiveAndEnabled || State != GameState.Playing || AllNucleosCollected)
            return false;

        CollectedNucleos++;
        NucleosChanged?.Invoke(CollectedNucleos, TotalNucleos);
        return true;
    }

    /// <summary>Adds the value of one pickup while playing.</summary>
    public bool TryCollectCoin(int value = 1)
    {
        if (!isActiveAndEnabled || State != GameState.Playing || value <= 0)
            return false;

        CollectedCoins = (int)Math.Min((long)CollectedCoins + value, int.MaxValue);
        CoinsChanged?.Invoke(CollectedCoins, TotalCoins);
        return true;
    }

    /// <summary>Includes a pickup's value in the automatic total.</summary>
    internal void RegisterCoin(int value = 1)
    {
        if (value <= 0) return;

        registeredCoins = (int)Math.Min((long)registeredCoins + value, int.MaxValue);
        CoinsChanged?.Invoke(CollectedCoins, TotalCoins);
    }

    /// <summary>Used by checkpoint, hazard and goal triggers to identify this player.</summary>
    public bool IsPlayer(Collider other)
    {
        return other != null && other.attachedRigidbody == playerRigidbody;
    }

    public void SetCheckpoint(Checkpoint checkpoint)
    {
        if (State != GameState.Playing || checkpoint == null || checkpoint == CurrentCheckpoint)
            return;

        if (CurrentCheckpoint != null)
            CurrentCheckpoint.Deactivate();

        CurrentCheckpoint = checkpoint;
        currentArrivalPoint = null;
        if (dimensionManager != null)
            checkpointDimension = dimensionManager.CurrentDimension;

        checkpoint.Activate();
    }

    /// <summary>Use a completed planet transfer's arrival point as the latest respawn.</summary>
    public bool SetRespawnPoint(Transform arrivalPoint)
    {
        if (State != GameState.Playing || arrivalPoint == null)
            return false;

        if (CurrentCheckpoint != null)
            CurrentCheckpoint.Deactivate();

        CurrentCheckpoint = null;
        currentArrivalPoint = arrivalPoint;
        if (dimensionManager != null)
            checkpointDimension = dimensionManager.CurrentDimension;
        return true;
    }

    /// <summary>Captured by the player at Start; used when no checkpoint or arrival point exists.</summary>
    internal void SetStartingPoint(Vector3 position, Quaternion rotation)
    {
        startingPointPosition = position;
        startingPointRotation = rotation;
        hasStartingPoint = true;
    }

    /// <summary>Defeat is transient: immediately respawn and return to Playing.</summary>
    public void Die()
    {
        if (State != GameState.Playing) return;
        State = GameState.Defeat;
        PlayerDied?.Invoke();
        if (deathClip != null)
            SfxPlayer.PlayAtPoint(deathClip, playerRigidbody.position, deathVolume);
        Respawn();
    }

    public void Respawn()
    {
        if (playerRigidbody == null || (State != GameState.Playing && State != GameState.Defeat))
            return;

        BeforeRespawn?.Invoke();

        // Disable input/controllers before teleporting, resetting their cached jump/input state.
        if (dimensionSwitcher != null) dimensionSwitcher.enabled = false;
        if (playerController != null) playerController.enabled = false;

        Vector3 position = currentArrivalPoint != null ? currentArrivalPoint.position :
            CurrentCheckpoint != null ? CurrentCheckpoint.SpawnPosition :
            hasStartingPoint ? startingPointPosition : playerRigidbody.position;
        Quaternion rotation = currentArrivalPoint != null ? currentArrivalPoint.rotation :
            CurrentCheckpoint != null ? CurrentCheckpoint.SpawnRotation :
            hasStartingPoint ? startingPointRotation : playerRigidbody.rotation;
        DimensionManager.Dimension destinationDimension = currentArrivalPoint != null || CurrentCheckpoint != null
            ? checkpointDimension : initialDimension;

        playerRigidbody.isKinematic = true;
        playerRigidbody.detectCollisions = false;
        playerRigidbody.position = position;
        playerRigidbody.rotation = rotation;
        playerRigidbody.transform.SetPositionAndRotation(position, rotation);
        Physics.SyncTransforms();

        // Use an explicit forced restore: respawning must not be blocked by overlapping geometry.
        // ChallengeController has already cancelled the active challenge via BeforeRespawn.
        if (dimensionManager != null)
            dimensionManager.SetDimension(destinationDimension);

        playerRigidbody.isKinematic = initialKinematic;
        playerRigidbody.detectCollisions = initialDetectCollisions;
        if (!playerRigidbody.isKinematic)
        {
            playerRigidbody.linearVelocity = Vector3.zero;
            playerRigidbody.angularVelocity = Vector3.zero;
            playerRigidbody.WakeUp();
        }

        State = GameState.Playing;
        if (playerController != null) playerController.enabled = true;
        if (dimensionSwitcher != null) dimensionSwitcher.enabled = true;
        PlayerRespawned?.Invoke();
    }

    public void Win()
    {
        if (State != GameState.Playing) return;
        completedRunCentiseconds = ReadRunClock();
        RunUsesDebugLeaderboard |= debug;
        State = GameState.Victory;
        SetCountdownStep(-1);

        if (dimensionSwitcher != null) dimensionSwitcher.enabled = false;
        if (playerController != null) playerController.enabled = false;

        if (!playerRigidbody.isKinematic)
        {
            playerRigidbody.linearVelocity = Vector3.zero;
            playerRigidbody.angularVelocity = Vector3.zero;
        }
        playerRigidbody.isKinematic = true;
        playerRigidbody.detectCollisions = false;
    }

    private long ReadRunClock()
    {
        if (!runStartedAt.HasValue) return 0L;

        double centiseconds = Math.Max(0d, Time.unscaledTimeAsDouble - runStartedAt.Value) * 100d;
        // Subtracting frame timestamps can put an exact boundary just below its integer.
        return (long)(centiseconds + RunClockBoundaryTolerance);
    }

    private void OnDestroy()
    {
        if (Instance == this)
        {
            ResumeWorld();
            Instance = null;
        }
    }
}
