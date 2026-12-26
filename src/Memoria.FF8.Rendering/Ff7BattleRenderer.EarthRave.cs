using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private const string EarthRaveDirectory = "ff7/data/battle/limit3/e_r/";
    private Ff7BattleBillboardRenderer? earthRaveShards;
    private Ff7BattleBillboardRenderer? earthRaveMagma;
    private Ff7BattleEffectModel?[]? earthRaveModels;

    private void DrawEarthRave(ITriangleRenderer renderer, Ff7BattlePrimaryEarthRaveDraw draw, CameraView view)
    {
        if (draw.Resource == 0)
        {
            earthRaveShards ??= LoadBillboard(EarthRaveDirectory + "kemu1.s", [EarthRaveDirectory + "kemu1.tex"], 16, _ => 0, TriangleBlend.AlphaAdd, nativePageOrigin: true);
            Ff7BattleSearchScopeBasis basis = draw.Basis!;
            Ff7BattleBillboardRenderer.Axes axes = new(view.TransformDirection(basis.Right.Position / 4096), view.TransformDirection(basis.Up.Position / 4096));
            Vector3 position = view.Transform(new(draw.Position.X, draw.Position.Y, draw.Position.Z));
            earthRaveShards.Draw(renderer, draw.Frame, position, view.Width, view.Height, view.Focal, 1, opacity: 128f / 255, axes: axes);
            return;
        }
        if (draw.Resource == 1)
        {
            earthRaveMagma ??= LoadBillboard("maguma.s", ["magma.tex"], 1, _ => 0, TriangleBlend.AlphaAdd, nativePageOrigin: true);
            foreach (Ff7BattleEarthRaveParticle particle in draw.Particles)
            {
                Ff7BattleParticlePoint p = particle.Position;
                Vector3 anchor = SpriteAnchor(p.X, p.Y, p.Z, particle.Scale >> 3, view);
                earthRaveMagma.Draw(renderer, 0, anchor, view.Width, view.Height, view.Focal, particle.Scale / 4096f, brightness: (128 - 8 * particle.Frame) / 128f, opacity: 128f / 255);
            }
            return;
        }

        earthRaveModels ??= new Ff7BattleEffectModel?[5];
        int index = draw.Resource == 10 ? 4 : (draw.Resource - 2) % 4;
        Ff7BattleEffectModel model = earthRaveModels[index] ??= Ff7BattleEffectModel.Read(MagicArchive(), EarthRaveDirectory, index == 4 ? "yougan1.rsd" : $"isi{index + 1}.rsd", 100);
        Matrix4x4 transform = Matrix4x4.CreateScale(draw.Scale / 4096f) * BattleRigidPose.Rotation(draw.Rotation);
        transform.Translation = new(draw.Position.X, draw.Position.Y, draw.Position.Z);
        DrawModel(renderer, model.Mesh, model.Textures, transform, view, BeginEffectMaterial(), colorBlend: new(0, 0, 0, draw.Weight), effectBlendMode: draw.Resource < 6 ? 4 : 1);
    }
}
