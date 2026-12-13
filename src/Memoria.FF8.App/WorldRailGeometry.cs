using System.Collections.Immutable;
using Memoria.FF8.Assets;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal static class WorldRailGeometry
{
    public static uint DistanceSquared(ImmutableArray<NativeWorldPathNodePresentation> presentation, NativeWorldPathWords player, NativeWorldPathProjectionCertificate context)
    {
        uint minimum = uint.MaxValue;
        foreach (NativeWorldPathNodePresentation pose in presentation)
        {
            NativeWorldPathNodeProjection projection = pose.Projection ?? throw new InvalidDataException("Native54E650 requires its executed node WORD16/18/20 and proximity byte48.");
            if (!context.IsNear(projection.Source))
            {
                continue;
            }
            short dx = unchecked((short)(player.X - projection.Words.X));
            short dy = unchecked((short)(player.Y - projection.Words.Y));
            short dz = unchecked((short)(player.Z - projection.Words.Z));
            minimum = Math.Min(minimum, unchecked((uint)(dx * dx + dy * dy + dz * dz)));
        }
        return minimum;
    }
}
