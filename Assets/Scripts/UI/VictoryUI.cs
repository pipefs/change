using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using PrimeTween;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;

[DisallowMultipleComponent]
public sealed class VictoryUI : MonoBehaviour
{
    private const int LeaderboardSize = 5;
    private const int InitialScore = 100_000;
    private const int PointsPerCoin = 10;
    private const int InitialsLength = 3;
    private const float RestartDelaySeconds = 1.25f;
    private const string DefaultInitials = "AAA";
    private const string LeaderboardKey = "DimensionalShift.SpeedrunLeaderboard.v1";
    private const string DebugLeaderboardKey = "DimensionalShift.SpeedrunLeaderboard.Debug.v1";
    private static readonly NumberFormatInfo LeaderboardScoreFormat = new NumberFormatInfo
    {
        NumberGroupSeparator = "."
    };

    private enum Stage
    {
        Hidden, ShowingScore, ShowingName, EnterName, ShowingScoreboard, Scoreboard,
        RestartFade, RestartWait, Loading
    }

    [Header("Panels")]
    [SerializeField] private CanvasGroup scorePanel;
    [SerializeField] private CanvasGroup enterNamePanel;
    [SerializeField] private CanvasGroup scoreboardPanel;

    [Header("Animation")]
    [SerializeField, Min(0f)] private float panelFadeDuration = 0.3f;
    [SerializeField, Min(0f)] private float scoreCountDuration = 1.1f;
    [SerializeField, Min(0f)] private float scoreHoldDuration = 0.4f;

    [Header("Run Result")]
    [SerializeField] private TMP_Text timeText;
    [SerializeField] private TMP_Text coinsText;
    [SerializeField] private TMP_Text scoreText;

    [Header("Leaderboard (1st to 5st)")]
    [SerializeField] private TMP_Text[] leaderboardRows = new TMP_Text[LeaderboardSize];

    [Header("Name Entry")]
    [SerializeField] private TMP_InputField initialsInput;
    [SerializeField] private TMP_Text initialsErrorText;

    [Header("Enter Hints")]
    [SerializeField] private TMP_Text enterNameHintText;
    [SerializeField] private TMP_Text scoreboardHintText;
    [SerializeField, Min(0.05f)] private float hintPulseDuration = 1.2f;
    [SerializeField, Range(0f, 1f)] private float hintMinimumAlpha = 0f;

    [Serializable]
    private sealed class LeaderboardEntry
    {
        public string initials;
        public long centiseconds;
        public long milliseconds;
        public int coins;

        public long Score => InitialScore - milliseconds / 100 + (long)coins * PointsPerCoin;
    }

    [Serializable]
    private sealed class LeaderboardData
    {
        public List<LeaderboardEntry> entries = new List<LeaderboardEntry>(LeaderboardSize);
    }

    private LeaderboardData leaderboard;
    private string activeLeaderboardKey;
    private LeaderboardEntry run;
    private Stage stage;
    private CanvasGroup victoryCanvas;
    private Tween activeTween;
    private Tween hintPulse;
    private TMP_Text pulsingHint;
    private float hintOriginalAlpha;
    private int inputReadyFrame;
    private int restartSceneIndex;
    private double restartAt;

    private void OnEnable()
    {
        HidePanel(scorePanel);
        HidePanel(enterNamePanel);
        HidePanel(scoreboardPanel);
        if (initialsInput != null) initialsInput.onValueChanged.AddListener(ClearInitialsError);
        if (HasLeaderboardRows()) RenderLeaderboard();
        ResumePresentation();
    }

    private void OnDisable()
    {
        if (initialsInput != null)
        {
            initialsInput.onValueChanged.RemoveListener(ClearInitialsError);
            if (stage == Stage.EnterName)
            {
                string initials = initialsInput.text;
                initialsInput.DeactivateInputField();
                initialsInput.SetTextWithoutNotify(initials);
            }
        }
        StopAllCoroutines();
        if (activeTween.isAlive) activeTween.Stop();
        StopHintPulse();
        ClearSelection();
    }

    private void ClearSelection()
    {
        EventSystem events = EventSystem.current;
        GameObject selected = events != null ? events.currentSelectedGameObject : null;
        if (selected != null && selected.transform.IsChildOf(transform))
            events.SetSelectedGameObject(null);
    }

