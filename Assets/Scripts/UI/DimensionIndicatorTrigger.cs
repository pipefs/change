using UnityEngine;

/// <summary>
/// Reveals the dimension indicator once when the player enters this trigger.
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(Collider))]
public sealed class DimensionIndicatorTrigger : MonoBehaviour
{
    [SerializeField] private GameplayUI gameplayUI;

    private bool hasTriggered;

    private void Reset()
    {
        Collider trigger = GetComponent<Collider>();
        if (trigger != null)
            trigger.isTrigger = true;
    }

    private void OnTriggerEnter(Collider other)
    {
        if (hasTriggered || gameplayUI == null || !gameplayUI.isActiveAndEnabled)
            return;

        if (other.GetComponentInParent<PlayerController>() == null)
            return;

        gameplayUI.UnlockDimensionIndicator();
        hasTriggered = true;
    }
}
