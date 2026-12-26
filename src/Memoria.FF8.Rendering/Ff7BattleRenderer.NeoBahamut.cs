using System.Numerics;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private const string NeoDirectory = "ff7/data/battle/summon/vahamut2/";
    private Ff7BattleEffectModel?[]? neoModels;
    private Ff7BattleBillboardRenderer?[]? neoSprites;
    private Ff7BattleExplosionMesh? neoSurface;
    private PixelImage? neoPage;
    private Ff7BattleSummonSpace neoSpace;

    private Ff7BattlePrimaryNeoBahamutTerrainDraw? PrepareNeoBahamutCapture(ITriangleRenderer renderer, Ff7BattlePrimaryState? primary)
    {
        if (primary is not null)
        {
            foreach (var packet in primary.Draws)
            {
                if (packet is not Ff7BattlePrimaryNeoBahamutTerrainDraw ground)
                {
                    continue;
                }
                if (neoPage is null || neoSpace != ground.Space)
                {
                    int sign = ground.Space.Sign;
                    neoSpace = ground.Space;
                    neoPage = CaptureArenaPage(renderer, new(0, -8192, -sign * ground.Space.TargetZ), new(0.25f * sign, 0, 0), new(0, 0, 0.5f * sign), depth: 1);
                }
                return ground;
            }
        }
        neoPage = null;
        return null;
    }

    private void DrawNeoBahamut(ITriangleRenderer renderer, Ff7BattlePrimaryNeoBahamutDraw draw, CameraView view)
    {
        if (draw.Scale == 0 || draw.Fade >= 4096)
        {
            return;
        }
        var p = draw.Position;
        Vector3 position = new(p.X, p.Y, p.Z);
        int resource = draw.Resource;
        if (resource == 20)
        {
            Vector4 edge = draw.Depth == 10 ? new(1, 1, 0.25f, 1) : new(0.5f, 1, 1, 1);
            DrawBahamutRay(renderer, position, draw.Rotation.Z, draw.Scale / 4096f * (1 - draw.Fade / 4096f), edge, view);
            return;
        }
        if (resource >= 16)
        {
            neoSprites ??= new Ff7BattleBillboardRenderer?[4];
            var sprite = neoSprites[resource - 16] ??= LoadNeoSprite(resource);
            var anchor = SpriteAnchor(p.X, p.Y, p.Z, resource is 16 or 19 ? -1000 : 0, view);
            sprite.Draw(renderer, draw.Frame, anchor, view.Width, view.Height, view.Focal, draw.Scale / 4096f, brightness: 1 - draw.Fade / 4096f, opacity: resource == 18 ? 0.5f : 1);
            return;
        }
        // The opaque and translucent descriptors share geometry and texture bindings.
        int index = resource switch
        {
            6 or 8 or 10 or 12 => resource - 1,
            _ => resource
        };
        neoModels ??= new Ff7BattleEffectModel?[16];
        var model = neoModels[index] ??= LoadNeoModel(index);
        var transform = Matrix4x4.CreateScale(draw.Scale / 4096f, (draw.Height ?? draw.Scale) / 4096f, (draw.Depth ?? draw.Scale) / 4096f) * BattleRigidPose.Rotation(draw.Rotation);
        if (resource is 1 or 2)
        {
            transform *= CameraFacingBasis(view);
        }
        if (draw.Yaw != 0)
        {
            transform *= Matrix4x4.CreateScale(-1, 1, -1);
        }
        transform.Translation = position;
        if (resource == 4)
        {
            // The foreground mask has its own camera-space matrix.
            view = view with { Position = Vector3.Zero, Right = Vector3.UnitX, Up = Vector3.UnitY, Forward = Vector3.UnitZ };
            transform.Translation = new(0, 370, 768);
        }
        int blend = resource is 5 or 7 or 9 or 11 or 13 ? 4 : 1;
        DrawModel(renderer, model.Mesh, model.Textures, transform, view, BeginEffectMaterial(), colorBlend: new(0, 0, 0, Ff7BattleStageFade.Alpha((short)draw.Fade)), effectBlendMode: blend);
    }

    private Ff7BattleEffectModel LoadNeoModel(int index)
    {
        string filename = index switch
        {
            0 => "bress_1.rsd",
            1 => "flash_1.rsd",
            2 => "flash_2.rsd",
            3 => "line_1.rsd",
            4 => "mask.rsd",
            5 => "rock_1.rsd",
            7 => "rock_2.rsd",
            9 => "rock_3.rsd",
            11 => "sky_a.rsd",
            13 => "sky_b.rsd",
            14 => "sky_c.rsd",
            15 => "sonic_1.rsd",
            _ => throw new InvalidDataException("Unknown Neo Bahamut mesh.")
        };
        int scale = index switch
        {
            3 or 11 or 13 or 14 => 500,
            4 => 220,
            _ => 200
        };
        return Ff7BattleEffectModel.Read(MagicArchive(), NeoDirectory, filename, scale);
    }

    private Ff7BattleBillboardRenderer LoadNeoSprite(int index)
    {
        if (index == 18)
        {
            return LoadSharedHitmarkBillboard(NeoDirectory + "smoke.s", 8, TriangleBlend.AlphaAdd);
        }
        string texture = index switch
        {
            16 => "vaha2_1.tex",
            19 => "vaha2_n.tex",
            _ => "vaha2_00.tex"
        };
        string name = index switch
        {
            17 => "tama1.s",
            _ => "elec_1.s"
        };
        var sprite = BattleBillboard.Read(Read(MagicArchive(), NeoDirectory + name));
        return new(sprite, [ReadMagicTexture(MagicArchive(), texture)], _ => 0, TriangleBlend.Add);
    }

    private static void DrawBahamutRay(ITriangleRenderer renderer, Vector3 position, int roll, float scale, Vector4 edge, CameraView view)
    {
        var center = view.Transform(position);
        float angle = roll * (MathF.Tau / 4096);
        (float sin, float cos) = MathF.SinCos(angle);
        Vector3 axis = new(cos, sin, 0);
        Vector3 side = new(-sin, cos, 0);
        float width = 50 * scale;
        Vector4 tint = Vector4.One;
        CameraSpaceVertex source = new(center, default, tint);
        Vector3 end = center + axis * 400;
        CameraSpaceVertex left = new(end - side * width, default, edge);
        CameraSpaceVertex right = new(end + side * width, default, edge);
        TriangleMaterial material = new(null, TriangleBlend.Add, TriangleDepthComparison.GreaterEqual, false);
        CameraSpaceTriangleSubmission.Draw(renderer, source, left, right, view.Width, view.Height, view.Focal, material);
    }

    private static void DrawNeoSky(ITriangleRenderer renderer, CameraView view, int targetZ, Ff7BattleNeoSky sky)
    {
        DrawScreenPulse(renderer, 0, sky.Green, sky.Blue, view, 255);
        if (sky.Glow is not byte intensity)
        {
            return;
        }

        // The aligned basis preserves vertical tilt and places the horizon along the camera heading.
        Vector3 heading = new(view.Forward.X, 0, view.Forward.Z);
        if (heading.LengthSquared() == 0)
        {
            return;
        }
        Vector3 center = new Vector3(0, 0, targetZ) + Vector3.Normalize(heading) * (9000 * 3.5f);
        float horizon = Project(1428);
        Vector4 dark = new(0, 0, 0, 1);
        Vector4 light = new(new Vector3(intensity / 255f), 1);
        TriangleMaterial material = new(null, TriangleBlend.Add, TriangleDepthComparison.Always, false);
        Strip(Project(-72), dark, horizon, light);
        Strip(horizon, light, Project(2628), dark);

        float Project(int y)
        {
            Vector3 point = view.Transform(center + Vector3.UnitY * (y * 3.5f));
            return point.Z > 0 ? MathF.Truncate(view.Height * 0.5f - view.Focal * point.Y / point.Z) : 0;
        }

        void Strip(float top, Vector4 upper, float bottom, Vector4 lower)
        {
            TriangleVertex a = new(new(0, top), 0, 1, default, upper);
            TriangleVertex b = new(new(view.Width, top), 0, 1, default, upper);
            TriangleVertex c = new(new(0, bottom), 0, 1, default, lower);
            TriangleVertex d = new(new(view.Width, bottom), 0, 1, default, lower);
            renderer.Draw(a, b, c, material);
            renderer.Draw(b, d, c, material);
        }
    }

    private void DrawNeoGround(ITriangleRenderer renderer, Ff7BattlePrimaryNeoBahamutTerrainDraw draw, CameraView view)
    {
        if (draw.Sky is { } sky)
        {
            DrawNeoSky(renderer, view, draw.Space.TargetZ, sky);
        }
        var mesh = neoSurface ??= Ff7PcExecutableData.LoadBattleNeoBahamutGround(EffectInstallation());
        PixelImage page = neoPage ?? throw new InvalidOperationException("Neo Bahamut requires a captured arena.");
        int frame = draw.Frame;
        int sign = draw.Space.Sign;
        int y = frame switch
        {
            < 45 => -(frame + 1) * 111,
            < 145 => -(frame - 44) * 200,
            _ => 0
        };
        int x = frame is >= 420 and < 465 ? (frame & 1) == 0 ? 30 : -30 : 0;
        Matrix4x4 ground = Matrix4x4.Identity;
        if (frame is >= 465 and < 495)
        {
            int elapsed = frame - 465;
            int progress = elapsed * 4096 / 30;
            ground = BattleRigidPose.Rotation(new((short)(-64 * progress >> 12), 0, (short)(128 * progress >> 12)));
            x = (elapsed & 1) == 0 ? -50 : 50;
            y = elapsed * 30;
            ground.Translation = new(x, y, y);
        }
        else if (frame >= 495)
        {
            ground = Matrix4x4.CreateScale(1 / 16f);
            ground.Translation = new(-5000, -20000, 0);
        }
        else
        {
            ground.Translation = new(x, y, 0);
        }
        ground *= Matrix4x4.CreateScale(sign, 1, sign);
        ground.Translation += new Vector3(0, 0, draw.Space.TargetZ);
        TriangleMaterial material = new(page, TriangleBlend.Replace, TriangleDepthComparison.GreaterEqual, true, Sampler: TriangleSampler.PointClamp);
        if (frame >= 465 && draw.Fragments.Length != mesh.Faces.Length)
        {
            throw new InvalidDataException("Neo Bahamut fragment count differs from the arena surface.");
        }
        for (int i = 0; i < mesh.Faces.Length; i++)
        {
            var face = mesh.Faces[i];
            Matrix4x4 world = ground;
            if (frame >= 465)
            {
                Vector3 sum = mesh.Vertices[face.A.Index] + mesh.Vertices[face.B.Index] + mesh.Vertices[face.C.Index];
                Vector3 center = face.Quad ? (sum + mesh.Vertices[face.D.Index]) / 4 : sum / 3;
                if (!NeoFragmentTransform(ref world, center, draw.Fragments[i], frame - 465))
                {
                    continue;
                }
            }
            CameraSpaceVertex a = Corner(face.A, world);
            CameraSpaceVertex b = Corner(face.B, world);
            CameraSpaceVertex c = Corner(face.C, world);
            CameraSpaceTriangleSubmission.Draw(renderer, a, b, c, view.Width, view.Height, view.Focal, material);
            if (face.Quad)
            {
                CameraSpaceTriangleSubmission.Draw(renderer, b, Corner(face.D, world), c, view.Width, view.Height, view.Focal, material);
            }
        }

        CameraSpaceVertex Corner(Ff7BattleExplosionCorner v, Matrix4x4 world)
        {
            Vector3 position = view.Transform(Vector3.Transform(mesh.Vertices[v.Index], world));
            return new(position, new((v.U - 127.5f) / page.Width, (v.V + 0.5f) / page.Height), Vector4.One);
        }
    }

    private static bool NeoFragmentTransform(ref Matrix4x4 world, Vector3 center, Ff7BattleNeoFragment fragment, int frame)
    {
        int count = frame + 1 - Math.Max(0, ((int)center.Z + 4500) * 45 / 9000);
        if (count <= 0)
        {
            return true;
        }
        int x = (int)center.X;
        int y = (int)center.Y;
        int z = (int)center.Z;
        int dx = x * fragment.Speed >> 12;
        int dy = (y - 1000) * fragment.Speed >> 12;
        int dz = fragment.Fall;
        for (int i = 0; i < count; i++)
        {
            if (z >= 25000)
            {
                return false;
            }
            x += dx;
            y += dy;
            z += dz;
            dx = dx * 3968 >> 12;
            dy = dy * 3968 >> 12;
            dz = (dz * 3968 >> 12) + 50;
        }
        var rotation = BattleRigidPose.Rotation(new((short)(18 * count), (short)(564 * count), (short)(1110 * count)));
        world = Matrix4x4.CreateTranslation(-center) * rotation * Matrix4x4.CreateTranslation(x, y, z) * world;
        return true;
    }
}
