using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private const string KnightsDirectory = "ff7/data/battle/summon/knights/";
    private Ff7BattleEffectModel?[]? knightsModels;
    private Ff7BattleBillboardRenderer? knightsHit;
    private Ff7BattleBillboardRenderer? knightsBomb;

    private Ff7BattleEffectModel KnightsModel(int resource)
    {
        knightsModels ??= new Ff7BattleEffectModel?[16];
        int index = resource == 8 ? 7 : resource;
        return knightsModels[index] ??= Ff7BattleEffectModel.Read(MagicArchive(), KnightsDirectory, index switch
        {
            0 => "beam_1.rsd",
            1 => "circle_1.rsd",
            2 => "cylinder.rsd",
            3 => "exp_1.rsd",
            4 => "hit1.rsd",
            5 => "hit2.rsd",
            6 => "hit3.rsd",
            7 => "ice_1.rsd",
            9 => "meteo_a.rsd",
            10 => "ring1.rsd",
            11 => "senkou.rsd",
            12 => "sphere_1.rsd",
            13 => "shpere_2.rsd",
            14 => "sphere_3.rsd",
            15 => "tube_1.rsd",
            _ => throw new InvalidDataException("Unknown FFVII Knight model.")
        }, vertexScale: resource == 13 ? 500 : 200);
    }

    private void DrawKnight(ITriangleRenderer renderer, Ff7BattlePrimaryKnightDraw draw, CameraView view)
    {
        switch (draw.Resource)
        {
            case 16:
                knightsBomb ??= LoadBillboard(KnightsDirectory + "bomb_a.s", [KnightsDirectory + "bomb_a.tex"], 16, _ => 0, TriangleBlend.Add, nativePageOrigin: true);
                DrawKnightBomb(renderer, draw, view, knightsBomb);
                return;
            case 1 or 6:
                Vector3 stretch = draw.CameraScale is { } scale ? new(scale.X, scale.Y, scale.Z) : new(draw.Scale);
                Vector3 position = draw.Resource == 6 ? new(0, -draw.Position.Y, draw.Position.Z) : view.Transform(draw.Position.Position);
                if (draw.DepthOffset != 0)
                {
                    position = OffsetTowardCamera(position, draw.DepthOffset);
                }
                DrawCameraEffectModel(renderer, view, KnightsModel(draw.Resource), Matrix4x4.CreateScale(stretch / 4096), position, 255, 1);
                return;
            case 17:
                knightsHit ??= LoadBillboard(KnightsDirectory + "hit_1.s", [KnightsDirectory + "hit_1.tex"], 8, _ => 0, TriangleBlend.Add, nativePageOrigin: true);
                knightsHit.Draw(renderer, draw.Frame, view.Transform(draw.Position.Position), view.Width, view.Height, view.Focal, draw.Scale / 4096f);
                return;
            case 19:
                DrawKnightTrail(renderer, draw, view);
                return;
            case 20:
                DrawKnightGlimmer(renderer, draw, view);
                return;
        }
        Ff7BattleEffectModel model = KnightsModel(draw.Resource);
        Matrix4x4 world = Matrix4x4.CreateScale(draw.Scale / 4096f) * draw.Basis!.Matrix;
        world.Translation = draw.Position.Position;
        byte weight = Ff7BattleStageFade.Alpha((short)draw.Fade);
        DrawModel(renderer, model.Mesh, model.Textures, world, view, BeginEffectMaterial(), colorBlend: new(0, 0, 0, weight), effectBlendMode: draw.Resource is 7 or 9 ? 4 : 1);
    }

    private static void DrawKnightBomb(ITriangleRenderer renderer, Ff7BattlePrimaryKnightDraw draw, CameraView view, Ff7BattleBillboardRenderer sprite)
    {
        Vector3 center = view.Transform(draw.Position.Position);
        if (draw.Basis is not { } basis)
        {
            sprite.Draw(renderer, draw.Frame, center, view.Width, view.Height, view.Focal);
            return;
        }

        for (int i = 0; i < 16; i++)
        {
            float angle = i * (MathF.Tau / 16);
            Vector3 offset = new(MathF.Sin(angle) * draw.Radius, 0, MathF.Cos(angle) * draw.Radius);
            Vector3 local = view.TransformDirection(Vector3.TransformNormal(offset, basis.Matrix));
            Vector3 point = center + new Vector3(local.X, local.Y, 4 * local.Z);
            if (point.Z is > 0 and < 32768)
            {
                sprite.Draw(renderer, draw.Frame, point, view.Width, view.Height, view.Focal, draw.Scale / 4096f);
            }
        }
    }

    private static void DrawKnightGlimmer(ITriangleRenderer renderer, Ff7BattlePrimaryKnightDraw draw, CameraView view)
    {
        if (renderer is not ILineRenderer lines)
        {
            throw new NotSupportedException("FFVII Knights require a line renderer.");
        }
        Vector3 position = view.Transform(draw.Position.Position);
        if (position.Z <= 0 || draw.Scale == 0)
        {
            return;
        }
        float spin = draw.Fade * (MathF.Tau / 4096);
        Vector3 axis = new(-MathF.Sin(spin) * draw.Scale, -MathF.Cos(spin) * draw.Scale, 0);
        TriangleMaterial material = new(null, TriangleBlend.Add, TriangleDepthComparison.GreaterEqual, false);
        Vector4 dark = new(0, 0, 0, 1);
        TriangleVertex center = ProjectLineVertex(view, position, new(new Vector3(128f / 255), 1));
        lines.DrawLine(ProjectLineVertex(view, position - axis, dark), center, material);
        lines.DrawLine(center, ProjectLineVertex(view, position + axis, dark), material);
    }

    private static void DrawKnightTrail(ITriangleRenderer renderer, Ff7BattlePrimaryKnightDraw draw, CameraView view)
    {
        Ff7BattleBraverTrail previous = draw.Previous!;
        Ff7BattleBraverTrail current = draw.Blade!;
        TriangleMaterial material = new(null, TriangleBlend.Add, TriangleDepthComparison.GreaterEqual, false);
        Vector3 tint = new Vector3(128, 192, 255) / 255;
        CameraSpaceVertex a = new(view.Transform(previous.Base.Position), default, new(tint, 1));
        CameraSpaceVertex b = new(view.Transform(previous.Tip.Position), default, new(tint, 1));
        for (int step = 1; step <= 8; step++)
        {
            Vector3 origin = Interpolate(previous.Base, current.Base, step);
            Vector3 tip = Interpolate(previous.Tip, current.Tip, step);
            Vector3 axis = tip - origin;
            if (axis.LengthSquared() > 0)
            {
                tip = origin + Vector3.Normalize(axis) * draw.Scale;
            }
            Vector4 color = new(tint * ((8 - step) / 8f), 1);
            CameraSpaceVertex c = new(view.Transform(origin), default, color);
            CameraSpaceVertex d = new(view.Transform(tip), default, color);
            CameraSpaceTriangleSubmission.Draw(renderer, a, b, c, view.Width, view.Height, view.Focal, material);
            CameraSpaceTriangleSubmission.Draw(renderer, b, d, c, view.Width, view.Height, view.Focal, material);
            a = c;
            b = d;
        }

        static Vector3 Interpolate(Ff7BattleBraverPoint start, Ff7BattleBraverPoint end, int step)
        {
            return new(start.X + ((end.X - start.X) * step >> 3), start.Y + ((end.Y - start.Y) * step >> 3), start.Z + ((end.Z - start.Z) * step >> 3));
        }
    }
}
