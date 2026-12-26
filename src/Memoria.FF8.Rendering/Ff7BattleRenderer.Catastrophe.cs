using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private const string CatastropheDirectory = "ff7/data/battle/limit/catastro/";
    private Ff7BattleEffectModel?[]? catastropheModels;
    private Ff7BattleBillboardRenderer?[]? catastropheSprites;

    private void DrawCatastrophe(ITriangleRenderer renderer, Ff7BattlePrimaryCatastropheDraw draw, CameraView view)
    {
        if (draw.Scale == 0 || draw.Weight == 0)
        {
            return;
        }
        int resource = draw.Resource;
        Vector3 position = view.Transform(draw.Position.Position);
        if (resource is >= 3 and <= 5)
        {
            catastropheSprites ??= new Ff7BattleBillboardRenderer?[3];
            Ff7BattleBillboardRenderer sprite = catastropheSprites[resource - 3] ??= resource switch
            {
                3 => LoadBillboard(CatastropheDirectory + "smoke_1.s", [CatastropheDirectory + "smoke_1.tex"], 12, _ => 0, TriangleBlend.AlphaAdd),
                4 => LoadBillboard(CatastropheDirectory + "hit_1.s", [CatastropheDirectory + "hit_1.tex"], 8, _ => 0, TriangleBlend.AlphaAdd),
                _ => LoadBillboard(CatastropheDirectory + "smoke_2.s", [CatastropheDirectory + "smoke_1.tex"], 12, _ => 0, TriangleBlend.AlphaAdd)
            };
            sprite.Draw(renderer, draw.Frame, position, view.Width, view.Height, view.Focal, draw.Scale / 4096f, opacity: 128f / 255);
            return;
        }
        if (resource is 0 or 6)
        {
            Vector3 down = view.TransformDirection(draw.Axis!.Position);
            Vector3 right = new(-down.Y, down.X, 0);
            if (right.LengthSquared() == 0)
            {
                return;
            }
            right = Vector3.Normalize(right) * (draw.Scale / 4096f);
            down = Vector3.Normalize(down) * (draw.Length / 4096f);
            if (resource == 6)
            {
                Vector3 start = position + right * draw.A.X + down * draw.A.Y;
                Vector3 end = position + right * draw.B.X + down * draw.B.Y;
                if (start.Z > 0 && end.Z > 0 && start != end)
                {
                    if (renderer is not ILineRenderer lines)
                    {
                        throw new NotSupportedException("FFVII Catastrophe requires ordered line rendering.");
                    }
                    lines.DrawLine(Project(start), Project(end), new(null, TriangleBlend.Add, TriangleDepthComparison.GreaterEqual, false));
                }
                return;
            }
            Vector3 forward = Vector3.Normalize(Vector3.Cross(down, right)) * (3328 / 4096f);
            Matrix4x4 beam = new(right.X, -right.Y, right.Z, 0, down.X, -down.Y, down.Z, 0, forward.X, -forward.Y, forward.Z, 0, 0, 0, 0, 1);
            DrawCameraEffectModel(renderer, view, CatastropheModel(0), beam, position, draw.Weight, 1);
            return;
        }
        Ff7BattleEffectModel model = CatastropheModel(resource);
        Matrix4x4 transform = Matrix4x4.CreateScale(draw.Scale / 4096f);
        if (draw.Basis is null)
        {
            DrawCameraEffectModel(renderer, view, model, transform, position, draw.Weight, 1);
            return;
        }
        transform *= draw.Basis.Matrix;
        transform.Translation = draw.Position.Position;
        DrawModel(renderer, model.Mesh, model.Textures, transform, view, BeginEffectMaterial(), colorBlend: new(0, 0, 0, draw.Weight), effectBlendMode: 1);

        TriangleVertex Project(Vector3 point)
        {
            CameraSpaceScreenVertex projected = CameraSpaceTriangleSubmission.Project(new(point, Vector2.Zero, Vector4.One), view.Width, view.Height, view.Focal);
            return new(projected.Position, projected.ReciprocalZ, projected.ReciprocalZ, Vector2.Zero, Vector4.One);
        }
    }

    private Ff7BattleEffectModel CatastropheModel(int resource)
    {
        catastropheModels ??= new Ff7BattleEffectModel?[3];
        return catastropheModels[resource] ??= Ff7BattleEffectModel.Read(MagicArchive(), CatastropheDirectory, resource switch
        {
            0 => "beam_1.rsd",
            1 => "beam_2.rsd",
            _ => "beam_3a.rsd"
        }, vertexScale: 200);
    }
}
