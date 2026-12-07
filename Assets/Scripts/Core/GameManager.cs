using System;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;

/// <summary>Single-level game state, immediate respawn and the latest checkpoint.</summary>
[DisallowMultipleComponent]
public sealed class GameManager : MonoBehaviour
{
    // Subtracting frame timestamps can put an exact boundary just below its integer.
    private const double RunClockBoundaryTolerance = 0.000001d;
    private const int CountdownLength = 3;
    internal const float CountdownStepDuration = 1f;
    internal const float CountdownGoDuration = 0.6f;

    public static GameManager Instance { get; private set; }
    public enum GameState { Playing, Defeat, Victory, Countdown, Restarting, MainMenu, Paused, ResumeCountdown, CelebratingNucleo }

    internal static bool IsInMainMenu => Instance != null && Instance.State == GameState.MainMenu;
    internal static bool IsPauseMenuOpen => Instance != null && Instance.State == GameState.Paused;
    internal static bool IsMenuCursorVisible => IsInMainMenu || IsPauseMenuOpen ||
        (Instance != null && Instance.State == GameState.Victory &&
         Instance.victoryMenu != null && Instance.victoryMenu.isActiveAndEnabled);
    internal static bool IsRunPaused => Instance != null &&
        (Instance.State == GameState.Paused || Instance.State == GameState.ResumeCountdown);
    internal static bool IsCelebratingNucleo => Instance != null &&
        Instance.State == GameState.CelebratingNucleo;
    internal bool PauseMenuAvailable => pauseUIReady && pauseUI != null && pauseUI.isActiveAndEnabled;
    internal static bool GameplayControlsBlocked => Instance != null &&
        (IsRunPaused || IsCelebratingNucleo || Instance.State == GameState.MainMenu || Instance.State == GameState.Countdown ||
            Instance.State == GameState.Restarting ||
            Instance.runStartFrame == Time.frameCount);

    [Header("Startup UI")]
    [SerializeField] private MainMenuUI mainMenuUI;
    [SerializeField] private CanvasGroup gameplayCanvasGroup;
    [SerializeField] private PauseUI pauseUI;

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
    [SerializeField, Tooltip("Orden de los núcleos para el aviso de Objetivo.")]
    private Nucleo[] nucleoOrder = Array.Empty<Nucleo>();

    public int TotalNucleos => Mathf.Max(1, totalNucleos);
    public int CollectedNucleos { get; private set; }
    public bool AllNucleosCollected => CollectedNucleos >= TotalNucleos;

    /// <summary>Raised after a Nucleo is collected: collected count, required count.</summary>
    public event Action<int, int> NucleosChanged;
    internal event Action<Nucleo> NucleoCelebrationStarted;
    internal event Action<Nucleo> NucleoCelebrationEnded;
    internal PlayerController Player => playerController;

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
    public long RunElapsedCentiseconds => (long)(RunElapsedSeconds * 100d + RunClockBoundaryTolerance);
    internal long RunElapsedMilliseconds => (long)(RunElapsedSeconds * 1000d + RunClockBoundaryTolerance * 10d);
    private double RunElapsedSeconds => State == GameState.Victory || State == GameState.Restarting
        ? completedRunSeconds : ReadRunClockSeconds();
    internal bool RunUsesDebugLeaderboard { get; private set; }
    internal int CountdownStep { get; private set; } = -1;
    internal event Action<int> CountdownChanged;

    private static int? countdownOnReloadScene;
    private double countdownEndsAt;
    private double goShownAt;
    private double? runStartedAt;
    private double? runPausedAt;
    private double nucleoCelebrationEndsAt;
    private Nucleo celebratingNucleo;
    private double completedRunSeconds;
    private int runStartFrame = -1;
    private bool ownsWorldPause;
    private float timeScaleBeforePause;
    private double? restartKeyPressedAt;
    private bool respawnOnRestartKeyRelease;
    private bool pauseUIReady;
    private VictoryUI victoryMenu;
    private bool cursorWasLocked;
    private bool restoreCursorLock;
#if UNITY_WEBGL && !UNITY_EDITOR
    private bool wasFullScreen;
#endif

    public Checkpoint CurrentCheckpoint { get; private set; }
    internal DimensionManager Dimensions => dimensionManager;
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

        pauseUIReady = pauseUI != null && pauseUI.Initialize(this);
#if UNITY_WEBGL && !UNITY_EDITOR
        if (pauseUIReady) WebGLInput.stickyCursorLock = false;
#endif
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

