using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal sealed class ChocoboJourneyClock
{
    private static readonly TimeSpan Step = TimeSpan.FromMilliseconds(40);
    private static readonly TimeSpan MaximumFrame = TimeSpan.FromMilliseconds(200);
    private const int MaximumPendingChanges = 2;
    private readonly Queue<ChocoboWorldButtons> changes = new();
    private TimeSpan pending;
    private ChocoboWorldButtons sampled;
    private ChocoboWorldButtons applied;

    internal static ChocoboWorldButtons ReadButtons(InputFrame input, ushort buttons, bool ctrlAction = false)
    {
        if (ctrlAction || (buttons & 0x40) != 0)
        {
            return ChocoboWorldButtons.Action;
        }
        ChocoboWorldButtons held = ChocoboWorldButtons.None;
        if ((buttons & 0x1000) != 0 || input.Vertical < -0.5f)
        {
            held |= ChocoboWorldButtons.Up;
        }
        else if ((buttons & 0x4000) != 0 || input.Vertical > 0.5f)
        {
            held |= ChocoboWorldButtons.Down;
        }
        if ((buttons & 0x2000) != 0 || input.Horizontal > 0.5f)
        {
            held |= ChocoboWorldButtons.Right;
        }
        else if ((buttons & 0x8000) != 0 || input.Horizontal < -0.5f)
        {
            held |= ChocoboWorldButtons.Left;
        }
        return held;
    }

    internal void Advance(TimeSpan elapsed, ChocoboWorldButtons held, Action<ChocoboWorldButtons> tick)
    {
        if (held != sampled)
        {
            sampled = held;
            // Keep a complete short press and release without replaying an input backlog.
            if (changes.Count == MaximumPendingChanges)
            {
                changes.Dequeue();
            }
            changes.Enqueue(held);
        }
        pending += elapsed > MaximumFrame ? MaximumFrame : elapsed;
        while (pending >= Step)
        {
            pending -= Step;
            if (changes.TryDequeue(out ChocoboWorldButtons next))
            {
                applied = next;
            }
            tick(applied);
        }
    }

    internal void Reset()
    {
        pending = TimeSpan.Zero;
        DiscardPendingInput();
    }

    internal void DiscardPendingInput()
    {
        sampled = ChocoboWorldButtons.None;
        applied = ChocoboWorldButtons.None;
        changes.Clear();
    }
}
