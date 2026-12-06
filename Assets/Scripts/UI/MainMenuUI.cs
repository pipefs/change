using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

[DisallowMultipleComponent]
[RequireComponent(typeof(Canvas), typeof(CanvasGroup), typeof(GraphicRaycaster))]
[RequireComponent(typeof(MenuPicker))]
public sealed class MainMenuUI : MonoBehaviour
{
    [Header("Panels")]
    [SerializeField] private CanvasGroup mainPanel;
    [SerializeField] private CanvasGroup audioPanel;

    [Header("Buttons")]
    [SerializeField] private Button playButton;
    [SerializeField] private Button optionsButton;
    [SerializeField] private Button quitButton;

    [SerializeField] private Sprite pickerSprite;

    [Header("Menu Audio")]
    [SerializeField] private AudioClip menuMusic;
    [SerializeField] private AudioClip menuAmbience;
    [SerializeField, Range(0f, 1f)] private float menuAmbienceVolume = 0.75f;

    private CanvasGroup root;
    private GameManager gameManager;
    private MenuAudioPanel audioMenu;
    private MenuPicker picker;

    private void Awake()
    {
        // Existing scenes can predate the required raycaster.
        if (!TryGetComponent<GraphicRaycaster>(out _))
            gameObject.AddComponent<GraphicRaycaster>();

        root = GetComponent<CanvasGroup>();
        picker = GetComponent<MenuPicker>();
        if (picker == null) picker = gameObject.AddComponent<MenuPicker>();
        Hide();
    }

    internal bool Initialize(GameManager manager)
    {
        if (!isActiveAndEnabled || !IsChildPanel(mainPanel) || !IsChildPanel(audioPanel) ||
            mainPanel == audioPanel || mainPanel.transform.IsChildOf(audioPanel.transform) ||
            audioPanel.transform.IsChildOf(mainPanel.transform) ||
            !IsPanelControl(playButton, mainPanel) || !IsPanelControl(optionsButton, mainPanel) ||
            !IsPanelControl(quitButton, mainPanel) || !audioPanel.TryGetComponent(out audioMenu))
        {
            Debug.LogError("MainMenuUI: assign the main panel and its buttons, and an Audio Panel with MenuAudioPanel.", this);
            return false;
        }

        if (!audioMenu.Initialize(BackToMainMenu)) return false;

        gameManager = manager;
        picker.ConfigureAppearance(pickerSprite, playButton, optionsButton, quitButton);
        playButton.onClick.AddListener(Play);
        optionsButton.onClick.AddListener(ShowOptions);
        quitButton.onClick.AddListener(Quit);
        return true;
    }

    internal void Show()
    {
        SetVisible(root, true);
        ShowMainPanel(playButton);
        MusicManager.PlayMainMenu(menuMusic, menuAmbience, menuAmbienceVolume);
    }

    internal void Hide()
    {
        audioMenu?.Close();
        SetVisible(root, false);
        SetVisible(mainPanel, false);
        SetVisible(audioPanel, false);

        picker.HidePanel();
    }

    private void ShowMainPanel(Button selection)
    {
        audioMenu.Close();
        SetVisible(audioPanel, false);
        SetVisible(mainPanel, true);
        picker.ShowPanel(selection, playButton, optionsButton, quitButton);
    }

    private void ShowOptions()
    {
        picker.HidePanel();
        SetVisible(mainPanel, false);
        SetVisible(audioPanel, true);
        audioMenu.Open();
    }

    private void BackToMainMenu() => ShowMainPanel(optionsButton);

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

    private void Update()
    {
        if (audioMenu != null && root.interactable && audioPanel.interactable &&
            Keyboard.current?.escapeKey.wasPressedThisFrame == true)
            BackToMainMenu();
    }

    private void Quit()
    {
#if UNITY_EDITOR
        UnityEditor.EditorApplication.isPlaying = false;
#else
        Application.Quit();
#endif
    }

    private void OnDisable() => audioMenu?.Close();

    private void OnDestroy()
    {
        if (playButton != null) playButton.onClick.RemoveListener(Play);
        if (optionsButton != null) optionsButton.onClick.RemoveListener(ShowOptions);
        if (quitButton != null) quitButton.onClick.RemoveListener(Quit);
    }
}
