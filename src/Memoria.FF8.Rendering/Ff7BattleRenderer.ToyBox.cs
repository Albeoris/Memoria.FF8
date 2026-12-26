using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private const string ToyBoxDirectory = "ff7/data/battle/limit2/toybox/";
    private Ff7BattleEffectModel?[]? toyBoxModels;
    private Ff7BattleBillboardRenderer? toyBoxSparks;
    private Ff7BattleBillboardRenderer? toyBoxHammerSparks;

    private void DrawToyBox(ITriangleRenderer renderer, Ff7BattlePrimaryToyBoxDraw draw, CameraView view)
    {
        if (draw.Resource is >= 1 and <= 4)
        {
            toyBoxModels ??= new Ff7BattleEffectModel?[4];
            Ff7BattleEffectModel model = toyBoxModels[draw.Resource - 1] ??= LoadToyBoxModel(draw.Resource);
            Matrix4x4 transform = draw.Basis!.Matrix;
            transform.Translation = draw.Position!.Position;
            DrawModel(renderer, model.Mesh, model.Textures, transform, view, BeginEffectMaterial(), effectBlendMode: 4);
            return;
        }
        Ff7BattleBillboardRenderer sprite = draw.Resource == 0
            ? toyBoxSparks ??= LoadBillboard(ToyBoxDirectory + "hatena1.s", [ToyBoxDirectory + "hatena_1.tex"], 12, _ => 0, TriangleBlend.AlphaAdd)
            : toyBoxHammerSparks ??= LoadHammerSparks(ReadMagicTexture(MagicArchive(), ToyBoxDirectory + "hatena_1.tex"), TriangleBlend.AlphaAdd);
        foreach (Ff7BattleFangSprite spark in draw.Sprites!)
        {
            Ff7BattleParticlePoint p = spark.Point;
            sprite.Draw(renderer, draw.Frame, view.Transform(new(p.X, p.Y, p.Z)), view.Width, view.Height, view.Focal, draw.Scale / 4096f, opacity: 128f / 255);
        }
    }

    private Ff7BattleEffectModel LoadToyBoxModel(int resource)
    {
        (string descriptor, int scale) = resource switch
        {
            1 => ("hanmer.rsd", 50),
            2 => ("hatena_2.rsd", 75),
            3 => ("debuc.rsd", 25),
            4 => ("hellh.rsd", 25),
            _ => throw new ArgumentOutOfRangeException(nameof(resource))
        };
        return Ff7BattleEffectModel.Read(MagicArchive(), ToyBoxDirectory, descriptor, scale);
    }
}
