using System.Buffers.Binary;
using System.Numerics;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF7.Formats;

namespace Memoria.FF8.Rendering;

internal sealed class Ff7BattleBillboardRenderer
{
    private readonly Quad[][] frames;
    private readonly PcTexture[] pages;
    private readonly Dictionary<(int Page, int Palette), PixelImage> images = [];
    private readonly bool useColorKey;
    private readonly TriangleBlend blend;
    private readonly float opacity;

    public Ff7BattleBillboardRenderer(IReadOnlyList<IReadOnlyList<BattleBillboardQuad>> billboard, PcTexture[] pages, Func<ushort, int> selectPage, TriangleBlend blend = TriangleBlend.Replace, int? paletteOverride = null, bool nativePageOrigin = false, bool useColorKey = false, int bottomAllowance = 0)
    {
        if (bottomAllowance is < 0 or > 2)
        {
            throw new ArgumentOutOfRangeException(nameof(bottomAllowance));
        }
        this.pages = pages;
        this.useColorKey = useColorKey;
        this.blend = blend;
        opacity = Ff7ModelMaterialState.EffectAlpha(blend) / 255f;
        frames = new Quad[billboard.Count][];
        for (int frame = 0; frame < frames.Length; frame++)
        {
            Quad[] quads = new Quad[billboard[frame].Count];
            int count = 0;
            for (int index = 0; index < quads.Length; index++)
            {
                BattleBillboardQuad source = billboard[frame][index];
                int page = selectPage(source.TexturePage);
                PcTexture texture = pages[page];
                if (nativePageOrigin)
                {
                    // TEX stores a VRAM origin in words and rows. The quad addresses texels within its selected page.
                    int depth = source.TexturePage >> 7 & 3;
                    if (depth == 3)
                    {
                        throw new InvalidDataException("FFVII battle billboard has a reserved texture page depth.");
                    }
                    int pageX = (source.TexturePage & 15) * 64;
                    int pageY = (source.TexturePage & 16) * 16;
                    int u = (BinaryPrimitives.ReadInt32LittleEndian(texture.Header.Span[0xE4..]) - pageX) << (2 - depth);
                    int v = BinaryPrimitives.ReadInt32LittleEndian(texture.Header.Span[0xE8..]) - pageY;
                    source = source with { U = checked((short)(source.U - u)), V = checked((short)(source.V - v)) };
                }
                int palette = paletteOverride ?? ((source.Clut >> 6) - BinaryPrimitives.ReadInt32LittleEndian(texture.Header.Span[0xE0..]));
                if (!paletteOverride.HasValue && (uint)palette >= texture.Palettes.Count)
                {
                    // Out-of-range CLUT rows select the first palette on the bound page.
                    palette = 0;
                }
                if ((uint)palette >= texture.Palettes.Count || (uint)source.U >= texture.Width || (uint)source.V >= texture.Height || (uint)source.Width > texture.Width - source.U || (uint)source.Height > texture.Height || source.Height > texture.Height - source.V + bottomAllowance)
                {
                    throw new InvalidDataException("FFVII battle billboard quad references data outside its original page.");
                }
                // Either zero dimension collapses both triangles without removing the frame.
                if (source.Width != 0 && source.Height != 0)
                {
                    quads[count++] = new(source.X, source.Y, source.U, source.V, source.Width, source.Height, page, palette, (ushort)(source.Flags & 3));
                }
            }
            frames[frame] = count == quads.Length ? quads : quads[..count];
        }
    }

    public readonly record struct Axes(Vector3 Right, Vector3 Down);

    public int FrameCount => frames.Length;

    public void Draw(ITriangleRenderer renderer, int frame, Vector3 anchor, int width, int height, float focal, float scale = 1, int flip = 0, float brightness = 1, float? verticalScale = null, Axes? axes = null, Vector3? tint = null)
    {
        if ((uint)frame >= frames.Length)
        {
            throw new InvalidDataException("FFVII battle billboard continuation lies outside its original frames.");
        }
        float scaleX = (flip & 1) != 0 ? -scale : scale;
        float scaleY = verticalScale ?? scale;
        if ((flip & 2) != 0)
        {
            scaleY = -scaleY;
        }
        Vector3 colorScale = tint is { } rgb ? rgb * brightness : new Vector3(brightness);
        Vector4 color = new(Vector3.Clamp(colorScale, Vector3.Zero, Vector3.One), 1);
        foreach (Quad quad in frames[frame])
        {
            PixelImage image = Image(quad.Page, quad.Palette);
            PcTexture page = pages[quad.Page];
            float u0 = (quad.U + 0.5f) / page.Width;
            float u1 = (quad.U + quad.Width - 0.5f) / page.Width;
            float v0 = (quad.V + 0.5f) / page.Height;
            float v1 = (quad.V + quad.Height - 0.5f) / page.Height;
            if ((quad.Flip & 1) != 0)
            {
                (u0, u1) = (u1, u0);
            }
            if ((quad.Flip & 2) != 0)
            {
                (v0, v1) = (v1, v0);
            }

            CameraSpaceVertex Vertex(int x, int y, float u, float v)
            {
                float dx = x * 8 * scaleX;
                float dy = y * 8 * scaleY;
                Vector3 position = axes is { } basis ? anchor + basis.Right * dx + basis.Down * dy : anchor + new Vector3(dx, -dy, 0);
                return new(position, new(u, v), color);
            }

            CameraSpaceVertex a = Vertex(quad.X, quad.Y, u0, v0);
            CameraSpaceVertex b = Vertex(quad.X + quad.Width, quad.Y, u1, v0);
            CameraSpaceVertex c = Vertex(quad.X, quad.Y + quad.Height, u0, v1);
            CameraSpaceVertex d = Vertex(quad.X + quad.Width, quad.Y + quad.Height, u1, v1);
            TriangleMaterial material = new(image, blend, TriangleDepthComparison.GreaterEqual, false, Sampler: TriangleSampler.PointClamp) { AlphaMultiplier = opacity };
            CameraSpaceTriangleSubmission.Draw(renderer, a, b, c, width, height, focal, material);
            CameraSpaceTriangleSubmission.Draw(renderer, b, d, c, width, height, focal, material);
        }
    }

    private PixelImage Image(int page, int palette)
    {
        if (!images.TryGetValue((page, palette), out PixelImage? image))
        {
            PcTexture texture = pages[page];
            image = Ff7TextureDecoder.Decode(texture, useColorKey, paletteOverride: palette);
            images.Add((page, palette), image);
        }
        return image;
    }

    private readonly record struct Quad(short X, short Y, short U, short V, int Width, int Height, int Page, int Palette, ushort Flip);
}
