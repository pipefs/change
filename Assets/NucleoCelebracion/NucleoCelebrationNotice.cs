using System;
using PrimeTween;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

[RequireComponent(typeof(RectTransform), typeof(CanvasGroup))]
public sealed class NucleoCelebrationNotice : MonoBehaviour
{
    [SerializeField] private CanvasGroup canvasGroup;
    [SerializeField] private Image accentLine;
    [SerializeField] private TMP_Text title;
    [SerializeField] private NucleoHudTrail trail;
    private Vector3 panelScale;
    private Vector3 accentScale;
    private Sequence noticeSequence;

    private void Awake()
    {
        panelScale = transform.localScale;
        accentScale = accentLine.rectTransform.localScale;
    }

    public void Show(Color accent, RectTransform destination, Action onArrival)
    {
        StopAnimation();
        gameObject.SetActive(true);
        canvasGroup.alpha = 0f;
        transform.localScale = panelScale * 0.88f;
        accentLine.rectTransform.localScale = Vector3.Scale(accentScale, new Vector3(0.12f, 1f, 1f));
        Color uiAccent = accent / Mathf.Max(1f, accent.maxColorComponent);
        uiAccent.a = 1f;
        accentLine.color = uiAccent;
        title.color = Color.Lerp(Color.white, uiAccent, 0.16f);

        const float fadeDuration = 0.25f;
        noticeSequence = Sequence.Create(useUnscaledTime: true)
            .Group(Tween.Alpha(canvasGroup, 1f, 0.17f, Ease.OutCubic, useUnscaledTime: true))
            .Group(Tween.Scale(transform, panelScale, 0.32f, Ease.OutBack, useUnscaledTime: true))
            .Group(Tween.Scale(accentLine.rectTransform, accentScale, 0.5f, Ease.OutCubic, useUnscaledTime: true))
            .Insert(Nucleo.CelebrationDuration - fadeDuration,
                Tween.Alpha(canvasGroup, 1f, 0f, fadeDuration, Ease.InQuad, useUnscaledTime: true));

        if (trail == null || destination == null)
        {
            onArrival();
            return;
        }

        const float launchTime = 0.42f;
        const float flightTime = 0.57f;
        trail.Prepare(title.rectTransform, destination, uiAccent);
        noticeSequence
            .Insert(launchTime, Tween.Custom(trail, 0f, 1f, flightTime,
                (target, progress) => target.SetProgress(progress), Ease.InOutSine, useUnscaledTime: true))
            .InsertCallback(launchTime + flightTime, () =>
            {
                trail.Clear();
                onArrival();
            });
    }

    public void Hide() => gameObject.SetActive(false);

    private void OnDisable() => StopAnimation();

    private void StopAnimation()
    {
        if (noticeSequence.isAlive) noticeSequence.Stop();
        if (trail != null) trail.Clear();
    }
}
