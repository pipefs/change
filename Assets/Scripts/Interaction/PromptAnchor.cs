using UnityEngine;

public sealed class PromptAnchor : MonoBehaviour
{
    [SerializeField] private Transform promptPoint;
    public Transform PromptPoint => promptPoint;
}
