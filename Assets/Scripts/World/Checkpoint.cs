using UnityEngine;

[RequireComponent(typeof(Collider))]
public sealed class Checkpoint : MonoBehaviour
{
    [Header("Referencias")]
    [SerializeField] private Transform baseVisual;
    [SerializeField] private Renderer baseRenderer;
    [SerializeField] private Renderer flagRenderer;
    [SerializeField] private Material sphereInactiveMaterial;
    [SerializeField] private Material sphereActiveMaterial;
    [SerializeField] private Material flagInactiveMaterial;
    [SerializeField] private Material flagActiveMaterial;
    [SerializeField] private AudioClip activationSound;
    
    [Header("Configuracion")]
    [SerializeField, Min(0.05f)] private float pulseDuration = 0.45f;
    [SerializeField, Min(1f)] private float pulseScale = 1.35f;
    [SerializeField, Range(0f, 1f)] private float volumeTrim = 1f;

    private GameManager gameManager;
    private Vector3 baseInitialScale = Vector3.one;
    private bool isPulsing;
    private float pulseElapsed;

    public Vector3 SpawnPosition => transform.position + (Vector3.up * 1f);

    public Quaternion SpawnRotation => transform.rotation;

    private void Start()
    {
        if (gameManager == null)
            gameManager = GameManager.Instance;

        GetComponent<Collider>().isTrigger = true;

        if (baseVisual == null)
        {
            Debug.LogWarning("Base Visual no esta asignado en el Inspector.");
        }

        if (baseRenderer == null)
            baseRenderer = baseVisual != null ? baseVisual.GetComponent<Renderer>() : null;

        if (flagRenderer == null)
        {
            Debug.LogWarning("Flag Visual no esta asignado en el Inspector.");
        }

        if (baseVisual != null)
            baseInitialScale = baseVisual.localScale;
        
        ApplyMaterials(false);
    }

    private void OnTriggerEnter(Collider other)
    {
        if (gameManager != null && gameManager.IsPlayer(other))
            gameManager.SetCheckpoint(this);
    }

    private void Update()
    {
        if (!isPulsing || baseVisual == null)
            return;

        pulseElapsed += Time.deltaTime;
        float t = Mathf.Clamp01(pulseElapsed / pulseDuration);
        float pulse = 1f + (pulseScale - 1f) * Mathf.Sin(t * Mathf.PI);
        
        baseVisual.localScale = baseInitialScale * pulse;

        if (t >= 1f)
        {
            isPulsing = false;
            baseVisual.localScale = baseInitialScale;
        }
    }

    public void Activate()
    {
        pulseElapsed = 0f;
        isPulsing = baseVisual != null && pulseDuration > 0f;
        ApplyMaterials(true);

        if (baseVisual != null && !isPulsing)
            baseVisual.localScale = baseInitialScale;

        if (activationSound != null)
            SfxPlayer.PlayAtPoint(activationSound, transform.position, volumeTrim);
    }

    public void Deactivate()
    {
        isPulsing = false;
        pulseElapsed = 0f;

        if (baseVisual != null)
            baseVisual.localScale = baseInitialScale;
        ApplyMaterials(false);
    }

    private void ApplyMaterials(bool active)
    {
        if (baseRenderer != null)
        {
            Material material = active ? sphereActiveMaterial : sphereInactiveMaterial;
            
            if (material != null)
                baseRenderer.sharedMaterial = material;
        }

        if (flagRenderer != null)
        {
            Material material = active ? flagActiveMaterial : flagInactiveMaterial;
            
            if (material != null)
                flagRenderer.sharedMaterial = material;
        }
    }
}
