using UnityEngine;

[RequireComponent(typeof(Collider))]
public sealed class Nucleo : MonoBehaviour
{
    [SerializeField] private GameManager gameManager;

    [Header("Audio")]
    [SerializeField] private AudioClip collectClip;
    [SerializeField, Range(0f, 1f)] private float collectVolume = 1f;

    private bool collected;

    private void Reset()
    {
        Collider trigger = GetComponent<Collider>();
        if (trigger != null)
            trigger.isTrigger = true;
    }

    private void Awake()
    {
        if (gameManager == null)
            gameManager = GameManager.Instance;
        if (gameManager == null)
            gameManager = FindFirstObjectByType<GameManager>();

        Collider trigger = GetComponent<Collider>();
        if (trigger == null || !trigger.isTrigger)
        {
            Debug.LogError("Nucleo: the Collider must have Is Trigger enabled.", this);
            enabled = false;
        }
    }

    private void OnTriggerEnter(Collider other)
    {
        if (collected)
            return;

        if (gameManager == null)
            gameManager = GameManager.Instance;
        if (gameManager == null || !gameManager.IsPlayer(other))
            return;

        if (!gameManager.TryCollectNucleo())
            return;

        collected = true;
        if (collectClip != null)
            SfxPlayer.PlayAtPoint(collectClip, transform.position, collectVolume);
        gameObject.SetActive(false);
    }
}
