using System.Numerics;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private Ff7BattleEffectModel? knightsReversedCylinder;
    private PixelImage? knightsSkyTile;

    private readonly record struct KnightsCylinder(int Start, int Rise, int Hold, int Fall, int Pitch, int Yaw, int Spin, int DepthScale, int Speed, int Offset, int StartZ, int Count, int Red, int Green, int Blue);
    private static readonly KnightsCylinder[] KnightsCylinders =
    [
        new(85, 84, 32, 27, 1024, 0, 4, 1024, 60, 0, -2462, 2, 128, 64, 64),
        new(85, 84, 32, 27, 1024, 0, 16, 1024, 20, 1231, -2462, 2, 255, 0, 0),
        new(201, 27, 78, 30, 0, 1024, 4, 1024, 20, 0, -2462, 2, 0, 0, 255),
        new(201, 27, 78, 30, 0, 1024, 8, 1024, 60, 1231, -2462, 2, 128, 0, 128),
        new(306, 30, 56, 37, 0, 0, 4, 2048, 25, 0, -1231, 2, 0, 64, 128),
        new(429, 37, 34, 36, 0, 2048, 4, 2048, 60, 0, -3693, 2, 0, 128, 0),
        new(500, 36, 192, 51, 0, 2048, -24, 2048, 0, 0, -3693, 3, 240, 128, 0)
    ];

    private void DrawKnightsSky(ITriangleRenderer renderer, Ff7BattlePrimaryKnightsSkyDraw draw, CameraView view)
    {
        int age = draw.Age;
        var overlay = new BattleRenderer.EffectOverlayPass(renderer);
        if (age is >= 392 and < 652)
        {
            DrawKnightsTiles(overlay, draw, view);
        }
        foreach (var cylinder in KnightsCylinders)
        {
            int frame = age - cylinder.Start;
            int duration = cylinder.Rise + cylinder.Hold + cylinder.Fall;
            if ((uint)frame >= duration)
            {
                continue;
            }
            int intensity = 4096 - KnightsFade(frame, cylinder.Rise, cylinder.Hold, cylinder.Fall);
            if (intensity == 0)
            {
                continue;
            }
            ModelColorBlend tint = new((byte)(cylinder.Red * intensity >> 12), (byte)(cylinder.Green * intensity >> 12), (byte)(cylinder.Blue * intensity >> 12), 0);
            int angle = cylinder.Spin * (frame + duration * draw.Cast);
            var matrix = Ff7BattlePrimaryKnightsSkyDraw.Spin(cylinder.Pitch, cylinder.Yaw, angle, 2048, 2048, cylinder.DepthScale);
            int distance = (frame * cylinder.Speed + cylinder.Offset) % 4924;
            int z = cylinder.StartZ + distance % 2462;
            for (int i = 0; i < cylinder.Count; i++)
            {
                bool reversed = (distance >= 2462) != ((i & 1) != 0);
                var model = reversed ? ReversedKnightsCylinder() : KnightsModel(2);
                var position = Vector3.TransformNormal(new(0, 0, z + i * 2462), matrix);
                position.Z += 256;
                DrawKnightsSkyModel(overlay, view, model, matrix, position, tint, 256, 46);
            }
        }
        if (age is >= 500 and < 865)
        {
            int time = age - 500 + draw.Cast * 365;
            var spin = Ff7BattlePrimaryKnightsSkyDraw.Spin(time * 32, time * 16, time * 5, 768, 768, 768);
            DrawKnightsOrb(overlay, view, 12, spin, KnightsFade(age - 500, 36, 254, 75));
        }
        if (age is >= 544 and < 865)
        {
            int time = age - 544 + draw.Cast * 321;
            var spin = Ff7BattlePrimaryKnightsSkyDraw.Spin(time * 136, time * 68, time * 17, 768, 768, 768);
            DrawKnightsOrb(overlay, view, 14, spin, KnightsFade(age - 544, 108, 198, 15));
        }
        if (age >= 500)
        {
            int time = age - 500;
            int scale = draw.PulseSize();
            byte weight = Ff7BattleStageFade.Alpha((short)KnightsFade(time, 36, 329, 30));
            var spin = Ff7BattlePrimaryKnightsSkyDraw.Spin(time * 128, time * 64, time * 32, scale, scale, scale);
            DrawKnightsSkyModel(overlay, view, KnightsModel(11), spin, new(0, 0, 512), new(0, 0, 0, weight));
            DrawKnightsSkyModel(overlay, view, KnightsModel(1), Matrix4x4.CreateScale(scale / 4096f), new(0, 0, 512), new(0, 0, 0, weight));
        }
        foreach (var star in draw.Stars)
        {
            var (x, y, scale) = star.Placement(age >= 661);
            if (scale > 0)
            {
                Matrix4x4 matrix = Ff7BattlePrimaryKnightsSkyDraw.StarRotation(star.Angle, scale);
                DrawKnightsSkyModel(overlay, view, KnightsModel(0), matrix, new(x, y, 512), new(0, 0, 0, 255));
            }
        }
    }

    private static int KnightsFade(int frame, int rise, int hold, int fall)
    {
        return frame < rise ? 4096 - frame * 4096 / rise : Math.Max(0, frame - rise - hold) * 4096 / fall;
    }

    private Ff7BattleEffectModel ReversedKnightsCylinder()
    {
        if (knightsReversedCylinder is null)
        {
            knightsReversedCylinder = ReverseKnightsV(KnightsModel(2));
        }
        return knightsReversedCylinder;
    }

    private static Ff7BattleEffectModel ReverseKnightsV(Ff7BattleEffectModel source)
    {
        var uv = source.Mesh.TextureCoordinates.Select(p => new Vector2(p.X, 251f / 256 - p.Y)).ToArray();
        return source with { Mesh = source.Mesh with { TextureCoordinates = Array.AsReadOnly(uv) } };
    }

    private void DrawKnightsOrb(ITriangleRenderer renderer, CameraView view, int resource, Matrix4x4 spin, int fade)
    {
        DrawKnightsSkyModel(renderer, view, KnightsModel(resource), spin, new(0, -74, 512), new(0, 0, 0, Ff7BattleStageFade.Alpha((short)fade)));
    }

    private void DrawKnightsSkyModel(ITriangleRenderer renderer, CameraView view, Ff7BattleEffectModel model, Matrix4x4 spin, Vector3 origin, ModelColorBlend tint, int focal = 512, int center = 84)
    {
        PixelBounds viewport = ViewportLayout.Fit(320, 240, view.Width, view.Height);
        float scale = viewport.Width / 320f;
        float offset = (view.Height * 0.5f - viewport.Y - center * scale) / (scale * focal);
        int count = model.Mesh.Vertices.Count;
        if (cameraEffectPositions is null || cameraEffectPositions.Length < count)
        {
            cameraEffectPositions = new Vector3[count];
        }
        for (int i = 0; i < count; i++)
        {
            Vector3 p = Vector3.TransformNormal(model.Mesh.Vertices[i], spin) + origin;
            cameraEffectPositions[i] = new(p.X, offset * p.Z - p.Y, p.Z);
        }
        DrawModel(renderer, model.Mesh, model.Textures, Matrix4x4.Identity, view with { Focal = focal * scale }, BeginEffectMaterial(cull: false), colorBlend: tint, cameraPositions: cameraEffectPositions.AsMemory(0, count), effectBlendMode: 1);
    }

    private void DrawKnightsTiles(ITriangleRenderer renderer, Ff7BattlePrimaryKnightsSkyDraw draw, CameraView view)
    {
        knightsSkyTile ??= Ff7TextureDecoder.Decode(ReadMagicTexture(MagicArchive(), "bg_1.tex"));
        var viewport = ViewportLayout.Fit(320, 240, view.Width, view.Height);
        int phase = draw.Age - 392;
        int offset = ((phase + draw.Cast * 260) * 4) & 255;
        float intensity = (128 - (128 * KnightsFade(phase, 37, 115, 108) + 4095 >> 12)) / 128f;
        Vector4 tint = new(intensity, intensity, intensity, 128f / 255);
        TriangleMaterial material = new(knightsSkyTile, TriangleBlend.AlphaAdd, TriangleDepthComparison.Always, false, Sampler: TriangleSampler.PointClamp);
        for (int x = offset - 256; x < 320; x += 256)
        {
            var a = Corner(x, 0, 0);
            var b = Corner(x + 256, 0, 1);
            var c = Corner(x, 256, 0);
            var d = Corner(x + 256, 256, 1);
            renderer.Draw(a, b, c, material);
            renderer.Draw(b, d, c, material);
        }

        TriangleVertex Corner(int x, int y, int u)
        {
            return new(new(viewport.X + x * viewport.Width / 320f, viewport.Y + y * viewport.Height / 240f), 0, 1, new(u, y / 256f), tint);
        }
    }
}
