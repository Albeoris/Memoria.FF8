using System.Numerics;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private const string ZeroDirectory = "ff7/data/battle/summon/vahamut3/";
    private Ff7BattleEffectModel?[]? zeroModels;
    private Ff7BattleBillboardRenderer?[]? zeroLenses;
    private Ff7BattleBillboardRenderer? zeroBomb;

    private void DrawZero(ITriangleRenderer renderer, Ff7BattlePrimaryZeroModelDraw draw, CameraView view)
    {
        if (draw.Scale == 0 || draw.Fade >= 4096 || draw.Depth == 0)
        {
            return;
        }
        var p = draw.Position;
        Vector3 position = new(p.X, p.Y, p.Z);
        int resource = draw.Resource;
        if (resource < 4)
        {
            zeroLenses ??= new Ff7BattleBillboardRenderer?[4];
            var lens = zeroLenses[resource] ??= LoadZeroLens(resource);
            var anchor = SpriteAnchor(p.X, p.Y, p.Z, 5000, view);
            lens.Draw(renderer, 0, anchor, view.Width, view.Height, view.Focal, draw.Scale / 4096f, brightness: 1 - draw.Fade / 4096f);
            return;
        }
        if (resource == 34)
        {
            DrawBahamutRay(renderer, position, draw.Rotation.Z, draw.Scale / 4096f, new(0.25f, 0.25f, 1, 1), view);
            return;
        }
        if (draw.Screen)
        {
            view = view with { Position = default, Right = Vector3.UnitX, Up = -Vector3.UnitY, Forward = Vector3.UnitZ };
        }
        Matrix4x4 rotation = draw.Basis?.Matrix ?? BattleRigidPose.Rotation(draw.Rotation);
        if (resource is 6 or 7 or 9 or 11 || resource == 16 && !draw.Screen && draw.Height == null && draw.Rotation == default)
        {
            rotation *= CameraFacingBasis(view);
        }
        if (draw.Yaw != 0)
        {
            rotation *= Matrix4x4.CreateScale(-1, 1, -1);
        }
        Matrix4x4 transform = Matrix4x4.CreateScale(draw.Scale / 4096f, (draw.Height ?? draw.Scale) / 4096f, (draw.Depth ?? draw.Scale) / 4096f) * rotation;
        transform.Translation = position;
        ZeroMesh(renderer, resource, transform, view, draw.Fade);
    }

    private void DrawZero(ITriangleRenderer renderer, Ff7BattlePrimaryZeroGroupDraw draw, CameraView view)
    {
        var space = draw.Space;
        int age = draw.Frame;
        int fade = Math.Max(0, age - 10) * 4096 / 5;
        foreach (var item in draw.Particles)
        {
            Matrix4x4 transform;
            switch (draw.Resource)
            {
                case 8:
                    int weight = 4096 - age * 4096 / 10;
                    int x = item.X * (weight + 767) >> 12;
                    int y = item.Y * (weight + 767) >> 12;
                    transform = Matrix4x4.CreateScale(0.25f, weight * (5f / 4096), 0.25f) * BattleRigidPose.Rotation(new(0, 0, item.Angle));
                    transform.Translation = new(x, -10000 + y, -10000);
                    break;
                case 20:
                    float radius = Ff7BattlePrimaryEffects.ZeroRingRadius(age, item.Size) / 4096f;
                    transform = Matrix4x4.CreateScale(radius, 1, radius) * BattleRigidPose.Rotation(new(0, item.Angle, 0));
                    transform.Translation = new(0, item.Y, 0);
                    break;
                case 21:
                    transform = Matrix4x4.CreateScale(1, 1, (age * 4096 / 15) / 4096f) * Matrix4x4.CreateTranslation(0, 0, 2000) * BattleRigidPose.Rotation(new(item.X, item.Y, 0));
                    break;
                case 27:
                    var sprite = zeroBomb ??= LoadZeroBomb();
                    var anchor = space.World(item.X, 0, item.Y);
                    sprite.Draw(renderer, age, SpriteAnchor(anchor.X, anchor.Y, anchor.Z, 0, view), view.Width, view.Height, view.Focal, item.Size / 4096f);
                    continue;
                default:
                    throw new InvalidDataException("Unknown Bahamut ZERO particle.");
            }
            if (space.Yaw != 0)
            {
                transform *= Matrix4x4.CreateScale(-1, 1, -1);
            }
            transform.Translation += new Vector3(0, 0, space.TargetZ);
            ZeroMesh(renderer, draw.Resource, transform, view, fade);
        }
    }

    private void ZeroMesh(ITriangleRenderer renderer, int resource, Matrix4x4 transform, CameraView view, int fade)
    {
        zeroModels ??= new Ff7BattleEffectModel?[23];
        var model = zeroModels[resource] ??= LoadZeroModel(resource);
        int blend = resource == 4 ? 4 : 1;
        DrawModel(renderer, model.Mesh, model.Textures, transform, view, BeginEffectMaterial(), colorBlend: new(0, 0, 0, Ff7BattleStageFade.Alpha((short)fade)), effectBlendMode: blend);
    }

    private Ff7BattleEffectModel LoadZeroModel(int resource)
    {
        (string filename, int scale) = resource switch
        {
            4 or 5 => ($"earth_{resource - 3}.rsd", 200),
            6 or 7 => ($"sun_{resource - 5}.rsd", 200),
            >= 8 and <= 15 => ($"bress_{resource - 7}.rsd", 200),
            16 => ("tera_1.rsd", 3000),
            17 => ("ster.rsd", 4000),
            18 => ("kira_1.rsd", 205),
            19 => ("k01.rsd", 50000),
            20 => ("sonic_2.rsd", 200),
            21 => ("line_1.rsd", 200),
            22 => ("tera_2.rsd", 200),
            _ => throw new InvalidDataException("Unknown Bahamut ZERO mesh.")
        };
        return Ff7BattleEffectModel.Read(MagicArchive(), ZeroDirectory, filename, scale);
    }

    private Ff7BattleBillboardRenderer LoadZeroLens(int resource)
    {
        var lens = BattleBillboard.Read(Ff7BattleEffectModel.ReadMember(MagicArchive(), ZeroDirectory, $"lens_{resource + 1}.s"));
        return new(lens, [ReadMagicTexture(MagicArchive(), resource == 1 ? "lens01.tex" : "lens02.tex")], _ => 0, TriangleBlend.Add);
    }

    private Ff7BattleBillboardRenderer LoadZeroBomb()
    {
        var texture = ReadMagicTexture(MagicArchive(), ZeroDirectory + "bomb_1.tex");
        var frames = new IReadOnlyList<BattleBillboardQuad>[16];
        for (int i = 0; i < frames.Length; i++)
        {
            var sprite = BattleBillboard.Read(Ff7BattleEffectModel.ReadMember(MagicArchive(), ZeroDirectory, $"bomb_{i + 1}.s"));
            frames[i] = sprite[0];
        }
        return new(frames, [texture], _ => 0, TriangleBlend.Add);
    }
}
