using System.Numerics;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private const string TypoonDirectory = "ff7/data/battle/summon/tupon/";
    private Ff7BattleEffectModel?[]? typoonModels;
    private Ff7BattleBillboardRenderer?[]? typoonSprites;
    private Ff7BattleExplosionMesh?[]? typoonRocks;
    private PixelImage? typoonUpper;
    private PixelImage? typoonLower;
    private PixelImage? typoonArena;
    private Ff7BattleSummonSpace typoonSpace;

    private static CameraView RotateTypoonView(CameraView view, Ff7BattlePrimaryState? primary)
    {
        if (primary is null || primary.Draws.Count == 0)
        {
            return view;
        }
        for (int i = 0; i < primary.Slots.Count; i++)
        {
            if (primary.Slots[i] is not Ff7BattlePrimaryTypoon { Age: >= 285 and <= 404 } main)
            {
                continue;
            }
            // In addition to moving the camera endpoints, the world matrix rotates about the origin.
            // Express the camera basis in that local frame so every participating layer rolls together.
            int pitch = Ff7BattlePrimaryEffects.TypoonPitch(main.Age - 1);
            Matrix4x4 inverse = BattleRigidPose.Rotation(new((short)-pitch, 0, 0));
            return view with
            {
                Position = Vector3.Transform(view.Position, inverse),
                Right = Vector3.TransformNormal(view.Right, inverse),
                Up = Vector3.TransformNormal(view.Up, inverse),
                Forward = Vector3.TransformNormal(view.Forward, inverse)
            };
        }
        return view;
    }

    private void PrepareTypoonCapture(ITriangleRenderer renderer, Ff7BattlePrimaryState? primary)
    {
        if (primary is not null)
        {
            foreach (var slot in primary.Slots)
            {
                if (slot is Ff7BattlePrimaryTypoon { Age: >= 155 and <= 408 } main)
                {
                    Capture(main.Space);
                    return;
                }
            }
            foreach (var draw in primary.Draws)
            {
                if (draw is Ff7BattlePrimaryTypoonDebrisDraw bank && Array.Exists(bank.Bank, p => p.Kind is >= 1 and <= 3))
                {
                    Capture(bank.Space);
                    return;
                }
            }
        }
        typoonArena = null;

        void Capture(Ff7BattleSummonSpace space)
        {
            if (typoonArena is null || typoonSpace != space)
            {
                float scale = -0.125f * space.Sign;
                var origin = space.World(new Vector3(0, -65536, 7000));
                typoonArena = CaptureArenaPage(renderer, origin, new(scale, 0, 0), new(0, 0, scale), depth: 0.125f, width: 256);
                typoonSpace = space;
            }
        }
    }

    private Ff7BattleBillboardRenderer TypoonSprite(int resource)
    {
        typoonSprites ??= new Ff7BattleBillboardRenderer?[17];
        if (typoonSprites[resource - 4] is { } cached)
        {
            return cached;
        }
        var magic = MagicArchive();
        string name = resource == 20 ? "smoke_a" : $"smoke_{resource - 3}";
        string path = magic.Find(TypoonDirectory + name + ".tex").Count == 1 ? TypoonDirectory + name : name;
        var texture = ReadMagicTexture(magic, path + ".tex");
        var frames = BattleBillboard.Read(Ff7BattleEffectModel.ReadMember(magic, TypoonDirectory, name + ".s"));
        if (frames.Count != (resource == 20 ? 8 : 1))
        {
            throw new InvalidDataException("Invalid FFVII Typoon smoke sheet.");
        }
        // The cropped smoke pages begin one or two rows above the sprite origin.
        // Keep the 64-pixel quad and let the existing point-clamp sampler repeat the bottom row.
        int bottomAllowance = resource < 12 ? 1 : resource < 20 ? 2 : 0;
        return typoonSprites[resource - 4] = new(frames, [texture], _ => 0, TriangleBlend.Add, nativePageOrigin: true, bottomAllowance: bottomAllowance);
    }

    private void DrawTypoon(ITriangleRenderer renderer, Ff7BattlePrimaryTypoonDraw draw, CameraView view)
    {
        int resource = draw.Resource;
        var p = draw.Position;
        Vector3 position = new(p.X, p.Y, p.Z);
        if (resource is >= 4 and <= 20)
        {
            TypoonSprite(resource).Draw(renderer, draw.Frame, view.Transform(position), view.Width, view.Height, view.Focal, draw.Scale / 4096f);
            return;
        }
        if (resource is 25 or 26)
        {
            byte shade = resource == 25 ? (byte)(draw.Weight * 255 >> 12) : (byte)draw.Weight;
            DrawScreenPulse(renderer, shade, shade, shade, view);
            return;
        }
        string name = resource switch
        {
            0 => "eye_1.rsd",
            1 => "sky_1.rsd",
            2 => "wind_1.rsd",
            3 => "wind_2.rsd",
            _ => throw new InvalidDataException("Unknown FFVII Typoon model.")
        };
        typoonModels ??= new Ff7BattleEffectModel?[4];
        var model = typoonModels[resource] ??= Ff7BattleEffectModel.Read(MagicArchive(), TypoonDirectory, name, vertexScale: 200);
        byte alpha = Ff7BattleStageFade.Alpha((short)draw.Weight);
        if (resource == 0)
        {
            DrawCameraEffectModel(renderer, view, model, Matrix4x4.CreateScale(draw.Scale / 4096f), view.Transform(position), alpha, 1);
            return;
        }
        var transform = draw.Basis?.Matrix ?? Matrix4x4.CreateRotationY(draw.Frame * 16 * (MathF.Tau / 4096)) * Matrix4x4.CreateScale(draw.Scale / 4096f);
        transform.Translation = position;
        // The horizontal sky disk faces away from the rolling camera and does not request culling.
        DrawModel(renderer, model.Mesh, model.Textures, transform, view, BeginEffectMaterial(cull: resource != 1), colorBlend: new(0, 0, 0, alpha), effectBlendMode: resource == 1 ? null : 1);
    }

    private void DrawTypoon(ITriangleRenderer renderer, Ff7BattlePrimaryTypoonFunnelDraw draw, CameraView view)
    {
        typoonUpper ??= Ff7TextureDecoder.Decode(ReadMagicTexture(MagicArchive(), "tupon1r.tex"));
        typoonLower ??= Ff7TextureDecoder.Decode(ReadMagicTexture(MagicArchive(), "tupon2r.tex"));
        Vector4 tint = new(new Vector3(draw.Brightness / 128f), 1);
        Span<Vector3> bank = stackalloc Vector3[32];
        for (int ring = 0; ring < draw.Rings.Length; ring++)
        {
            int row = (ring & 1) * 16;
            int previous = 16 - row;
            for (int i = 0; i < 16; i++)
            {
                var point = draw.Point(ring, i);
                bank[row + i] = view.Transform(new(point.X, point.Y, point.Z));
            }
            if (ring == 0)
            {
                continue;
            }
            TriangleMaterial material = new(ring < 8 ? typoonLower : typoonUpper, TriangleBlend.Add, TriangleDepthComparison.GreaterEqual, false, Sampler: TriangleSampler.PointClamp);
            int y = (ring - 1) & 7;
            float v0 = (112.5f - 16 * y) / 128;
            float v1 = (127.5f - 16 * y) / 128;
            for (int i = 0; i < 16; i++)
            {
                int next = (i + 1) & 15;
                int x = i & 7;
                float u0 = (x < 4 ? x * 16 + 0.5f : (8 - x) * 16 - 0.5f) / 64;
                float u1 = u0 + (x < 4 ? 15f : -15f) / 64;
                CameraSpaceVertex a = new(bank[row + i], new(u0, v0), tint);
                CameraSpaceVertex b = new(bank[row + next], new(u1, v0), tint);
                CameraSpaceVertex c = new(bank[previous + i], new(u0, v1), tint);
                CameraSpaceVertex d = new(bank[previous + next], new(u1, v1), tint);
                CameraSpaceTriangleSubmission.Draw(renderer, a, b, c, view.Width, view.Height, view.Focal, material);
                CameraSpaceTriangleSubmission.Draw(renderer, b, d, c, view.Width, view.Height, view.Focal, material);
            }
        }
    }

    private void DrawTypoon(ITriangleRenderer renderer, Ff7BattlePrimaryTypoonDebrisDraw draw, CameraView view)
    {
        typoonRocks ??= new Ff7BattleExplosionMesh?[3];
        Span<Vector3> bank = stackalloc Vector3[12];
        TriangleMaterial material = new(typoonArena, TriangleBlend.Replace, TriangleDepthComparison.GreaterEqual, true, Sampler: TriangleSampler.PointClamp);
        foreach (ref readonly var particle in draw.Bank.AsSpan())
        {
            if (particle.Kind == 0)
            {
                continue;
            }
            if (particle.Kind >= 4)
            {
                var point = particle.Kind == 4 ? draw.Space.World(particle.Position) : particle.Position;
                var position = OffsetTowardCamera(view.Transform(new(point.X, point.Y, point.Z)), 1000);
                TypoonSprite(20).Draw(renderer, particle.Age, position, view.Width, view.Height, view.Focal, particle.Scale / 4096f);
                continue;
            }
            if (typoonArena is null)
            {
                throw new InvalidOperationException("FFVII Typoon lost its arena capture.");
            }
            int index = particle.Kind - 1;
            var mesh = typoonRocks[index] ??= Ff7PcExecutableData.LoadBattleTypoonRock(EffectInstallation(), index);
            var matrix = particle.RockTransform(draw.Space);
            for (int i = 0; i < bank.Length; i++)
            {
                bank[i] = view.Transform(Vector3.Transform(mesh.Vertices[i], matrix));
            }
            foreach (var face in mesh.Faces)
            {
                CameraSpaceVertex a = Corner(bank[face.A.Index], face.A, particle.U, particle.V);
                CameraSpaceVertex b = Corner(bank[face.B.Index], face.B, particle.U, particle.V);
                CameraSpaceVertex c = Corner(bank[face.C.Index], face.C, particle.U, particle.V);
                CameraSpaceTriangleSubmission.Draw(renderer, a, b, c, view.Width, view.Height, view.Focal, material, cull: true, clockwiseFront: true);
            }
        }

        static CameraSpaceVertex Corner(Vector3 point, Ff7BattleExplosionCorner corner, int u, int v)
        {
            Vector2 uv = new((corner.U + u - 127.5f) / 128, (corner.V + v + 0.5f) / 128);
            return new(point, uv, new(new Vector3(corner.Red / 128f), 1));
        }
    }

    private static void DrawTypoon(ITriangleRenderer renderer, Ff7BattlePrimaryTypoonHolesDraw draw, CameraView view)
    {
        TriangleMaterial material = new(null, TriangleBlend.Replace, TriangleDepthComparison.GreaterEqual, true);
        Span<CameraSpaceVertex> vertices = stackalloc CameraSpaceVertex[6];
        for (int i = 0; i < draw.Vertices.Length; i += vertices.Length)
        {
            for (int j = 0; j < vertices.Length; j++)
            {
                var p = draw.Space.World(draw.Vertices[i + j]);
                vertices[j] = new(view.Transform(new(p.X, p.Y, p.Z)), default, new(0, 0, 0, 1));
            }
            for (int j = 1; j < 5; j++)
            {
                CameraSpaceTriangleSubmission.Draw(renderer, vertices[0], vertices[j], vertices[j + 1], view.Width, view.Height, view.Focal, material);
            }
        }
    }
}
