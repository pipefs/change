using System.Collections;
using UnityEngine;
using PrimeTween;

/// <summary>
/// Final interaction at the starting ship. Retracts landing legs, takes off along
/// a cubic Bezier curve at constant speed, fades to black and presents the run results.
/// </summary>
[DisallowMultipleComponent]
public sealed class EscapeShip : MonoBehaviour
{
    [Header("Victory References")]
    [SerializeField] private GameManager gameManager;
    [SerializeField] private OrbitCamera orbitCamera;
    [SerializeField] private Transform playerVisualRoot;
    [SerializeField] private Transform cameraFocusPoint;
    [SerializeField] private Transform finalCameraPose;
    [SerializeField] private CanvasGroup victoryCanvasGroup;
    [SerializeField] private CanvasGroup gameplayCanvasGroup;

    [Header("Landing Legs")]
    [SerializeField] private Animator shipAnimator;
    [SerializeField, Min(0f)] private float retractDuration = 0.6f;

    [Header("Bezier Takeoff")]
    [SerializeField] private Transform shipTransform;
    [SerializeField] private Transform controlPoint1;
    [SerializeField] private Transform controlPoint2;
    [SerializeField] private Transform endPoint;
    [SerializeField, Min(0.01f)] private float takeoffSpeed = 10f;
    [SerializeField, Range(16, 512)] private int pathSamples = 128;

    [Header("Ending Timing")]
    [SerializeField, Min(0f)] private float finalShotDuration = 3f;
    [SerializeField, Min(0f)] private float fadeOutDuration = 1f;

    private bool ending;
    private Coroutine endingRoutine;
    private Coroutine flightRoutine;
    private Tween fadeTween;
    private Tween gameplayFadeTween;

    public bool CanInteract => isActiveAndEnabled && !ending &&
        gameManager != null && gameManager.State == GameManager.GameState.Playing &&
        gameManager.AllNucleosCollected;

    private void Awake()
    {
        if (shipTransform == null)
            shipTransform = transform;

        if (GetComponentInChildren<Collider>() == null)
            Debug.LogWarning("EscapeShip: add a Collider to the ship or a child for PlayerInteraction detection.", this);

        if (gameManager == null)
            gameManager = GameManager.Instance;
        if (gameManager == null)
            gameManager = FindFirstObjectByType<GameManager>();

        if (victoryCanvasGroup != null)
        {
            victoryCanvasGroup.alpha = 0f;
            victoryCanvasGroup.interactable = false;
            victoryCanvasGroup.blocksRaycasts = false;
        }
    }

    /// <summary>Called by PlayerInteraction when the player selects IRSE.</summary>
    public bool TryInteract()
    {
        if (!CanInteract)
            return false;

        if (orbitCamera == null || !orbitCamera.isActiveAndEnabled ||
            playerVisualRoot == null || cameraFocusPoint == null || finalCameraPose == null ||
            victoryCanvasGroup == null || !victoryCanvasGroup.gameObject.activeInHierarchy ||
            (cameraFocusPoint.position - finalCameraPose.position).sqrMagnitude < 0.000001f)
        {
            Debug.LogError("EscapeShip: assign Player Visual Root, an active OrbitCamera, Camera Focus Point, " +
                           "Final Camera Pose and an active black Victory CanvasGroup. " +
                           "The final camera position must differ from the focus point.", this);
            return false;
        }

        if (shipTransform == null || controlPoint1 == null || controlPoint2 == null || endPoint == null ||
            !cameraFocusPoint.IsChildOf(shipTransform))
        {
            Debug.LogError("EscapeShip: assign Ship Transform and the three Bezier points. " +
                           "Camera Focus Point must be a child of Ship Transform.", this);
            return false;
        }

        if (!orbitCamera.BeginFinalShot(cameraFocusPoint, finalCameraPose))
        {
            Debug.LogError("EscapeShip: OrbitCamera could not begin the final shot.", this);
            return false;
        }

        ending = true;
        gameManager.Win();

        // Hide visuals, but keep the player object and game-state components alive.
        Renderer[] visuals = playerVisualRoot.GetComponentsInChildren<Renderer>(true);
        for (int i = 0; i < visuals.Length; i++)
            visuals[i].enabled = false;

        victoryCanvasGroup.alpha = 0f;
        victoryCanvasGroup.interactable = false;
        victoryCanvasGroup.blocksRaycasts = true;

        endingRoutine = StartCoroutine(PlayEnding());
        return true;
    }

