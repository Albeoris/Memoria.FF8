using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private const string DragonDiveDirectory = "ff7/data/battle/limit3/d_dive/";
    private AnimatedEffectMesh? dragonDiveModel;
    private Ff7BattleBillboardRenderer? dragonDiveSpark;

    private void DrawDragonDive(ITriangleRenderer renderer, Ff7BattlePrimaryDragonDiveSparkDraw draw, CameraView view)
    {
        dragonDiveSpark ??= LoadSharedHitmarkBillboard(DragonDiveDirectory + "jo_a.s", 8);
        Ff7BattleParticlePoint p = draw.Position;
        dragonDiveSpark.Draw(renderer, draw.Frame, view.Transform(new(p.X, p.Y, p.Z)), view.Width, view.Height, view.Focal, 4);
    }

    private void DrawDragonDive(ITriangleRenderer renderer, Ff7BattlePrimaryDragonDiveModelDraw draw, CameraView view)
    {
        if (dragonDiveModel is null)
        {
            Ff7BattleEffectModel model = Ff7BattleEffectModel.Read(MagicArchive(), DragonDiveDirectory, "explo_1.rsd", vertexScale: 400);
            dragonDiveModel = new(model, Ff7PcExecutableData.LoadBattleDragonDiveAnimation(EffectInstallation(), model.Mesh));
        }
        Vector3 position = new(draw.Position.X, draw.Position.Y, draw.Position.Z);
        Matrix4x4 transform = Matrix4x4.CreateScale(draw.Width / 4096f, draw.Height / 4096f, draw.Width / 4096f) * Matrix4x4.CreateTranslation(position);
        DrawCidAnimatedMesh(renderer, dragonDiveModel, draw.Phase / 5f, transform, view);
    }

    private void DrawCidAnimatedMesh(ITriangleRenderer renderer, AnimatedEffectMesh mesh, float amount, Matrix4x4 transform, CameraView view, int? blend = null)
    {
        Ff7BattleVertexAnimation animation = mesh.Animation;
        for (int i = 0; i < mesh.CameraPositions.Length; i++)
        {
            int index = animation.Indices[i];
            Vector3 start = animation.Positions[index];
            Vector3 point = start + (animation.Positions[index + animation.FrameStride] - start) * amount;
            mesh.CameraPositions[i] = view.Transform(Vector3.Transform(point, transform));
        }
        DrawModel(renderer, mesh.Model.Mesh, mesh.Model.Textures, transform, view, BeginEffectMaterial(), cameraPositions: mesh.CameraPositions, effectBlendMode: blend);
    }
}
