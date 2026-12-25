using System.Numerics;
using Memoria.FF7.Resources;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private Vector3[]? cameraEffectPositions;

    private void DrawCameraEffectModel(ITriangleRenderer renderer, CameraView view, Ff7BattleEffectModel model, Matrix4x4 transform, Vector3 position, byte weight, int? blend, bool cull = true)
    {
        int count = model.Mesh.Vertices.Count;
        if (cameraEffectPositions is null || cameraEffectPositions.Length < count)
        {
            cameraEffectPositions = new Vector3[count];
        }
        for (int i = 0; i < count; i++)
        {
            Vector3 local = Vector3.TransformNormal(model.Mesh.Vertices[i], transform);
            cameraEffectPositions[i] = position + new Vector3(local.X, -local.Y, local.Z);
        }
        DrawModel(renderer, model.Mesh, model.Textures, Matrix4x4.Identity, view, BeginEffectMaterial(cull: cull), colorBlend: new(0, 0, 0, weight), cameraPositions: cameraEffectPositions.AsMemory(0, count), effectBlendMode: blend);
    }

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
