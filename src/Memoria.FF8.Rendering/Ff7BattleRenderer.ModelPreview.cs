using System.Numerics;
using Memoria.FF7.Formats;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    public (Vector3 Minimum, Vector3 Maximum) MeasureModelPreview(Ff7BattleActorVisual actor, BattleCameraBasis camera)
    {
        Vector3 minimum = new(float.PositiveInfinity);
        Vector3 maximum = new(float.NegativeInfinity);
        VisitActorGeometry(actor, (model, _, transform) =>
        {
            foreach (Vector3 vertex in model.Vertices)
            {
                Vector3 point = camera.Transform(Vector3.Transform(vertex, transform));
                minimum = Vector3.Min(minimum, point);
                maximum = Vector3.Max(maximum, point);
            }
        });
        return (minimum, maximum);
    }

    public void RenderModelPreview(ITriangleRenderer renderer, int width, int height, Ff7BattleActorVisual actor, SceneCameraPlacement camera, Vector4 clearColor)
    {
        CameraView view = CameraView.Create(camera, width, height);
        ModelPreviewPass pass = new(renderer);
        pass.Begin(width, height, clearColor, 0);
        try
        {
            DrawActor(pass, actor, view, captureBounds: false);
        }
        finally
        {
            pass.End();
        }
    }

    // Keep the opaque background when the menu composites the resolved preview in its SpriteBatch.
    private sealed class ModelPreviewPass(ITriangleRenderer renderer) : ITriangleRenderer
    {
        public void Begin(int width, int height, Vector4 clearColor, float clearDepth)
        {
            renderer.Begin(width, height, clearColor, clearDepth);
        }

        public void Draw(in TriangleVertex a, in TriangleVertex b, in TriangleVertex c, in TriangleMaterial material)
        {
            renderer.Draw(a, b, c, material with { PreserveTargetAlpha = true });
        }

        public void End()
        {
            renderer.End();
        }
    }
}
