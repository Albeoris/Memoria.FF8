using System.Numerics;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Rendering;

public sealed partial class BattleRenderer
{
    private sealed class NativeBattlePilotProjectedVertices
    {
        private const int MaximumVertices = 16384;
        private Vector3[] projected = [];
        private readonly Dictionary<(NativeBattlePilotPoseSurface First, NativeBattlePilotPoseSurface Next), int> surfaceOffsets = [];
        private (NativeBattlePilotPoseSurface First, NativeBattlePilotPoseSurface Next) lastSurface;
        private int lastOffset;
        private int used;

        internal ReadOnlyMemory<Vector3> Prepare(NativeBattlePilotPoseSurface first, NativeBattlePilotPoseSurface next, float alpha, in NativeBattlePilotProjector projector)
        {
            ReadOnlySpan<Vector3> from = first.VertexPositions;
            if (from.Length == 0)
            {
                return default;
            }
            if (lastSurface.First.Equals(first) && lastSurface.Next.Equals(next))
            {
                return projected.AsMemory(lastOffset, from.Length);
            }
            var key = (first, next);
            if (!surfaceOffsets.TryGetValue(key, out int offset))
            {
                if (from.Length > MaximumVertices - used)
                {
                    return default;
                }
                offset = used;
                used += from.Length;
                if (used > projected.Length)
                {
                    Array.Resize(ref projected, GrowPilotStorage(projected.Length, used, MaximumVertices));
                }
                ReadOnlySpan<Vector3> to = next.VertexPositions;
                for (int vertex = 0; vertex < from.Length; vertex++)
                {
                    projected[offset + vertex] = projector.Project(Vector3.Lerp(from[vertex], to[vertex], alpha));
                }
                surfaceOffsets.Add(key, offset);
            }
            lastSurface = key;
            lastOffset = offset;
            return projected.AsMemory(offset, from.Length);
        }

        internal void Clear()
        {
            surfaceOffsets.Clear();
            lastSurface = default;
            lastOffset = 0;
            used = 0;
        }
    }
}
