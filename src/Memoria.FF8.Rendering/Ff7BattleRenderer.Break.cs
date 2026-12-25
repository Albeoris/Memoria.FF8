using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private Ff7BattleEffectModel? breakWind;
    private Ff7BattleEffectModel? breakRock;
    private Ff7BattleEffectModel? breakRing;

    private void DrawBreak(ITriangleRenderer renderer, Ff7BattlePrimaryBreakDraw draw, CameraView view)
    {
        if (draw.Weight == 0)
        {
            return;
        }
        const string directory = "ff7/data/battle/magic/break";
        Ff7BattleEffectModel model = draw.Layer switch
        {
            Ff7BattleBreakLayer.Wind => breakWind ??= Ff7BattleEffectModel.Read(MagicArchive(), directory, "wind_1.rsd", vertexScale: 500),
            Ff7BattleBreakLayer.Rock => breakRock ??= Ff7BattleEffectModel.Read(MagicArchive(), directory, "break_1.rsd", vertexScale: 500),
            Ff7BattleBreakLayer.Ring => breakRing ??= Ff7BattleEffectModel.Read(MagicArchive(), directory, "wind_2.rsd", vertexScale: 100),
            _ => throw new InvalidDataException("Unknown FFVII Break layer.")
        };
        Matrix4x4 scale = Matrix4x4.CreateScale(draw.Scale / 4096f, draw.Height / 4096f, draw.Scale / 4096f);
        Matrix4x4 transform = scale * BattleRigidPose.Rotation(new(0, draw.Yaw, 0));
        transform.Translation = draw.Position.Position;
        DrawModel(renderer, model.Mesh, model.Textures, transform, view, BeginEffectMaterial(), colorBlend: new(0, 0, 0, draw.Weight), effectBlendMode: draw.Solid ? 4 : 1);
    }
}
