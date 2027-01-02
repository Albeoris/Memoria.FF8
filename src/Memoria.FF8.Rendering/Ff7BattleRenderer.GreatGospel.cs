using System.Collections.Immutable;
using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private const string GreatGospelDirectory = "ff7/data/battle/limit/eva/";
    private Ff7BattleEffectModel?[]? greatGospelModels;
    private ImmutableArray<Vector3> greatGospelPoses;
    private Vector3[]? greatGospelVertices;
    private Ff7BattleBillboardRenderer? greatGospelSpark;
    private Ff7BattleBillboardRenderer? greatGospelRipple;

    private void DrawGreatGospel(ITriangleRenderer renderer, Ff7BattlePrimaryGreatGospelDraw draw, CameraView view)
    {
        if (draw.Scale == 0 || draw.Weight == 0)
        {
            return;
        }

        Ff7BattleParticlePoint point = draw.Position;
        switch (draw.Resource)
        {
            case 7:
                DrawGreatGospelRain(renderer, draw, view);
                return;
            case 6:
                greatGospelRipple ??= LoadBillboard(GreatGospelDirectory + "ripple_1.s", ["gospel01.tex"], 6, _ => 0, TriangleBlend.Add);
                Matrix4x4 space = draw.Space.Matrix;
                Ff7BattleBillboardRenderer.Axes axes = new(view.TransformDirection(Vector3.TransformNormal(Vector3.UnitX, space)), view.TransformDirection(Vector3.TransformNormal(Vector3.UnitZ, space)));
                foreach (Ff7BattleGospelDrop drop in draw.Drops!)
                {
                    Vector3 anchor = view.Transform(Vector3.Transform(new Vector3(drop.X, 0, drop.Z), space));
                    greatGospelRipple.Draw(renderer, drop.Life - 1, anchor, view.Width, view.Height, view.Focal, axes: axes);
                }
                return;
            case 5:
                greatGospelSpark ??= LoadBillboard(GreatGospelDirectory + "kira_1.s", ["gospel01.tex"], 8, _ => 0, TriangleBlend.Add);
                float light = Math.Min(255, 256 - draw.Frame * 16) / 255f;
                Vector3 tint = new(draw.Color == 0 ? 1 : light, draw.Color == 1 ? 1 : light, draw.Color == 2 ? 1 : light);
                greatGospelSpark.Draw(renderer, draw.Frame, SpriteAnchor(point.X, point.Y, point.Z, 500, view), view.Width, view.Height, view.Focal, draw.Scale / 4096f, tint: tint);
                return;
        }

        greatGospelModels ??= new Ff7BattleEffectModel?[5];
        Ff7BattleEffectModel model = greatGospelModels[draw.Resource] ??= LoadGreatGospelModel(draw.Resource);
        if (draw.Resource == 4)
        {
            DrawCameraEffectModel(renderer, view, model, Matrix4x4.CreateScale(draw.Scale / 4096f), new(point.X, -point.Y, point.Z), draw.Weight, 1, cull: false);
            return;
        }

        Matrix4x4 transform = draw.LocalMatrix() * draw.Space.Matrix;
        if (draw.Resource == 0)
        {
            if (greatGospelPoses.IsDefault)
            {
                greatGospelPoses = Ff7PcExecutableData.LoadBattleGreatGospelPoses(EffectInstallation(), model.Mesh);
            }
            greatGospelVertices ??= new Vector3[model.Mesh.Vertices.Count];
            int offset = draw.Frame * greatGospelVertices.Length;
            for (int i = 0; i < greatGospelVertices.Length; i++)
            {
                greatGospelVertices[i] = view.Transform(Vector3.Transform(greatGospelPoses[offset + i], transform));
            }
            DrawModel(renderer, model.Mesh, model.Textures, Matrix4x4.Identity, view, BeginEffectMaterial(), cameraPositions: greatGospelVertices);
            return;
        }
        DrawModel(renderer, model.Mesh, model.Textures, transform, view, BeginEffectMaterial(), colorBlend: new(0, 0, 0, draw.Weight), nativeUvOffset: draw.Resource == 2 ? (ushort)draw.Frame : null, effectBlendMode: 1);
    }

    private Ff7BattleEffectModel LoadGreatGospelModel(int resource)
    {
        string descriptor = resource switch
        {
            0 => "01.rsd",
            1 => "line_1.rsd",
            2 => "puddle_1.rsd",
            3 => "sky_a.rsd",
            4 => "sunshine.rsd",
            _ => throw new InvalidDataException("Unknown FFVII Great Gospel model.")
        };
        return Ff7BattleEffectModel.Read(MagicArchive(), GreatGospelDirectory, descriptor, 200);
    }

    private static void DrawGreatGospelRain(ITriangleRenderer renderer, Ff7BattlePrimaryGreatGospelDraw draw, CameraView view)
    {
        if (renderer is not ILineRenderer lines)
        {
            throw new NotSupportedException("FFVII Great Gospel requires a line renderer.");
        }
        TriangleMaterial material = new(null, TriangleBlend.Add, TriangleDepthComparison.GreaterEqual, false);
        Matrix4x4 space = draw.Space.Matrix;
        Vector3 velocity = view.TransformDirection(Vector3.TransformNormal(new Vector3(0, 500, -50), space));
        foreach (Ff7BattleGospelDrop drop in draw.Drops!)
        {
            Vector3 start = view.Transform(Vector3.Transform(new Vector3(drop.X, drop.Y, drop.Z), space));
            Vector3 end = start + velocity;
            if (start.Z > 0 && end.Z > 0)
            {
                lines.DrawLine(Project(start, 0.25f), Project(end, 0.75f), material);
            }
        }

        TriangleVertex Project(Vector3 point, float light)
        {
            CameraSpaceScreenVertex projected = CameraSpaceTriangleSubmission.Project(new(point, Vector2.Zero), view.Width, view.Height, view.Focal);
            return new(projected.Position, projected.ReciprocalZ, projected.ReciprocalZ, Vector2.Zero, new(light, light, light, 1));
        }
    }
}
