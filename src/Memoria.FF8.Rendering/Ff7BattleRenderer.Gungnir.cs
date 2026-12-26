using System.Collections.Immutable;
using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private const string GungnirDirectory = "ff7/data/battle/summon/odin1/";
    private Ff7BattleEffectModel?[]? gungnirModels;
    private ImmutableArray<Ff7BattleGungnirVertex>[]? gungnirSkies;
    private Vector3[]? gungnirPositions;
    private Ff7BattleBillboardRenderer? gungnirCloud;
    private Ff7BattleBillboardRenderer? gungnirSmoke;

    private void DrawGungnir(ITriangleRenderer renderer, Ff7BattlePrimaryGungnirDraw draw, CameraView view)
    {
        switch (draw.Resource)
        {
            case 6:
                DrawGungnirCloud(renderer, draw, view);
                return;
            case 7:
                gungnirSmoke ??= LoadBillboard(GungnirDirectory + "kemu_1.s", [GungnirDirectory + "smoke_x.tex"], 8, _ => 0, TriangleBlend.Add);
                gungnirSmoke.Draw(renderer, draw.Frame, OffsetTowardCamera(view.Transform(draw.Position.Position), 512), view.Width, view.Height, view.Focal, draw.Scale / 4096f);
                return;
            case 10:
                DrawGungnirRain(renderer, draw, view);
                return;
            case 12 or 13 or 14:
                DrawGungnirTrail(renderer, draw, view);
                return;
            case 15:
                DrawGungnirBackdrop(renderer, view);
                return;
        }
        gungnirModels ??= new Ff7BattleEffectModel?[12];
        Ff7BattleEffectModel model = gungnirModels[draw.Resource] ??= Ff7BattleEffectModel.Read(MagicArchive(), GungnirDirectory, draw.Resource switch
        {
            0 => "sky_a.rsd",
            1 => "sky_c.rsd",
            2 => "wind_1.rsd",
            3 => "flash_1.rsd",
            4 => "ring_2.rsd",
            8 => "01.rsd",
            9 => "gung.rsd",
            11 => "yari_1.rsd",
            _ => throw new InvalidDataException("Unknown FFVII lance layer.")
        }, vertexScale: draw.Resource is 9 or 11 ? 50 : 200);
        Matrix4x4 world = Matrix4x4.CreateScale(draw.Scale / 4096f) * (draw.Basis?.Matrix ?? CameraFacingBasis(view));
        world.Translation = draw.Position.Position;
        byte weight = Ff7BattleStageFade.Alpha((short)draw.Transparency);
        int? blend = draw.Resource is 1 or 3 or 4 ? 1 : null;
        ReadOnlyMemory<Vector3> positions = default;
        if (draw.Resource is 0 or 1)
        {
            gungnirSkies ??= new ImmutableArray<Ff7BattleGungnirVertex>[2];
            ref ImmutableArray<Ff7BattleGungnirVertex> sky = ref gungnirSkies[draw.Resource];
            if (sky.IsDefault)
            {
                sky = Ff7PcExecutableData.LoadBattleGungnirSky(EffectInstallation(), model.Mesh, draw.Resource);
            }
            gungnirPositions ??= new Vector3[sky.Length];
            for (int i = 0; i < sky.Length; i++)
            {
                gungnirPositions[i] = view.Transform(Vector3.Transform(sky[i].Interpolate(draw.Frame), world));
            }
            positions = gungnirPositions;
            world = Matrix4x4.Identity;
        }
        DrawModel(renderer, model.Mesh, model.Textures, world, view, BeginEffectMaterial(), colorBlend: new(0, 0, 0, weight), cameraPositions: positions, effectBlendMode: blend);
    }

    private void DrawGungnirCloud(ITriangleRenderer renderer, Ff7BattlePrimaryGungnirDraw draw, CameraView view)
    {
        gungnirCloud ??= LoadBillboard(GungnirDirectory + "smoke_x2.s", [GungnirDirectory + "smoke_x.tex"], 16, _ => 0, TriangleBlend.Alpha);
        Vector3 origin = draw.Position.Position;
        foreach (var cloud in draw.Particles!.Value.AsSpan())
        {
            if (cloud.Age == byte.MaxValue)
            {
                continue;
            }
            Ff7BattleParticlePoint p = cloud.Position;
            Vector3 anchor = origin + new Vector3(draw.Frame * p.X, p.Y, draw.Frame * p.Z);
            int frame = cloud.Type == 1 ? 0 : cloud.Age;
            int shade = cloud.Type == 1 ? draw.Transparency : 32;
            gungnirCloud.Draw(renderer, frame, view.Transform(anchor), view.Width, view.Height, view.Focal, 2, brightness: shade / 128f, opacity: 128f / 255);
        }
    }

    private static void DrawGungnirRain(ITriangleRenderer renderer, Ff7BattlePrimaryGungnirDraw draw, CameraView view)
    {
        if (renderer is not ILineRenderer lines)
        {
            throw new NotSupportedException("FFVII Gungnir requires a line renderer.");
        }
        TriangleMaterial material = new(null, TriangleBlend.Add, TriangleDepthComparison.GreaterEqual, false);
        Vector3 origin = draw.Position.Position;
        Vector3 step = view.TransformDirection(new(0, 500, -50 * draw.Frame));
        foreach (var rain in draw.Particles!.Value.AsSpan())
        {
            Ff7BattleParticlePoint p = rain.Position;
            Vector3 start = view.Transform(origin + new Vector3(p.X * draw.Frame, p.Y, p.Z * draw.Frame));
            Vector3 end = start + step;
            if (start.Z > 0 && end.Z > 0)
            {
                lines.DrawLine(ProjectLineVertex(view, start, new(0, 0, 0, 1)), ProjectLineVertex(view, end, new(0.5f, 0.5f, 0.5f, 1)), material);
            }
        }
    }

    private static void DrawGungnirTrail(ITriangleRenderer renderer, Ff7BattlePrimaryGungnirDraw draw, CameraView view)
    {
        Matrix4x4 world = Matrix4x4.CreateScale(draw.Scale / 4096f) * draw.Basis!.Matrix;
        world.Translation = draw.Position.Position;
        TriangleMaterial material = new(null, TriangleBlend.Add, TriangleDepthComparison.GreaterEqual, false);
        Vector4 black = new(0, 0, 0, 1);
        Vector4 white = new(new Vector3(draw.Transparency / 255f), 1);
        if (draw.Resource == 12)
        {
            Matrix4x4 previous = draw.Last!.Basis.Matrix;
            previous.Translation = draw.Last.Origin.Position;
            Vector4 red = new(128f / 255, 0, 64f / 255, 1);
            Quad(Corner(previous, new(0, -2515, 0), black), Corner(previous, new(0, 2681, 0), black),
                Corner(world, new(0, -2515, 0), red), Corner(world, new(0, 2681, 0), red));
        }
        else if (draw.Resource == 13)
        {
            Quad(Corner(world, new(2000, 0, -100), black), Corner(world, new(2000, 0, 100), black),
                Corner(world, new(4000, 0, -300), white), Corner(world, new(4000, 0, 300), white));
        }
        else
        {
            CameraSpaceVertex a = Corner(world, Vector3.Zero, white);
            CameraSpaceVertex b = Corner(world, new(3000, 0, -draw.Frame), black);
            CameraSpaceVertex c = Corner(world, new(3000, 0, draw.Frame), black);
            CameraSpaceTriangleSubmission.Draw(renderer, a, b, c, view.Width, view.Height, view.Focal, material);
        }

        CameraSpaceVertex Corner(Matrix4x4 matrix, Vector3 point, Vector4 color) => new(view.Transform(Vector3.Transform(point, matrix)), default, color);

        void Quad(CameraSpaceVertex a, CameraSpaceVertex b, CameraSpaceVertex c, CameraSpaceVertex d)
        {
            CameraSpaceTriangleSubmission.Draw(renderer, a, b, c, view.Width, view.Height, view.Focal, material);
            CameraSpaceTriangleSubmission.Draw(renderer, b, d, c, view.Width, view.Height, view.Focal, material);
        }
    }

    private static void DrawGungnirBackdrop(ITriangleRenderer renderer, CameraView view)
    {
        Vector4 color = new(64f / 255, 192f / 255, 1, 1);
        TriangleVertex a = new(new(0, 0), 0.0001f, 1, Vector2.Zero, color);
        TriangleVertex b = new(new(view.Width, 0), 0.0001f, 1, Vector2.Zero, color);
        TriangleVertex c = new(new(0, view.Height), 0.0001f, 1, Vector2.Zero, color);
        TriangleVertex d = new(new(view.Width, view.Height), 0.0001f, 1, Vector2.Zero, color);
        TriangleMaterial material = new(null, TriangleBlend.Replace, TriangleDepthComparison.GreaterEqual, false);
        renderer.Draw(a, b, c, material);
        renderer.Draw(b, d, c, material);
    }
}
