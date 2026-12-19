using Memoria.FF7.Formats;

namespace Memoria.FF7.Resources;

public sealed record Ff7FontGlyph(byte Code, int SourceX, int SourceY, int Width, int Height, int LeftPadding, int Advance, int Palette);
public sealed record Ff7FontResources(TimTexture Atlas, ReadOnlyMemory<byte> Metrics)
{
    public const int LineHeight = 16;
    public const int FixedAdvance = 13;
    public const int WesternPageSize = 256;
    private static readonly int[] JapaneseBankOffsets = [0, 231, 441, 672, 882, 1092, 1302];
    private Func<int, PcTexture>? readJapaneseAtlas;
    private Func<string, int, PcTextureImage?>? readExternalImage;

    public bool Japanese => readJapaneseAtlas is not null;

    public Ff7FontGlyph GetGlyph(byte code, int color = 7, bool fixedSpacing = false, int bank = 0)
    {
        if ((uint)color > 7)
        {
            throw new ArgumentOutOfRangeException(nameof(color));
        }
        if (Japanese)
        {
            ArgumentOutOfRangeException.ThrowIfGreaterThan((uint)bank, 5u);
            int offset = JapaneseBankOffsets[bank];
            ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((int)code, JapaneseBankOffsets[bank + 1] - offset);
            byte japaneseMetric = Metrics.Span[offset + code];
            int japanesePadding = japaneseMetric >> 5;
            int japaneseWidth = ((japaneseMetric & 31) + 1) / 2;
            return new Ff7FontGlyph(code, code % 16 * 64, code / 16 * 64, 64, 64, japanesePadding, fixedSpacing ? FixedAdvance : japaneseWidth + japanesePadding, color * 2);
        }
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((int)code, 224);
        ArgumentOutOfRangeException.ThrowIfNotEqual(bank, 0);
        byte metric = Metrics.Span[code];
        int padding = metric >> 5;
        int width = metric & 31;
        return new Ff7FontGlyph(code, code % 21 * 12, code / 21 * 12, 12, 12, padding, fixedSpacing ? FixedAdvance : width + padding, color * 2);
    }

    public static Ff7FontResources Load(Ff7Installation installation)
    {
        IReadOnlyList<KernelSection> window = KernelArchive.Read(File.ReadAllBytes(installation.GetRequired(Ff7ResourceRole.Window).Path));
        if (window.Count != 3 || window[0].Type != 0 || window[1].Type != 0 || window[2].Type != 1 || window[2].Data.Length != 1302)
        {
            throw new InvalidDataException("Unsupported FF7 WINDOW archive profile.");
        }
        TimTexture atlas = TimTexture.Read(window[1].Data.Span);
        if (atlas.Width != 256 || atlas.Height != 252 || atlas.BitsPerPixel != 4 || atlas.Palettes.Count != 16)
        {
            throw new InvalidDataException("Unsupported native western FF7 field font atlas dimensions.");
        }
        Ff7FontResources resources = new(atlas, window[2].Data);
        if (installation.Language == "ja")
        {
            resources.readJapaneseAtlas = bank =>
            {
                using LgpArchive archive = installation.OpenArchive(Ff7ResourceRole.MenuArchive);
                PcTexture texture = PcTexture.Read(archive.ReadEntry(archive.Find($"jafont_{bank + 1}.tex").Single()));
                if (texture is not { Width: 1024, Height: 1024, BytesPerPixel: 4 })
                {
                    throw new InvalidDataException("Unsupported FFVII Japanese font atlas dimensions.");
                }
                return texture;
            };
        }
        else
        {
            resources.readExternalImage = installation.GetExternalImage;
        }
        return resources;
    }

    /// <summary>The western field font uses the two halves of the double-size USFONT_L page.</summary>
    public PcTextureImage? ReadWesternPage(bool right, int palette)
    {
        PcTextureImage? page = readExternalImage?.Invoke(right ? "menu/usfont_b_l" : "menu/usfont_a_l", palette);
        if (page is not null && (page.Width < WesternPageSize || page.Width != page.Height || page.Width % WesternPageSize != 0))
        {
            throw new InvalidDataException("A western FFVII field font page requires an integral multiple of its 256 by 256 atlas.");
        }
        return page;
    }

    public PcTexture ReadJapaneseAtlas(int bank)
    {
        return (readJapaneseAtlas ?? throw new InvalidOperationException("This font does not use Japanese glyph banks."))(bank);
    }
}
