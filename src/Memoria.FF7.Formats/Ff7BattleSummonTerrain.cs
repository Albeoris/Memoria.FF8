using System.Collections.Immutable;
using System.Numerics;

namespace Memoria.FF7.Formats;

public sealed record Ff7BattleTerrainStep(int Frame, int Duration, ImmutableArray<Vector3> Origin, ImmutableArray<Vector3> Increment);

public sealed record Ff7BattleSummonTerrain(ImmutableArray<Ff7BattleTerrainStep> Steps, bool InterpolateEndpoints = false)
{
    public Vector3 Position(int index, int frame)
    {
        for (int i = Steps.Length - 1; i >= 0; i--)
        {
            Ff7BattleTerrainStep step = Steps[i];
            if (frame >= step.Frame)
            {
                Vector3 point = step.Origin[index] + step.Increment[index] * Math.Min(step.Duration, frame - step.Frame);
                return InterpolateEndpoints ? new(MathF.Floor(point.X), MathF.Floor(point.Y), MathF.Floor(point.Z)) : point;
            }
        }
        throw new InvalidDataException("FFVII terrain frame precedes the first keyframe.");
    }
}
