using System.Buffers.Binary;
using System.Numerics;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF7.Formats;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private const string LaserCannonPath = "ff7/data/battle/special/reza1/";
    private PixelImage? laserCannonBeam;
    private Ff7BattleBillboardRenderer? laserCannonFlare;
    private Ff7BattleBillboardRenderer? laserCannonImpact;

    private void DrawLaserCannonBeam(ITriangleRenderer renderer, Ff7BattlePrimaryLaserCannonBeamDraw beam, CameraView view)
    {
        Vector3 start = view.Transform(beam.Source.Position);
        Vector3 end = view.Transform(beam.Target.Position);
        if (start.Z <= 0 || end.Z <= 0)
        {
            return;
        }

        // Quantize the endpoints and construct the perpendicular in the original screen coordinates.
        Vector2 Project(Vector3 point)
        {
            Vector2 pixel = CameraSpaceTriangleSubmission.Project(new(point, Vector2.Zero), 320, 240, view.NativeFocal).Position;
            return new(unchecked((short)pixel.X), unchecked((short)pixel.Y));
        }

        Vector2 sourcePixel = Project(start);
        Vector2 targetPixel = Project(end);
        Vector2 delta = targetPixel - sourcePixel;
        int averageDepth = (LaserCannonOrderDepth(start.Z) + LaserCannonOrderDepth(end.Z)) / 2;
        float length = delta.Length();
        if (length == 0 || averageDepth <= 0)
        {
            return;
        }

        float unit = 4096 / length;
        int dx = ((int)(delta.X * unit) * view.NativeFocal / averageDepth) >> 6;
        int dy = ((int)(delta.Y * unit) * view.NativeFocal / averageDepth) >> 6;
        Vector2 offset = new(dy, -dx);
        PixelImage texture = laserCannonBeam ??= ReadLaserCannonBeamTexture();
        float v0 = beam.Frame * 32f / texture.Height;
        float v1 = (beam.Frame * 32 + 31f) / texture.Height;
        float u1 = 255f / texture.Width;
        float reciprocalDepth = 1 / start.Z;
        float scale = view.Focal / view.NativeFocal;
        Vector2 center = new(view.Width * 0.5f, view.Height * 0.5f);
        TriangleVertex Vertex(Vector2 position, float u, float v) => new(center + (position - new Vector2(160, 120)) * scale, reciprocalDepth, 1, new(u, v), Vector4.One);
        TriangleVertex a = Vertex(sourcePixel + offset, 0, v0);
        TriangleVertex b = Vertex(sourcePixel - offset, 0, v1);
        TriangleVertex c = Vertex(targetPixel + offset, u1, v0);
        TriangleVertex d = Vertex(targetPixel - offset, u1, v1);
        TriangleMaterial material = new(texture, TriangleBlend.Add, TriangleDepthComparison.GreaterEqual, false, Sampler: TriangleSampler.PointClamp);
        renderer.Draw(a, b, c, material);
        renderer.Draw(b, d, c, material);
    }

    private static int LaserCannonOrderDepth(float cameraDepth)
    {
        const float near = 250;
        const float far = 64000;
        const float projectionDepth = (120f / 512) * far / (far - near);
        return (int)(MathF.FusedMultiplyAdd(cameraDepth, projectionDepth, -near * projectionDepth) * 0.25f);
    }

    private PixelImage ReadLaserCannonBeamTexture()
    {
        PcTexture texture = ReadMagicTexture(MagicArchive(), "laser02.tex");
        const ushort nativeClut = 0x7808;
        int palette = (nativeClut >> 6) - BinaryPrimitives.ReadInt32LittleEndian(texture.Header.Span[0xE0..]);
        if (texture.Width != 256 || texture.Height != 256 || (uint)palette >= texture.Palettes.Count)
        {
            throw new InvalidDataException("FFVII Laser Cannon texture differs from its original quad packet.");
        }

        return Ff7TextureDecoder.Decode(texture, paletteOverride: palette);
    }

    private static void DrawLaserCannonSprite(ITriangleRenderer renderer, Ff7BattleBillboardRenderer sprite, Ff7BattleBraverPoint position, int frame, CameraView view)
    {
        Vector3 anchor = SpriteAnchor(position.X, position.Y, position.Z, 200, view);
        sprite.Draw(renderer, frame, anchor, view.Width, view.Height, view.Focal);
    }
}
