using System.Collections.Immutable;
using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private ImmutableArray<Vector3> superNovaSun;
    private Vector3[]? superNovaSunPositions;

    private void DrawSuperNovaSun(ITriangleRenderer renderer, Ff7BattlePrimarySuperNovaSunDraw draw, CameraView view)
    {
        if (draw.Scale == 0 || draw.Weight == 0)
        {
            return;
        }
        Vector3 position = new(draw.Position.X, draw.Position.Y, draw.Position.Z);
        if (draw.Resource is 15 or 16 or 17)
        {
            Vector3 anchor = draw.Resource == 17 ? view.Transform(Vector3.Zero) + position with { Y = -position.Y } : view.Transform(position);
            if (draw.Resource == 15)
            {
                anchor.Z = 20000;
            }
            SuperNovaSprite(draw.Resource).Draw(renderer, draw.Frame, anchor, view.Width, view.Height, view.Focal, draw.Scale / 4096f, brightness: draw.Weight / 255f);
            return;
        }

        Ff7BattleEffectModel model = SuperNovaModel(draw.Resource);
        Matrix4x4 transform = draw.Transform();
        if (draw.CameraFacing)
        {
            Vector3 anchor = view.Transform(position);
            if (draw.Resource == 27 || draw is { Resource: 11, Frame: 1 })
            {
                anchor.Z -= 1000;
            }
            DrawCameraEffectModel(renderer, view, model, transform, anchor, draw.Weight, 1, cull: false);
            return;
        }
        transform.Translation = position;
        if (draw.Resource == 18)
        {
            DrawSuperNovaSunSurface(renderer, model, view, transform, draw);
            return;
        }
        int? blend = draw.Resource == 19 || draw.Translucent ? 1 : null;
        DrawModel(renderer, model.Mesh, model.Textures, transform, view, BeginEffectMaterial(), colorBlend: new(0, 0, 0, draw.Weight), effectBlendMode: blend);
    }

    private void DrawSuperNovaSunSurface(ITriangleRenderer renderer, Ff7BattleEffectModel model, CameraView view, Matrix4x4 transform, Ff7BattlePrimarySuperNovaSunDraw draw)
    {
        if (superNovaSun.IsDefault)
        {
            superNovaSun = Ff7PcExecutableData.LoadBattleSuperNovaSun(EffectInstallation(), model.Mesh);
        }
        int count = model.Mesh.Vertices.Count;
        superNovaSunPositions ??= new Vector3[count];
        int pose = draw.Frame / 3;
        int phase = draw.Frame == 0 ? 1 : draw.Frame % 3;
        Matrix4x4 world = transform * SuperNovaViewMatrix(view);
        for (int i = 0; i < count; i++)
        {
            Vector3 a = superNovaSun[pose * count + i];
            Vector3 b = superNovaSun[(pose + 1) * count + i];
            Vector3 delta = b - a;
            Vector3 offset = new((int)delta.X * phase / 3, (int)delta.Y * phase / 3, (int)delta.Z * phase / 3);
            superNovaSunPositions[i] = Vector3.Transform(a + offset, world);
        }
        DrawModel(renderer, model.Mesh, model.Textures, Matrix4x4.Identity, view, BeginEffectMaterial(), colorBlend: new(0, 0, 0, draw.Weight), cameraPositions: superNovaSunPositions);
    }
}
