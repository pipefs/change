using UnityEngine;

/// <summary>
/// Shows a temporary objective when the player enters this trigger.
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(Collider))]
public sealed class ObjectiveTrigger : MonoBehaviour
{
    [SerializeField] private GameplayUI gameplayUI;
    [SerializeField, TextArea(2, 3)] private string objectiveText = "Alcanza la siguiente plataforma";
    [SerializeField, Min(0f)] private float displayDuration = 3f;
    [SerializeField] private bool triggerOnce = true;

    private bool hasTriggered;

    private void Reset()
    {
        Collider trigger = GetComponent<Collider>();
        if (trigger != null)
            trigger.isTrigger = true;
    }

    private void OnTriggerEnter(Collider other)
    {
        if ((triggerOnce && hasTriggered) || gameplayUI == null || !gameplayUI.isActiveAndEnabled)
            return;

        if (other.GetComponentInParent<PlayerController>() == null)
            return;

        gameplayUI.ShowObjective(objectiveText, displayDuration);
        hasTriggered = true;
    }
}
