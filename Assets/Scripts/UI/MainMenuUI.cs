using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.Events;
using UnityEngine.UI;

[DisallowMultipleComponent]
[RequireComponent(typeof(Canvas), typeof(CanvasGroup), typeof(GraphicRaycaster))]
public sealed class MainMenuUI : MonoBehaviour
{
    [Header("Panels")]
    [SerializeField] private CanvasGroup mainPanel;
    [SerializeField] private CanvasGroup audioPanel;

    [Header("Buttons")]
    [SerializeField] private Button playButton;
    [SerializeField] private Button optionsButton;
    [SerializeField] private Button quitButton;
    [SerializeField] private Button backButton;

    [Header("Menu Audio")]
    [SerializeField] private AudioClip menuMusic;
    [SerializeField] private AudioClip menuAmbience;
    [SerializeField, Range(0f, 1f)] private float menuAmbienceVolume = 0.75f;

    [Header("Volume Sliders")]
    [SerializeField] private Slider masterSlider;
    [SerializeField] private Slider musicSlider;
    [SerializeField] private Slider sfxSlider;

    private CanvasGroup root;
    private GameManager gameManager;
    private bool preferencesChanged;

    private void Awake()
    {
        // Existing scenes can predate the required raycaster.
        if (!TryGetComponent<GraphicRaycaster>(out _))
            gameObject.AddComponent<GraphicRaycaster>();

        root = GetComponent<CanvasGroup>();
        Hide();
    }

    internal bool Initialize(GameManager manager)
    {
        if (!isActiveAndEnabled || !IsChildPanel(mainPanel) || !IsChildPanel(audioPanel) ||
            mainPanel == audioPanel || mainPanel.transform.IsChildOf(audioPanel.transform) ||
            audioPanel.transform.IsChildOf(mainPanel.transform) ||
            !IsPanelControl(playButton, mainPanel) || !IsPanelControl(optionsButton, mainPanel) ||
            !IsPanelControl(quitButton, mainPanel) || !IsPanelControl(backButton, audioPanel) ||
            !IsPanelControl(masterSlider, audioPanel) || !IsPanelControl(musicSlider, audioPanel) ||
            !IsPanelControl(sfxSlider, audioPanel))
        {
            Debug.LogError("MainMenuUI: assign two separate active panels and their buttons and volume sliders.", this);
            return false;
        }

        gameManager = manager;
        InitializeSlider(masterSlider, AudioRouting.MasterVolume, SetMasterVolume);
        InitializeSlider(musicSlider, AudioRouting.MusicVolume, SetMusicVolume);
        InitializeSlider(sfxSlider, AudioRouting.SfxVolume, SetSfxVolume);
        playButton.onClick.AddListener(Play);
        optionsButton.onClick.AddListener(ShowOptions);
        backButton.onClick.AddListener(BackToMainMenu);
        quitButton.onClick.AddListener(Quit);
        return true;
    }

    internal void Show()
    {
        SetVisible(root, true);
        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;
        ShowMainPanel(playButton);
        MusicManager.PlayMainMenu(menuMusic, menuAmbience, menuAmbienceVolume);
    }

    internal void Hide()
    {
        SetVisible(root, false);
        SetVisible(mainPanel, false);
        SetVisible(audioPanel, false);

        EventSystem events = EventSystem.current;
        if (events != null && events.currentSelectedGameObject != null &&
            events.currentSelectedGameObject.transform.IsChildOf(transform))
            events.SetSelectedGameObject(null);
    }

    private void ShowMainPanel(Button selection)
    {
        SetVisible(audioPanel, false);
        SetVisible(mainPanel, true);
        Select(selection);
    }

    private void ShowOptions()
    {
        SetVisible(mainPanel, false);
        SetVisible(audioPanel, true);
        Select(masterSlider.IsInteractable() ? (Selectable)masterSlider : backButton);
    }

    private void BackToMainMenu()
    {
        SavePreferences();
        ShowMainPanel(optionsButton);
    }

    private void Play()
    {
        if (gameManager != null) gameManager.StartRun();
    }

    private bool IsChildPanel(CanvasGroup panel) =>
        panel != null && panel != root && panel.gameObject.activeInHierarchy &&
        panel.transform.IsChildOf(transform);

    private static bool IsPanelControl(Selectable control, CanvasGroup panel) =>
        control != null && control.transform.IsChildOf(panel.transform);

    private static void SetVisible(CanvasGroup group, bool visible)
    {
        if (group == null) return;
        group.alpha = visible ? 1f : 0f;
        group.interactable = visible;
        group.blocksRaycasts = visible;
    }

    private static void Select(Selectable control)
    {
        if (EventSystem.current != null)
            EventSystem.current.SetSelectedGameObject(control.gameObject);
    }

    private void InitializeSlider(Slider slider, AudioRouting.VolumeControl volume, UnityAction<float> onChange)
    {
        slider.minValue = 0f;
        slider.maxValue = 100f;
        slider.wholeNumbers = true;
        bool ready = volume.Restore(out float value);
        slider.SetValueWithoutNotify(value * 100f);
        if (ready) slider.onValueChanged.AddListener(onChange);
        else DisableSlider(slider, volume);
    }

    private void SetMasterVolume(float percent) => SetVolume(masterSlider, AudioRouting.MasterVolume, percent);
    private void SetMusicVolume(float percent) => SetVolume(musicSlider, AudioRouting.MusicVolume, percent);
    private void SetSfxVolume(float percent) => SetVolume(sfxSlider, AudioRouting.SfxVolume, percent);

    private void SetVolume(Slider slider, AudioRouting.VolumeControl volume, float percent)
    {
        if (volume.TrySet(percent / 100f)) preferencesChanged = true;
        else DisableSlider(slider, volume);
    }

    private void DisableSlider(Slider slider, AudioRouting.VolumeControl volume)
    {
        slider.interactable = false;
        Debug.LogWarning($"MainMenuUI: could not set mixer parameter '{volume.Parameter}'. Check Exposed Parameters.", this);
    }

    private void SavePreferences()
    {
        if (!preferencesChanged) return;
        PlayerPrefs.Save();
        preferencesChanged = false;
    }

    private void Quit()
    {
        SavePreferences();
#if UNITY_EDITOR
        UnityEditor.EditorApplication.isPlaying = false;
#else
        Application.Quit();
#endif
    }

    private void OnDisable() => SavePreferences();
    private void OnApplicationQuit() => SavePreferences();

    private void OnDestroy()
    {
        if (playButton != null) playButton.onClick.RemoveListener(Play);
        if (optionsButton != null) optionsButton.onClick.RemoveListener(ShowOptions);
        if (backButton != null) backButton.onClick.RemoveListener(BackToMainMenu);
        if (quitButton != null) quitButton.onClick.RemoveListener(Quit);
        if (masterSlider != null) masterSlider.onValueChanged.RemoveListener(SetMasterVolume);
        if (musicSlider != null) musicSlider.onValueChanged.RemoveListener(SetMusicVolume);
        if (sfxSlider != null) sfxSlider.onValueChanged.RemoveListener(SetSfxVolume);
    }
}
