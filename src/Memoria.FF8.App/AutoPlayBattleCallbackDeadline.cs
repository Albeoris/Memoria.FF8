using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal sealed class AutoPlayBattleCallbackDeadline(AutoPlayIdleDeadline wallDeadline, TimeSpan idleLimit)
{
    private object? owner;
    private long lastCallback;
    private long lastSemanticCallback;

    internal bool Active => owner is not null;

    internal void Clear()
    {
        owner = null;
    }

    internal void Observe(object battle, long callback, bool progressed)
    {
        if (!ReferenceEquals(owner, battle))
        {
            owner = battle;
            lastCallback = lastSemanticCallback = callback;
            wallDeadline.Reset();
            return;
        }
        if (callback > lastCallback)
        {
            lastCallback = callback;
            wallDeadline.Reset();
        }
        if (progressed)
        {
            lastSemanticCallback = lastCallback;
        }
    }

    internal void Check(int multiplier)
    {
        if (wallDeadline.Expired)
        {
            throw new TimeoutException("Automatic battle presentation produced no native callbacks before the wall-clock deadline.");
        }
        long silentCallbacks = lastCallback - lastSemanticCallback;
        // At full speed this is the original idle time. Rendering delays do not spend native callback time.
        TimeSpan allowedNativeTime = TimeSpan.FromTicks(checked(idleLimit.Ticks * multiplier));
        if (BattlePresentationTiming.ElapsedForCallbacks(silentCallbacks) >= allowedNativeTime)
        {
            throw new TimeoutException($"Automatic battle made no semantic progress across {silentCallbacks} native presentation callbacks.");
        }
    }
}
