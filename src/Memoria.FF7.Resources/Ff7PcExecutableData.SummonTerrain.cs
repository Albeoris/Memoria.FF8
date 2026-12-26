using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Numerics;
using Memoria.FF7.Formats;

namespace Memoria.FF7.Resources;

public sealed partial class Ff7PcExecutableData
{
    private static Ff7BattleSummonTerrain ReadSummonTerrain(Ff7PcExecutableImage image, ImmutableArray<Vector3> origin, uint pointers, ReadOnlySpan<short> times, bool interpolateEndpoints = false)
    {
        ReadOnlySpan<byte> table = image.ReadVirtual(pointers, times.Length / 2 * 4);
        var steps = ImmutableArray.CreateBuilder<Ff7BattleTerrainStep>();
        int frame = 0;
        for (int i = 0; i < times.Length; i += 2)
        {
            int duration = times[i];
            if (duration < 0 || times[i + 1] < 0)
            {
                throw new InvalidDataException("Invalid FFVII terrain duration.");
            }
            if (duration > 0)
            {
                uint pointer = BinaryPrimitives.ReadUInt32LittleEndian(table[(i * 2)..]);
                var target = ReadEffectPositions(image.ReadVirtual(pointer, origin.Length * 8));
                var increments = ImmutableArray.CreateBuilder<Vector3>(origin.Length);
                var next = interpolateEndpoints ? null : ImmutableArray.CreateBuilder<Vector3>(origin.Length);
                for (int index = 0; index < target.Length; index++)
                {
                    Vector3 delta = (target[index] - origin[index]) / duration;
                    Vector3 increment = interpolateEndpoints ? delta : new((int)delta.X, (int)delta.Y, (int)delta.Z);
                    increments.Add(increment);
                    // The native integer increments can leave a residual for the next keyframe.
                    next?.Add(origin[index] + increment * duration);
                }
                steps.Add(new(frame, duration, origin, increments.MoveToImmutable()));
                origin = next?.MoveToImmutable() ?? target;
            }
            frame += duration + times[i + 1];
        }
        return new(steps.DrainToImmutable(), interpolateEndpoints);
    }
}
