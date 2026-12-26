using System.Numerics;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private const string OmnislashDirectory = "ff7/data/battle/limit/busin/";
    private Ff7BattleEffectModel?[]? omnislashModels;
    private Ff7BattleBillboardRenderer? omnislashSmoke;
    private Ff7BattleBillboardRenderer? omnislashHit;
    private Ff7BattleBillboardRenderer? omnislashLight;
    private PixelImage? omnislashColumn;

    private Ff7BattleEffectModel OmnislashModel(int resource)
    {
        omnislashModels ??= new Ff7BattleEffectModel?[12];
        return omnislashModels[resource] ??= LoadOmnislashModel(resource);
    }

    private Ff7BattleEffectModel LoadOmnislashModel(int resource)
    {
        (string file, int scale) = resource switch
        {
            0 => ("ring_1.rsd", 100),
            1 => ("ring_2.rsd", 50),
            3 => ("line_1.rsd", 25),
            4 => ("flash_1.rsd", 25),
            5 => ("air_1.rsd", 25),
            6 => ("flash_2.rsd", 100),
            7 => ("line_2.rsd", 200),
            8 => ("air_2.rsd", 25),
            9 => ("sonic_1.rsd", 50),
            10 => ("line_3.rsd", 200),
            11 => ("line_4.rsd", 200),
            _ => throw new InvalidDataException("Unknown Omnislash model.")
        };
        return Ff7BattleEffectModel.Read(MagicArchive(), OmnislashDirectory, file, scale);
    }

    private void DrawOmnislash(ITriangleRenderer renderer, Ff7BattlePrimaryOmnislashModelDraw draw, CameraView view)
    {
        if (draw.Scale == 0 || draw.Fade >= 4096)
        {
            return;
        }
        Ff7BattleEffectModel model = OmnislashModel(draw.Resource);
        Ff7BattleParticlePoint p = draw.Point;
        byte weight = (byte)(255 - (draw.Fade * 255 >> 12));
        Matrix4x4 scale = Matrix4x4.CreateScale(draw.Scale / 4096f, (draw.Height ?? draw.Scale) / 4096f, (draw.Depth ?? draw.Scale) / 4096f);
        Matrix4x4 transform = scale * BattleRigidPose.Rotation(draw.Rotation);
        if (draw.Resource is 4 or 5 or 6 or 7 or 10)
        {
            transform *= CameraFacingBasis(view);
        }
        transform.Translation = new(p.X, p.Y, p.Z);
        DrawModel(renderer, model.Mesh, model.Textures, transform, view, BeginEffectMaterial(), colorBlend: new(0, 0, 0, weight), effectBlendMode: 1);
    }

    private void DrawOmnislash(ITriangleRenderer renderer, Ff7BattlePrimaryOmnislashLinesDraw draw, CameraView view)
    {
        Ff7BattleEffectModel model = OmnislashModel(draw.Resource);
        if (draw.Resource == 11)
        {
            foreach (Ff7BattleOmnislashLine line in draw.Lines)
            {
                Matrix4x4 camera = Matrix4x4.CreateScale(0.0625f, line.Scale / 4096f, 0.25f) * BattleRigidPose.Rotation(new(-1024, (short)(line.Yaw + 1024), 0));
                DrawCameraEffectModel(renderer, view, model, camera, new(line.Point.X, -line.Point.Y - line.Step.Y * line.Age, line.Point.Z + line.Step.Z * line.Age), 255, 1);
            }
            return;
        }
        float pulse = MathF.Sin(draw.Frame * 204 * MathF.PI / 2048);
        foreach (Ff7BattleOmnislashLine line in draw.Lines)
        {
            Vector3 step = new(line.Step.X, line.Step.Y, line.Step.Z);
            Vector3 position = new(line.Point.X, line.Point.Y, line.Point.Z);
            Vector3 up = Math.Abs(step.X) + Math.Abs(step.Z) < 1 ? Vector3.UnitZ : Vector3.UnitY;
            Matrix4x4 transform = Matrix4x4.CreateScale(2, 2, pulse * line.Scale / 4096f) * Matrix4x4.CreateWorld(position + draw.Frame * step, -step, up);
            DrawModel(renderer, model.Mesh, model.Textures, transform, view, BeginEffectMaterial(), effectBlendMode: 1);
        }
    }

    private void DrawOmnislash(ITriangleRenderer renderer, Ff7BattlePrimaryOmnislashSpriteDraw draw, CameraView view)
    {
        if (draw.Resource == 14)
        {
            omnislashLight ??= LoadBillboard("light_1.s", [OmnislashDirectory + "light_1.tex"], 1, _ => 0, TriangleBlend.Add);
            float light = Math.Min(16, draw.Frame) / 16f;
            Vector3 point = new(0, 1000, 16000);
            omnislashLight.Draw(renderer, 0, point, view.Width, view.Height, view.Focal, 4, brightness: light, axes: LimitSpriteAxes((short)(-draw.Frame * 32)));
            omnislashLight.Draw(renderer, 0, point, view.Width, view.Height, view.Focal, 3, brightness: light, axes: LimitSpriteAxes((short)(draw.Frame * 32)));
            return;
        }
        Ff7BattleBillboardRenderer sprite = draw.Resource == 12
            ? omnislashHit ??= LoadBillboard(OmnislashDirectory + "hit_1.s", ["bushin00.tex"], 8, _ => 0, TriangleBlend.Add)
            : omnislashSmoke ??= LoadBillboard(OmnislashDirectory + "smoke_1.s", ["bushin01.tex"], 8, _ => 0, TriangleBlend.Add);
        foreach (Ff7BattleOmnislashSprite particle in draw.Sprites)
        {
            Ff7BattleParticlePoint p = particle.Point;
            sprite.Draw(renderer, draw.Frame, view.Transform(new(p.X, p.Y, p.Z)), view.Width, view.Height, view.Focal, particle.Scale / 4096f);
        }
    }

    private void DrawOmnislash(ITriangleRenderer renderer, Ff7BattlePrimaryOmnislashColumnDraw draw, CameraView view)
    {
        if (draw.Height == 0)
        {
            return;
        }
        omnislashColumn ??= Ff7TextureDecoder.Decode(ReadMagicTexture(MagicArchive(), "bushin01.tex"), paletteOverride: 1);
        TriangleMaterial material = new(omnislashColumn, TriangleBlend.Add, TriangleDepthComparison.GreaterEqual, false, Sampler: TriangleSampler.PointClamp);
        Vector4 tint = new(new Vector3(draw.Light / 128f), 1);
        float height = draw.Height * (400f / 4096);
        for (int band = 0; band < 2; band++)
        {
            int rotation = draw.Frame * (band == 0 ? 128 : 196);
            int radius = band == 0 ? 600 : 700;
            CameraSpaceVertex previous = default;
            CameraSpaceVertex above = default;
            for (int column = 0; column <= 32; column++)
            {
                var (sin, cos) = Math.SinCos((column * 128 + rotation) * (Math.PI / 2048));
                float u = (Math.Min(255, column * 8) + 0.5f) / 256;
                Vector3 ground = new(draw.Origin.X + radius * (float)sin, draw.Origin.Y, draw.Origin.Z + radius * (float)cos);
                CameraSpaceVertex bottom = new(view.Transform(ground), new(u, 255.5f / 256), tint);
                CameraSpaceVertex top = new(view.Transform(ground - new Vector3(0, height, 0)), new(u, 128.5f / 256), tint);
                if (column > 0)
                {
                    CameraSpaceTriangleSubmission.Draw(renderer, previous, bottom, above, view.Width, view.Height, view.Focal, material);
                    CameraSpaceTriangleSubmission.Draw(renderer, above, bottom, top, view.Width, view.Height, view.Focal, material);
                }
                previous = bottom;
                above = top;
            }
        }
    }
}
