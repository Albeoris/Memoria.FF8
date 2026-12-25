using System.Numerics;
using Memoria.FF7.Resources;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private void DrawBillboardLight(ITriangleRenderer renderer, CameraView view, Ff7BattleEffectModel model, ref Vector3[]? positions, Vector3 anchor, float scale, byte weight)
    {
        positions ??= new Vector3[model.Mesh.Vertices.Count];
        for (int i = 0; i < positions.Length; i++)
        {
            Vector3 local = model.Mesh.Vertices[i];
            positions[i] = anchor + new Vector3(local.X, -local.Y, local.Z) * scale;
        }
        DrawModel(renderer, model.Mesh, model.Textures, Matrix4x4.Identity, view, BeginEffectMaterial(), colorBlend: new(0, 0, 0, weight), cameraPositions: positions, effectBlendMode: 1);
    }
}
