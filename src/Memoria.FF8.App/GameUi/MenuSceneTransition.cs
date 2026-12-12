namespace Memoria.FF8.GameUi;

/// <summary>Presentation-only scene handoff, with both surfaces meeting at black.</summary>
internal sealed class MenuSceneTransition(bool opening)
{
    internal static readonly TimeSpan LegDuration = TimeSpan.FromSeconds(.25);
    private TimeSpan elapsed;
    internal bool Opening { get; } = opening;
    internal bool Switched { get; private set; }
    internal bool Complete => Switched && elapsed >= LegDuration;
    internal float BlackOpacity => (float)Math.Clamp(Switched ? 1 - elapsed.TotalSeconds / LegDuration.TotalSeconds : elapsed.TotalSeconds / LegDuration.TotalSeconds, 0, 1);

    internal void Advance(TimeSpan delta, Action switchAtBlack)
    {
        if (Complete || delta <= TimeSpan.Zero)
        {
            return;
        }
        elapsed += delta;
        if (!Switched && elapsed >= LegDuration)
        {
            // Present the handoff at black even after a late host update.
            elapsed = TimeSpan.Zero;
            Switched = true;
            switchAtBlack();
        }
    }
}
