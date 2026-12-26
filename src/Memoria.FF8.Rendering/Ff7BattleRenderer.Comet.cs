using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private sealed class CometResources(string directory)
    {
        public string Directory { get; } = directory;
        public Ff7BattleEffectModel?[] Models { get; } = new Ff7BattleEffectModel?[6];
        public Ff7BattleBillboardRenderer? Explosion;
    }

    private CometResources? comet;
    private CometResources? comet2;

    private CometResources CometBank(bool multiple)
    {
        return multiple ? comet2 ??= new("ff7/data/battle/magic/cometeo/") : comet ??= new("ff7/data/battle/magic/comet/");
    }

    private void DrawCometMesh(ITriangleRenderer renderer, Ff7BattlePrimaryCometMeshDraw draw, CameraView view)
    {
        CometResources bank = CometBank(draw.Multiple);
        int resource = draw.Resource is 6 or 7 ? draw.Resource - 2 : draw.Resource;
        string descriptor = resource switch
        {
            0 => "comet_1.rsd",
            1 => "comet_2.rsd",
            2 => "exp_1.rsd",
            3 => "sonic_1.rsd",
            4 => "stone_1.rsd",
            5 => "stone_2.rsd",
            _ => throw new InvalidDataException("Unknown FFVII Comet mesh.")
        };
        Ff7BattleEffectModel model = bank.Models[resource] ??= Ff7BattleEffectModel.Read(MagicArchive(), bank.Directory, descriptor, vertexScale: 100);
        Matrix4x4 basis = draw.Rotation == default ? Matrix4x4.Identity : BattleRigidPose.Rotation(draw.Rotation);
        if (draw.Basis is { } direction)
        {
            basis *= direction.Matrix;
        }
        else
        {
            basis *= Matrix4x4.CreateScale(draw.Scale / 4096f);
        }
        Ff7BattleCometPoint point = draw.Position;
        basis.Translation = new(point.X, point.Y, point.Z);
        byte tint = draw.White ? (byte)255 : (byte)0;
        int blend = draw.Resource is 0 or 4 or 5 ? 4 : 1;
        DrawModel(renderer, model.Mesh, model.Textures, basis, view, BeginEffectMaterial(), colorBlend: new(tint, tint, tint, draw.Weight), effectBlendMode: blend);
        if (shadow is not null && draw.Resource is 0 or >= 4)
        {
            float scale = draw.Resource == 0 ? 1f : 1280 / 4096f;
            DrawGroundShadow(renderer, shadow, Matrix4x4.CreateScale(scale) * Matrix4x4.CreateTranslation(point.X, 0, point.Z), 255, view);
        }
    }

    private void DrawCometExplosion(ITriangleRenderer renderer, Ff7BattlePrimaryCometExplosionDraw draw, CameraView view)
    {
        CometResources bank = CometBank(draw.Multiple);
        bank.Explosion ??= LoadBillboard(bank.Directory + "bomb_a.s", [bank.Directory + "bomb_a.tex"], 8, _ => 0, TriangleBlend.Add);
        Ff7BattleCometPoint point = draw.Position;
        Vector3 anchor = view.Transform(new(point.X, point.Y, point.Z));
        bank.Explosion.Draw(renderer, draw.Frame, anchor, view.Width, view.Height, view.Focal, (draw.Multiple ? 9472 : 10240) / 4096f);
    }

    private static void DrawCometSpark(ITriangleRenderer renderer, Ff7BattlePrimaryCometSparkDraw draw, CameraView view)
    {
        Ff7BattleCometPoint point = draw.Position;
        DrawWorldSpark(renderer, view, new(point.X, point.Y, point.Z), new(1, draw.Green / 255f, 0, 1));
    }

    private static void DrawWorldSpark(ITriangleRenderer renderer, CameraView view, Vector3 position, Vector4 color, int logicalSize = 1)
    {
        Vector3 camera = view.Transform(position);
        if (camera.Z <= 0)
        {
            return;
        }
        CameraSpaceScreenVertex projected = CameraSpaceTriangleSubmission.Project(new(camera, Vector2.Zero, color), view.Width, view.Height, view.Focal);
        float extent = view.Height * logicalSize / 240f;
        Vector2 start = projected.Position;
        TriangleVertex a = new(start, projected.ReciprocalZ, projected.ReciprocalZ, Vector2.Zero, color);
        TriangleVertex b = a with { Position = start + new Vector2(extent, 0) };
        TriangleVertex c = a with { Position = start + new Vector2(0, extent) };
        TriangleVertex d = a with { Position = start + new Vector2(extent) };
        TriangleMaterial material = new(null, TriangleBlend.Add, TriangleDepthComparison.GreaterEqual, false);
        renderer.Draw(a, b, c, material);
        renderer.Draw(b, d, c, material);
    }
}
