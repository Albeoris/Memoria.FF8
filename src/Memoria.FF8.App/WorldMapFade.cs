using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal sealed class WorldMapFade
{
    private static readonly TimeSpan HalfDuration = TimeSpan.FromMilliseconds(250);
    private SceneKind? destination;
    private TimeSpan elapsed;

    public bool HoldOutgoingFrame => destination.HasValue && elapsed < HalfDuration;
    public float BlackOpacity => destination.HasValue ? 1f - Math.Abs(1f - (float)(elapsed / HalfDuration)) : 0f;

    public void Observe(SceneKind? presented, SceneKind current)
    {
        if (destination == current)
        {
            return;
        }

        elapsed = TimeSpan.Zero;
        destination = (presented, current) switch
        {
            (SceneKind.Field, SceneKind.WorldMap) or (SceneKind.WorldMap, SceneKind.Field) => current,
            _ => null
        };
    }

    public void Advance(TimeSpan delta, SceneKind? presented)
    {
        if (destination is null)
        {
            return;
        }

        elapsed += delta;
        if (presented != destination && elapsed > HalfDuration)
        {
            elapsed = HalfDuration;
        }
        if (elapsed >= HalfDuration + HalfDuration)
        {
            destination = null;
        }
    }

    public void Reset()
    {
        destination = null;
    }
}
