using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private Ff7BattleEffectModel? barrierPanel;
    private Ff7BattleEffectModel? barrierFill;
    private Ff7BattleEffectModel? magicBarrier;
    private Ff7BattleEffectModel? reflect;
    private Ff7BattleEffectModel? wall;

    private void DrawProtection(ITriangleRenderer renderer, Ff7BattlePrimaryProtectionDraw draw, CameraView view)
    {
        const string directory = "ff7/data/battle/magic/";
        Ff7BattleEffectModel model = draw.Anchor.Family switch
        {
            Ff7BattlePrimaryFamily.Barrier when (draw.Start & 1) == 0 => barrierPanel ??= Ff7BattleEffectModel.Read(MagicArchive(), directory + "baria", "bari_a1.rsd", vertexScale: 50),
            Ff7BattlePrimaryFamily.Barrier => barrierFill ??= Ff7BattleEffectModel.Read(MagicArchive(), directory + "baria", "bari_a2.rsd", vertexScale: 50),
            Ff7BattlePrimaryFamily.MBarrier => magicBarrier ??= Ff7BattleEffectModel.Read(MagicArchive(), directory + "mbaria", "bari_m.rsd", vertexScale: 25),
            Ff7BattlePrimaryFamily.Reflect => reflect ??= Ff7BattleEffectModel.Read(MagicArchive(), directory + "rifrek", "rifrek.rsd", vertexScale: 25),
            Ff7BattlePrimaryFamily.Wall => wall ??= Ff7BattleEffectModel.Read(MagicArchive(), directory + "wall", "woll.rsd", vertexScale: 25),
            _ => throw new InvalidDataException("Unknown FFVII protection model.")
        };
        Vector3 position = draw.Anchor.Position.Position;
        if (draw.DepthScale != 0)
        {
            Ff7BattleBraverPoint forward = draw.Anchor.Basis.Forward;
            int Offset(short component) => component * draw.DepthScale / 4096 * -500 / 4096;
            position += new Vector3(Offset(forward.X), Offset(forward.Y), Offset(forward.Z));
        }
        float scale = draw.Scale / 4096f;
        Matrix4x4 size = Matrix4x4.CreateScale((draw.Reflection & 1) == 0 ? scale : -scale, (draw.Reflection & 2) == 0 ? scale : -scale, scale);
        Matrix4x4 transform = size * draw.Anchor.Basis.Matrix * Matrix4x4.CreateTranslation(position);
        DrawModel(renderer, model.Mesh, model.Textures, transform, view, BeginEffectMaterial(), colorBlend: new(0, 0, 0, draw.Weight), effectBlendMode: draw.Anchor.Family == Ff7BattlePrimaryFamily.Barrier && draw.Start + draw.Age < 17 ? 4 : 1);
    }
}