    private IEnumerator PlayEnding()
    {
        // Start the imported Blender animation directly: Idle -> Hide_Legs.
        // Hide_Legs lasts 0.5 s. The extra 0.1 s ensures the legs finish retracting.
        if (shipAnimator != null)
        {
            int hideLegsHash = Animator.StringToHash("Hide_Legs");
            if (shipAnimator.HasState(0, hideLegsHash))
                shipAnimator.Play(hideLegsHash, 0, 0f);
            else
                Debug.LogWarning("EscapeShip: Animator layer 0 has no Hide_Legs state.", shipAnimator);
        }
        else
        {
            Debug.LogWarning("EscapeShip: Ship Animator not assigned; skipping Hide_Legs.", this);
        }

        // Fade the HUD out while the landing legs retract, not after.
        // It reaches alpha 0 at the end of Retract Duration.
        if (gameplayCanvasGroup != null)
        {
            gameplayCanvasGroup.interactable = false;
            gameplayCanvasGroup.blocksRaycasts = false;

            if (retractDuration > 0f)
            {
                gameplayFadeTween = Tween.Alpha(gameplayCanvasGroup, endValue: 0f,
                    duration: retractDuration, ease: Ease.Linear);
            }
            else
            {
                gameplayCanvasGroup.alpha = 0f;
            }
        }

        if (retractDuration > 0f)
            yield return new WaitForSeconds(retractDuration);

        // Ensure the HUD is fully hidden before the flight begins.
        if (gameplayCanvasGroup != null)
        {
            if (gameplayFadeTween.isAlive) gameplayFadeTween.Stop();
            gameplayCanvasGroup.alpha = 0f;
        }

        // Start flight and final-shot countdown together. Neither waits for the other.
        flightRoutine = StartCoroutine(FlyAlongBezier());

        if (finalShotDuration > 0f)
            yield return new WaitForSeconds(finalShotDuration);

        if (fadeOutDuration > 0f)
        {
            fadeTween = Tween.Alpha(victoryCanvasGroup, endValue: 1f,
                duration: fadeOutDuration, ease: Ease.InOutSine);
            yield return fadeTween.ToYieldInstruction();
        }
        victoryCanvasGroup.alpha = 1f;

        // Stop any remaining flight before finishing the scene.
        if (flightRoutine != null)
        {
            StopCoroutine(flightRoutine);
            flightRoutine = null;
        }
        if (!victoryCanvasGroup.TryGetComponent(out VictoryUI victoryUI) ||
            !victoryUI.TryShow(gameManager, victoryCanvasGroup))
            FinishGame();
    }

    private IEnumerator FlyAlongBezier()
    {
        // Capture all points once. They may be children of the ship, but the path stays fixed.
        Vector3 p0 = shipTransform.position;
        Vector3 p1 = controlPoint1.position;
        Vector3 p2 = controlPoint2.position;
        Vector3 p3 = endPoint.position;

        // Approximate arc length once, then advance by takeoffSpeed * deltaTime.
        // This gives nearly constant speed in world units even on tight Bezier bends.
        int samples = Mathf.Clamp(pathSamples, 16, 512);
        float[] cumulativeLengths = new float[samples + 1];
        Vector3 previous = p0;
        for (int i = 1; i <= samples; i++)
        {
            Vector3 point = EvaluateBezier(p0, p1, p2, p3, (float)i / samples);
            cumulativeLengths[i] = cumulativeLengths[i - 1] + Vector3.Distance(previous, point);
            previous = point;
        }

        float pathLength = cumulativeLengths[samples];
        float traveled = 0f;
        if (pathLength > 0.0001f)
        {
            while (traveled < pathLength)
            {
                traveled = Mathf.Min(pathLength, traveled + takeoffSpeed * Time.deltaTime);
                float t = DistanceToBezierParameter(cumulativeLengths, traveled, samples);
                shipTransform.position = EvaluateBezier(p0, p1, p2, p3, t);
                if (traveled < pathLength)
                    yield return null;
            }
        }
        shipTransform.position = p3;

        flightRoutine = null;
    }

    private static Vector3 EvaluateBezier(Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3, float t)
    {
        float u = 1f - t;
        return u * u * u * p0 + 3f * u * u * t * p1 + 3f * u * t * t * p2 + t * t * t * p3;
    }

    private static float DistanceToBezierParameter(float[] cumulativeLengths, float distance, int samples)
    {
        if (distance <= 0f) return 0f;
        if (distance >= cumulativeLengths[samples]) return 1f;

        // Binary search over precomputed cumulative distances.
        int low = 0;
        int high = samples;
        while (low + 1 < high)
        {
            int mid = (low + high) / 2;
            if (cumulativeLengths[mid] < distance)
                low = mid;
            else
                high = mid;
        }

        float segmentLength = cumulativeLengths[high] - cumulativeLengths[low];
        float fraction = segmentLength > 0.000001f
            ? (distance - cumulativeLengths[low]) / segmentLength
            : 0f;
        return (low + fraction) / samples;
    }

    private static void FinishGame()
    {
#if UNITY_EDITOR
        UnityEditor.EditorApplication.isPlaying = false;
#else
        Application.Quit();
#endif
    }

    private void OnDisable()
    {
        if (fadeTween.isAlive) fadeTween.Stop();
        if (gameplayFadeTween.isAlive) gameplayFadeTween.Stop();
        if (endingRoutine != null)
        {
            StopCoroutine(endingRoutine);
            endingRoutine = null;
        }
        if (flightRoutine != null)
        {
            StopCoroutine(flightRoutine);
            flightRoutine = null;
        }
    }

    private void OnDrawGizmosSelected()
    {
        Transform movingRoot = shipTransform != null ? shipTransform : transform;
        if (controlPoint1 == null || controlPoint2 == null || endPoint == null)
            return;

        Vector3 p0 = movingRoot.position;
        Vector3 p1 = controlPoint1.position;
        Vector3 p2 = controlPoint2.position;
        Vector3 p3 = endPoint.position;

        Gizmos.color = Color.gray;
        Gizmos.DrawLine(p0, p1);
        Gizmos.DrawLine(p1, p2);
        Gizmos.DrawLine(p2, p3);
        Gizmos.color = Color.cyan;
        Vector3 previous = p0;
        const int segments = 36;
        for (int i = 1; i <= segments; i++)
        {
            Vector3 next = EvaluateBezier(p0, p1, p2, p3, (float)i / segments);
            Gizmos.DrawLine(previous, next);
            previous = next;
        }
        Gizmos.DrawWireSphere(p3, 0.2f);
    }
}
