using System.Numerics;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private const string AlexanderDirectory = "ff7/data/battle/summon/alexand/";
    private Ff7BattleAlexanderGeometry? alexanderGeometry;
    private Ff7BattleBillboardRenderer? alexanderSmoke;
    private Ff7BattleBillboardRenderer? alexanderExplosion;
    private Ff7BattleEffectModel? alexanderFlash;
    private Ff7BattleEffectModel? alexanderBlast;
    private Ff7BattleSummonSpace alexanderSpace;
    private PixelImage? alexanderGround;

    private void PrepareAlexanderCapture(ITriangleRenderer renderer, Ff7BattlePrimaryState? primary)
    {
        if (primary is not null)
        {
            for (int i = 0; i < primary.Draws.Count; i++)
            {
                if (primary.Draws[i] is not Ff7BattlePrimaryAlexanderGroundDraw ground)
                {
                    continue;
                }
                if (alexanderGround is null || alexanderSpace != ground.Space)
                {
                    int sign = ground.Space.Sign;
                    Vector3 origin = ground.Space.World(new Vector3(0, -24576, -563 / 0.375f));
                    alexanderGround = CaptureArenaPage(renderer, origin, new(0, 0, -0.375f * sign), new(0.5f * sign, 0, 0), depth: 0.5f, width: 192);
                    alexanderSpace = ground.Space;
                }
                return;
            }
        }
        alexanderGround = null;
    }

    private void DrawAlexander(ITriangleRenderer renderer, Ff7BattlePrimaryAlexanderGroundDraw draw, CameraView view)
    {
        if (draw.Age is < 6 or > 105 && draw.Rocks.Length == 0)
        {
            return;
        }
        var geometry = alexanderGeometry ??= Ff7PcExecutableData.LoadBattleAlexander(EffectInstallation());
        PixelImage texture = alexanderGround ?? throw new InvalidOperationException("FFVII Alexander requires a terrain capture.");
        if (draw.Age is >= 6 and <= 105)
        {
            int sign = draw.Space.Sign;
            Matrix4x4 world = new(0, 0, -sign, 0, 0, 1, 0, 0, sign, 0, 0, 0, 0, 0, draw.Space.TargetZ - sign * 1500, 1);
            DrawSummonTerrain(renderer, view, geometry.Surface, geometry.Terrain, world, draw.Age - 5, texture);
        }
        foreach (var rock in draw.Rocks)
        {
            bool translucent = rock.Age >= (rock.Burst ? 8 : 10);
            DrawSummonTerrain(renderer, view, geometry.Rocks[rock.Index], null, rock.Matrix(draw.Space), 0, texture, fade: rock.Fade, forceTranslucent: translucent);
        }
    }

    private Ff7BattleBillboardRenderer AlexanderExplosion()
    {
        var magic = MagicArchive();
        var frames = new IReadOnlyList<BattleBillboardQuad>[12];
        for (int i = 0; i < frames.Length; i++)
        {
            string name = i switch
            {
                0 => "exp_1a.s",
                1 or 2 => AlexanderDirectory + $"exp_{i + 1}.s",
                _ => $"exp_{i + 1}.s"
            };
            frames[i] = BattleBillboard.Read(Read(magic, name)).Single();
        }
        PcTexture[] pages = [ReadMagicTexture(magic, "alex2_00.tex"), ReadMagicTexture(magic, "alex2_01.tex"), ReadMagicTexture(magic, "alex2_02.tex")];
        return new(frames, pages, page => (page & 15) - 13, TriangleBlend.AlphaAdd);
    }

    private void DrawAlexander(ITriangleRenderer renderer, Ff7BattlePrimaryAlexanderDraw draw, CameraView view)
    {
        float scale = draw.Scale / 4096f;
        Vector3 position = new(draw.Position.X, draw.Position.Y, draw.Position.Z);
        switch (draw.Resource)
        {
            case 0:
                alexanderFlash ??= Ff7BattleEffectModel.Read(MagicArchive(), AlexanderDirectory, "flash_1.rsd", vertexScale: 400);
                DrawCameraEffectModel(renderer, view, alexanderFlash, Matrix4x4.CreateScale(scale), view.Transform(position), 255, 1, cull: false);
                break;
            case 1:
                alexanderBlast ??= Ff7BattleEffectModel.Read(MagicArchive(), AlexanderDirectory, "exp_1.rsd", vertexScale: 200);
                var world = Matrix4x4.CreateScale(scale, draw.VerticalScale / 4096f, scale) * draw.Basis!.Matrix;
                world.Translation = position;
                DrawModel(renderer, alexanderBlast.Mesh, alexanderBlast.Textures, world, view, BeginEffectMaterial(), colorBlend: new(0, 0, 0, Ff7BattleStageFade.Alpha((short)draw.Fade)), effectBlendMode: 1);
                break;
            case 2:
                alexanderSmoke ??= LoadBillboard(AlexanderDirectory + "smoke_1.s", ["alex1.tex"], 16, _ => 0, TriangleBlend.AlphaAdd);
                foreach (var particle in draw.Smoke!)
                {
                    if (particle.Age < 0)
                    {
                        continue;
                    }
                    var point = draw.Space.World(particle.Point);
                    bool jet = particle.Type == Ff7BattleAlexanderSmokeType.Jet;
                    int frame = jet ? particle.Age * 16 / 10 : Math.Min(15, particle.Age);
                    alexanderSmoke.Draw(renderer, frame, view.Transform(new(point.X, point.Y, point.Z)), view.Width, view.Height, view.Focal, particle.Scale / 4096f, brightness: jet ? 0.5f : 1, opacity: 128f / 255);
                }
                break;
            case >= 3 and <= 14:
                alexanderExplosion ??= AlexanderExplosion();
                alexanderExplosion.Draw(renderer, draw.Resource - 3, new(position.X, -position.Y, position.Z), view.Width, view.Height, view.Focal, scale, opacity: 128f / 255);
                break;
            case 15:
                var geometry = alexanderGeometry ??= Ff7PcExecutableData.LoadBattleAlexander(EffectInstallation());
                var matrix = Matrix4x4.CreateScale(scale, 1, 1) * draw.Basis!.Matrix;
                matrix.Translation = position;
                TriangleMaterial material = new(null, TriangleBlend.Add, TriangleDepthComparison.GreaterEqual, false);
                foreach (var face in geometry.Ray.Faces)
                {
                    CameraSpaceVertex Vertex(Ff7BattleExplosionCorner corner)
                    {
                        Vector3 point = Vector3.Transform(geometry.Ray.Vertices[corner.Index], matrix);
                        Vector3 color = new(corner.Red, corner.Green, corner.Blue);
                        return new(view.Transform(point), default, new(color * ((4096 - draw.Fade) / (4096f * 255)), 1));
                    }
                    CameraSpaceTriangleSubmission.Draw(renderer, Vertex(face.A), Vertex(face.B), Vertex(face.C), view.Width, view.Height, view.Focal, material);
                }
                break;
            default:
                throw new InvalidDataException("Unknown Alexander resource.");
        }
    }

    private static void DrawAlexander(ITriangleRenderer renderer, Ff7BattlePrimaryAlexanderBeamDraw draw, CameraView view)
    {
        if (draw.Age >= 250)
        {
            TriangleMaterial cracks = new(null, TriangleBlend.Replace, TriangleDepthComparison.GreaterEqual, true);
            CameraSpaceVertex Vertex(Ff7BattleParticlePoint point) => new(view.Transform(draw.Space.World(new Vector3(point.X, point.Y, point.Z))), default, new(0, 0, 0, 1));
            for (int i = 0; i < draw.Cracks.Length; i += 3)
            {
                CameraSpaceTriangleSubmission.Draw(renderer, Vertex(draw.Cracks[i]), Vertex(draw.Cracks[i + 1]), Vertex(draw.Cracks[i + 2]), view.Width, view.Height, view.Focal, cracks);
            }
            return;
        }

        int age = draw.Age - 215;
        int progress = Math.Clamp(age - 15, 0, 15) * 4096 / 15;
        int width = 100 + (progress * 900 >> 12);
        float brightness = (128 + (progress * -128 >> 12)) / 255f;
        Vector4 center = new(128f / 255, brightness, brightness, 1);
        Vector4 black = new(0, 0, 0, 1);
        TriangleMaterial material = new(null, TriangleBlend.Add, TriangleDepthComparison.GreaterEqual, false);
        for (int side = 0; side < 2; side++)
        {
            Vector3 source = view.Transform(draw.Space.World(new Vector3(side == 0 ? -200 : 200, -4200, 2500)));
            for (int i = 0; i < Math.Min(30, (age + 1) * 2); i++)
            {
                var old = draw.Beams[side * 31 + i];
                var next = draw.Beams[side * 31 + i + 1];
                Vector3 a = view.Transform(draw.Space.World(new Vector3(old.X, 0, old.Z)));
                Vector3 b = view.Transform(draw.Space.World(new Vector3(next.X, 0, next.Z)));
                int phase = (age - i / 2) * 2 + 1 - (i & 1);
                if (phase < 6)
                {
                    var color = AlexanderRayColor(phase, Math.Max(0, i - 19));
                    var other = AlexanderRayColor(phase + 1, Math.Max(0, i - 20));
                    CameraSpaceTriangleSubmission.Draw(renderer, new(source, default, color), new(b, default, color), new(a, default, other), view.Width, view.Height, view.Focal, material);
                }
                for (int sign = -1; sign <= 1; sign += 2)
                {
                    var offset = view.TransformDirection(new(0, 0, sign * width * draw.Space.Sign));
                    CameraSpaceTriangleSubmission.Draw(renderer, new(b, default, center), new(a, default, center), new(b + offset, default, black), view.Width, view.Height, view.Focal, material);
                    CameraSpaceTriangleSubmission.Draw(renderer, new(a, default, center), new(a + offset, default, black), new(b + offset, default, black), view.Width, view.Height, view.Focal, material);
                }
            }
        }
    }

    private static Vector4 AlexanderRayColor(int phase, int fade)
    {
        int initial = fade * 4096 / 10;
        int t = initial + ((4096 - initial) * (phase * 4096 / 6) >> 12);
        int part = t % 1365 * 3;
        return t switch
        {
            < 1365 => new((128 + (-128 * part >> 12)) / 255f, (128 + (-64 * part >> 12)) / 255f, 128f / 255, 1),
            < 2730 => new((32 * part >> 12) / 255f, (64 + (-64 * part >> 12)) / 255f, (128 + (-64 * part >> 12)) / 255f, 1),
            < 4095 => new((32 + (-32 * part >> 12)) / 255f, 0, (64 + (-64 * part >> 12)) / 255f, 1),
            _ => new(0, 0, 0, 1)
        };
    }
}
