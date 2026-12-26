using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private Ff7BattleEffectModel? magicHammerModel;
    private Ff7BattleBillboardRenderer? magicHammerSparks;

    private void DrawMagicHammer(ITriangleRenderer renderer, Ff7BattlePrimaryMagicHammerDraw draw, CameraView view)
    {
        if (draw.Basis is Ff7BattleSearchScopeBasis basis)
        {
            magicHammerModel ??= Ff7BattleEffectModel.Read(MagicArchive(), "ff7/data/battle/blue/hanmmer/", "hanmer.rsd", vertexScale: 50);
            Matrix4x4 transform = basis.Matrix * Matrix4x4.CreateTranslation(draw.Position.Position);
            DrawModel(renderer, magicHammerModel.Mesh, magicHammerModel.Textures, transform, view, BeginEffectMaterial(), effectBlendMode: 4);
            return;
        }

        magicHammerSparks ??= LoadHammerSparks(grenadeTexture ?? throw new InvalidOperationException("FFVII Magic Hammer requires the original shared hitmark texture."), TriangleBlend.Add);
        magicHammerSparks.Draw(renderer, draw.Frame, view.Transform(draw.Position.Position), view.Width, view.Height, view.Focal, draw.Scale / 4096f);
    }

    private static Ff7BattleBillboardRenderer LoadHammerSparks(PcTexture texture, TriangleBlend blend)
    {
        IReadOnlyList<BattleBillboardQuad>[] frames = new IReadOnlyList<BattleBillboardQuad>[8];
        for (int i = 0; i < frames.Length; i++)
        {
            frames[i] = [new(0, 0, -16, -16, (short)(i * 32), 0x20, 0x3C, 0x7DC7, 31, 31)];
        }
        return new(frames, [texture], _ => 0, blend);
    }
}
