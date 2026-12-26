using System.Numerics;
using Memoria.FF7.Resources;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private Vector3[]? cameraEffectPositions;

    // DrawModel consumes these positions synchronously. A slice is valid until the next effect draw.
    private Memory<Vector3> EffectVertexBuffer(int count)
    {
        if (cameraEffectPositions is null || cameraEffectPositions.Length < count)
        {
            cameraEffectPositions = new Vector3[count];
        }
        return cameraEffectPositions.AsMemory(0, count);
    }

    private void DrawCameraEffectModel(ITriangleRenderer renderer, CameraView view, Ff7BattleEffectModel model, Matrix4x4 transform, Vector3 position, byte weight, int? blend, bool cull = true)
    {
        Memory<Vector3> positions = EffectVertexBuffer(model.Mesh.Vertices.Count);
        for (int i = 0; i < positions.Length; i++)
        {
            Vector3 local = Vector3.TransformNormal(model.Mesh.Vertices[i], transform);
            positions.Span[i] = position + new Vector3(local.X, -local.Y, local.Z);
        }
        DrawModel(renderer, model.Mesh, model.Textures, Matrix4x4.Identity, view, BeginEffectMaterial(cull: cull), colorBlend: new(0, 0, 0, weight), cameraPositions: positions, effectBlendMode: blend);
    }

    private void DrawBillboardLight(ITriangleRenderer renderer, CameraView view, Ff7BattleEffectModel model, Vector3 anchor, float scale, byte weight)
    {
        DrawCameraEffectModel(renderer, view, model, Matrix4x4.CreateScale(scale), anchor, weight, 1);
    }
}
