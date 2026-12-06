using UnityEngine;

[RequireComponent(typeof(Collider))]
public sealed class Defeat : MonoBehaviour
{
    public enum DefeatType { Normal = 0, Special = 1 }

    [SerializeField] private DefeatType defeatType = DefeatType.Normal;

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
            gameManager.Die(defeatType);
    }
}
