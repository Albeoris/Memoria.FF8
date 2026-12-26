using System.Numerics;
using Memoria.FF9.Runtime;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff9BattleRenderer
{
    private void PrepareCapture(Ff9Battle battle)
    {
        effects.PrepareCapture(battle, ground.Count == 0 ? null : DrawGround);
    }

    private void DrawGround(ITriangleRenderer renderer, Ff9BattleGroundCapture capture, int frame, float intensity)
    {
        // The floor camera looks down the negative Y axis. The requested
        // rectangle's centre is the principal point in its 256-pixel page.
        const float near = 512;
        float centerX = (capture.X & 63) + (capture.Width >> 1);
        float centerY = (capture.Y & 255) + (capture.Height >> 1);
        Matrix4x4 camera = new(
            1, 0, 0, 0,
            0, 0, 1, 0,
            0, 1, 0, 0,
            -capture.CameraX, capture.CameraY, 10496f + capture.CameraZ, 1);
        Matrix4x4 projection = Matrix4x4.CreateScale(1 / near);
        projection.M31 = (centerX - 128) / (near * near);
        projection.M32 = (128 - centerY) / (near * near);
        View view = new(256, 256, near, camera * projection);
        foreach (Layer layer in ground)
        {
            // The display pass preserves destination alpha. The sampled
            // floor needs coverage from its rendered geometry instead.
            UnityRenderState state = layer.State with { Material = layer.State.Material with { PreserveTargetAlpha = false } };
            DrawMesh(renderer, view, layer.Part, view.Camera, new Vector3(intensity), layer.TextureOffset(frame + openingFrame), state);
        }
    }
}
