using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private const string DragonForceDirectory = "ff7/data/battle/blue/dragonn/";
    private readonly Ff7BattleEffectModel?[] dragonForceModels = new Ff7BattleEffectModel?[4];
    private Ff7BattleEffectModel? dragonForceLight;
    private Vector3[]? dragonForceLightVertices;

    private void DrawDragonForce(ITriangleRenderer renderer, Ff7BattlePrimaryDragonForceDraw draw, CameraView view)
    {
        if (draw.Scale == 0 || draw.Weight == 0)
        {
            return;
        }
        Matrix4x4 transform = draw.Basis.Matrix;
        if (draw.Part == Ff7BattleDragonForcePart.Light)
        {
            dragonForceLight ??= Ff7BattleEffectModel.Read(MagicArchive(), DragonForceDirectory, "light.rsd", vertexScale: 75);
            dragonForceLightVertices ??= new Vector3[dragonForceLight.Mesh.Vertices.Count];
            Vector3 center = OffsetTowardCamera(view.Transform(draw.Center.Position), draw.Scale >> 2);
            for (int i = 0; i < dragonForceLightVertices.Length; i++)
            {
                Vector3 local = Vector3.TransformNormal(dragonForceLight.Mesh.Vertices[i], transform);
                dragonForceLightVertices[i] = center + new Vector3(local.X, -local.Y, local.Z);
            }
            DrawModel(renderer, dragonForceLight.Mesh, dragonForceLight.Textures, Matrix4x4.Identity, view, BeginEffectMaterial(), colorBlend: new(0, 0, 0, draw.Weight), cameraPositions: dragonForceLightVertices, effectBlendMode: 1);
            return;
        }

        Ff7BattleEffectModel model = dragonForceModels[draw.Index] ??= Ff7BattleEffectModel.Read(MagicArchive(), DragonForceDirectory, $"dragon_{draw.Index + 1}.rsd", vertexScale: 25);
        transform.Translation = draw.Center.Position;
        DrawModel(renderer, model.Mesh, model.Textures, transform, view, BeginEffectMaterial(), colorBlend: new(0, 0, 0, draw.Weight), effectBlendMode: 1);
    }
}
