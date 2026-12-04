using UnityEngine;
using UnityEngine.Audio;
#if UNITY_WEBGL && !UNITY_EDITOR
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Utilities;
#endif

/// <summary>
/// Plays the main menu tracks and crossfades music as the player travels between planets.
/// </summary>
public sealed class MusicManager : MonoBehaviour
{
    private const float MusicSourceVolume = 1f;
    private const float CrossfadeDuration = 2f;
    private const float MenuCrossfadeDuration = 0.5f;

    private static MusicManager instance;
    private static Planet pendingTransferPlanet;

    private readonly AudioSource[] sources = new AudioSource[2];
    private readonly Planet[] sourcePlanets = new Planet[2];
    private readonly bool[] waitingForLoop = new bool[2];

    private AudioSource menuMusic;
    private AudioSource menuAmbience;
    private float menuAmbienceVolume;
    private bool menuActive;
    private float menuFadeRemaining;
    private bool playbackAllowed = true;
#if UNITY_WEBGL && !UNITY_EDITOR
    private System.IDisposable firstInteraction;
#endif
    private PlayerController player;
    private int currentSource;
    private Planet currentPlanet;
    private bool fading;
    private int fadeFrom;
    private int fadeTo;
    private float fadeElapsed;
    private float fadeDuration;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Bootstrap()
    {
        if (instance != null) return;
        GameObject host = new GameObject("MusicManager");
        host.AddComponent<MusicManager>();
    }

    internal static void PlayMainMenu(AudioClip music, AudioClip ambience, float ambienceVolume)
    {
        if (instance != null)
            instance.StartMainMenu(music, ambience, ambienceVolume);
    }

    /// <summary>Remember the destination track without changing the music yet.</summary>
    public static void PrepareTransfer(Planet destination)
    {
        pendingTransferPlanet = destination;
    }

    /// <summary>Start the crossfade to the track prepared for the trip destination.</summary>
    public static void ApplyTransfer()
    {
        Planet destination = pendingTransferPlanet;
        pendingTransferPlanet = null;
        if (destination != null && instance != null)
            instance.Request(destination, CrossfadeDuration);
    }

    /// <summary>Discard a pending switch and fade back to the departure planet.</summary>
    public static void CancelTransfer(Planet fallback)
    {
        pendingTransferPlanet = null;
        if (fallback != null && instance != null)
            instance.Request(fallback, CrossfadeDuration);
    }

    private void Awake()
    {
        if (instance != null && instance != this)
        {
            Destroy(gameObject);
            return;
        }

        instance = this;
        // Older scenes place this singleton under a scene object.
        if (transform.parent != null) transform.SetParent(null, true);
        DontDestroyOnLoad(gameObject);
        AudioMixerGroup musicGroup = AudioRouting.MusicGroup;
        for (int i = 0; i < sources.Length; i++)
            sources[i] = CreateAudioSource(musicGroup);

        menuMusic = CreateAudioSource(musicGroup);
        menuAmbience = CreateAudioSource(AudioRouting.SfxGroup);

#if UNITY_WEBGL && !UNITY_EDITOR
        playbackAllowed = false;
        firstInteraction = InputSystem.onAnyButtonPress
            .Where(control => control.device is Keyboard or Touchscreen ||
                (control.device is Mouse mouse && control == mouse.leftButton))
            .CallOnce(_ =>
            {
                firstInteraction = null;
                playbackAllowed = true;
                if (menuActive && GameManager.IsInMainMenu) PlayMenuLoops();
            });
#endif
    }

    private AudioSource CreateAudioSource(AudioMixerGroup outputGroup)
    {
        AudioSource source = gameObject.AddComponent<AudioSource>();
        source.playOnAwake = false;
        source.spatialBlend = 0f;
        source.volume = 0f;
        source.outputAudioMixerGroup = outputGroup;
        return source;
    }

    private void Start()
    {
        if (playbackAllowed && !GameManager.IsInMainMenu && TryBindPlayer())
            Request(player.GravitySource, 0f);
    }

    private void OnDestroy()
    {
        if (instance != this) return;

#if UNITY_WEBGL && !UNITY_EDITOR
        firstInteraction?.Dispose();
#endif
        pendingTransferPlanet = null;
        if (player != null)
            player.PlanetChanged -= OnPlanetChanged;
        instance = null;
    }

