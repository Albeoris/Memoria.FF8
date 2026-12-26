using System.Buffers.Binary;
using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private const string TifaDirectory = "ff7/data/battle/limit2/tifa1/";
    private Ff7BattleBillboardRenderer? tifaHit;
    private Ff7BattleBillboardRenderer? tifaSplash;
    private Ff7BattleBillboardRenderer? tifaImpact;
    private Ff7BattleEffectModel? tifaFlash;
    private Ff7BattleEffectModel? tifaRing;
    private Ff7BattleEffectModel?[]? tifaModels;
    private PcTexture[]?[]? tifaModelAlternates;
    private Ff7BattleDolphinAnimation? tifaDolphin;
    private Vector3[]? tifaDolphinPositions;
    private Vector2[]? tifaSparkPoints;
    private Vector2[]? tifaWaveOuter;
    private Vector2[]? tifaWaveInner;

    private void DrawTifa(ITriangleRenderer renderer, Ff7BattlePrimaryTifaSpriteDraw draw, CameraView view)
    {
        Ff7BattleBillboardRenderer sprite = draw.Resource switch
        {
            0 => tifaHit ??= LoadBillboard(TifaDirectory + "hit_1.s", [TifaDirectory + "hit_1.tex"], 8, _ => 0, TriangleBlend.Add, paletteOverride: 1),
            1 when draw.Palette == 0 => tifaImpact ??= LoadBillboard("hit_2.s", ["hit_2.tex"], 8, _ => 0, TriangleBlend.Add, nativePageOrigin: true, paletteOverride: 0),
            1 => tifaSplash ??= LoadBillboard("hit_2.s", ["hit_2.tex"], 8, _ => 0, TriangleBlend.Add, nativePageOrigin: true, paletteOverride: 1),
            _ => throw new InvalidDataException("Unknown FFVII Tifa sprite.")
        };
        Vector3 anchor = OffsetTowardCamera(view.Transform(draw.Position.Position), draw.Scale >> 3);
        sprite.Draw(renderer, draw.Frame, anchor, view.Width, view.Height, view.Focal, draw.Scale / 4096f);
    }

    private void DrawTifa(ITriangleRenderer renderer, Ff7BattlePrimaryTifaModelDraw draw, CameraView view)
    {
        if (draw.Resource is >= 13 and <= 15)
        {
            DrawTifaRock(renderer, draw, view);
            return;
        }
        if (draw.Resource is 4 or 6 or 8 or 9 or 10 or 11 or 12)
        {
            tifaModels ??= new Ff7BattleEffectModel?[16];
            string name = draw.Resource switch
            {
                4 => "exp_1.rsd",
                6 => "meteo_1.rsd",
                8 => "sonic_1.rsd",
                9 => "water_1.rsd",
                10 => "water_2.rsd",
                11 => "exp_2.rsd",
                _ => "exp_3.rsd"
            };
            var model = tifaModels[draw.Resource] ??= Ff7BattleEffectModel.Read(MagicArchive(), TifaDirectory, name, vertexScale: draw.Resource switch { 9 or 10 => 25, 12 => 50, _ => 100 });
            var textures = model.Textures;
            if (draw.Palette == 1)
            {
                tifaModelAlternates ??= new PcTexture[]?[16];
                if (tifaModelAlternates[draw.Resource] == null)
                {
                    PcTexture original = model.Textures.Single();
                    byte[] header = original.Header.ToArray();
                    BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(0xD0), 1);
                    tifaModelAlternates[draw.Resource] = [original with { Header = header }];
                }
                textures = tifaModelAlternates[draw.Resource]!;
            }
            Matrix4x4 basis = draw.Basis!.Matrix;
            basis.Translation = draw.Position.Position;
            DrawModel(renderer, model.Mesh, textures, basis, view, BeginEffectMaterial(), colorBlend: new(0, 0, 0, draw.Weight), effectBlendMode: 1);
            return;
        }
        if (draw.Resource == 7)
        {
            tifaRing ??= Ff7BattleEffectModel.Read(MagicArchive(), TifaDirectory, "ring_2.rsd", vertexScale: 100);
            var transform = Matrix4x4.CreateScale(draw.Scale / 4096f) * Matrix4x4.CreateTranslation(draw.Position.Position);
            DrawModel(renderer, tifaRing.Mesh, tifaRing.Textures, transform, view, BeginEffectMaterial(), colorBlend: new(0, 0, 0, draw.Weight), effectBlendMode: 1);
            return;
        }
        tifaFlash ??= Ff7BattleEffectModel.Read(MagicArchive(), TifaDirectory, "hit_3.rsd", vertexScale: 100);
        Vector3 anchor = OffsetTowardCamera(view.Transform(draw.Position.Position), draw.Scale >> 4);
        DrawCameraEffectModel(renderer, view, tifaFlash, Matrix4x4.CreateScale(draw.Scale / 4096f), anchor, draw.Weight, 1);
    }

    private void DrawTifa(ITriangleRenderer renderer, Ff7BattlePrimaryTifaDolphinDraw draw, CameraView view)
    {
        var animation = tifaDolphin ??= Ff7PcExecutableData.LoadBattleDolphinAnimation(EffectInstallation());
        var vertices = animation.Frames[draw.Frame];
        var positions = tifaDolphinPositions ??= new Vector3[vertices.Length];
        Matrix4x4 transform = draw.Basis.Matrix;
        transform.Translation = draw.Position.Position;
        for (int i = 0; i < vertices.Length; i++)
        {
            positions[i] = view.Transform(Vector3.Transform(vertices[i], transform));
        }
        bool opaque = draw.Fade == 0;
        TriangleMaterial material = new(null, opaque ? TriangleBlend.Replace : TriangleBlend.Add, TriangleDepthComparison.GreaterEqual, opaque);
        foreach (var face in animation.Faces)
        {
            CameraSpaceTriangleSubmission.Draw(renderer, Vertex(face.A), Vertex(face.B), Vertex(face.C), view.Width, view.Height, view.Focal, material, cull: true, clockwiseFront: true);
        }

        CameraSpaceVertex Vertex(Ff7BattleExplosionCorner corner)
        {
            int color = corner.Red | corner.Green << 8 | corner.Blue << 16;
            return new(positions[corner.Index], Vector2.Zero, TifaColor(color, draw.Fade));
        }
    }

    private static void DrawTifa(ITriangleRenderer renderer, Ff7BattlePrimaryTifaTrailDraw draw, CameraView view)
    {
        int count = draw.Outer.Length;
        int step = 256 / (count - draw.Start);
        TriangleMaterial material = new(null, TriangleBlend.Add, TriangleDepthComparison.GreaterEqual, false);
        for (int i = draw.Start; i < count - 1; i++)
        {
            var a = Point(i, false);
            var b = Point(i + 1, false);
            var c = Point(i, true);
            var d = Point(i + 1, true);
            CameraSpaceTriangleSubmission.Draw(renderer, a, b, c, view.Width, view.Height, view.Focal, material);
            CameraSpaceTriangleSubmission.Draw(renderer, b, d, c, view.Width, view.Height, view.Focal, material);
        }

        CameraSpaceVertex Point(int i, bool inner)
        {
            var v = inner ? i < draw.Inner.Length ? draw.Inner[i] : default : draw.Outer[i];
            float weight = ((i - draw.Start) * step) / 255f;
            float gray = inner ? 0 : weight;
            return new(view.Transform(new(v.X, v.Y, v.Z)), Vector2.Zero, new(gray, gray, weight, 1));
        }
    }

    private static void DrawTifa(ITriangleRenderer renderer, Ff7BattlePrimaryTifaArcDraw draw, CameraView view)
    {
        TriangleMaterial material = new(null, TriangleBlend.Add, TriangleDepthComparison.GreaterEqual, false);
        CameraSpaceTriangleSubmission.Draw(renderer, Point(draw.Origin, 0xA08080), Point(draw.A, 0x040404), Point(draw.B, 0x040404), view.Width, view.Height, view.Focal, material);

        CameraSpaceVertex Point(Ff7BattleHomingVector p, int rgb) => new(view.Transform(new(p.X, p.Y, p.Z)), Vector2.Zero, TifaColor(rgb));
    }

    private void DrawTifa(ITriangleRenderer renderer, Ff7BattlePrimaryTifaSparkFieldDraw draw, CameraView view)
    {
        tifaSparkPoints ??= TifaCircle(8, 256);
        Vector4 edge = TifaColor(0x100402);
        foreach (var spark in draw.Particles)
        {
            var p = spark.Position;
            Vector3 position = OffsetTowardCamera(view.Transform(new(p.X, p.Y, p.Z)), spark.Scale >> 3);
            SubmitTifaCircle(renderer, view, tifaSparkPoints, position, TifaColor(0x523020 + spark.Red), edge, spark.Scale);
        }
    }

    private void DrawTifa(ITriangleRenderer renderer, Ff7BattlePrimaryTifaWaveDraw draw, CameraView view)
    {
        tifaWaveOuter ??= TifaCircle(32, 512);
        tifaWaveInner ??= TifaCircle(32, 384);
        Vector3 origin = OffsetTowardCamera(view.Transform(draw.Position.Position), draw.Scale >> 3);
        if (origin.Z <= 0 || draw.Fade >= 4096)
        {
            return;
        }
        float scale = draw.Scale / 4096f;
        TriangleMaterial material = new(null, TriangleBlend.Add, TriangleDepthComparison.GreaterEqual, false);
        Vector4 outer = TifaColor(0x785858, draw.Fade);
        Vector4 inner = TifaColor(0x280202, draw.Fade);
        CameraSpaceVertex a = Point(tifaWaveOuter[0], outer);
        CameraSpaceVertex b = Point(tifaWaveInner[0], inner);
        for (int i = 1; i <= 32; i++)
        {
            var c = Point(tifaWaveOuter[i & 31], outer);
            var d = Point(tifaWaveInner[i & 31], inner);
            CameraSpaceTriangleSubmission.Draw(renderer, a, c, b, view.Width, view.Height, view.Focal, material);
            CameraSpaceTriangleSubmission.Draw(renderer, b, c, d, view.Width, view.Height, view.Focal, material);
            a = c;
            b = d;
        }

        CameraSpaceVertex Point(Vector2 offset, Vector4 color) => new(origin + new Vector3(offset * scale, 0), Vector2.Zero, color);
    }

    private static Vector2[] TifaCircle(int count, int radius)
    {
        Vector2[] points = new Vector2[count];
        for (int i = 0; i < count; i++)
        {
            double angle = i * Math.Tau / count;
            int x = radius * (int)(Math.Cos(angle) * 4096) >> 12;
            int y = radius * (int)(Math.Sin(angle) * 4096) >> 12;
            points[i] = new(x, -y);
        }
        return points;
    }

    private static Vector4 TifaColor(int color, int fade = 0)
    {
        float Channel(int shift) => MathF.Round((color >> shift & 255) * (4096 - fade) / 4096f) / 255;
        return new(Channel(0), Channel(8), Channel(16), 1);
    }
}
