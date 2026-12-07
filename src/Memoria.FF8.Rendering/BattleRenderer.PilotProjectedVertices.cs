using System.Numerics;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Rendering;

public sealed partial class BattleRenderer
{
    private sealed class NativeBattlePilotProjectedVertices
    {
        private const int MaximumVertices = 65536;
        private Vector3[] projected = [];
        private (int Offset, int Length)[] ranges = [];
        private int usedSurfaces;
        private int used;

        internal ReadOnlyMemory<Vector3> Prepare(NativeBattlePilotInterval interval, int surface, float alpha, in NativeBattlePilotProjector projector)
        {
            int index = surface - 1;
            if (index >= ranges.Length)
            {
                Array.Resize(ref ranges, GrowPilotStorage(ranges.Length, surface, NativeBattlePilotInterval.MaximumCachedPolygons));
            }
            ref (int Offset, int Length) range = ref ranges[index];
            if (range.Length == 0)
            {
                range = Project(interval.ReadSurface(surface), alpha, projector);
                usedSurfaces = Math.Max(usedSurfaces, surface);
            }
            return range.Length > 0 ? projected.AsMemory(range.Offset, range.Length) : default;
        }

        private (int Offset, int Length) Project((NativeBattlePilotPoseSurface Earlier, NativeBattlePilotPoseSurface Later) pair, float alpha, in NativeBattlePilotProjector projector)
        {
            ReadOnlySpan<Vector3> from = pair.Earlier.VertexPositions;
            if (from.Length == 0 || from.Length > MaximumVertices - used)
            {
                return (0, -1);
            }
            int offset = used;
            used += from.Length;
            if (used > projected.Length)
            {
                Array.Resize(ref projected, GrowPilotStorage(projected.Length, used, MaximumVertices));
            }
            ReadOnlySpan<Vector3> to = pair.Later.VertexPositions;
            for (int vertex = 0; vertex < from.Length; vertex++)
            {
                projected[offset + vertex] = projector.Project(Vector3.Lerp(from[vertex], to[vertex], alpha));
            }
            return (offset, from.Length);
        }

        internal void Clear()
        {
            Array.Clear(ranges, 0, usedSurfaces);
            usedSurfaces = 0;
            used = 0;
        }
    }
}
