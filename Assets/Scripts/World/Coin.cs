using PrimeTween;
using UnityEngine;

/// <summary>
/// Optional collectible that only adds score. It never gates victory, so it can
/// live on risky side routes without blocking the main path.
/// Coins report themselves to the GameManager so the HUD total is automatic.
/// </summary>
[RequireComponent(typeof(Collider))]
public sealed class Coin : MonoBehaviour
{
    [SerializeField] private GameManager gameManager;
    [SerializeField, Min(1)] private int coinValue = 1;

    [Header("Visual (optional)")]
    [Tooltip("Object that spins and bobs. Falls back to the first child Renderer.")]
    [SerializeField] private Transform visualRoot;
    [SerializeField, Min(0f)] private float spinDegreesPerSecond = 140f;
    [SerializeField, Min(0f)] private float bobAmplitude = 0.12f;
    [SerializeField, Min(0f)] private float bobCyclesPerSecond = 0.8f;

    [Header("Collect Feedback (optional)")]
    [SerializeField] private AudioClip collectClip;
    [SerializeField, Range(0f, 1f)] private float collectVolume = 1f;
    [SerializeField, Min(0f)] private float collectPopDuration = 0.15f;
    [SerializeField, Min(0f)] private float collectRiseHeight = 0.6f;

    private Collider trigger;
    private Vector3 visualInitialLocalPosition;
    private Vector3 visualInitialLocalScale;
    private float bobElapsed;
    private int pickupValue;
    private bool collected;
    private bool ready;

    private void Reset()
    {
        Collider ownCollider = GetComponent<Collider>();
        if (ownCollider != null)
            ownCollider.isTrigger = true;
    }

    private void Awake()
    {
        if (gameManager == null)
            gameManager = GameManager.Instance;

        trigger = GetComponent<Collider>();
        if (trigger == null || !trigger.isTrigger)
        {
            Debug.LogError("Coin: the Collider must have Is Trigger enabled.", this);
            enabled = false;
            return;
        }

        if (visualRoot == null)
        {
            Renderer renderer = GetComponentInChildren<Renderer>();
            if (renderer != null)
                visualRoot = renderer.transform;
        }

        if (visualRoot != null)
        {
            visualInitialLocalPosition = visualRoot.localPosition;
            visualInitialLocalScale = visualRoot.localScale;
        }

        pickupValue = Mathf.Max(1, coinValue);
        ready = true;
    }

    private void Start()
    {
        // GameManager.Awake has already run, so the instance is available here.
        if (gameManager == null)
            gameManager = GameManager.Instance;
        if (gameManager == null)
            gameManager = FindFirstObjectByType<GameManager>();

        // Coins report themselves so the HUD total works without extra setup.
        if (gameManager != null)
            gameManager.RegisterCoin(pickupValue);
    }

    private void Update()
    {
        if (!ready || collected || visualRoot == null)
            return;

        if (spinDegreesPerSecond > 0f)
            visualRoot.Rotate(Vector3.up, spinDegreesPerSecond * Time.deltaTime, Space.Self);

        if (bobAmplitude > 0f && bobCyclesPerSecond > 0f)
        {
            bobElapsed += Time.deltaTime * bobCyclesPerSecond * 2f * Mathf.PI;
            Vector3 position = visualInitialLocalPosition;
            position.y += Mathf.Sin(bobElapsed) * bobAmplitude;
            visualRoot.localPosition = position;
        }
    }

    private void OnTriggerEnter(Collider other)
    {
        if (collected || !ready)
            return;

        if (gameManager == null)
            gameManager = GameManager.Instance;
        if (gameManager == null || !gameManager.IsPlayer(other))
            return;

        if (!gameManager.TryCollectCoin(pickupValue))
            return;

        collected = true;

        // Stop being a target immediately so the pickup can never double-fire.
        if (trigger != null)
            trigger.enabled = false;

        if (collectClip != null)
            SfxPlayer.PlayAtPoint(collectClip, transform.position, collectVolume);

        PlayCollectPop();
    }

    private void PlayCollectPop()
    {
        if (visualRoot == null || collectPopDuration <= 0f)
        {
            gameObject.SetActive(false);
            return;
        }

        Vector3 startScale = visualRoot.localScale;
        Vector3 startPosition = visualRoot.localPosition;
        Vector3 endPosition = startPosition + Vector3.up * collectRiseHeight;
        float half = collectPopDuration * 0.5f;

        Sequence.Create()
            .Chain(Tween.Scale(visualRoot, startScale * 1.25f, half, Ease.OutQuad))
            .Chain(Tween.Scale(visualRoot, Vector3.zero, half, Ease.InQuad))
            .ChainCallback(() =>
            {
                visualRoot.localScale = startScale;
                visualRoot.localPosition = startPosition;
                gameObject.SetActive(false);
            });

        Tween.LocalPosition(visualRoot, endPosition, collectPopDuration, Ease.OutQuad);
    }

    private void OnDisable()
    {
        if (visualRoot == null)
            return;

        visualRoot.localPosition = visualInitialLocalPosition;
        visualRoot.localScale = visualInitialLocalScale;
        bobElapsed = 0f;

        if (ready && trigger != null)
            trigger.enabled = true;
    }
}
