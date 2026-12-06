using PrimeTween;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using UnityEngine.UI;

public sealed class MenuVolumeSlider : Slider
{
    private const float RepeatDelay = 0.5f;
    private const float InitialRepeatInterval = 0.10f;
    private const float MinimumRepeatInterval = 0.04f;
    private const float AccelerationDuration = 1f;

    private Graphic selector;
    private Color selectorColor;
    private TMP_Text percentage;
    private Graphic leftArrow;
    private Graphic rightArrow;

    private int heldDirection;
    private double nextRepeatTime;
    private double firstRepeatTime;
    private Tween arrowTween;
    private Transform animatedArrow;
    private Vector3 originalArrowScale;

    internal void Initialize(Graphic rowSelector, TMP_Text percentageLabel, Graphic decreaseArrow, Graphic increaseArrow)
    {
        selector = rowSelector;
        percentage = percentageLabel;
        leftArrow = decreaseArrow;
        rightArrow = increaseArrow;
        selectorColor = selector.color;
        selector.raycastTarget = true;
        selector.canvasRenderer.cullTransparentMesh = false;
        selector.gameObject.SetActive(true);
        percentage.raycastTarget = false;
        leftArrow.raycastTarget = false;
        rightArrow.raycastTarget = false;
        ShowInputState(false, false);
    }

    internal bool IsPointerOverRow(GameObject hit) =>
        hit != null && hit.transform.IsChildOf(selector.transform.parent);

    internal void ShowInputState(bool highlighted, bool showArrows)
    {
        // Keep the row available to pointer raycasts when its highlight is transparent.
        Color color = selectorColor;
        if (!highlighted) color.a = 0f;
        selector.color = color;
        if (leftArrow.gameObject.activeSelf != showArrows) leftArrow.gameObject.SetActive(showArrows);
        if (rightArrow.gameObject.activeSelf != showArrows) rightArrow.gameObject.SetActive(showArrows);
    }

    protected override void Set(float input, bool sendCallback = true)
    {
        base.Set(input, sendCallback);
        if (percentage != null) percentage.SetText("{0:0}%", value);
    }

    public override void OnMove(AxisEventData eventData)
    {
        // The repeat loop owns horizontal keyboard input. Other navigation uses uGUI.
        Keyboard keyboard = Keyboard.current;
        if ((eventData.moveDir is MoveDirection.Left or MoveDirection.Right) && keyboard != null &&
            (IsDown(keyboard.leftArrowKey) || IsDown(keyboard.rightArrowKey) ||
             IsDown(keyboard.aKey) || IsDown(keyboard.dKey))) return;
        base.OnMove(eventData);
    }

    private static bool IsDown(KeyControl key) => key.wasPressedThisFrame || key.isPressed;

    internal void UpdateKeyboardAdjustment(bool focused)
    {
        Keyboard keyboard = Keyboard.current;
        if (!focused || keyboard == null)
        {
            ClearKeyboardAdjustment();
            return;
        }

        double now = Time.unscaledTimeAsDouble;
        bool pressedLeft = keyboard.leftArrowKey.wasPressedThisFrame || keyboard.aKey.wasPressedThisFrame;
        bool pressedRight = keyboard.rightArrowKey.wasPressedThisFrame || keyboard.dKey.wasPressedThisFrame;
        int pressedDirection = pressedLeft ? -1 : pressedRight ? 1 : 0;
        if (pressedDirection != 0)
        {
            heldDirection = pressedDirection;
            firstRepeatTime = nextRepeatTime = now + RepeatDelay;
            AdjustWithKeyboard(pressedDirection);
            return;
        }

        if (heldDirection == 0) return;
        bool stillHeld = heldDirection < 0 ? keyboard.leftArrowKey.isPressed || keyboard.aKey.isPressed :
            keyboard.rightArrowKey.isPressed || keyboard.dKey.isPressed;
        if (!stillHeld)
        {
            heldDirection = 0;
            return;
        }

        if (now < nextRepeatTime) return;
        AdjustWithKeyboard(heldDirection);
        float progress = Mathf.Clamp01((float)((now - firstRepeatTime) / AccelerationDuration));
        nextRepeatTime = now + Mathf.Lerp(InitialRepeatInterval, MinimumRepeatInterval, progress);
    }

    private void AdjustWithKeyboard(int direction)
    {
        value += direction;
        Transform arrow = direction < 0 ? leftArrow.transform : rightArrow.transform;
        if (arrowTween.isAlive && animatedArrow == arrow) return;

        StopArrowAnimation();
        animatedArrow = arrow;
        originalArrowScale = arrow.localScale;
        arrowTween = Tween.Scale(arrow, originalArrowScale * 1.2f, 0.06f, Ease.OutQuad,
            cycles: 2, cycleMode: CycleMode.Yoyo, useUnscaledTime: true);
    }

    internal void ClearKeyboardAdjustment()
    {
        heldDirection = 0;
        StopArrowAnimation();
    }

    private void StopArrowAnimation()
    {
        if (arrowTween.isAlive) arrowTween.Stop();
        if (animatedArrow != null) animatedArrow.localScale = originalArrowScale;
        animatedArrow = null;
    }

    protected override void OnDisable()
    {
        ClearKeyboardAdjustment();
        base.OnDisable();
    }
}
