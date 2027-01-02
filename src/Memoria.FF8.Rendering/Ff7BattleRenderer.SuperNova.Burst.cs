using System.Numerics;
using Memoria.FF7.Formats;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private void DrawSuperNovaBurst(ITriangleRenderer renderer, Ff7BattlePrimarySuperNovaBurstDraw draw, CameraView view)
    {
        float shift = 30f / view.NativeFocal;
        float angle = draw.Angle * (MathF.Tau / 4096);
        if (draw.Resource == 36)
        {
            Matrix4x4 transform = Matrix4x4.CreateScale(3, 3, 32512f / 4096) * Matrix4x4.CreateRotationZ(angle);
            transform.M32 -= transform.M33 * shift;
            Vector3 center = new(0, 4000 * shift, 4000);
            DrawCameraEffectModel(renderer, view, SuperNovaModel(36), transform, center, (byte)Math.Min(255, draw.Brightness * 2), 1);
            return;
        }
        if (draw.Resource is 34 or 35)
        {
            (float sine, float cosine) = MathF.SinCos(angle);
            Ff7BattleBillboardRenderer.Axes axes = new(new(cosine, -sine, 0), new(-sine, -cosine, 0));
            Vector3 center = new(0, 6000 * shift, 6000);
            SuperNovaSprite(draw.Resource).Draw(renderer, 0, center, view.Width, view.Height, view.Focal, draw.Resource == 34 ? 1 : 1.5f, brightness: Math.Min(255, draw.Brightness * 2) / 255f, axes: axes);
            return;
        }
        if (draw.Resource != -1)
        {
            throw new InvalidDataException("Unknown FFVII Super Nova burst layer.");
        }
        float pixel = view.Focal / view.NativeFocal;
        Vector4 color = new(new Vector3(draw.Brightness / 255f), 1);
        TriangleMaterial material = new(null, TriangleBlend.Replace, TriangleDepthComparison.GreaterEqual, true);
        foreach (var star in draw.Stars)
        {
            Vector3 point = new(star.X, -star.Y + star.Z * shift, star.Z);
            CameraSpaceScreenVertex projected = CameraSpaceTriangleSubmission.Project(new(point, Vector2.Zero), view.Width, view.Height, view.Focal);
            TriangleVertex a = new(projected.Position, projected.ReciprocalZ, projected.ReciprocalZ, Vector2.Zero, color);
            TriangleVertex b = a with { Position = a.Position + new Vector2(pixel, 0) };
            TriangleVertex c = a with { Position = a.Position + new Vector2(0, pixel) };
            TriangleVertex d = a with { Position = a.Position + new Vector2(pixel, pixel) };
            renderer.Draw(a, b, c, material);
            renderer.Draw(b, d, c, material);
        }
    }
}
