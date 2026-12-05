using System.Numerics;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    /// <summary>Places host surfaces in the native scene's main spatial ordering range during a camera lease.</summary>
    internal sealed class NativeSceneDepthPass(ITriangleRenderer target, NativeBattlePrimitiveDepthState state, float originToHostScale, ushort focalLength) : ITriangleRenderer
    {
        public void Begin(int width, int height, Vector4 clearColor, float clearDepth = 1)
        {
        }

        public void End()
        {
        }

        public void Draw(in TriangleVertex a, in TriangleVertex b, in TriangleVertex c, in TriangleMaterial material)
        {
            int first = CameraDepth(a.Depth);
            int second = CameraDepth(b.Depth);
            int third = CameraDepth(c.Depth);
            int minimum = Math.Min(first, Math.Min(second, third));
            // The camera's native stage/model admission rejects polygons with any near-clipped corner.
            if (NativeBattleGeometryProjection.IsNearClipped(minimum, focalLength))
            {
                return;
            }
            int bucket = NativeBattleGeometryPackets.MainSceneTableBase + (minimum >> NativeBattleGeometryPackets.MainSceneDepthShift);
            Span<int> depths = stackalloc int[4] { first, second, third, third };
            Span<NativeBattlePrimitiveDepthVertex> projected = stackalloc NativeBattlePrimitiveDepthVertex[4];
            state.Project461220(bucket, true, 0, depths, projected);
            // Both the native packet pass and the host scene use FFVII's greater-is-nearer depth test.
            target.Draw(a with { Depth = 1 - projected[0].Depth }, b with { Depth = 1 - projected[1].Depth }, c with { Depth = 1 - projected[2].Depth }, material);
        }

        private int CameraDepth(float reciprocal)
        {
            return NativePrecision53.RoundInteger(Math.Clamp(1 / (reciprocal * originToHostScale), 1, ushort.MaxValue));
        }
    }
}
