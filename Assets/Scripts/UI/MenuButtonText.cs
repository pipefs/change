using PrimeTween;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

internal sealed class MenuButtonText
{
    private const float HoverScale = 1.05f;
    private const float PickerOffset = 4f;
    private const float Duration = 0.15f;

    internal enum State { Idle, Hover, Picker }
    internal Button Button { get; }

    private readonly TextMeshProUGUI text;
    private readonly RectTransform rect;
    private readonly Vector3 originalScale;
    private readonly Vector2 originalPosition;
    private readonly Color originalColor;
    private readonly Color idleColor;
    private State state;
    private Tween animation;
    private (Vector3 scale, Vector2 position, Color color) start;
    private (Vector3 scale, Vector2 position, Color color) end;

    internal MenuButtonText(Button button, TextMeshProUGUI label)
    {
        Button = button;
        text = label;
        rect = label.rectTransform;
        originalScale = rect.localScale;
        originalPosition = rect.anchoredPosition;
        originalColor = label.color;
        idleColor = Color.Lerp(originalColor, new Color(0.5f, 0.5f, 0.5f, originalColor.a), 0.25f);
        // Keep the button's hit area stable while its text moves.
        label.raycastTarget = false;
        Reset();
    }

    internal void SetState(State next)
    {
        if (state == next || text == null) return;

        state = next;
        StopAnimation();
        start = (rect.localScale, rect.anchoredPosition, text.color);
        end = (
            next == State.Hover ? originalScale * HoverScale : originalScale,
            next == State.Picker ? originalPosition + Vector2.right * PickerOffset : originalPosition,
            next == State.Idle ? idleColor : originalColor);
        animation = Tween.Custom(this, 0f, 1f, Duration,
            static (label, progress) => label.Apply(progress), Ease.OutQuad, useUnscaledTime: true);
    }

    private void Apply(float progress)
    {
        if (text == null) return;
        rect.localScale = Vector3.LerpUnclamped(start.scale, end.scale, progress);
        rect.anchoredPosition = Vector2.LerpUnclamped(start.position, end.position, progress);
        text.color = Color.LerpUnclamped(start.color, end.color, progress);
    }

    internal void Reset()
    {
        StopAnimation();
        state = State.Idle;
        if (text == null) return;
        rect.localScale = originalScale;
        rect.anchoredPosition = originalPosition;
        text.color = idleColor;
    }

    private void StopAnimation()
    {
        if (animation.isAlive) animation.Stop();
    }
}
