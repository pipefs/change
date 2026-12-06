using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

[DisallowMultipleComponent]
[RequireComponent(typeof(Canvas), typeof(CanvasGroup), typeof(GraphicRaycaster))]
public sealed class PauseUI : MonoBehaviour
{
    [Header("Panels")]
    [SerializeField] private CanvasGroup pausePanel;
    [SerializeField] private CanvasGroup audioPanel;

    [Header("Buttons")]
    [SerializeField] private Button resumeButton;
    [SerializeField] private Button optionsButton;
    [SerializeField] private Button mainMenuButton;

    [Header("Pause Tooltip")]
    [SerializeField] private RectTransform tooltip;
    [SerializeField] private TMP_Text tooltipText;
    [SerializeField, Min(0)] private int tooltipPadding = 16;
    [SerializeField, Min(0f)] private float tooltipOffset = 24f;

    private CanvasGroup root;
    private GameManager gameManager;
    private MenuAudioPanel audioMenu;
    private Button lastPauseSelection;

    internal bool WantsCursorVisible => !pausePanel.interactable || !MenuPicker.UsingKeyboard;

    private void Awake()
    {
        root = GetComponent<CanvasGroup>();
        Hide();
    }

    internal bool Initialize(GameManager manager)
    {
        if (!isActiveAndEnabled || !IsChildPanel(pausePanel) || !IsChildPanel(audioPanel) ||
            pausePanel == audioPanel || pausePanel.transform.IsChildOf(audioPanel.transform) ||
            audioPanel.transform.IsChildOf(pausePanel.transform) ||
            !IsPanelControl(resumeButton, pausePanel) || !IsPanelControl(optionsButton, pausePanel) ||
            !IsPanelControl(mainMenuButton, pausePanel) || !audioPanel.TryGetComponent(out audioMenu) ||
            tooltip == null || tooltip.parent != pausePanel.transform ||
            tooltipText == null || !tooltipText.transform.IsChildOf(tooltip) ||
            !tooltip.TryGetComponent(out HorizontalLayoutGroup tooltipLayout))
        {
            Debug.LogError("PauseUI: assign the pause controls and tooltip, and add MenuAudioPanel to Audio Panel.", this);
            return false;
        }

        if (!audioMenu.Initialize(ShowPauseAfterAudio)) return false;

        gameManager = manager;
        RectOffset padding = tooltipLayout.padding;
        int horizontalPadding = Mathf.Max(0, tooltipPadding);
        tooltipLayout.padding = new RectOffset(horizontalPadding, horizontalPadding, padding.top, padding.bottom);
        resumeButton.onClick.AddListener(Resume);
        optionsButton.onClick.AddListener(ShowOptions);
        mainMenuButton.onClick.AddListener(ReturnToMainMenu);
        return true;
    }

    internal void Show()
    {
        SetVisible(root, true);
        ShowPausePanel(resumeButton);
    }

    internal void Hide()
    {
        audioMenu?.Close();
        SetVisible(root, false);
        SetVisible(pausePanel, false);
        SetVisible(audioPanel, false);

        HideTooltip();
        EventSystem events = EventSystem.current;
        GameObject selected = events != null ? events.currentSelectedGameObject : null;
        if (selected != null && selected.transform.IsChildOf(transform))
            events.SetSelectedGameObject(null);
    }

    internal void BackOrResume()
    {
        if (audioPanel.interactable) ShowPauseAfterAudio();
        else Resume();
    }

    private void ShowPausePanel(Button selection)
    {
        audioMenu.Close();
        SetVisible(audioPanel, false);
        SetVisible(pausePanel, true);
        lastPauseSelection = selection;
        EventSystem.current?.SetSelectedGameObject(selection.gameObject);
    }

    private void ShowOptions()
    {
        HideTooltip();
        SetVisible(pausePanel, false);
        SetVisible(audioPanel, true);
        audioMenu.Open();
    }

    private void ShowPauseAfterAudio() => ShowPausePanel(optionsButton);

    private void LateUpdate()
    {
        if (pausePanel == null || !pausePanel.interactable) return;

        EventSystem events = EventSystem.current;
        if (events == null)
        {
            HideTooltip();
            return;
        }

        GameObject focused = events.currentSelectedGameObject;
        Button selection = focused != null ? focused.GetComponent<Button>() : null;
        if (TooltipLabel(selection) != null)
            lastPauseSelection = selection;
        else if (TooltipLabel(lastPauseSelection) != null)
            events.SetSelectedGameObject(lastPauseSelection.gameObject);

        Button target = MenuPicker.UsingKeyboard ? lastPauseSelection : MenuPicker.GetHoveredButton(events);
        string label = TooltipLabel(target);
        if (label == null)
        {
            HideTooltip();
            return;
        }

        tooltipText.text = label;
        RectTransform button = (RectTransform)target.transform;
        Vector3 top = tooltip.parent.InverseTransformPoint(button.TransformPoint(button.rect.center.x, button.rect.yMax, 0f));
        tooltip.localPosition = new Vector3(top.x, top.y + tooltipOffset, 0f);
        if (!tooltip.gameObject.activeSelf) tooltip.gameObject.SetActive(true);
    }

    private string TooltipLabel(Button button)
    {
        if (button == null || !button.IsActive() || !button.IsInteractable()) return null;
        if (button == resumeButton) return "Continuar";
        if (button == optionsButton) return "Ajustes";
        if (button == mainMenuButton) return "Volver al menú";
        return null;
    }

    private void HideTooltip()
    {
        if (tooltip != null && tooltip.gameObject.activeSelf) tooltip.gameObject.SetActive(false);
    }

    private void Resume() => gameManager.ResumeRun();

    private void ReturnToMainMenu() => gameManager.ReturnToMainMenu();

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

    private void OnDestroy()
    {
        if (resumeButton != null) resumeButton.onClick.RemoveListener(Resume);
        if (optionsButton != null) optionsButton.onClick.RemoveListener(ShowOptions);
        if (mainMenuButton != null) mainMenuButton.onClick.RemoveListener(ReturnToMainMenu);
    }
}
