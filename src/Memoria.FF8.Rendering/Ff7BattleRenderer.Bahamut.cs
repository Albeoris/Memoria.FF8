using System.Collections.Immutable;
using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private const string BahamutDirectory = "ff7/data/battle/summon/vahamut/";
    private Ff7BattleEffectModel?[]? bahamutModels;
    private Ff7BattleBillboardRenderer?[]? bahamutSprites;
    private ImmutableArray<Vector3> bahamutSkyShape;
    private Vector3[]? bahamutSkyPositions;

    private void DrawBahamut(ITriangleRenderer renderer, Ff7BattlePrimaryBahamutModelDraw draw, CameraView view)
    {
        if (draw.Scale == 0 || draw.Fade >= 4096)
        {
            return;
        }
        bahamutModels ??= new Ff7BattleEffectModel?[28];
        Ff7BattleEffectModel model = bahamutModels[draw.Resource] ??= LoadBahamutModel(draw.Resource);
        Matrix4x4 scale = Matrix4x4.CreateScale(draw.Scale / 4096f, (draw.Height ?? draw.Scale) / 4096f, (draw.Depth ?? draw.Scale) / 4096f);
        Matrix4x4 transform = scale * BattleRigidPose.Rotation(draw.Rotation);
        if (draw.Resource is 5 or 27)
        {
            transform *= CameraFacingBasis(view);
        }
        if (draw.Yaw != 0)
        {
            transform *= Matrix4x4.CreateScale(-1, 1, -1);
        }
        transform.Translation = new(draw.Position.X, draw.Position.Y, draw.Position.Z);
        ReadOnlyMemory<Vector3> positions = draw.Resource == 2 ? BahamutSkyPositions(model, draw.Frame, transform, view) : default;
        byte weight = (byte)(255 - (draw.Fade * 255 >> 12));
        DrawModel(renderer, model.Mesh, model.Textures, transform, view, BeginEffectMaterial(), colorBlend: new(0, 0, 0, weight), cameraPositions: positions, effectBlendMode: draw.Resource == 2 && draw.Position.Y == -20100 ? 4 : 1);
    }

    private ReadOnlyMemory<Vector3> BahamutSkyPositions(Ff7BattleEffectModel model, int frame, Matrix4x4 transform, CameraView view)
    {
        if (bahamutSkyPositions is null)
        {
            bahamutSkyShape = Ff7PcExecutableData.LoadBattleBahamutSky(EffectInstallation());
            if (model.Mesh.Vertices.Count != bahamutSkyShape.Length)
            {
                throw new InvalidDataException("Bahamut sky deformation does not match the selected mesh.");
            }
            bahamutSkyPositions = new Vector3[bahamutSkyShape.Length];
        }
        float weight = frame / 40f;
        for (int i = 0; i < bahamutSkyShape.Length; i++)
        {
            Vector3 local = Vector3.Lerp(model.Mesh.Vertices[i], bahamutSkyShape[i], weight);
            bahamutSkyPositions[i] = view.Transform(Vector3.Transform(local, transform));
        }
        return bahamutSkyPositions;
    }

    private Ff7BattleEffectModel LoadBahamutModel(int resource)
    {
        string file = resource switch
        {
            2 => "sky_a.rsd",
            3 => "wind_1.rsd",
            4 => "wind_2.rsd",
            5 => "circle_1.rsd",
            6 => "bress_1.rsd",
            7 => "bress_2.rsd",
            8 => "ring_1.rsd",
            9 => "exp_1.rsd",
            26 => "ring_2.rsd",
            27 => "light_1.rsd",
            _ => throw new InvalidDataException("Unknown Bahamut model.")
        };
        return Ff7BattleEffectModel.Read(MagicArchive(), BahamutDirectory, file, 200);
    }

    private void DrawBahamut(ITriangleRenderer renderer, Ff7BattlePrimaryBahamutSpriteDraw draw, CameraView view)
    {
        if (draw.Light <= 0)
        {
            return;
        }
        bahamutSprites ??= new Ff7BattleBillboardRenderer?[26];
        Ff7BattleBillboardRenderer sprite = bahamutSprites[draw.Resource] ??= LoadBahamutSprite(draw.Resource);
        Ff7BattleParticlePoint p = draw.Position;
        Vector3 position = SpriteAnchor(p.X, p.Y, p.Z, draw.Resource >= 10 ? -256 : 0, view);
        sprite.Draw(renderer, 0, position, view.Width, view.Height, view.Focal, draw.Scale / 4096f, brightness: draw.Light / 128f);
    }

    private Ff7BattleBillboardRenderer LoadBahamutSprite(int resource)
    {
        string name = resource < 2 ? $"flash_{resource + 1}" : $"bomb_{resource - 9}";
        PcTexture texture = ReadMagicTexture(MagicArchive(), (resource == 10 ? BahamutDirectory : "") + name + ".tex");
        var frames = BattleBillboard.Read(Read(MagicArchive(), name + ".s"));
        if (frames is not [[var quad]] || quad.Width > texture.Width || quad.Height > texture.Height)
        {
            throw new InvalidDataException("Invalid Bahamut sprite page.");
        }
        // Each atlas cell is stored as a separate PC texture, including its palette.
        return new([[quad with { U = 0, V = 0 }]], [texture], _ => 0, TriangleBlend.Add);
    }

    private static void DrawBahamut(ITriangleRenderer renderer, Ff7BattlePrimaryBahamutRaysDraw draw, CameraView view)
    {
        TriangleMaterial material = new(null, TriangleBlend.Add, TriangleDepthComparison.GreaterEqual, false);
        Vector3 center = new(draw.Center.X, draw.Center.Y, draw.Center.Z);
        int weight = Ff7BattlePrimaryEffects.BahamutRayWeight(draw.Frame);
        foreach (Ff7BattleBahamutRay ray in draw.Rays)
        {
            Vector3 axis = new Vector3(ray.Direction.X, ray.Direction.Y, ray.Direction.Z) / 4096;
            int length = ray.Radius - ray.Radius / 10 * (draw.Frame + 1);
            Vector3 a = view.Transform(center + axis * length);
            Vector3 b = view.Transform(center + axis * (length + ((4096 - weight) * 500 >> 12)));
            Vector3 side = new Vector3(a.Y - b.Y, b.X - a.X, 0);
            if (side.LengthSquared() < 0.001f)
            {
                continue;
            }
            side = Vector3.Normalize(side) * MathF.Max(1, a.Z / view.Focal) * 0.5f;
            Vector4 inner = new(1, 1, 0, 1);
            Vector4 outer = new(0.5f, 0.5f, 0, 1);
            CameraSpaceVertex left = new(a - side, default, inner);
            CameraSpaceVertex right = new(a + side, default, inner);
            CameraSpaceVertex farLeft = new(b - side, default, outer);
            CameraSpaceVertex farRight = new(b + side, default, outer);
            CameraSpaceTriangleSubmission.Draw(renderer, left, right, farLeft, view.Width, view.Height, view.Focal, material);
            CameraSpaceTriangleSubmission.Draw(renderer, right, farRight, farLeft, view.Width, view.Height, view.Focal, material);
        }
    }
}
