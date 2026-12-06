using System;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;

[DisallowMultipleComponent]
[RequireComponent(typeof(Canvas))]
public sealed class MenuPicker : MonoBehaviour
{
    private const float Size = 40f;
    private const float Gap = 8f;
    private const float HalfDiagonal = Size * 0.70710678f;

    private static int inputFrame = -1;
    private static bool usingKeyboard;
    private static bool navigationPressed;

    private readonly Vector3[] corners = new Vector3[4];
    private RectTransform canvasRect;
    private RectTransform indicator;
    private Image indicatorImage;
    private MenuButtonText[] buttonTexts = Array.Empty<MenuButtonText>();
    private Selectable[] controls;
    private Selectable lastSelected;

    internal static bool UsingKeyboard
    {
        get
        {
            ReadInput();
            return usingKeyboard;
        }
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetInput()
    {
        inputFrame = -1;
        usingKeyboard = true;
        navigationPressed = false;
    }

    private void Awake()
    {
        canvasRect = (RectTransform)transform;
        var marker = new GameObject("Picker", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(Outline));
        marker.SetActive(false);
        indicator = (RectTransform)marker.transform;
        indicator.SetParent(canvasRect, false);
        indicator.anchorMin = indicator.anchorMax = canvasRect.pivot;
        indicator.sizeDelta = Vector2.one * Size;
        indicator.localRotation = Quaternion.Euler(0f, 0f, 45f);
        indicatorImage = marker.GetComponent<Image>();
        indicatorImage.raycastTarget = false;
        Outline outline = marker.GetComponent<Outline>();
        outline.effectColor = new Color(0f, 0f, 0f, 0.85f);
        outline.effectDistance = Vector2.one;
    }

    internal void ConfigureAppearance(Sprite sprite, params Button[] buttons)
    {
        if (sprite != null)
        {
            indicatorImage.sprite = sprite;
            indicatorImage.preserveAspect = true;
            indicator.sizeDelta = new Vector2(Size * sprite.rect.width / sprite.rect.height, Size);
            indicator.localRotation = Quaternion.Euler(0f, 0f, -90f);
        }

        buttonTexts = new MenuButtonText[buttons.Length];
        for (int i = 0; i < buttons.Length; i++)
        {
            TextMeshProUGUI text = buttons[i].GetComponentInChildren<TextMeshProUGUI>(true);
            if (text != null) buttonTexts[i] = new MenuButtonText(buttons[i], text);
        }
    }

    internal void ShowPanel(Selectable preferred, params Selectable[] orderedControls)
    {
        ResetButtonTexts();
        controls = orderedControls;
        Selectable first = UpdateNavigation();
        lastSelected = IsAvailable(preferred) ? preferred : first;
        EventSystem.current?.SetSelectedGameObject(lastSelected != null ? lastSelected.gameObject : null);
    }

    internal void HidePanel()
    {
        ResetButtonTexts();
        controls = null;
        lastSelected = null;
        if (indicator != null) indicator.gameObject.SetActive(false);
        EventSystem events = EventSystem.current;
        GameObject selected = events != null ? events.currentSelectedGameObject : null;
        if (selected != null && selected.transform.IsChildOf(transform))
            events.SetSelectedGameObject(null);
    }

    private void OnDisable() => HidePanel();

    private void LateUpdate()
    {
        ReadInput();
        EventSystem events = EventSystem.current;
        if (controls == null || events == null) return;

        Selectable first = UpdateNavigation();
        GameObject focused = events.currentSelectedGameObject;
        Selectable selected = null;
        foreach (Selectable control in controls)
        {
            if (!IsAvailable(control) || control.gameObject != focused) continue;
            selected = control;
            lastSelected = control;
            break;
        }

        // Restore after the EventSystem processes the key so recovering focus doesn't skip a control.
        if (selected == null && usingKeyboard && navigationPressed)
        {
            selected = IsAvailable(lastSelected) ? lastSelected : first;
            if (selected != null)
            {
                events.SetSelectedGameObject(selected.gameObject);
                lastSelected = selected;
                if (selected is TMP_InputField input) input.ActivateInputField();
            }
        }

        indicator.gameObject.SetActive(usingKeyboard && selected != null);
        if (indicator.gameObject.activeSelf)
            PositionIndicator((RectTransform)selected.transform);
        UpdateButtonTexts(events, selected);
    }

    private void UpdateButtonTexts(EventSystem events, Selectable selected)
    {
        if (buttonTexts.Length == 0) return;

        Button highlighted = selected as Button;
        MenuButtonText.State activeState = MenuButtonText.State.Picker;
        if (!usingKeyboard)
        {
            activeState = MenuButtonText.State.Hover;
            highlighted = GetHoveredButton(events);
        }

        if (!IsAvailable(highlighted) || Array.IndexOf(controls, highlighted) < 0)
            highlighted = null;

        foreach (MenuButtonText text in buttonTexts)
            text?.SetState(text.Button == highlighted ? activeState : MenuButtonText.State.Idle);
    }

    internal static Button GetHoveredButton(EventSystem events)
    {
        GameObject hit = GetHoveredObject(events);
        return hit != null ? hit.GetComponentInParent<Button>() : null;
    }

    internal static GameObject GetHoveredObject(EventSystem events)
    {
        Mouse mouse = Mouse.current;
        if (mouse == null || events == null || !(events.currentInputModule is InputSystemUIInputModule module)) return null;

        return module.GetLastRaycastResult(mouse.deviceId).gameObject;
    }

    private void ResetButtonTexts()
    {
        foreach (MenuButtonText text in buttonTexts)
            text?.Reset();
    }

    private Selectable UpdateNavigation()
    {
        Selectable first = null;
        Selectable above = null;
        Selectable current = null;
        foreach (Selectable control in controls)
        {
            if (!IsAvailable(control)) continue;
            if (first == null) first = control;
            if (current != null) SetNavigation(current, above, control);
            above = current;
            current = control;
        }

        if (current != null) SetNavigation(current, above, null);
        return first;
    }

    private static void SetNavigation(Selectable control, Selectable above, Selectable below)
    {
        Navigation vertical = new Navigation
        {
            mode = Navigation.Mode.Explicit,
            selectOnUp = above,
            selectOnDown = below
        };
        if (!control.navigation.Equals(vertical))
            control.navigation = vertical;
    }

    private static bool IsAvailable(Selectable control) =>
        control != null && control.IsActive() && control.IsInteractable();

    private void PositionIndicator(RectTransform target)
    {
        target.GetWorldCorners(corners);
        Vector3 left = canvasRect.InverseTransformPoint((corners[0] + corners[1]) * 0.5f);
        bool hasSprite = indicatorImage.sprite != null;
        float halfWidth = hasSprite ? indicator.rect.width * 0.5f : HalfDiagonal;
        float offset = Gap + halfWidth;
        float x = left.x - offset;
        bool pointsLeft = false;
        if (x - halfWidth < canvasRect.rect.xMin)
        {
            Vector3 right = canvasRect.InverseTransformPoint((corners[2] + corners[3]) * 0.5f);
            x = right.x + offset;
            pointsLeft = x + halfWidth <= canvasRect.rect.xMax;
            if (!pointsLeft) x = left.x + offset;
        }

        indicator.anchoredPosition = new Vector2(x, left.y);
        if (hasSprite) indicator.localScale = new Vector3(pointsLeft ? -1f : 1f, 1f, 1f);
    }

    private static void ReadInput()
    {
        if (inputFrame == Time.frameCount) return;
        inputFrame = Time.frameCount;

        Keyboard keyboard = Keyboard.current;
        navigationPressed = keyboard != null &&
            (keyboard.upArrowKey.wasPressedThisFrame || keyboard.downArrowKey.wasPressedThisFrame ||
             keyboard.leftArrowKey.wasPressedThisFrame || keyboard.rightArrowKey.wasPressedThisFrame ||
             keyboard.wKey.wasPressedThisFrame || keyboard.aKey.wasPressedThisFrame ||
             keyboard.sKey.wasPressedThisFrame || keyboard.dKey.wasPressedThisFrame ||
             keyboard.enterKey.wasPressedThisFrame || keyboard.numpadEnterKey.wasPressedThisFrame);

        Mouse mouse = Mouse.current;
        if (mouse != null && (mouse.delta.ReadValue().sqrMagnitude >= 1f ||
            mouse.scroll.ReadValue() != Vector2.zero || mouse.leftButton.wasPressedThisFrame ||
            mouse.rightButton.wasPressedThisFrame || mouse.middleButton.wasPressedThisFrame ||
            mouse.backButton.wasPressedThisFrame || mouse.forwardButton.wasPressedThisFrame))
            usingKeyboard = false;
        else if (navigationPressed || keyboard?.anyKey.wasPressedThisFrame == true)
            usingKeyboard = true;
    }
}
