using System.Collections.Immutable;
using System.Numerics;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private const string Quake2Directory = "ff7/data/battle/magic/queir";
    private const string Quake3Directory = "ff7/data/battle/magic/queig";
    private Ff7BattleEffectModel? quake2Light;
    private Ff7BattleEffectModel? quake2Ground;
    private Ff7BattleEffectModel?[]? quake3Lights;
    private Ff7BattleEffectModel? quake3Smoke;
    private Ff7BattleBillboardRenderer? quake2SolidStones;
    private Ff7BattleBillboardRenderer? quake2FadingStones;
    private Ff7BattleBillboardRenderer? quake3Stones;
    private PcTexture? quake2Stone;
    private PcTexture? quake3Particles;
    private PixelImage? quake2Flash;
    private PixelImage? quake3Flash;
    private PixelImage? quake2Terrain;
    private PixelImage? quake3Terrain;
    private ImmutableArray<Ff7BattleQuakeFace> quake2Faces;
    private ImmutableArray<Ff7BattleQuakeFace> quake3Faces;

    private void DrawQuakeLayer(ITriangleRenderer renderer, Ff7BattlePrimaryQuakeLayerDraw draw, CameraView view)
    {
        if (draw.Brightness == 0)
        {
            return;
        }
        Ff7BattleEffectModel model;
        switch (draw.Layer)
        {
            case Ff7BattleQuakeLayer.Stone:
                DrawQuakeStone(renderer, draw, view);
                return;
            case Ff7BattleQuakeLayer.Flash:
                DrawQuakeFlash(renderer, draw, view);
                return;
            case Ff7BattleQuakeLayer.Fragments:
            case Ff7BattleQuakeLayer.Ground when draw.Third:
                DrawQuakeTerrain(renderer, draw, view);
                return;
            case Ff7BattleQuakeLayer.Ground:
                model = quake2Ground ??= Ff7BattleEffectModel.Read(MagicArchive(), Quake2Directory, "queir.rsd", vertexScale: 28);
                break;
            case Ff7BattleQuakeLayer.Smoke:
                model = quake3Smoke ??= Ff7BattleEffectModel.Read(MagicArchive(), Quake3Directory, "smoke.rsd", vertexScale: 25);
                break;
            case Ff7BattleQuakeLayer.Light when draw.Third:
                quake3Lights ??= new Ff7BattleEffectModel?[4];
                model = quake3Lights[draw.Index] ??= Ff7BattleEffectModel.Read(MagicArchive(), Quake3Directory, $"light_{draw.Index + 1}.rsd", vertexScale: 25);
                break;
            case Ff7BattleQuakeLayer.Light:
                model = quake2Light ??= Ff7BattleEffectModel.Read(MagicArchive(), Quake2Directory, "light_1.rsd", vertexScale: 25);
                break;
            default:
                throw new InvalidDataException("Unknown FFVII Quake layer.");
        }
        Matrix4x4 scale = Matrix4x4.CreateScale(draw.ScaleX / 4096f, draw.ScaleY / 4096f, draw.ScaleZ / 4096f);
        Matrix4x4 transform = scale * BattleRigidPose.Rotation(new(0, (short)draw.Angle, 0));
        transform.Translation = draw.Position.Position;
        ModelColorBlend? tint = draw.Brightness < 128 ? new(0, 0, 0, (byte)(draw.Brightness * 2)) : null;
        DrawModel(renderer, model.Mesh, model.Textures, transform, view, BeginEffectMaterial(), colorBlend: tint, effectBlendMode: draw.Layer == Ff7BattleQuakeLayer.Ground ? 4 : 1);
    }

    private void DrawQuakeStone(ITriangleRenderer renderer, Ff7BattlePrimaryQuakeLayerDraw draw, CameraView view)
    {
        Ff7BattleBillboardRenderer stones;
        if (draw.Third)
        {
            quake3Particles ??= ReadMagicTexture(MagicArchive(), "queig01.tex");
            stones = quake3Stones ??= QuakeStones(quake3Particles, 0x7AC8, TriangleBlend.Add);
        }
        else
        {
            quake2Stone ??= ReadMagicTexture(MagicArchive(), Quake2Directory + "/stone.tex");
            stones = draw.Frame < 4
                ? quake2SolidStones ??= QuakeStones(quake2Stone, 0x78C8, TriangleBlend.Replace)
                : quake2FadingStones ??= QuakeStones(quake2Stone, 0x78C8, TriangleBlend.Add);
        }
        Vector3 anchor = SpriteAnchor(draw.Position.X, draw.Position.Y, draw.Position.Z, draw.ScaleX >> 4, view);
        stones.Draw(renderer, (draw.Index - 128) >> 5, anchor, view.Width, view.Height, view.Focal, draw.ScaleX / 4096f, brightness: Math.Min(255, draw.Brightness * 2) / 255f);
    }

    private static Ff7BattleBillboardRenderer QuakeStones(PcTexture texture, ushort clut, TriangleBlend blend)
    {
        IReadOnlyList<BattleBillboardQuad>[] frames = new IReadOnlyList<BattleBillboardQuad>[4];
        for (int index = 0; index < frames.Length; index++)
        {
            short u = (short)((128 + index * 32) % texture.Width);
            short v = (short)(clut == 0x7AC8 ? 128 : 0);
            frames[index] = [new(0, 0, -16, -32, u, v, 0x2D, clut, 31, 31)];
        }
        return new(frames, [texture], _ => 0, blend);
    }

    private void DrawQuakeFlash(ITriangleRenderer renderer, Ff7BattlePrimaryQuakeLayerDraw draw, CameraView view)
    {
        PixelImage texture;
        if (draw.Third)
        {
            quake3Particles ??= ReadMagicTexture(MagicArchive(), "queig01.tex");
            texture = quake3Flash ??= Ff7TextureDecoder.Decode(quake3Particles, paletteOverride: 10);
        }
        else
        {
            texture = quake2Flash ??= Ff7TextureDecoder.Decode(ReadMagicTexture(MagicArchive(), "light_5.tex"));
        }
        float length = draw.ScaleX * (2560f / 4096);
        Vector3 center = draw.Position.Position;
        CameraSpaceVertex Vertex(int x, int z)
        {
            float u = x < 0 ? 0.5f : 128.5f;
            float v = z < 0 ? 127.5f : 0.5f;
            if (draw.Third)
            {
                v += 128;
            }
            return new(view.Transform(center + new Vector3(x * length, 0, z * length)), new(u / texture.Width, v / texture.Height));
        }
        TriangleMaterial material = new(texture, TriangleBlend.Add, TriangleDepthComparison.GreaterEqual, false, Sampler: TriangleSampler.PointClamp);
        CameraSpaceVertex a = Vertex(-1, 1);
        CameraSpaceVertex b = Vertex(1, 1);
        CameraSpaceVertex c = Vertex(-1, -1);
        CameraSpaceVertex d = Vertex(1, -1);
        CameraSpaceTriangleSubmission.Draw(renderer, a, b, c, view.Width, view.Height, view.Focal, material);
        CameraSpaceTriangleSubmission.Draw(renderer, b, d, c, view.Width, view.Height, view.Focal, material);
    }

    private void DrawQuakeTerrain(ITriangleRenderer renderer, Ff7BattlePrimaryQuakeLayerDraw draw, CameraView view)
    {
        bool third = draw.Third;
        ref ImmutableArray<Ff7BattleQuakeFace> faces = ref (third ? ref quake3Faces : ref quake2Faces);
        if (faces.IsDefault)
        {
            faces = Ff7PcExecutableData.LoadBattleQuakeTerrain(EffectInstallation(), third);
        }
        PixelImage texture = third
            ? quake3Terrain ??= Ff7TextureDecoder.Decode(ReadMagicTexture(MagicArchive(), "queig00.tex"))
            : quake2Terrain ??= Ff7TextureDecoder.Decode(ReadMagicTexture(MagicArchive(), "queir_1.tex"));
        bool broken = draw.Layer == Ff7BattleQuakeLayer.Fragments;
        if (broken && draw.Seeds.Length != faces.Length)
        {
            throw new InvalidDataException("FFVII Quake requires one random word for each terrain face.");
        }
        Vector2 size = new(texture.Width, texture.Height);
        TriangleMaterial solid = new(texture, TriangleBlend.Replace, TriangleDepthComparison.GreaterEqual, true, Sampler: TriangleSampler.PointClamp);
        TriangleMaterial fading = new(texture, TriangleBlend.Add, TriangleDepthComparison.GreaterEqual, false, Sampler: TriangleSampler.PointClamp);
        Matrix4x4 scale = Matrix4x4.CreateScale(draw.ScaleX / 4096f, draw.ScaleY / 4096f, draw.ScaleZ / 4096f);
        int morph = Math.Clamp(draw.Frame - 16, 0, 4);
        int fadeStart = third ? 3 : 7;
        int fade = 0;
        for (int index = 0; index < faces.Length; index++)
        {
            Ff7BattleQuakeFace face = faces[index];
            Vector3 center = draw.Position.Position;
            Matrix4x4 transform = scale;
            TriangleMaterial material = solid;
            Vector4 color = Vector4.One;
            if (broken)
            {
                int elapsed = Math.Max(0, draw.Frame - (third ? face.Delay : Math.Max(3, face.Delay)));
                int before = Math.Max(0, elapsed - 1);
                // Each primitive group carries one fade register. The color is read after the per-face clock advances.
                if (face.Quad && !faces[index - 1].Quad)
                {
                    fade = 0;
                }
                if (before >= fadeStart)
                {
                    fade = (before - fadeStart) * (third ? 10 : 6);
                    if (fade > 128)
                    {
                        continue;
                    }
                }
                if (elapsed >= fadeStart)
                {
                    material = fading;
                    color = new(new Vector3(Math.Min(255, (128 - fade) * 2) / 255f), 1);
                }
                int seed = draw.Seeds[index];
                int velocity = third ? (draw.Multiple ? 16 : 8) + face.Delay : face.Delay - 28;
                center += QuakeFloor(face.Center * (draw.ScaleX / 4096f));
                center.Y += before * velocity * (3 + (seed & 1));
                transform = FragmentRotation(seed, elapsed, draw.ScaleX, 16);
            }
            CameraSpaceVertex Vertex(Ff7BattleQuakeVertex vertex)
            {
                Vector3 point = broken
                    ? vertex.Raised - face.Center
                    : vertex.Position + QuakeFloor((vertex.Raised - vertex.Position) * (morph * 0.25f));
                Vector3 world = center + Vector3.Transform(point, transform);
                return new(view.Transform(world), (vertex.Uv + new Vector2(0.5f)) / size, color);
            }
            CameraSpaceVertex a = Vertex(face.A);
            CameraSpaceVertex b = Vertex(face.B);
            CameraSpaceVertex c = Vertex(face.C);
            CameraSpaceTriangleSubmission.Draw(renderer, a, b, c, view.Width, view.Height, view.Focal, material, cull: true, clockwiseFront: true);
            if (face.Quad)
            {
                CameraSpaceTriangleSubmission.Draw(renderer, b, Vertex(face.D), c, view.Width, view.Height, view.Focal, material, cull: true, clockwiseFront: true);
            }
        }
    }

    private static Vector3 QuakeFloor(Vector3 value) => new(MathF.Floor(value.X), MathF.Floor(value.Y), MathF.Floor(value.Z));
}
