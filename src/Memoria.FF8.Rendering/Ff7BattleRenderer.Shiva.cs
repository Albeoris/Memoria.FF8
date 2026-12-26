using System.Collections.Immutable;
using System.Numerics;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private const string ShivaDirectory = "ff7/data/battle/summon/siva/";
    private Ff7BattleEffectModel?[]? shivaModels;
    private ImmutableArray<Ff7BattleShivaFace>[]? shivaCrystals;
    private Ff7BattleBillboardRenderer? shivaSmoke;
    private Ff7BattleBillboardRenderer? shivaSnow;
    private Ff7BattleBillboardRenderer? shivaSpark;
    private PixelImage? shivaShards;

    private Ff7BattleEffectModel ShivaModel(int resource)
    {
        shivaModels ??= new Ff7BattleEffectModel?[9];
        string name = resource switch
        {
            0 => "ice_1.rsd",
            1 => "ice_2.rsd",
            2 => "ice_3.rsd",
            3 => "ise_4.rsd",
            4 => "partic_1.rsd",
            6 => "spot_1.rsd",
            7 => "stome_1.rsd",
            8 => "stome_2.rsd",
            _ => throw new InvalidDataException("Unknown Shiva model.")
        };
        return shivaModels[resource] ??= Ff7BattleEffectModel.Read(MagicArchive(), ShivaDirectory, name, vertexScale: resource < 4 ? 50 : 200);
    }

    private void DrawShiva(ITriangleRenderer renderer, Ff7BattlePrimaryShivaDraw draw, CameraView view)
    {
        if (draw.Scale == 0 || draw.Fade >= 4096)
        {
            return;
        }
        float scale = draw.Scale / 4096f;
        Vector3 position = draw.Position.Position;
        if (draw.Resource == 10)
        {
            shivaSmoke ??= LoadBillboard(ShivaDirectory + "smoke_1.s", ["siva03.tex"], 16, _ => 0, TriangleBlend.AlphaAdd);
            Vector3 down = Vector3.Normalize(view.TransformDirection(draw.Up!.Position));
            Vector3 right = new(-down.Y, down.X, 0);
            if (right.LengthSquared() > 0)
            {
                shivaSmoke.Draw(renderer, draw.Frame, view.Transform(position), view.Width, view.Height, view.Focal, scale, opacity: 128f / 255, axes: new(Vector3.Normalize(right), down));
            }
            return;
        }
        var model = ShivaModel(draw.Resource);
        byte weight = Ff7BattleStageFade.Alpha((short)draw.Fade);
        if (draw.Resource is 6 or 7)
        {
            Vector3 center = OffsetTowardCamera(view.Transform(position), draw.Resource == 6 ? -500 : 500);
            DrawCameraEffectModel(renderer, view, model, Matrix4x4.CreateScale(scale), center, weight, 1);
            return;
        }
        var transform = Matrix4x4.CreateScale(scale) * draw.Basis!.Matrix;
        transform.Translation = position;
        DrawModel(renderer, model.Mesh, model.Textures, transform, view, BeginEffectMaterial(), colorBlend: new(0, 0, 0, weight), effectBlendMode: 1);
    }

    private void DrawShiva(ITriangleRenderer renderer, Ff7BattlePrimaryShivaSparksDraw draw, CameraView view)
    {
        shivaSpark ??= LoadBillboard(ShivaDirectory + "kira_1.s", ["siva02.tex"], 8, _ => 0, TriangleBlend.AlphaAdd);
        foreach (var spark in draw.Sparks)
        {
            if (spark.Life > 0)
            {
                var point = spark.Position;
                shivaSpark.Draw(renderer, 8 - spark.Life, view.Transform(new(point.X, point.Y, point.Z)), view.Width, view.Height, view.Focal, 2, opacity: 128f / 255);
            }
        }
    }

    private void DrawShiva(ITriangleRenderer renderer, Ff7BattlePrimaryShivaFlakesDraw draw, CameraView view)
    {
        shivaSnow ??= LoadBillboard(ShivaDirectory + "snow_1.s", ["siva02.tex"], 1, _ => 0, TriangleBlend.AlphaAdd);
        TriangleMaterial material = new(null, TriangleBlend.Add, TriangleDepthComparison.GreaterEqual, false);
        float width = 2 * view.Focal / view.NativeFocal;
        foreach (var flake in draw.Flakes)
        {
            if (flake.Remaining <= 0)
            {
                continue;
            }
            var p = flake.Position;
            var center = view.Transform(new(p.X * draw.Sign, p.Y, draw.TargetZ + p.Z * draw.Sign));
            if (center.Z <= 0)
            {
                continue;
            }
            if (!flake.Star)
            {
                shivaSnow.Draw(renderer, 0, center, view.Width, view.Height, view.Focal, opacity: 128f / 255);
                continue;
            }
            float brightness = (20 + (20 - flake.Remaining) * 8) / 255f;
            TriangleVertex a = ProjectLineVertex(view, center, new(new Vector3(brightness), 1));
            TriangleVertex b = a with { Position = a.Position + new Vector2(width, 0) };
            TriangleVertex c = a with { Position = a.Position + new Vector2(0, width) };
            TriangleVertex d = a with { Position = a.Position + new Vector2(width) };
            renderer.Draw(a, b, c, material);
            renderer.Draw(b, d, c, material);
        }
    }

    private void DrawShiva(ITriangleRenderer renderer, Ff7BattlePrimaryShivaShatterDraw draw, CameraView view)
    {
        shivaCrystals ??= new ImmutableArray<Ff7BattleShivaFace>[4];
        if (shivaCrystals[draw.Resource].IsDefault)
        {
            shivaCrystals[draw.Resource] = Ff7PcExecutableData.LoadBattleShivaCrystal(EffectInstallation(), draw.Resource);
        }
        shivaShards ??= Ff7TextureDecoder.Decode(ShivaModel(draw.Resource).Textures.Single());
        TriangleMaterial material = new(shivaShards, TriangleBlend.Add, TriangleDepthComparison.GreaterEqual, false, Sampler: TriangleSampler.PointClamp);
        Matrix4x4 basis = draw.Basis.Matrix;
        basis.Translation = draw.Position.Position;
        int fade = draw.Frame * 4096 / 30;
        foreach (var face in shivaCrystals[draw.Resource])
        {
            Vector3 offset = face.Position(draw.Frame);
            Vector4 color = new(Vector3.Min(Vector3.One, Ice3Color(face.Color, fade) / 128), 1);
            CameraSpaceVertex Vertex(Ff7BattleShivaCorner corner)
            {
                var point = Vector3.Transform(corner.Offset + offset, basis);
                return new(view.Transform(point), (corner.Uv + new Vector2(0.5f)) / 256, color);
            }
            CameraSpaceTriangleSubmission.Draw(renderer, Vertex(face.A), Vertex(face.B), Vertex(face.C), view.Width, view.Height, view.Focal, material);
        }
    }
}
