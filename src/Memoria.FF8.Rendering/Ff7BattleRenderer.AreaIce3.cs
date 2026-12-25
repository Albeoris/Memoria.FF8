using System.Buffers.Binary;
using System.Numerics;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private const string Ice3AreaDirectory = "ff7/data/battle/magic/brizag2/";
    private Ff7BattleEffectModel? ice3AreaSpire;
    private Ff7BattleEffectModel? ice3Ring;
    private Ff7BattleBillboardRenderer? ice3Smoke;
    private Ff7BattleBillboardRenderer? ice3Lens;
    private Ff7BattleExplosionMesh? ice3Sphere;
    private Ff7BattleExplosionMesh? ice3Ground;
    private PixelImage? ice3BurstTexture;

    private void DrawIce3Smoke(ITriangleRenderer renderer, Ff7BattlePrimaryIce3SmokeDraw draw, CameraView view)
    {
        ice3Smoke ??= LoadBillboard(Ice3AreaDirectory + "smoke1.s", [Ice3AreaDirectory + "smoke_1.tex"], 8, _ => 0, TriangleBlend.AlphaAdd, nativePageOrigin: true);
        Matrix4x4 transform = draw.Basis.Matrix * Matrix4x4.CreateTranslation(draw.Position.Position);
        ice3Smoke.Draw(renderer, draw.Frame, default, view.Width, view.Height, view.Focal, transform: local => view.Transform(Vector3.Transform(local, transform)), opacity: 128f / 255);
    }

    private void DrawIce3Lens(ITriangleRenderer renderer, Ff7BattlePrimaryIce3LensDraw draw, CameraView view)
    {
        if (ice3Lens is null)
        {
            LgpArchive archive = MagicArchive();
            PcTexture[] pages = [ReadMagicTexture(archive, "brizag1.tex"), ReadMagicTexture(archive, "brizag2.tex")];
            ice3Lens = new Ff7BattleBillboardRenderer(Ff7PcExecutableData.LoadBattleIce3Lens(EffectInstallation()), pages, page => page switch
            {
                0x2D => 0,
                0x2E => 1,
                _ => throw new InvalidDataException("FFVII Ice3 flare selects an invalid page.")
            }, TriangleBlend.AlphaAdd);
        }
        Vector3 anchor = SpriteAnchor(draw.Position.X, draw.Position.Y, draw.Position.Z, draw.Scale >> 4, view);
        ice3Lens.Draw(renderer, draw.Frame, anchor, view.Width, view.Height, view.Focal, draw.Scale / 4096f, brightness: draw.Brightness / 255f, opacity: 128f / 255);
    }

    private void DrawIce3Burst(ITriangleRenderer renderer, Ff7BattlePrimaryIce3BurstDraw draw, CameraView view)
    {
        Ff7BattleExplosionMesh mesh = draw.Ground
            ? ice3Ground ??= Ff7PcExecutableData.LoadBattleIce3Burst(EffectInstallation(), true)
            : ice3Sphere ??= Ff7PcExecutableData.LoadBattleIce3Burst(EffectInstallation(), false);
        if (ice3BurstTexture is null)
        {
            PcTexture texture = ReadMagicTexture(MagicArchive(), "ice.tex");
            int palette = (mesh.Clut >> 6) - BinaryPrimitives.ReadInt32LittleEndian(texture.Header.Span[0xE0..]);
            ice3BurstTexture = Ff7TextureDecoder.Decode(texture, paletteOverride: palette);
        }
        bool broken = draw.FractureAge >= 0;
        if (broken && draw.Seeds.Length != mesh.Faces.Length * 3)
        {
            throw new InvalidDataException("FFVII Ice3 burst seeds do not match the mesh.");
        }
        Vector2 size = new(ice3BurstTexture.Width, ice3BurstTexture.Height);
        Matrix4x4 world = Matrix4x4.CreateScale(draw.Scale / 4096f) * Matrix4x4.CreateTranslation(draw.Position.Position);
        TriangleMaterial textured = new(ice3BurstTexture, TriangleBlend.Add, TriangleDepthComparison.GreaterEqual, false, Sampler: TriangleSampler.PointClamp);
        TriangleMaterial solid = new(null, TriangleBlend.Replace, TriangleDepthComparison.GreaterEqual);
        TriangleMaterial translucent = new(null, TriangleBlend.Add, TriangleDepthComparison.GreaterEqual, false);
        for (int i = 0; i < mesh.Faces.Length; i++)
        {
            Ff7BattleExplosionFace face = mesh.Faces[i];
            Matrix4x4 transform = world;
            Vector3 center = default;
            if (broken)
            {
                Vector3 sum = mesh.Vertices[face.A.Index] + mesh.Vertices[face.B.Index] + mesh.Vertices[face.C.Index];
                if (face.Quad)
                {
                    sum += mesh.Vertices[face.D.Index];
                }
                int count = face.Quad ? 4 : 3;
                center = new((int)sum.X / count, (int)sum.Y / count, (int)sum.Z / count);
                transform = draw.Fragment(i, center) * world;
            }
            TriangleMaterial material = face.Textured ? textured : broken || face.Translucent ? translucent : solid;
            CameraSpaceVertex Vertex(Ff7BattleExplosionCorner corner)
            {
                Vector3 position = Vector3.Transform(mesh.Vertices[corner.Index] - center, transform);
                Vector2 uv = new Vector2(corner.U + 0.5f, corner.V + 0.5f) / size;
                Vector3 color = face.Textured
                    ? new Vector3(broken ? 208 : Math.Min(255, corner.Red * 2))
                    : new(corner.Red, corner.Green, corner.Blue);
                return new(view.Transform(position), uv, new(color / 255, 1));
            }
            CameraSpaceVertex a = Vertex(face.A);
            CameraSpaceVertex b = Vertex(face.B);
            CameraSpaceVertex c = Vertex(face.C);
            CameraSpaceTriangleSubmission.Draw(renderer, a, b, c, view.Width, view.Height, view.Focal, material);
            if (face.Quad)
            {
                CameraSpaceTriangleSubmission.Draw(renderer, b, Vertex(face.D), c, view.Width, view.Height, view.Focal, material);
            }
        }
    }
}
