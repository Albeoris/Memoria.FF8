using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private const string BigGuardFolder = "ff7/data/battle/blue/mytyg";
    private Ff7BattleEffectModel? bigGuardShield;
    private Ff7BattleEffectModel? bigGuardLight;

    private void DrawBigGuardMesh(ITriangleRenderer renderer, Ff7BattlePrimaryBigGuardMeshDraw draw, CameraView view)
    {
        Ff7BattleEffectModel model = draw.Shield
            ? bigGuardShield ??= Ff7BattleEffectModel.Read(MagicArchive(), BigGuardFolder, "mytyg_1.rsd", vertexScale: 75)
            : bigGuardLight ??= Ff7BattleEffectModel.Read(MagicArchive(), BigGuardFolder, "light_1.rsd", vertexScale: 100);
        Matrix4x4 transform = Matrix4x4.CreateScale(draw.Scale / 4096f) * BattleRigidPose.Rotation(draw.Rotation) * Matrix4x4.CreateTranslation(draw.Position.Position);
        DrawModel(renderer, model.Mesh, model.Textures, transform, view, BeginEffectMaterial(), colorBlend: new(0, 0, 0, draw.Weight), effectBlendMode: 1);
    }

    private void DrawBigGuardSpark(ITriangleRenderer renderer, Ff7BattlePrimaryBigGuardSparkDraw draw, CameraView view)
    {
        Vector3 anchor = SpriteAnchor(draw.X, draw.Y, draw.Z, draw.Scale >> 4, view);
        SharedParticleStrip(0x7B07, 0x40).Draw(renderer, draw.Frame, anchor, view.Width, view.Height, view.Focal, draw.Scale / 4096f);
    }
}
