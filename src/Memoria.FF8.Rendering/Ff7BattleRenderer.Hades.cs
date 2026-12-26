using System.Numerics;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private const string HadesDirectory = "ff7/data/battle/summon/hardeath/";
    private Ff7BattleEffectModel?[]? hadesModels;
    private Ff7BattleExplosionMesh?[]? hadesMeshes;
    private PixelImage? hadesFloor;
    private PixelImage? hadesStone;
    private Ff7BattleHadesField? hadesField;
    private Ff7BattleBillboardRenderer? hadesFlame;
    private Ff7BattleBillboardRenderer? hadesSmoke;

    private Ff7BattleHadesField HadesField() => hadesField ??= Ff7PcExecutableData.LoadBattleHadesField(EffectInstallation());

    private Ff7BattleEffectModel HadesModel(int resource)
    {
        (int index, string name) = resource switch
        {
            7 => (0, "erupt_2.rsd"),
            8 or 9 => (1, "light_1.rsd"),
            10 => (2, "light_2.rsd"),
            11 => (3, "rope_1.rsd"),
            _ => throw new InvalidDataException("Unknown FFVII Hades model.")
        };
        hadesModels ??= new Ff7BattleEffectModel?[4];
        return hadesModels[index] ??= Ff7BattleEffectModel.Read(MagicArchive(), HadesDirectory, name, vertexScale: 25);
    }

    private void DrawHades(ITriangleRenderer renderer, Ff7BattlePrimaryHadesDraw draw, CameraView view)
    {
        var p = draw.Position;
        Vector3 position = new(p.X, p.Y, p.Z);
        switch (draw.Resource)
        {
            case 4:
                hadesFlame ??= LoadBillboard("fire_1.s", [HadesDirectory + "fire_1.tex"], 8, _ => 0, TriangleBlend.AlphaAdd, nativePageOrigin: true);
                hadesFlame.Draw(renderer, draw.Frame, OffsetTowardCamera(view.Transform(position), draw.Scale >> 3), view.Width, view.Height, view.Focal, draw.Scale / 4096f, draw.Flip ? 1 : 0, draw.Weight / 128f, opacity: 128f / 255);
                break;
            case 10:
                var light = OffsetTowardCamera(view.Transform(position), draw.Scale == 8192 ? 900 : 800);
                DrawCameraEffectModel(renderer, view, HadesModel(10), Matrix4x4.CreateScale(draw.Scale / 4096f), light + new Vector3(0, 50, 0), Ff7BattleStageFade.Alpha((short)draw.Weight), 1);
                break;
            case 0:
            case 2:
            case 12:
                DrawHadesMesh(renderer, draw, position, view);
                break;
            default:
                var model = HadesModel(draw.Resource);
                var transform = draw.Basis!.Matrix;
                transform.Translation = position;
                byte alpha = draw.Resource == 7 ? (byte)(draw.Weight * 255 / 128) : Ff7BattleStageFade.Alpha((short)draw.Weight);
                DrawModel(renderer, model.Mesh, model.Textures, transform, view, BeginEffectMaterial(), colorBlend: new(0, 0, 0, alpha), effectBlendMode: draw.Resource is 8 or 11 ? 4 : 1);
                break;
        }
    }

    private static Vector3 HadesRgb(uint packed) => new(packed & 255, (packed >> 8) & 255, (packed >> 16) & 255);

    private void DrawHades(ITriangleRenderer renderer, Ff7BattlePrimaryHadesSmokeDraw draw, CameraView view)
    {
        hadesSmoke ??= LoadBillboard(HadesDirectory + "smoke_1.s", [HadesDirectory + "smoke_1.tex"], 16, _ => 0, TriangleBlend.AlphaAdd);
        bool ground = draw.Part is Ff7BattleHadesPart.Ground or Ff7BattleHadesPart.Stones;
        foreach (ref readonly var particle in draw.Particles.AsSpan())
        {
            if (particle.Life == 0)
            {
                continue;
            }
            var p = particle.Position;
            Vector3 local = new(p.X, p.Y, p.Z);
            if (!ground)
            {
                local = local * (3584f / 4096) + new Vector3(0, -1665, 0);
            }
            Vector3 tint = draw.Part switch
            {
                Ff7BattleHadesPart.Cauldron => HadesRgb(HadesField().Shades[particle.Red]) / 128,
                Ff7BattleHadesPart.Steam or Ff7BattleHadesPart.Fog => new Vector3(particle.Red, 0, particle.Blue) / 128,
                Ff7BattleHadesPart.Stones => new Vector3(104f / 128),
                _ => Vector3.One
            };
            int frame = (particle.Life - (draw.Part == Ff7BattleHadesPart.Fog ? 0 : 1)) & 15;
            var point = view.Transform(draw.Space.World(local));
            hadesSmoke.Draw(renderer, frame, point, view.Width, view.Height, view.Focal, particle.Scale / 4096f, opacity: ground ? 64f / 255 : 128f / 255, tint: tint);
        }
    }

    private void DrawHades(ITriangleRenderer renderer, Ff7BattlePrimaryHadesTrailDraw draw, CameraView view)
    {
        var field = HadesField();
        int count = draw.Segments;
        int sides = draw.Width < 0 ? 32 : 1;
        TriangleMaterial material = new(null, TriangleBlend.Add, TriangleDepthComparison.GreaterEqual, false);
        Vector3 start = Vector3.Zero;
        Vector3 end = HadesRgb(field.Trail);
        if (draw.Width > 0)
        {
            start = HadesRgb(field.RayBase);
            end = HadesRgb(field.RayEnd);
        }
        else if (draw.Width < 0)
        {
            var blue = HadesRgb(field.ShaftBottom);
            var white = HadesRgb(field.ShaftTop);
            int progress = Math.Clamp(draw.Frame - 5, 0, 8);
            float brightness = 1 - Math.Max(0, draw.Frame - 20) * (409f / 4096);
            start = white * brightness;
            end = Vector3.Lerp(blue, white, progress / 8f) * brightness;
        }
        for (int side = 0; side < sides; side++)
        {
            var a = Point(0, side);
            var b = Point(0, side + 1);
            for (int step = 1; step <= count; step++)
            {
                var c = Point(step, side);
                var d = Point(step, side + 1);
                CameraSpaceTriangleSubmission.Draw(renderer, a, b, c, view.Width, view.Height, view.Focal, material);
                CameraSpaceTriangleSubmission.Draw(renderer, b, d, c, view.Width, view.Height, view.Focal, material);
                a = c;
                b = d;
            }
        }

        CameraSpaceVertex Point(int step, int side)
        {
            var p = draw.Point(step, side);
            var rgb = draw.Width == 0 && side != 0 ? Vector3.Zero : Vector3.Lerp(start, end, (4096 / count) * step / 4096f);
            return new(view.Transform(new(p.X, p.Y, p.Z)), default, new(rgb / 255, 1));
        }
    }

    private void DrawHadesMesh(ITriangleRenderer renderer, Ff7BattlePrimaryHadesDraw draw, Vector3 position, CameraView view)
    {
        hadesMeshes ??= new Ff7BattleExplosionMesh?[3];
        int index = draw.Resource == 0 ? 0 : draw.Resource == 2 ? 1 : 2;
        var mesh = hadesMeshes[index] ??= Ff7PcExecutableData.LoadBattleHadesMesh(EffectInstallation(), draw.Resource);
        PixelImage? image = draw.Resource switch
        {
            0 => hadesFloor ??= Ff7TextureDecoder.Decode(ReadMagicTexture(MagicArchive(), "magic_a.tex"), paletteOverride: 0),
            2 => hadesStone ??= Ff7TextureDecoder.Decode(ReadMagicTexture(MagicArchive(), HadesDirectory + "stone.tex"), paletteOverride: 0),
            _ => null
        };
        bool ring = draw.Resource == 12;
        var matrix = draw.Basis!.Matrix;
        matrix.Translation = position;
        TriangleMaterial material = new(image, ring ? TriangleBlend.Add : TriangleBlend.Replace, TriangleDepthComparison.GreaterEqual, !ring, Sampler: TriangleSampler.PointClamp);
        Vector3 color = Vector3.Zero;
        Vector3 next = Vector3.Zero;
        float phase = 0;
        if (ring)
        {
            var keys = HadesField().Ring;
            int age = Math.Min(22, draw.Frame);
            color = HadesRgb(keys[age / 5 & 3]);
            next = HadesRgb(keys[(age / 5 + 1) & 3]);
            phase = (age % 5) * 819f / 4096;
            if (draw.Frame >= 22)
            {
                color = Vector3.Lerp(color, next, phase);
                next = Vector3.Zero;
                phase = (draw.Frame - 22) * 682f / 4096;
            }
        }
        foreach (var face in mesh.Faces)
        {
            var a = Local(face.A);
            var b = Local(face.B);
            var c = Local(face.C);
            var d = face.Quad ? Local(face.D) : default;
            if (draw.Resource == 0 && !face.Quad)
            {
                a = ClipRadius(a, c);
                b = ClipRadius(b, c);
            }
            if (draw.Resource == 2)
            {
                if (a.Position.Y >= draw.Weight)
                {
                    if (!face.Quad || c.Position.Y >= draw.Weight)
                    {
                        continue;
                    }
                    a = ClipHeight(a, c);
                    b = ClipHeight(b, d);
                }
                else if (face.Quad && c.Position.Y >= draw.Weight)
                {
                    c = ClipHeight(c, a);
                    d = ClipHeight(d, b);
                }
            }
            var p = Project(a);
            var q = Project(b);
            var r = Project(c);
            CameraSpaceTriangleSubmission.Draw(renderer, p, q, r, view.Width, view.Height, view.Focal, material, cull: !ring, clockwiseFront: true);
            if (face.Quad)
            {
                CameraSpaceTriangleSubmission.Draw(renderer, q, Project(d), r, view.Width, view.Height, view.Focal, material, cull: !ring, clockwiseFront: true);
            }
        }

        CameraSpaceVertex Local(Ff7BattleExplosionCorner corner)
        {
            Vector3 tint = ring
                ? corner.Red == 0 ? Vector3.Zero : Vector3.Lerp(color * (corner.Red / 128f), next, phase) / 255
                : new Vector3(corner.Red / 128f);
            return new(mesh.Vertices[corner.Index], new(corner.U, corner.V), new(tint, 1));
        }

        CameraSpaceVertex Project(CameraSpaceVertex v)
        {
            Vector2 uv = image is null ? default : (v.Uv + new Vector2(0.5f)) / new Vector2(image.Width, image.Height);
            return new(view.Transform(Vector3.Transform(v.Position, matrix)), uv, v.Color);
        }

        CameraSpaceVertex ClipRadius(CameraSpaceVertex v, CameraSpaceVertex center)
        {
            var distance = v.Position - center.Position;
            int length = (int)MathF.Sqrt(distance.X * distance.X + distance.Z * distance.Z);
            if (length <= draw.Weight)
            {
                return v;
            }
            Vector3 clipped = new(center.Position.X + MathF.Floor(distance.X * draw.Weight / length), v.Position.Y, center.Position.Z + MathF.Floor(distance.Z * draw.Weight / length));
            Vector2 delta = (v.Uv - center.Uv) * draw.Weight / length;
            return new(clipped, center.Uv + new Vector2((int)delta.X, (int)delta.Y), v.Color);
        }

        CameraSpaceVertex ClipHeight(CameraSpaceVertex v, CameraSpaceVertex other)
        {
            int offset = (int)((draw.Weight - other.Position.Y) * (v.Uv.Y - other.Uv.Y) / (v.Position.Y - other.Position.Y));
            return new(new(v.Position.X, draw.Weight + 1, v.Position.Z), new(v.Uv.X, other.Uv.Y + offset), v.Color);
        }
    }
}
