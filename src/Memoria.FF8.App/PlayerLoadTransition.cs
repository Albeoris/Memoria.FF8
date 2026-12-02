namespace Memoria.FF8;

/// <summary>Gates each load step on the frame that presents its progress to the player.</summary>
internal sealed class PlayerLoadTransition
{
    private const float FadeSeconds = 0.22f;
    private const float CompleteSeconds = 0.12f;
    private const float ProgressPerSecond = 3.2f;

    private enum Phase
    {
        Idle,
        FadeOut,
        Loading,
        Complete,
        FadeIn
    }

    private Phase phase;
    private float elapsedSeconds;
    private float targetProgress;
    private TaskCompletionSource? framePresented;
    private bool completionPresented;

    public bool Active => phase != Phase.Idle;
    public bool ShowProgress => phase is Phase.Loading or Phase.Complete;
    public float Progress { get; private set; }
    public float BlackOpacity => phase switch
    {
        Phase.FadeOut => SmoothStep(elapsedSeconds / FadeSeconds),
        Phase.Loading or Phase.Complete => 1,
        Phase.FadeIn => 1 - SmoothStep(elapsedSeconds / FadeSeconds),
        _ => 0
    };

    public Task Begin()
    {
        if (Active)
        {
            throw new InvalidOperationException("A save is already loading.");
        }
        phase = Phase.FadeOut;
        elapsedSeconds = 0;
        Progress = 0;
        return PresentProgressAsync(0.06f);
    }

    public Task PresentProgressAsync(float progress)
    {
        targetProgress = progress;
        framePresented = new(TaskCreationOptions.RunContinuationsAsynchronously);
        return framePresented.Task;
    }

    public void Finish(bool succeeded)
    {
        elapsedSeconds = 0;
        completionPresented = false;
        targetProgress = 1;
        phase = succeeded ? Phase.Complete : Phase.FadeIn;
    }

    public void Advance(TimeSpan elapsed)
    {
        // Time spent in synchronous resource preparation did not produce visible animation frames.
        float delta = (float)Math.Min(elapsed.TotalSeconds, 0.05);
        elapsedSeconds += delta;
        switch (phase)
        {
            case Phase.FadeOut when elapsedSeconds >= FadeSeconds:
                phase = Phase.Loading;
                Progress = targetProgress;
                break;
            case Phase.Loading:
                Progress = Math.Min(targetProgress, Progress + ProgressPerSecond * delta);
                break;
            case Phase.Complete:
                Progress = Math.Min(1, Progress + ProgressPerSecond * delta);
                if (completionPresented && elapsedSeconds >= CompleteSeconds)
                {
                    phase = Phase.FadeIn;
                    elapsedSeconds = 0;
                }
                break;
            case Phase.FadeIn when elapsedSeconds >= FadeSeconds:
                phase = Phase.Idle;
                break;
        }
    }

    public void Presented()
    {
        if (phase == Phase.Loading && Progress == targetProgress && framePresented is { } presented)
        {
            framePresented = null;
            presented.SetResult();
        }
        if (phase == Phase.Complete && Progress == 1 && !completionPresented)
        {
            completionPresented = true;
            elapsedSeconds = 0;
        }
    }

    private static float SmoothStep(float value) => value * value * (3 - 2 * value);
}
