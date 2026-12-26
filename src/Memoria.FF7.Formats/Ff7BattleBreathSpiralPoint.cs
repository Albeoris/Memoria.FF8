using System.Collections.Immutable;

namespace Memoria.FF7.Formats;

public readonly record struct Ff7BattleBreathSpiralPoint(short Radius, short Angle, short Age)
{
    internal Ff7BattleParticlePoint Position(Ff7BattleBraverPoint origin, Ff7BattleBraverPoint step, Ff7BattleSearchScopeBasis yaw, int width)
    {
        int distance = Radius * Age;
        int x = unchecked(Ff7BattleSearchScopeEffect.Sine(Angle + 1024) * distance / 20 * width) >> 20;
        int y = unchecked(Ff7BattleSearchScopeEffect.Sine(Angle) * distance / 20 * width) >> 20;
        return new((short)(origin.X + step.X * Age + x * yaw.Right.X / 4096), (short)(origin.Y + y), (short)(origin.Z + step.Z * Age + x * yaw.Right.Z / 4096));
    }

    internal static ImmutableArray<Ff7BattleBreathSpiralPoint> Advance(ImmutableArray<Ff7BattleBreathSpiralPoint> points, int spawn, int radius, Func<int> nextCrt)
    {
        int first = 0;
        while (first < points.Length && points[first].Age == 24)
        {
            first++;
        }
        ImmutableArray<Ff7BattleBreathSpiralPoint>.Builder next = ImmutableArray.CreateBuilder<Ff7BattleBreathSpiralPoint>(points.Length - first + spawn);
        for (int i = first; i < points.Length; i++)
        {
            Ff7BattleBreathSpiralPoint point = points[i];
            next.Add(new(point.Radius, (short)(point.Angle - 128), (short)(point.Age + 1)));
        }
        for (int i = 0; i < spawn; i++)
        {
            next.Add(new((short)(nextCrt() % radius), (short)((nextCrt() & 4095) - 128), 1));
        }
        return next.MoveToImmutable();
    }
}
