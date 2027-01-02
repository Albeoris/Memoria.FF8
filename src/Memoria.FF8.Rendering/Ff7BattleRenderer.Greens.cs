using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private Ff7BattleEffectModel?[]? greensModels;

    private void DrawGreens(ITriangleRenderer renderer, Ff7BattlePrimaryGreensDraw draw, CameraView view)
    {
        ReadOnlySpan<byte> scales = [10, 10, 6, 5, 5, 5, 10, 15];
        if (draw.Variety >= scales.Length)
        {
            throw new InvalidDataException("Unknown FFVII greens model.");
        }
        greensModels ??= new Ff7BattleEffectModel[scales.Length];
        Ff7BattleEffectModel model = greensModels[draw.Variety] ??= Ff7BattleEffectModel.Read(MagicArchive(), "ff7/data/battle/item/veget", $"yasai_{draw.Variety + 1}.rsd", vertexScale: scales[draw.Variety]);
        Matrix4x4 transform = Matrix4x4.CreateTranslation(draw.X, draw.Y, draw.Z);
        DrawModel(renderer, model.Mesh, model.Textures, transform, view, BeginEffectMaterial(), effectBlendMode: draw.Translucent ? 1 : null);
        if (shadow is not null)
        {
            Matrix4x4 shape = Matrix4x4.CreateScale(0.25f) * Matrix4x4.CreateTranslation(draw.X, 0, draw.Z);
            DrawGroundShadow(renderer, shadow, shape, 255, view);
        }
    }
}
