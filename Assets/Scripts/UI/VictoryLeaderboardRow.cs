using TMPro;
using UnityEngine;

[DisallowMultipleComponent]
[RequireComponent(typeof(RectTransform))]
public sealed class VictoryLeaderboardRow : MonoBehaviour
{
    [SerializeField] private TMP_Text initialsText;
    [SerializeField] private TMP_Text timeText;
    [SerializeField] private TMP_Text coinsText;
    [SerializeField] private TMP_Text scoreText;

    internal bool IsConfigured => initialsText != null && timeText != null &&
        coinsText != null && scoreText != null;

    internal void Render(string initials, string time, string coins, string score)
    {
        initialsText.text = initials;
        timeText.text = time;
        coinsText.text = coins;
        scoreText.text = score;
    }

    internal void Clear() => Render("---", "---", "---", "---");
}
