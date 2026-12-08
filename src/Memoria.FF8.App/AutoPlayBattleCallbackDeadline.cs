using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal sealed class AutoPlayBattleCallbackDeadline(AutoPlayIdleDeadline wallDeadline, TimeSpan idleLimit)
{
    private object? owner;
    private long lastCallback;
    private long lastSemanticCallback;
    private int overduePresentationAttempts;

    internal bool Active => owner is not null;

    internal void Clear()
    {
        owner = null;
    }

    internal void Observe(object battle, long callback, bool progressed, bool attemptedPresentation)
    {
        if (!ReferenceEquals(owner, battle))
        {
            owner = battle;
            lastCallback = lastSemanticCallback = callback;
            overduePresentationAttempts = 0;
            wallDeadline.Reset();
            return;
        }
        if (callback > lastCallback)
        {
            lastCallback = callback;
            overduePresentationAttempts = 0;
            wallDeadline.Reset();
        }
        else if (attemptedPresentation)
        {
            overduePresentationAttempts = wallDeadline.Expired ? overduePresentationAttempts + 1 : 0;
        }
        if (progressed)
        {
            lastSemanticCallback = lastCallback;
        }
    }

    internal void Check(int multiplier)
    {
        // A delayed render/update or suspended process may make the clock overdue before the next native callback gets an opportunity to run.
        // Require evidence from completed presentation attempts. The host observer handles a process that stops servicing its control queue.
        if (overduePresentationAttempts >= 2 && wallDeadline.Expired)
        {
            throw new TimeoutException("Automatic battle presentation produced no native callbacks before the wall-clock deadline.");
        }
        long silentCallbacks = lastCallback - lastSemanticCallback;
        // At full speed this is the original idle time. Rendering delays do not spend native callback time.
        TimeSpan allowedNativeTime = TimeSpan.FromTicks(checked(idleLimit.Ticks * multiplier));
        TimeSpan elapsed = owner is BattleSession { Presentation: { } presentation } ? presentation.ElapsedForHostCallbacks(silentCallbacks) : BattlePresentationTiming.ElapsedForCallbacks(silentCallbacks);
        if (elapsed >= allowedNativeTime)
        {
            throw new TimeoutException($"Automatic battle made no semantic progress across {silentCallbacks} native presentation callbacks.");
        }
    }
}