    internal bool TryShow(GameManager gameManager, CanvasGroup canvasGroup)
    {
        if (gameManager.State != GameManager.GameState.Victory)
            return false;
        if (stage != Stage.Hidden) return true;
        if (!IsConfigured(canvasGroup))
        {
            Debug.LogWarning("VictoryUI requires three child panel CanvasGroups, the score text, the initials input, " +
                "the initials error text and five leaderboard texts.", this);
            return false;
        }

        activeLeaderboardKey = gameManager.RunUsesDebugLeaderboard ? DebugLeaderboardKey : LeaderboardKey;
        leaderboard = LoadLeaderboard(activeLeaderboardKey);
        run = new LeaderboardEntry
        {
            centiseconds = gameManager.RunElapsedCentiseconds,
            milliseconds = gameManager.RunElapsedMilliseconds,
            coins = gameManager.CollectedCoins
        };
        if (timeText != null) timeText.text = FormatRunTime(run.milliseconds);
        if (coinsText != null) coinsText.text = FormatCoins(run.coins);
        scoreText.text = FormatScore(0);

        initialsInput.contentType = TMP_InputField.ContentType.Standard;
        initialsInput.lineType = TMP_InputField.LineType.SingleLine;
        initialsInput.characterLimit = InitialsLength;
        initialsInput.SetTextWithoutNotify(string.Empty);
        initialsErrorText.text = string.Empty;
        RenderLeaderboard();

        victoryCanvas = canvasGroup;
        gameManager.ShowVictoryMenu(this);
        stage = Stage.ShowingScore;
        if (isActiveAndEnabled) ResumePresentation();
        return true;
    }

    private void ResumePresentation()
    {
        if (stage == Stage.Hidden || stage == Stage.Loading) return;

        victoryCanvas.interactable = true;
        victoryCanvas.blocksRaycasts = true;

        switch (stage)
        {
            case Stage.ShowingScore:
                StartCoroutine(ShowScoreAndName());
                break;
            case Stage.ShowingName:
                StartCoroutine(ShowName());
                break;
            case Stage.EnterName:
                EnableNameEntry();
                break;
            case Stage.ShowingScoreboard:
                StartCoroutine(ShowScoreboard());
                break;
            case Stage.Scoreboard:
                EnableScoreboard();
                break;
            case Stage.RestartFade:
                scoreboardPanel.gameObject.SetActive(true);
                scoreboardPanel.alpha = 1f;
                StartCoroutine(FadeScoreboardAndReload());
                break;
            case Stage.RestartWait:
                StartCoroutine(ReloadAfterDelay());
                break;
        }
    }

    private bool IsConfigured(CanvasGroup root) => HasLeaderboardRows() && scoreText != null &&
        initialsInput != null && initialsErrorText != null &&
        IsChildPanel(scorePanel, root) && IsChildPanel(enterNamePanel, root) && IsChildPanel(scoreboardPanel, root) &&
        scorePanel != enterNamePanel && scorePanel != scoreboardPanel && enterNamePanel != scoreboardPanel;

    private static bool IsChildPanel(CanvasGroup panel, CanvasGroup root) =>
        panel != null && panel != root && panel.transform.IsChildOf(root.transform);

    private bool HasLeaderboardRows() => leaderboardRows != null &&
        leaderboardRows.Length == LeaderboardSize && Array.TrueForAll(leaderboardRows, row => row != null);

    private void LateUpdate()
    {
        if (stage != Stage.EnterName && stage != Stage.Scoreboard) return;
        if (Time.frameCount == inputReadyFrame) return;

        Keyboard keyboard = Keyboard.current;
        if (keyboard == null ||
            (!keyboard.enterKey.wasPressedThisFrame && !keyboard.numpadEnterKey.wasPressedThisFrame))
            return;

        if (stage == Stage.EnterName) SubmitInitials();
        else RestartScene();
    }

    private IEnumerator ShowScoreAndName()
    {
        scoreText.text = FormatScore(0);
        scorePanel.gameObject.SetActive(true);
        yield return FadePanel(scorePanel, 1f);

        if (scoreCountDuration > 0f && run.Score != 0)
        {
            activeTween = Tween.Custom(0f, 1f, scoreCountDuration, UpdateScoreLabel,
                Ease.OutCubic, useUnscaledTime: true);
            yield return activeTween.ToYieldInstruction();
        }
        scoreText.text = FormatScore(run.Score);
        if (scoreHoldDuration > 0f) yield return new WaitForSecondsRealtime(scoreHoldDuration);

        yield return FadePanel(scorePanel, 0f);
        stage = Stage.ShowingName;
        yield return ShowName();
    }

