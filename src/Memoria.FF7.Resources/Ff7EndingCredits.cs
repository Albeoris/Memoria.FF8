using System.Buffers.Binary;
using Memoria.FF7.Formats;

namespace Memoria.FF7.Resources;

public sealed record Ff7EndingCreditRow(byte Style, int DrawArgument, int CenteredX, int VerticalAdvance, ReadOnlyMemory<byte> Glyphs)
{
    public string? LocalizedText { get; init; }
}

/// <summary>The installed PC credit roll at its original 640-pixel layout scale.</summary>
public sealed class Ff7EndingCredits
{
    public const int CanvasWidth = 640;
    public const int CanvasHeight = 480;
    public const int ScrollWindowRows = 11;
    public const int ScrollUpdatesPerSecond = 39;
    public const int ScrollPixelsPerUpdate = 2;
    public const int RollOutUpdatesPerSecond = 10;
    public const byte CenterCursor = 0x30;

    private const int RowSize = 64;
    private const byte EndOfGlyphs = 0x7F;
    private readonly int[] glyphWidths;
    private readonly PcTexture[] fonts;

    private Ff7EndingCredits(Ff7EndingCreditRow[] rows, int[] glyphWidths, PcTexture[] fonts, PcTexture afterCreditsTexture)
    {
        Rows = Array.AsReadOnly(rows);
        this.glyphWidths = glyphWidths;
        this.fonts = fonts;
        AfterCreditsTexture = afterCreditsTexture;
        // The last scrolling window includes the reserved trailing rows.
        LastScrollingRow = rows.Length - ScrollWindowRows;
        ScrollUpdateCount = rows.Take(LastScrollingRow + 1).Sum(row => (row.VerticalAdvance - 1) / ScrollPixelsPerUpdate + 1);
    }

    public IReadOnlyList<Ff7EndingCreditRow> Rows { get; }
    public PcTexture AfterCreditsTexture { get; }
    public int LastScrollingRow { get; }
    public int ScrollUpdateCount { get; }

    public static IReadOnlyDictionary<string, string> Export(Ff7Installation installation)
    {
        using LgpArchive archive = installation.OpenArchive("cr");
        Ff7EndingCreditRow[] rows = ReadRows(ReadMember(archive, "people.bin"), Ff7PcExecutableData.ReadEndingCreditGlyphWidths(installation));
        Dictionary<string, string> text = new(StringComparer.Ordinal);
        for (int index = 0; index < rows.Length; index++)
        {
            string value = DecodeText(rows[index].Glyphs, installation.Language);
            if (!string.IsNullOrWhiteSpace(value))
            {
                text.Add(Key(index), value);
            }
        }
        return text;
    }

    private static string Key(int index) => FormattableString.Invariant($"ff7.credits.{index}");

    public static void ValidateText(string text)
    {
        if (text.Any(character => char.IsControl(character) && character != '\t') || text.Count(character => character == '\t') > 1)
        {
            throw new InvalidDataException("A FFVII credit row must be a single line with at most one column tab.");
        }
    }

    internal static string DecodeText(ReadOnlyMemory<byte> glyphs, string language)
    {
        // The credits have their own alphabet. A tab resets the horizontal cursor to the second column.
        const string common = "ABCDEFGHIJKLMNOPQRSTUVWXYZ12:,.&()'“”-3Å";
        string alphabet = language == "es" ? common + "ÁÍÓÑÉÈÚ \t" : common + "ÁÄÓÖÉÈÜ \t";
        return string.Create(glyphs.Length, (glyphs, alphabet), static (text, source) =>
        {
            for (int index = 0; index < text.Length; index++)
            {
                text[index] = source.alphabet[source.glyphs.Span[index]];
            }
        });
    }

    private static byte[] ReadMember(LgpArchive archive, string name)
    {
        IReadOnlyList<LgpEntry> members = archive.Find(name);
        if (members.Count != 1)
        {
            throw new InvalidDataException($"Native FFVII credits require exactly one archive member named '{name}'.");
        }
        return archive.ReadEntry(members[0], 1024 * 1024);
    }

