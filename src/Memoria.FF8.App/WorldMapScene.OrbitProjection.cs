using Memoria.FF8.Assets;
using Memoria.FF8.Rendering;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal sealed partial class WorldMapScene
{
    private WorldOrbitProjection? orbitProjection;

    // The logical screen crop belongs to the original view. Retain its sector
    // window and only submit existing poses for clipping by the sampled view.
    internal static bool SubmitWorldModel(WorldState state, NativeWorldPathProjectionCertificate context, NativeWorldPathNodeProjection node, bool hasPose = true)
    {
        return node.Visible || hasPose && state.OrbitCamera is { Active: true } && context.IsNear(node.Source);
    }

    private WorldRenderFrame ApplyOrbitProjection(WorldState state, WorldRenderFrame frame)
    {
        if (state.OrbitCamera is not { Active: true } orbit || !frame.Camera.NativeFoot)
        {
            return frame;
        }
        orbitProjection ??= new WorldOrbitProjection(id => assets.GetSegment(id, replacements));
        return frame with { Camera = orbitProjection.Apply(frame.Camera, frame.Position, state.CameraYaw, orbit) };
    }
}