    private IEnumerator ShowName()
    {
        enterNamePanel.gameObject.SetActive(true);
        yield return FadePanel(enterNamePanel, 1f);
        EnableNameEntry();
    }

    private void EnableNameEntry()
    {
        enterNamePanel.gameObject.SetActive(true);
        enterNamePanel.alpha = 1f;
        enterNamePanel.interactable = true;
        enterNamePanel.blocksRaycasts = true;
        initialsInput.interactable = true;
        inputReadyFrame = Time.frameCount;
        stage = Stage.EnterName;
        StartHintPulse(enterNameHintText);
        initialsInput.ActivateInputField();
    }

    private void UpdateScoreLabel(float progress) =>
        scoreText.text = FormatScore((long)Math.Round(run.Score * (double)progress, MidpointRounding.AwayFromZero));

    private IEnumerator FadePanel(CanvasGroup panel, float alpha)
    {
        if (panelFadeDuration > 0f)
        {
            activeTween = Tween.Alpha(panel, alpha, panelFadeDuration, Ease.InOutSine, useUnscaledTime: true);
            yield return activeTween.ToYieldInstruction();
        }
        panel.alpha = alpha;
    }

    private static void HidePanel(CanvasGroup panel)
    {
        if (panel == null) return;
        panel.alpha = 0f;
        panel.interactable = false;
        panel.blocksRaycasts = false;
    }

    private void ClearInitialsError(string _)
    {
        if (initialsErrorText != null) initialsErrorText.text = string.Empty;
    }

    private void SubmitInitials()
    {
        if (!TryGetInitials(initialsInput.text, out string initials))
        {
            initialsErrorText.text = "Ingresa exactamente 3 letras (A–Z).";
            initialsInput.ActivateInputField();
            return;
        }

        run.initials = initials;
        if (!TrySaveRun())
        {
            initialsErrorText.text = "No se pudo guardar el puntaje. Presiona Enter para reintentar.";
            initialsInput.ActivateInputField();
            return;
        }

        stage = Stage.ShowingScoreboard;
        StopHintPulse();
        initialsInput.SetTextWithoutNotify(initials);
        initialsInput.DeactivateInputField();
        enterNamePanel.interactable = false;
        enterNamePanel.blocksRaycasts = false;
        ClearSelection();
        StartCoroutine(ShowScoreboard());
    }

    private bool TrySaveRun()
    {
        if (FindInsertIndex(leaderboard.entries, run) >= LeaderboardSize)
            return true;

        var updatedLeaderboard = new LeaderboardData { entries = new List<LeaderboardEntry>(leaderboard.entries) };
        InsertEntry(updatedLeaderboard.entries, run);
        try
        {
            PlayerPrefs.SetString(activeLeaderboardKey, JsonUtility.ToJson(updatedLeaderboard));
            PlayerPrefs.Save();
        }
        catch (PlayerPrefsException exception)
        {
            Debug.LogException(exception, this);
            return false;
        }

        leaderboard = updatedLeaderboard;
        return true;
    }

    private IEnumerator ShowScoreboard()
    {
        if (enterNamePanel.alpha > 0f) yield return FadePanel(enterNamePanel, 0f);
        RenderLeaderboard();
        scoreboardPanel.gameObject.SetActive(true);
        yield return FadePanel(scoreboardPanel, 1f);
        EnableScoreboard();
    }

    private void EnableScoreboard()
    {
        scoreboardPanel.gameObject.SetActive(true);
        scoreboardPanel.alpha = 1f;
        inputReadyFrame = Time.frameCount;
        stage = Stage.Scoreboard;
        StartHintPulse(scoreboardHintText);
    }

    private void StartHintPulse(TMP_Text hint)
    {
        if (hint == null) return;

        pulsingHint = hint;
        hintOriginalAlpha = hint.alpha;
        hintPulse = GameplayUI.CreateHintPulse(hintPulseDuration, hintMinimumAlpha, SetHintAlpha, useUnscaledTime: true);
    }

    private void SetHintAlpha(float alpha)
    {
        if (pulsingHint != null) pulsingHint.alpha = hintOriginalAlpha * alpha;
    }

    private void StopHintPulse()
    {
        if (hintPulse.isAlive) hintPulse.Stop();
        SetHintAlpha(1f);
        pulsingHint = null;
    }

