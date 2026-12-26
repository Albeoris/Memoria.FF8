using System.Collections.Immutable;
using System.Numerics;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private const string KjataDirectory = "ff7/data/battle/summon/kjata/";
    private Ff7BattleEffectModel?[]? kjataModels;
    private ImmutableArray<Ff7BattleKjataFace> kjataFaces;
    private Ff7BattleBillboardRenderer? kjataSpark;
    private Ff7BattleBillboardRenderer? kjataExplosion;
    private PcTexture? kjataPage;
    private PixelImage? kjataLightning;
    private PixelImage? kjataIce;
    private PixelImage? kjataGround;
    private Ff7BattleSummonSpace kjataGroundSpace;

    private Ff7BattlePrimaryKjataGroundDraw? PrepareKjataCapture(ITriangleRenderer renderer, Ff7BattlePrimaryState? primary)
    {
        if (primary is not null)
        {
            for (int i = 0; i < primary.Draws.Count; i++)
            {
                if (primary.Draws[i] is not Ff7BattlePrimaryKjataGroundDraw ground)
                {
                    continue;
                }
                if (kjataGround is null || kjataGroundSpace != ground.Space)
                {
                    float scale = 0.25f * ground.Space.Sign;
                    Vector3 origin = ground.Space.World(new Vector3(0, -49152, -5000));
                    kjataGround = CaptureArenaPage(renderer, origin, new(scale, 0, 0), new(0, 0, scale), width: 256);
                    kjataGroundSpace = ground.Space;
                }
                return ground;
            }
        }
        kjataGround = null;
        return null;
    }

    private void DrawKjata(ITriangleRenderer renderer, Ff7BattlePrimaryKjataGroundDraw draw, CameraView view)
    {
        if (draw.Age < 13)
        {
            return;
        }
        PixelImage texture = kjataGround ?? throw new InvalidOperationException("FFVII Kjata requires a terrain capture.");
        TriangleMaterial material = new(texture, TriangleBlend.Replace, TriangleDepthComparison.Always, true, Sampler: TriangleSampler.PointClamp);
        Span<CameraSpaceVertex> vertices = stackalloc CameraSpaceVertex[32];
        for (int ring = 0; ring <= 32; ring++)
        {
            int current = (ring & 1) * 16;
            int previous = 16 - current;
            int radius = Math.Min(127, ring * 4);
            int height = draw.RingHeight(ring);
            for (int sector = 0; sector < 16; sector++)
            {
                (int sine, int cosine) = WhirlsandDirections[sector];
                int x = radius * 96 * sine >> 12;
                int z = -5000 + (-radius * 96 * cosine >> 12);
                int u = 128 + (radius * sine >> 12);
                int v = 128 + (radius * cosine >> 12);
                Vector3 point = draw.Space.World(new Vector3(x, height, z));
                vertices[current + sector] = new(view.Transform(point), new(u / 256f, v / 256f));
            }
            if (ring == 0)
            {
                continue;
            }
            for (int sector = 0; sector < 16; sector++)
            {
                int next = (sector + 1) & 15;
                var a = vertices[previous + sector];
                var b = vertices[previous + next];
                var c = vertices[current + sector];
                var d = vertices[current + next];
                CameraSpaceTriangleSubmission.Draw(renderer, a, b, c, view.Width, view.Height, view.Focal, material);
                CameraSpaceTriangleSubmission.Draw(renderer, b, d, c, view.Width, view.Height, view.Focal, material);
            }
        }
    }

    private void DrawKjata(ITriangleRenderer renderer, Ff7BattlePrimaryKjataTrailDraw draw, CameraView view)
    {
        var explosion = KjataExplosion();
        foreach (var ember in draw.Embers)
        {
            var point = draw.Space.World(ember.Position);
            explosion.Draw(renderer, 16 - ember.Life, view.Transform(new(point.X, point.Y, point.Z)), view.Width, view.Height, view.Focal, 2.5f, opacity: 128f / 255);
        }
    }

    private Ff7BattleBillboardRenderer KjataExplosion()
    {
        if (kjataExplosion is not null)
        {
            return kjataExplosion;
        }
        var magic = MagicArchive();
        kjataPage ??= ReadMagicTexture(magic, "kujata00.tex");
        var frames = new IReadOnlyList<BattleBillboardQuad>[16];
        for (int i = 0; i < frames.Length; i++)
        {
            frames[i] = BattleBillboard.Read(Read(magic, $"exp{i + 1}.s")).Single();
        }
        kjataExplosion = new(frames, [kjataPage, ReadMagicTexture(magic, "kujata01.tex")], page => (page & 15) - 12, TriangleBlend.AlphaAdd);
        return kjataExplosion;
    }

    private Ff7BattleEffectModel KjataModel(int resource)
    {
        kjataModels ??= new Ff7BattleEffectModel?[7];
        string name = resource switch
        {
            0 => "bomb_1.rsd",
            1 => "fire_1.rsd",
            2 => "fire_2.rsd",
            3 => "flash_1.rsd",
            4 => "line_1.rsd",
            5 => "line_2.rsd",
            6 => "sonic_1.rsd",
            _ => throw new InvalidDataException("Unknown Kjata model.")
        };
        return kjataModels[resource] ??= Ff7BattleEffectModel.Read(MagicArchive(), KjataDirectory, name, vertexScale: 200);
    }

    private void DrawKjata(ITriangleRenderer renderer, Ff7BattlePrimaryKjataDraw draw, CameraView view)
    {
        if (draw.Scale == 0 || draw.Fade >= 4096)
        {
            return;
        }
        Vector3 position = new(draw.Position.X, draw.Position.Y, draw.Position.Z);
        float scale = draw.Scale / 4096f;
        if (draw.Resource == 23)
        {
            kjataSpark ??= LoadSharedHitmarkBillboard(KjataDirectory + "jo_c01.s", 8, TriangleBlend.AlphaAdd);
            kjataSpark.Draw(renderer, draw.Frame, OffsetTowardCamera(view.Transform(position), draw.DepthOffset), view.Width, view.Height, view.Focal, scale, opacity: 128f / 255);
            return;
        }
        if (draw.Resource is >= 7 and <= 22)
        {
            int frame = draw.Resource switch
            {
                7 => 0,
                < 15 => draw.Resource + 1,
                _ => draw.Resource - 14
            };
            KjataExplosion().Draw(renderer, frame, view.Transform(position), view.Width, view.Height, view.Focal, scale, opacity: 128f / 255);
            return;
        }
        var model = KjataModel(draw.Resource);
        byte weight = Ff7BattleStageFade.Alpha((short)draw.Fade);
        var transform = Matrix4x4.CreateScale(scale, (draw.VerticalScale ?? draw.Scale) / 4096f, (draw.DepthScale ?? draw.Scale) / 4096f);
        if (draw.Basis is null)
        {
            Vector3 center = draw.Camera ? new(position.X, -position.Y, position.Z) : view.Transform(position);
            DrawCameraEffectModel(renderer, view, model, transform, center, weight, 1, cull: false);
            return;
        }
        transform *= draw.Basis.Matrix;
        transform.Translation = position;
        DrawModel(renderer, model.Mesh, model.Textures, transform, view, BeginEffectMaterial(), colorBlend: new(0, 0, 0, weight), effectBlendMode: 1);
    }

    private void DrawKjata(ITriangleRenderer renderer, Ff7BattlePrimaryKjataFieldDraw draw, CameraView view)
    {
        TriangleMaterial lightning = default;
        Span<int> indices = stackalloc int[150];
        if (draw.Age < 80)
        {
            kjataPage ??= ReadMagicTexture(MagicArchive(), "kujata00.tex");
            kjataLightning ??= Ff7TextureDecoder.Decode(kjataPage, paletteOverride: 0);
            lightning = new(kjataLightning, TriangleBlend.Add, TriangleDepthComparison.GreaterEqual, false, Sampler: TriangleSampler.PointClamp);
            int count = 0;
            for (int i = 0; i < draw.Points.Length; i++)
            {
                var point = draw.Points[i];
                if (point.Parent == 0)
                {
                    continue;
                }
                if (draw.Age >= 50)
                {
                    indices[count++] = i;
                    continue;
                }
                var parent = draw.Points[point.Parent];
                CameraSpaceVertex Vertex(Ff7BattleKjataPoint node, int x, int y)
                {
                    Vector3 position = new(node.X - point.Width / 2 + x * point.Width, node.Y, node.Z);
                    Vector2 uv = new((point.Tile & 3) * 64 + x * 63 + 0.5f, (point.Tile & 4) * 16 + y * 63 + 0.5f);
                    return new(view.Transform(draw.Space.World(position)), uv / 256);
                }
                var a = Vertex(parent, 0, 0);
                var b = Vertex(parent, 1, 0);
                var c = Vertex(point, 0, 1);
                var d = Vertex(point, 1, 1);
                CameraSpaceTriangleSubmission.Draw(renderer, a, b, c, view.Width, view.Height, view.Focal, lightning);
                CameraSpaceTriangleSubmission.Draw(renderer, b, d, c, view.Width, view.Height, view.Focal, lightning);
            }
            if (draw.Age < 50)
            {
                return;
            }
            if (count < 138)
            {
                throw new InvalidDataException("Kjata crystal has too few lightning branches.");
            }
        }
        if (kjataFaces.IsDefault)
        {
            kjataFaces = Ff7PcExecutableData.LoadBattleKjata(EffectInstallation());
        }
        kjataIce ??= Ff7TextureDecoder.Decode(ReadMagicTexture(MagicArchive(), KjataDirectory + "ice_1.tex"));
        bool solid = draw.Age is >= 80 and < 100;
        TriangleMaterial ice = new(kjataIce, solid ? TriangleBlend.Replace : TriangleBlend.Add, TriangleDepthComparison.GreaterEqual, solid, Sampler: TriangleSampler.PointClamp);
        Matrix4x4 basis = draw.Basis?.Matrix ?? Matrix4x4.Identity;
        float scale = draw.Age < 100 ? 1 : (4096 - draw.Shade / 2) / 4096f;
        float intensity = draw.Shade / 4096f;
        float iceWeight = draw.Age < 65 ? intensity : 1 - intensity;
        float blend = draw.Blend / 4096f;
        for (int i = 0; i < kjataFaces.Length; i += draw.Age >= 120 ? 2 : 1)
        {
            var face = kjataFaces[i];
            Vector3 normal = new(face.Normal.X, face.Normal.Y, face.Normal.Z);
            Vector3 center = face.Center;
            int tile = 0;
            if (draw.Age < 80 && face.Brightness != 0)
            {
                var point = draw.Points[indices[i / 2]];
                tile = point.Tile;
                Vector3 start = new(point.X, point.Y, point.Z);
                Vector3 distance = normal + QuakeFloor(start * 0.25f);
                center = draw.Age < 65 ? QuakeFloor(start * (1 - blend) + (center + distance) * blend) : center + QuakeFloor(distance * blend);
            }
            if (draw.Age >= 100)
            {
                center = draw.Age < 120 ? center + QuakeFloor(normal * blend) : QuakeFloor((center + normal) * blend);
                if ((i & 1) == 0 && (intensity > 0 || draw.Age >= 120))
                {
                    KjataExplosion().Draw(renderer, 0, view.Transform(draw.Space.World(center)), view.Width, view.Height, view.Focal, draw.Age < 120 ? intensity * 2 : 2, opacity: 128f / 255);
                }
            }
            if (draw.Age >= 120 || face.Brightness == 0)
            {
                continue;
            }
            Vector3 Project(Ff7BattleKjataCorner corner) => view.Transform(draw.Space.World(center + QuakeFloor(Vector3.Transform(corner.Offset, basis) * scale)));
            Vector3 a = Project(face.A);
            Vector3 b = Project(face.B);
            Vector3 c = Project(face.C);
            void Submit(Vector2 u, Vector2 v, Vector2 w, float weight, TriangleMaterial material)
            {
                Vector4 color = new(new Vector3(weight), 1);
                Vector2 offset = new(0.5f);
                CameraSpaceTriangleSubmission.Draw(renderer, new(a, (u + offset) / 256, color), new(b, (v + offset) / 256, color), new(c, (w + offset) / 256, color), view.Width, view.Height, view.Focal, material);
            }
            if (draw.Age < 80 && iceWeight < 1)
            {
                Vector2 origin = new((tile & 3) * 64, (tile & 4) * 16);
                bool first = (i & 1) == 0;
                Submit(first ? origin : origin + new Vector2(0, 63), first ? origin + new Vector2(63, 0) : origin, origin + new Vector2(32), 1 - iceWeight, lightning);
            }
            if (iceWeight > 0)
            {
                Submit(face.A.Uv, face.B.Uv, face.C.Uv, iceWeight, ice);
            }
        }
    }
}
