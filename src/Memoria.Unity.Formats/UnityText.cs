using System.Numerics;

namespace Memoria.Unity.Formats;

public sealed record UnityCanvas(UnityReference Owner, bool Enabled, int RenderMode, UnityReference Camera, float PlaneDistance, bool PixelPerfect, bool ReceivesEvents, bool OverrideSorting, bool OverridePixelPerfect, int SortingLayer, short SortingOrder);
public sealed record UnityTextMesh(UnityReference Owner, string Text, float OffsetZ, float CharacterSize, float LineSpacing, byte Anchor, byte Alignment, float TabSize, int FontSize, int FontStyle, bool RichText, UnityReference Font, Vector4 Color);
public sealed record UnityGuiText(UnityReference Owner, bool Enabled, string Text, UnityReference Material, Vector2 PixelOffset, int Alignment, int Anchor, float TabSize, UnityReference Font, int FontSize, int FontStyle, Vector4 Color, bool AlignToPixel, bool RichText);
public sealed record UnityCgProgram(string Name, string Script, string PathName);
public readonly record struct UnityGlyph(int Index, Vector4 Uv, Vector4 Rectangle, float Width, bool Flipped);
public readonly record struct UnityKerningPair(int Key, float Adjustment);
public sealed record UnityFont(string Name, int AsciiStart, float Kerning, float LineSpacing, int CharacterSpacing, int Padding, int ConvertCase, UnityReference Material, IReadOnlyList<UnityGlyph> Glyphs, UnityReference Texture, IReadOnlyList<UnityKerningPair> Pairs, float PixelScale, ReadOnlyMemory<byte> FontData, float Size, float Ascent, int DefaultStyle, IReadOnlyList<string> FontNames, IReadOnlyList<UnityReference> Fallbacks, int RenderingMode);

public sealed partial class UnityArchive
{
    public UnityReference ReadCanvasRenderer(UnityObject asset)
    {
        UnityReader reader = UnityModelData.Open(this, asset, 222);
        UnityReference owner = reader.Pointer();
        reader.Finish();
        return owner;
    }

    public UnityCanvas ReadCanvas(UnityObject asset)
    {
        UnityReader reader = UnityModelData.Open(this, asset, 223);
        UnityReference owner = reader.Pointer();
        bool enabled = AlignedFlag(reader);
        int mode = reader.Int32();
        UnityReference camera = reader.Pointer();
        float distance = reader.Number();
        bool pixels = reader.Byte() != 0;
        bool events = reader.Byte() != 0;
        bool sort = reader.Byte() != 0;
        bool overridePixels = reader.Byte() != 0;
        int layer = reader.Int32();
        short order = (short)reader.UInt16();
        reader.Finish();
        return new UnityCanvas(owner, enabled, mode, camera, distance, pixels, events, sort, overridePixels, layer, order);
    }

    public UnityTextMesh ReadTextMesh(UnityObject asset)
    {
        UnityReader reader = UnityModelData.Open(this, asset, 102);
        UnityReference owner = reader.Pointer();
        string text = reader.AlignedString();
        float offset = reader.Number();
        float size = reader.Number();
        float spacing = reader.Number();
        byte anchor = reader.Byte();
        byte alignment = reader.Byte();
        reader.Align();
        float tab = reader.Number();
        int fontSize = reader.Int32();
        int style = reader.Int32();
        bool richText = AlignedFlag(reader);
        UnityReference font = reader.Pointer();
        Vector4 color = ReadColor32(reader);
        reader.Finish();
        return new UnityTextMesh(owner, text, offset, size, spacing, anchor, alignment, tab, fontSize, style, richText, font, color);
    }

    public UnityGuiText ReadGuiText(UnityObject asset)
    {
        UnityReader reader = UnityModelData.Open(this, asset, 132);
        UnityReference owner = reader.Pointer();
        bool enabled = AlignedFlag(reader);
        string text = reader.AlignedString();
        UnityReference material = reader.Pointer();
        Vector2 offset = reader.Point2();
        int alignment = reader.Int32();
        int anchor = reader.Int32();
        float tab = reader.Number();
        UnityReference font = reader.Pointer();
        int fontSize = reader.Int32();
        int style = reader.Int32();
        Vector4 color = ReadColor32(reader);
        bool pixels = reader.Byte() != 0;
        bool richText = reader.Byte() != 0;
        reader.Finish();
        return new UnityGuiText(owner, enabled, text, material, offset, alignment, anchor, tab, font, fontSize, style, color, pixels, richText);
    }

    public UnityFont ReadFont(UnityObject asset)
    {
        UnityReader reader = UnityModelData.Open(this, asset, 128);
        string name = reader.AlignedString();
        int start = reader.Int32();
        float kerning = reader.Number();
        float lineSpacing = reader.Number();
        int spacing = reader.Int32();
        int padding = reader.Int32();
        int convertCase = reader.Int32();
        UnityReference material = reader.Pointer();
        UnityGlyph[] glyphs = ReadRecords(reader, 44, r => new UnityGlyph(r.Int32(), r.Point4(), r.Point4(), r.Number(), AlignedFlag(r)));
        UnityReference texture = reader.Pointer();
        UnityKerningPair[] pairs = ReadRecords(reader, 8, r => new UnityKerningPair(r.Int32(), r.Number()));
        float scale = reader.Number();
        byte[] bytes = reader.Bytes(reader.Count(1));
        reader.Align();
        float size = reader.Number();
        float ascent = reader.Number();
        int style = reader.Int32();
        string[] names = ReadRecords(reader, 4, r => r.AlignedString());
        UnityReference[] fallbacks = reader.Pointers();
        int mode = reader.Int32();
        reader.Finish();
        return new UnityFont(name, start, kerning, lineSpacing, spacing, padding, convertCase, material, glyphs, texture, pairs, scale, bytes, size, ascent, style, names, fallbacks, mode);
    }

    public UnityCgProgram ReadCgProgram(UnityObject asset)
    {
        UnityReader reader = UnityModelData.Open(this, asset, 109);
        UnityCgProgram program = new(reader.AlignedString(), reader.AlignedString(), reader.AlignedString());
        reader.Finish();
        return program;
    }

    private static Vector4 ReadColor32(UnityReader reader)
    {
        return new Vector4(reader.Byte(), reader.Byte(), reader.Byte(), reader.Byte()) / 255;
    }
}