    public static Ff7EndingCredits Load(Ff7Installation installation)
    {
        using LgpArchive archive = installation.OpenArchive("cr");
        int[] glyphWidths = Ff7PcExecutableData.ReadEndingCreditGlyphWidths(installation);
        Ff7EndingCreditRow[] rows = ReadRows(ReadMember(archive, "people.bin"), glyphWidths);
        if (installation.Localizer is { } localizer)
        {
            for (int index = 0; index < rows.Length; index++)
            {
                string? translated = localizer.Find(Key(index));
                if (translated is null || translated == DecodeText(rows[index].Glyphs, installation.Language))
                {
                    continue;
                }
                ValidateText(translated);
                rows[index] = rows[index] with { LocalizedText = translated };
            }
        }
        string[] fontNames = ["font.tex", "font_ub.tex", "font_ua.tex", "font_s.tex"];
        PcTexture[] fonts = fontNames.Select(name => archive.BindTexture(PcTexture.Read(ReadMember(archive, name)), name)).ToArray();
        PcTexture afterCreditsTexture = archive.BindTexture(PcTexture.Read(ReadMember(archive, "after_1.tex")), "after_1.tex");
        return new Ff7EndingCredits(rows, glyphWidths, fonts, afterCreditsTexture);
    }

    public PcTexture Font(int style)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(style);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(style, 5);
        return fonts[Math.Min(style, 3)];
    }

    public int GlyphAdvance(int style, byte glyph)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(style);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(style, 5);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(glyph, CenterCursor);
        return glyphWidths[glyph] >> (style / 3);
    }

    private static Ff7EndingCreditRow[] ReadRows(ReadOnlySpan<byte> source, int[] glyphWidths)
    {
        int rowCount = source.Length / RowSize;
        if (rowCount < ScrollWindowRows || source.Length % RowSize != 0)
        {
            throw new InvalidDataException("The native FFVII credit roll requires a complete window of 64-byte rows.");
        }

        Ff7EndingCreditRow[] rows = new Ff7EndingCreditRow[rowCount];
        for (int index = 0; index < rows.Length; index++)
        {
            ReadOnlySpan<byte> row = source.Slice(index * RowSize, RowSize);
            int style = BinaryPrimitives.ReadInt32LittleEndian(row);
            int drawArgument = BinaryPrimitives.ReadInt32LittleEndian(row[4..]);
            int verticalAdvance = BinaryPrimitives.ReadInt32LittleEndian(row[60..]);
            ReadOnlySpan<byte> glyphs = row.Slice(12, 48);
            int end = glyphs.IndexOf(EndOfGlyphs);
            if (style is < 0 or > 5 || drawArgument is < 0 or > 3 || verticalAdvance is <= 0 or > CanvasHeight || end < 0)
            {
                throw new InvalidDataException($"Native FFVII credit row {index} has invalid layout or glyph bounds.");
            }

            glyphs = glyphs[..end];
            bool centersCursor = false;
            int width = 0;
            foreach (byte glyph in glyphs)
            {
                if (glyph > CenterCursor)
                {
                    throw new InvalidDataException($"Native FFVII credit row {index} has an unsupported glyph control.");
                }
                if (glyph == CenterCursor)
                {
                    centersCursor = true;
                }
                else
                {
                    width += glyphWidths[glyph] >> (style / 3);
                }
            }

            int centeredX = centersCursor ? 0 : (CanvasWidth - width) >> 1;
            rows[index] = new Ff7EndingCreditRow((byte)style, drawArgument, centeredX, verticalAdvance, glyphs.ToArray());
        }
        return rows;
    }
}

public sealed partial class Ff7PcExecutableData
{
    internal static int[] ReadEndingCreditGlyphWidths(Ff7Installation installation)
    {
        Ff7PcExecutableImage image = GetNativeImage(installation);
        int[] widths = new int[48];
        ReadOnlySpan<byte> data = image.ReadVirtual(0x99C5F0, widths.Length * sizeof(int));
        for (int glyph = 0; glyph < widths.Length; glyph++)
        {
            widths[glyph] = BinaryPrimitives.ReadInt32LittleEndian(data[(glyph * sizeof(int))..]);
        }
        return widths;
    }
}