    private void Update()
    {
        if (!playbackAllowed || GameManager.IsInMainMenu) return;

        bool leavingMenu = menuActive;
        if (leavingMenu)
        {
            menuActive = false;
            menuFadeRemaining = MenuCrossfadeDuration;
        }

        if ((leavingMenu || player == null) && TryBindPlayer())
            Request(player.GravitySource, leavingMenu ? MenuCrossfadeDuration : CrossfadeDuration);

        UpdateMenuFade();

        // Intro clips play once; their source then switches to the planet's loop.
        for (int i = 0; i < sources.Length; i++)
        {
            if (!waitingForLoop[i] || sources[i].isPlaying) continue;
            waitingForLoop[i] = false;
            AudioClip loop = sourcePlanets[i] != null ? sourcePlanets[i].MusicLoop : null;
            if (loop == null) continue;
            sources[i].clip = loop;
            sources[i].loop = true;
            sources[i].Play();
        }

        if (!fading) return;
        fadeElapsed += Time.unscaledDeltaTime;
        float t = fadeDuration <= 0f ? 1f : Mathf.Clamp01(fadeElapsed / fadeDuration);
        sources[fadeFrom].volume = MusicSourceVolume * (1f - t);
        sources[fadeTo].volume = MusicSourceVolume * t;
        if (t < 1f) return;

        StopPlanetSource(fadeFrom);
        sources[fadeTo].volume = MusicSourceVolume;
        fading = false;
    }

    private void StartMainMenu(AudioClip music, AudioClip ambience, float ambienceVolume)
    {
        StopPlanetMusic();
        menuActive = true;
        menuFadeRemaining = 0f;
        menuAmbienceVolume = Mathf.Clamp01(ambienceVolume);
        PrepareMenuLoop(menuMusic, music, MusicSourceVolume);
        PrepareMenuLoop(menuAmbience, ambience, menuAmbienceVolume);
        if (playbackAllowed) PlayMenuLoops();
    }

    private static void PrepareMenuLoop(AudioSource source, AudioClip clip, float volume)
    {
        source.Stop();
        source.clip = clip;
        source.loop = true;
        source.volume = volume;
    }

    private void PlayMenuLoops()
    {
        if (menuMusic.clip != null) menuMusic.Play();
        if (menuAmbience.clip != null) menuAmbience.Play();
    }

    private void UpdateMenuFade()
    {
        if (menuFadeRemaining <= 0f) return;

        menuFadeRemaining = Mathf.Max(0f, menuFadeRemaining - Time.unscaledDeltaTime);
        float fadeGain = menuFadeRemaining / MenuCrossfadeDuration;
        menuMusic.volume = MusicSourceVolume * fadeGain;
        menuAmbience.volume = menuAmbienceVolume * fadeGain;
        if (menuFadeRemaining > 0f) return;

        menuMusic.Stop();
        menuAmbience.Stop();
        menuMusic.clip = null;
        menuAmbience.clip = null;
    }

    private bool TryBindPlayer()
    {
        if (player != null) return true;
        player = FindFirstObjectByType<PlayerController>();
        if (player == null) return false;
        player.PlanetChanged += OnPlanetChanged;
        return true;
    }

    private void OnPlanetChanged(Planet planet)
    {
        if (!GameManager.IsInMainMenu && !menuActive)
            Request(planet, CrossfadeDuration);
    }

    private void Request(Planet planet, float duration)
    {
        if (!playbackAllowed) return;
        if (planet == currentPlanet && !fading) return;
        if (fading && planet == sourcePlanets[fadeTo]) return;

        AudioClip intro = planet != null ? planet.MusicIntro : null;
        AudioClip loop = planet != null ? planet.MusicLoop : null;
        AudioClip first = intro != null ? intro : loop;
        if (first == null)
        {
            // No track configured on this planet: remember it, but stay silent.
            StopPlanetMusic();
            currentPlanet = planet;
            return;
        }

        int incoming = 1 - currentSource;
        AudioSource source = sources[incoming];
        source.Stop();
        source.clip = first;
        source.loop = intro == null;
        source.time = 0f;
        if (!fading) source.volume = 0f;
        source.Play();

        sourcePlanets[incoming] = planet;
        waitingForLoop[incoming] = intro != null && loop != null;

        fadeFrom = currentSource;
        fadeTo = incoming;
        fadeElapsed = 0f;
        fadeDuration = Mathf.Max(0f, duration);
        fading = fadeDuration > 0f;
        if (!fading)
        {
            StopPlanetSource(fadeFrom);
            sources[fadeTo].volume = MusicSourceVolume;
        }

        currentSource = incoming;
        currentPlanet = planet;
    }

    private void StopPlanetMusic()
    {
        for (int i = 0; i < sources.Length; i++)
            StopPlanetSource(i);

        currentPlanet = null;
        fading = false;
    }

    private void StopPlanetSource(int index)
    {
        sources[index].Stop();
        sources[index].volume = 0f;
        waitingForLoop[index] = false;
        sourcePlanets[index] = null;
    }
}
