using UnityEngine;

[RequireComponent(typeof(Collider))]
public sealed class Defeat : MonoBehaviour
{
    private GameManager gameManager;

    private void Start()
    {
        if (gameManager == null)
            gameManager = GameManager.Instance;

        GetComponent<Collider>().isTrigger = true;
    }

    private void OnTriggerEnter(Collider other)
    {
        if (gameManager != null && gameManager.IsPlayer(other))
            gameManager.Die();
    }
}
