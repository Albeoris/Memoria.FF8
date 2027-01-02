using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private static readonly string[] CardDirectories = ["spade1", "heart1", "club1", "dia1", "joker1", "spade2", "heart2", "club2", "dia2", "joker2"];
    private Ff7BattleEffectModel?[]? cardModels;

    private void DrawCardModel(ITriangleRenderer renderer, Ff7BattlePrimaryCardModelDraw draw, CameraView view)
    {
        if (draw.Weight == 0)
        {
            return;
        }

        int index = draw.Selector - 0x2E;
        cardModels ??= new Ff7BattleEffectModel?[CardDirectories.Length];
        Ff7BattleEffectModel model = cardModels[index] ??= Ff7BattleEffectModel.Read(MagicArchive(), $"ff7/data/battle/special/{CardDirectories[index]}/", "card1.rsd", vertexScale: 25);
        Matrix4x4 transform = draw.Basis.Matrix;
        if (draw.Phase == Ff7BattleCardPhase.Reveal)
        {
            DrawCameraEffectModel(renderer, view, model, transform, new(draw.Position.X, -draw.Position.Y, draw.Position.Z), draw.Weight, null);
            return;
        }
        transform.Translation = draw.Position.Position;
        DrawModel(renderer, model.Mesh, model.Textures, transform, view, BeginEffectMaterial(), opacity: draw.Weight / 255f);
    }
}