    private void RestartScene()
    {
        Scene scene = SceneManager.GetActiveScene();
        if (scene.buildIndex < 0)
        {
            Debug.LogError($"VictoryUI could not restart '{scene.name}'. Add it to the build's scene list.", this);
            return;
        }

        restartSceneIndex = scene.buildIndex;
        stage = Stage.RestartFade;
        StopHintPulse();
        StartCoroutine(FadeScoreboardAndReload());
    }

    private IEnumerator FadeScoreboardAndReload()
    {
        yield return FadePanel(scoreboardPanel, 0f);
        restartAt = Time.unscaledTimeAsDouble + RestartDelaySeconds;
        stage = Stage.RestartWait;
        yield return ReloadAfterDelay();
    }

    private IEnumerator ReloadAfterDelay()
    {
        double remaining = restartAt - Time.unscaledTimeAsDouble;
        if (remaining > 0d) yield return new WaitForSecondsRealtime((float)remaining);

        stage = Stage.Loading;
        SceneManager.LoadSceneAsync(restartSceneIndex, LoadSceneMode.Single);
    }

    private void RenderLeaderboard()
    {
        for (int index = 0; index < leaderboardRows.Length; index++)
        {
            LeaderboardEntry entry = leaderboard != null && index < leaderboard.entries.Count
                ? leaderboard.entries[index] : null;
            leaderboardRows[index].text = FormatLeaderboardRow(index + 1, entry);
        }
    }

    private static string FormatLeaderboardRow(int position, LeaderboardEntry entry) => entry == null
        ? string.Empty
        : position.ToString(CultureInfo.InvariantCulture) + "st   " +
            FormatScore(entry.Score) + "   " + entry.initials;

    private static LeaderboardData LoadLeaderboard(string key)
    {
        var leaderboard = new LeaderboardData();
        string json = PlayerPrefs.GetString(key, string.Empty);
        if (string.IsNullOrEmpty(json)) return leaderboard;

        LeaderboardData saved;
        try
        {
            saved = JsonUtility.FromJson<LeaderboardData>(json);
        }
        catch (ArgumentException)
        {
            return leaderboard;
        }
        if (saved?.entries == null) return leaderboard;

        foreach (LeaderboardEntry entry in saved.entries)
        {
            if (entry == null || entry.milliseconds < 0 || entry.centiseconds < 0 ||
                entry.centiseconds > long.MaxValue / 10 || entry.coins < 0 ||
                !TryGetInitials(entry.initials, out string validatedInitials) || validatedInitials != entry.initials)
                continue;

            // Older saves only stored centiseconds.
            if (entry.milliseconds == 0) entry.milliseconds = entry.centiseconds * 10;
            InsertEntry(leaderboard.entries, entry);
        }
        return leaderboard;
    }

    private static void InsertEntry(List<LeaderboardEntry> entries, LeaderboardEntry candidate)
    {
        int position = FindInsertIndex(entries, candidate);
        if (position >= LeaderboardSize) return;
        entries.Insert(position, candidate);
        if (entries.Count > LeaderboardSize) entries.RemoveAt(LeaderboardSize);
    }

    private static int FindInsertIndex(List<LeaderboardEntry> entries, LeaderboardEntry candidate)
    {
        int index = entries.FindIndex(entry => CompareEntries(candidate, entry) < 0);
        return index >= 0 ? index : entries.Count;
    }

    private static int CompareEntries(LeaderboardEntry first, LeaderboardEntry second)
    {
        int byScore = second.Score.CompareTo(first.Score);
        if (byScore != 0) return byScore;

        int byTime = first.milliseconds.CompareTo(second.milliseconds);
        return byTime != 0 ? byTime : second.coins.CompareTo(first.coins);
    }

    private static bool TryGetInitials(string text, out string initials)
    {
        if (string.IsNullOrEmpty(text))
        {
            initials = DefaultInitials;
            return true;
        }

        initials = null;
        if (text.Length != InitialsLength) return false;
        foreach (char letter in text)
        {
            if (!(letter >= 'A' && letter <= 'Z') && !(letter >= 'a' && letter <= 'z'))
                return false;
        }

        initials = text.ToUpperInvariant();
        return true;
    }

    private static string FormatRunTime(long milliseconds) => string.Format(CultureInfo.InvariantCulture,
        "{0:00}:{1:00}:{2:000}", milliseconds / 60000, milliseconds / 1000 % 60, milliseconds % 1000);

    private static string FormatCoins(int coins) => coins.ToString("D3", CultureInfo.InvariantCulture);
    private static string FormatScore(long score) => score.ToString("N0", LeaderboardScoreFormat);
}
