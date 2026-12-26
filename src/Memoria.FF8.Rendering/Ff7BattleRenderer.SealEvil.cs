using System.Numerics;
using Memoria.FF7.Formats;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private Ff7BattleBillboardRenderer? sealEvilMotes;
    private Ff7BattleBillboardRenderer? sealEvilRays;

    private void DrawSealEvil(ITriangleRenderer renderer, Ff7BattlePrimarySealEvilDraw draw, CameraView view)
    {
        if (draw.Weight == 0)
        {
            return;
        }

        bool ray = draw.Resource == 0;
        Ff7BattleBillboardRenderer sprite = ray
            ? sealEvilRays ??= LoadBillboard("koukasen.s", ["jaki.tex"], 4, _ => 0, TriangleBlend.Add)
            : sealEvilMotes ??= LoadBillboard("ryuushi.s", ["jaki.tex"], 3, _ => 0, TriangleBlend.Add);
        int half = draw.Wave.Length / 2;
        for (int i = 0; i < half; i++)
        {
            Ff7BattleSealEvilParticle particle = draw.Wave[ray ? i + half : i];
            Ff7BattleParticlePoint point = particle.Position(draw.Distance);
            Vector3 position = view.Transform(new(point.X, point.Y, point.Z));
            Ff7BattleBillboardRenderer.Axes? axes = null;
            if (ray)
            {
                Vector3 step = new(particle.Step.X, particle.Step.Y, particle.Step.Z);
                Vector3 down = new(Vector3.Dot(step, view.Right), Vector3.Dot(step, view.Up), Vector3.Dot(step, view.Forward));
                Vector3 right = new(-down.Y, down.X, 0);
                axes = new(right == Vector3.Zero ? default : Vector3.Normalize(right), Vector3.Normalize(down));
            }
            sprite.Draw(renderer, ray ? 0 : particle.Frame, position, view.Width, view.Height, view.Focal, particle.Scale / 4096f, brightness: draw.Weight / 255f, axes: axes);
        }
    }
}
