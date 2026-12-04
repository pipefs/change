using UnityEngine;

/// <summary>A goal trigger completes only its assigned, currently running challenge.</summary>
[RequireComponent(typeof(Collider))]
[DisallowMultipleComponent]
public sealed class ChallengeGoal : MonoBehaviour
{
    [SerializeField] private ChallengeBase challenge;
    [SerializeField] private ChallengeController controller;
    [SerializeField] private GameManager gameManager;

    private void Awake()
    {
        if (controller == null) controller = FindFirstObjectByType<ChallengeController>();
        if (gameManager == null) gameManager = GameManager.Instance;
        if (gameManager == null) gameManager = FindFirstObjectByType<GameManager>();
        GetComponent<Collider>().isTrigger = true;
    }

    private void OnTriggerEnter(Collider other)
    {
        if (gameManager == null || gameManager.State != GameManager.GameState.Playing ||
            !gameManager.IsPlayer(other)) return;
        ChallengeController c = controller != null ? controller : ChallengeController.Instance;
        if (c != null && challenge != null && c.ActiveChallenge == challenge)
            c.CompleteChallenge(challenge);
    }
}