        if (mainMenuUI != null) mainMenuUI.Hide();
        SetGameplayHudVisible(true);
        BeginCountdown(GameState.Countdown);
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
        if (Instance == this && (IsRunPaused || State == GameState.MainMenu || State == GameState.Countdown ||
            State == GameState.Restarting))
            PauseWorld();
        if (Instance == this && IsRunPaused)
            AudioRouting.SfxVolume.SetMuted(true);
    }

    private void OnDisable()
    {
        restartKeyPressedAt = null;
        if (State == GameState.CelebratingNucleo)
            FinishNucleoCelebration(Time.unscaledTimeAsDouble);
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
        if (UpdatePauseInput(keyboard, now)) return;
        if (State == GameState.CelebratingNucleo)
        {
            if (now >= nucleoCelebrationEndsAt)
                FinishNucleoCelebration(now);
            return;
        }
        if (UpdateRestartInput(keyboard, now)) return;

        if (State == GameState.Countdown || State == GameState.ResumeCountdown)
        {
            UpdateCountdown(now);
            return;
        }
        if (State != GameState.Playing) return;

        if (CountdownStep == 0 && now - goShownAt >= CountdownGoDuration)
            SetCountdownStep(-1);

        if (!debug) return;
        RunUsesDebugLeaderboard = true;
        if (keyboard?.f9Key.wasPressedThisFrame == true)
            TryCollectNucleo();
    }

    private void LateUpdate()
    {
        bool menuOpen = IsMenuCursorVisible;
        if (menuOpen && Cursor.lockState != CursorLockMode.None)
            Cursor.lockState = CursorLockMode.None;
        bool visible = menuOpen && (!IsPauseMenuOpen || pauseUI.WantsCursorVisible);
        if (Cursor.visible != visible)
            Cursor.visible = visible;
    }

    internal void ShowVictoryMenu(VictoryUI menu) => victoryMenu = menu;

    private bool UpdatePauseInput(Keyboard keyboard, double now)
    {
        bool cursorLocked = Cursor.lockState == CursorLockMode.Locked;
        bool hadCursorLock = cursorLocked || cursorWasLocked;
        bool browserReleasedCapture = false;
#if UNITY_WEBGL && !UNITY_EDITOR
        bool fullScreen = Screen.fullScreen;
        browserReleasedCapture = (cursorWasLocked && !cursorLocked) || (wasFullScreen && !fullScreen);
        wasFullScreen = fullScreen;
#endif
        cursorWasLocked = cursorLocked;
        if (!PauseMenuAvailable) return false;

        bool escapePressed = keyboard?.escapeKey.wasPressedThisFrame == true;
        bool pauseKeyPressed = keyboard?.pKey.wasPressedThisFrame == true;
        if (State == GameState.Paused)
        {
            if (escapePressed || pauseKeyPressed) pauseUI.BackOrResume();
            return true;
        }

        if (State != GameState.Playing || (!escapePressed && !pauseKeyPressed && !browserReleasedCapture))
            return false;

        restoreCursorLock = hadCursorLock;
        runPausedAt = now;
        restartKeyPressedAt = null;
        State = GameState.Paused;
        PauseWorld();
        AudioRouting.SfxVolume.SetMuted(true);
        SetCountdownStep(-1);
        SetGameplayHudVisible(false);
        pauseUI.Show();
        return true;
    }

    internal void ResumeRun()
    {
        if (State != GameState.Paused) return;

        pauseUI.Hide();
        SetGameplayHudVisible(true);
        BeginCountdown(GameState.ResumeCountdown);
        if (restoreCursorLock)
            Cursor.lockState = CursorLockMode.Locked;
    }

    internal void ReturnToMainMenu()
    {
        if (State == GameState.Paused && ReloadScene(skipMainMenu: false))
            pauseUI.Hide();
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
        if (playerController != null && playerController.IsTransferring)
            respawnOnRestartKeyRelease = false;

        if (!restartKey.isPressed && !restartKey.wasReleasedThisFrame)
        {
            restartKeyPressedAt = null;
            return false;
        }

        if (now - restartKeyPressedAt.Value >= Mathf.Max(0.1f, restartHoldDuration))
        {
            restartKeyPressedAt = null;
            return ReloadScene(skipMainMenu: true);
        }

        if (!restartKey.isPressed)
        {
            restartKeyPressedAt = null;
            if (respawnOnRestartKeyRelease && State == GameState.Playing) Respawn();
        }

        return false;
    }

    private void BeginCountdown(GameState countdownState)
    {
        State = countdownState;
        countdownEndsAt = Time.unscaledTimeAsDouble + CountdownLength * CountdownStepDuration;
        SetCountdownStep(CountdownLength);
    }

    private void UpdateCountdown(double now)
    {
        double remaining = countdownEndsAt - now;
        if (remaining > 0d)
        {
            SetCountdownStep(Math.Min(CountdownLength, (int)Math.Ceiling(remaining / CountdownStepDuration)));
            return;
        }

        if (State == GameState.ResumeCountdown)
            ResumeRunClock(now);
        else
        {
            runStartedAt = now;
            RunUsesDebugLeaderboard = debug;
        }

        goShownAt = now;
        runStartFrame = Time.frameCount;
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

    private bool ReloadScene(bool skipMainMenu)
    {
        Scene scene = SceneManager.GetActiveScene();
        if (scene.buildIndex < 0)
        {
            Debug.LogError($"GameManager could not reload '{scene.name}'. Add it to the build's scene list.", this);
            return false;
        }

        if (SceneManager.LoadSceneAsync(scene.buildIndex, LoadSceneMode.Single) == null)
            return false;

        countdownOnReloadScene = skipMainMenu ? scene.buildIndex : null;
        completedRunSeconds = ReadRunClockSeconds();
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
        AudioRouting.SfxVolume.SetMuted(false);
    }

    /// <summary>Counts a Nucleo once, only during play and while progress is incomplete.</summary>
    public bool TryCollectNucleo()
    {
        return TryCollectNucleo(null);
    }

    internal bool TryCollectNucleo(Nucleo source)
    {
        if (!isActiveAndEnabled || State != GameState.Playing || AllNucleosCollected)
            return false;

        if (source != null)
        {
            double now = Time.unscaledTimeAsDouble;
            runPausedAt = now;
            nucleoCelebrationEndsAt = now + Nucleo.CelebrationDuration;
            celebratingNucleo = source;
            restartKeyPressedAt = null;
            respawnOnRestartKeyRelease = false;
            State = GameState.CelebratingNucleo;
            PauseWorld();
            SetCountdownStep(-1);
            source.BeginCelebration();
        }

        CollectedNucleos++;
        NucleosChanged?.Invoke(CollectedNucleos, TotalNucleos);
        if (source != null)
            NucleoCelebrationStarted?.Invoke(source);
        return true;
    }

    private void FinishNucleoCelebration(double now)
    {
        if (celebratingNucleo != null)
            celebratingNucleo.gameObject.SetActive(false);
        celebratingNucleo = null;
        ResumeRunClock(now);
        runStartFrame = Time.frameCount;
        State = GameState.Playing;
        ResumeWorld();

        Nucleo nextNucleo = null;
        if (!AllNucleosCollected)
            nextNucleo = Array.Find(nucleoOrder, nucleo => nucleo != null && !nucleo.IsCollected);
        NucleoCelebrationEnded?.Invoke(nextNucleo);
    }

    private void ResumeRunClock(double now)
    {
        if (!runPausedAt.HasValue) return;
        runStartedAt += now - runPausedAt.Value;
        runPausedAt = null;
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
    public void Die() => Die(Defeat.DefeatType.Normal);

    public void Die(Defeat.DefeatType defeatType)
    {
        if (State != GameState.Playing) return;
        State = GameState.Defeat;
        PlayerDied?.Invoke();
        if (deathClip != null)
            SfxPlayer.PlayAtPoint(deathClip, playerRigidbody.position, deathVolume);
        Respawn(defeatType);
    }

    public void Respawn() => Respawn(Defeat.DefeatType.Normal);

    private void Respawn(Defeat.DefeatType defeatType)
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

        if (defeatType == Defeat.DefeatType.Special && playerController != null)
        {
            // Cleanup can move or re-enable level geometry before the destination is checked.
            Physics.SyncTransforms();
            if (playerController.TryGetSafeRespawnPose(out Pose safePose))
            {
                position = safePose.position;
                rotation = safePose.rotation;
                if (dimensionManager != null)
                    destinationDimension = dimensionManager.CurrentDimension;
            }
        }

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
        completedRunSeconds = ReadRunClockSeconds();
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

    private double ReadRunClockSeconds()
    {
        if (!runStartedAt.HasValue) return 0d;

        double clockTime = runPausedAt ?? Time.unscaledTimeAsDouble;
        return Math.Max(0d, clockTime - runStartedAt.Value);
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
