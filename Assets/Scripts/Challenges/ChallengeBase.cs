using UnityEngine;

/// <summary>Base class for independent challenge rules. The controller owns lifecycle transitions.</summary>
public abstract class ChallengeBase : MonoBehaviour
{
    public enum ChallengeState { Inactive, Running, Completed, Failed }

    public ChallengeState State { get; private set; } = ChallengeState.Inactive;
    public bool IsRunning => State == ChallengeState.Running;

    internal bool Begin()
    {
        if (State == ChallengeState.Running || !isActiveAndEnabled)
            return false;

        State = ChallengeState.Running;
        OnStarted();
        return true;
    }

    internal void FinishSuccessfully()
    {
        if (!IsRunning) return;
        State = ChallengeState.Completed;
        OnCompleted();
    }

    internal void FinishWithFailure()
    {
        if (!IsRunning) return;
        State = ChallengeState.Failed;
        OnFailed();
    }

    internal void Cancel()
    {
        if (!IsRunning) return;
        State = ChallengeState.Inactive;
        OnCancelled();
    }

    /// <summary>For a replayable challenge, return a terminal state to Inactive.</summary>
    public bool ResetForReplay()
    {
        if (IsRunning) return false;
        State = ChallengeState.Inactive;
        OnReset();
        return true;
    }

    protected void Complete()
    {
        ChallengeController controller = ChallengeController.Instance;
        if (controller != null) controller.CompleteChallenge(this);
    }

    protected void Fail()
    {
        ChallengeController controller = ChallengeController.Instance;
        if (controller != null) controller.FailChallenge(this);
    }

    protected virtual void OnStarted() { }
    protected virtual void OnCompleted() { }
    protected virtual void OnFailed() { }
    protected virtual void OnCancelled() { }
    protected virtual void OnReset() { }
}
