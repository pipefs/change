using System;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

[DisallowMultipleComponent]
public sealed class MenuAudioPanel : MonoBehaviour
{
    [Serializable]
    private sealed class SliderRow
    {
        [SerializeField] private MenuVolumeSlider slider;
        [SerializeField] private Graphic selector;
        [SerializeField] private TMP_Text percentage;
        [SerializeField] private Graphic leftArrow;
        [SerializeField] private Graphic rightArrow;

        internal MenuVolumeSlider Slider => slider;
        internal bool IsConfigured => slider != null && selector != null && percentage != null &&
            leftArrow != null && rightArrow != null && leftArrow != rightArrow;

        internal void Initialize() => slider.Initialize(selector, percentage, leftArrow, rightArrow);
    }

    [Serializable]
    private sealed class ActionButton
    {
        [SerializeField] private Button button;
        [SerializeField] private Graphic icon;
        [SerializeField] private TMP_Text label;

        internal Button Button => button;
        internal bool IsConfigured => button != null && button.targetGraphic != null && icon != null && label != null;

        internal void Initialize()
        {
            button.transition = Selectable.Transition.None;
            icon.raycastTarget = false;
            label.raycastTarget = false;
        }

        internal void ShowHighlight(bool highlighted)
        {
            float background = highlighted ? 1f : 0f;
            Color foreground = highlighted ? Color.black : Color.white;
            button.targetGraphic.color = new Color(background, background, background, 128f / 255f);
            icon.color = foreground;
            label.color = foreground;
        }
    }

    [SerializeField] private SliderRow master;
    [SerializeField] private SliderRow music;
    [SerializeField] private SliderRow effects;
    [SerializeField] private ActionButton back;
    [SerializeField] private ActionButton reset;

    private MenuVolumeSlider[] sliders;
    private MenuAudioSliders volumes;
    private Action backRequested;
    private Selectable lastSelection;
    private bool isOpen;

    internal bool Initialize(Action onBack)
    {
        if (!isActiveAndEnabled || !IsValidRow(master) || !IsValidRow(music) || !IsValidRow(effects) ||
            master.Slider == music.Slider || master.Slider == effects.Slider || music.Slider == effects.Slider ||
            back == null || reset == null || !back.IsConfigured || !reset.IsConfigured ||
            !IsChild(back.Button) || !IsChild(reset.Button) || back.Button == reset.Button)
        {
            Debug.LogError("MenuAudioPanel: assign the three sliders with their row visuals, plus Back and Reset.", this);
            return false;
        }

        master.Initialize();
        music.Initialize();
        effects.Initialize();
        sliders = new[] { master.Slider, music.Slider, effects.Slider };
        volumes = new MenuAudioSliders(master.Slider, music.Slider, effects.Slider);
        back.Initialize();
        reset.Initialize();
        backRequested = onBack;
        back.Button.onClick.AddListener(GoBack);
        reset.Button.onClick.AddListener(ResetVolumes);
        return true;
    }

    internal void Open()
    {
        volumes.Refresh();
        isOpen = true;
        lastSelection = UpdateNavigation();
        EventSystem.current?.SetSelectedGameObject(lastSelection != null ? lastSelection.gameObject : null);
        UpdatePresentation(lastSelection, MenuPicker.UsingKeyboard, EventSystem.current);
    }

    internal void Close()
    {
        if (!isOpen) return;

        isOpen = false;
        volumes.Save();
        foreach (MenuVolumeSlider slider in sliders) slider.ClearKeyboardAdjustment();
        if (isActiveAndEnabled) UpdatePresentation(null, true, null);

        EventSystem events = EventSystem.current;
        GameObject selected = events != null ? events.currentSelectedGameObject : null;
        if (selected != null && selected.transform.IsChildOf(transform))
            events.SetSelectedGameObject(null);
    }

    private void LateUpdate()
    {
        if (!isOpen) return;

        Selectable first = UpdateNavigation();
        EventSystem events = EventSystem.current;
        GameObject focused = events != null ? events.currentSelectedGameObject : null;
        Selectable selection = focused != null ? focused.GetComponent<Selectable>() : null;
        if (IsAvailable(selection) && IsMenuControl(selection))
            lastSelection = selection;
        else
        {
            if (!IsAvailable(lastSelection)) lastSelection = first;
            if (lastSelection != null) events?.SetSelectedGameObject(lastSelection.gameObject);
        }

        bool usingKeyboard = MenuPicker.UsingKeyboard;
        UpdatePresentation(lastSelection, usingKeyboard, events);
        foreach (MenuVolumeSlider slider in sliders)
            slider.UpdateKeyboardAdjustment(events != null && usingKeyboard && lastSelection == slider);
    }

    private void UpdatePresentation(Selectable selection, bool usingKeyboard, EventSystem events)
    {
        GameObject hovered = usingKeyboard ? null : MenuPicker.GetHoveredObject(events);
        foreach (MenuVolumeSlider slider in sliders)
        {
            bool keyboardFocused = usingKeyboard && selection == slider;
            bool mouseHovered = slider.IsPointerOverRow(hovered) && IsAvailable(slider);
            slider.ShowInputState(keyboardFocused || mouseHovered, keyboardFocused);
        }

        Selectable highlighted = usingKeyboard ? selection : hovered != null ? hovered.GetComponentInParent<Button>() : null;
        back.ShowHighlight(highlighted == back.Button && IsAvailable(back.Button));
        reset.ShowHighlight(highlighted == reset.Button && IsAvailable(reset.Button));
    }

    private Selectable UpdateNavigation()
    {
        Button backButton = IsAvailable(back.Button) ? back.Button : null;
        Button resetButton = IsAvailable(reset.Button) ? reset.Button : null;
        Selectable first = null;
        Selectable previous = null;
        Selectable current = null;
        foreach (MenuVolumeSlider slider in sliders)
        {
            if (!IsAvailable(slider)) continue;
            if (first == null) first = slider;
            if (current != null) SetNavigation(current, previous, slider);
            previous = current;
            current = slider;
        }

        Button firstAction = backButton != null ? backButton : resetButton;
        if (current != null) SetNavigation(current, previous, firstAction);
        if (backButton != null) SetNavigation(backButton, current, null, right: resetButton);
        if (resetButton != null) SetNavigation(resetButton, current, null, left: backButton);
        return first != null ? first : firstAction;
    }

    private static void SetNavigation(Selectable control, Selectable up, Selectable down,
        Selectable left = null, Selectable right = null)
    {
        Navigation navigation = new Navigation
        {
            mode = Navigation.Mode.Explicit,
            selectOnUp = up,
            selectOnDown = down,
            selectOnLeft = left,
            selectOnRight = right
        };
        if (!control.navigation.Equals(navigation)) control.navigation = navigation;
    }

    private bool IsChild(Selectable control) => control != null && control.transform.IsChildOf(transform);

    private bool IsValidRow(SliderRow row) => row != null && row.IsConfigured && IsChild(row.Slider);

    private bool IsMenuControl(Selectable control) => control == master.Slider || control == music.Slider ||
        control == effects.Slider || control == back.Button || control == reset.Button;

    private static bool IsAvailable(Selectable control) => control != null && control.IsActive() && control.IsInteractable();

    private void GoBack() => backRequested?.Invoke();

    private void ResetVolumes() => volumes.ResetToDefaults();

    private void OnDisable() => Close();

    private void OnApplicationQuit() => volumes?.Save();

    private void OnDestroy()
    {
        if (volumes == null) return;
        back.Button.onClick.RemoveListener(GoBack);
        reset.Button.onClick.RemoveListener(ResetVolumes);
        volumes.Unbind();
    }
}
