using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Reflection.PortableExecutable;
using Memoria.FF8.Resources;

namespace Memoria.FF8.Assets;

public sealed class ChocoboWorldDisplayData
{
    private readonly Dictionary<uint, ImmutableArray<byte>> banks = [];
    private readonly record struct EventScene(ushort MainClip, ushort OverlayClip, byte Flags);
    private readonly ImmutableArray<EventScene>[] eventScripts = new ImmutableArray<EventScene>[14];
    private ReadOnlySpan<EventScene> EventScript(int kind) => (uint)kind < eventScripts.Length ? eventScripts[kind].AsSpan() : [];

    public int EventFlags(int kind, int scene)
    {
        ReadOnlySpan<EventScene> script = EventScript(kind);
        return scene > 0 && scene <= script.Length ? script[scene - 1].Flags : 0;
    }

    internal (int Main, int Overlay) EventClips(int kind, int scene)
    {
        ReadOnlySpan<EventScene> script = EventScript(kind);
        if (script.IsEmpty)
        {
            return (1, 0);
        }
        EventScene entry = script[Math.Clamp(scene, 1, script.Length) - 1];
        return (entry.MainClip, entry.OverlayClip);
    }

    public ImmutableArray<uint> Ground { get; }
    public ImmutableArray<byte> DamageOffsets { get; }

    internal ChocoboWorldDisplayData(PEReader pe)
    {
        foreach (uint bank in new uint[] { 0x4167FC, 0x416810, 0x416CC4, 0x417248, 0x417324 })
        {
            ReadOnlySpan<byte> table = NativeChocoboWorldAnimationState.ReadClips(pe, bank);
            banks.Add(bank, table.ToArray().ToImmutableArray());
        }
        for (int kind = 0; kind < eventScripts.Length; kind++)
        {
            uint script = BinaryPrimitives.ReadUInt32LittleEndian(NativeChocoboWorldPresentationReader.ReadSectionData(pe, 0xF380 + kind * 8, 4).AsSpan());
            if (script == 0)
            {
                continue;
            }
            var scenes = ImmutableArray.CreateBuilder<EventScene>();
            for (int scene = 0; ; scene++)
            {
                var instruction = NativeChocoboWorldPresentationReader.ReadSectionData(pe, checked((int)script - 0x400000 + scene * 8), 8).AsSpan();
                ushort main = BinaryPrimitives.ReadUInt16LittleEndian(instruction);
                if (main == 255)
                {
                    break;
                }
                scenes.Add(new(main, BinaryPrimitives.ReadUInt16LittleEndian(instruction[2..]), instruction[4]));
            }
            eventScripts[kind] = scenes.ToImmutable();
        }
        // The companion initializes the eight scrolling rows from immediate operands.
        var ground = ImmutableArray.CreateBuilder<uint>(8);
        for (int row = 0; row < 8; row++)
        {
            ground.Add(BinaryPrimitives.ReadUInt32LittleEndian(NativeChocoboWorldPresentationReader.ReadSectionData(pe, 0x4AF2 + 10 * row, 4).AsSpan()));
        }
        Ground = ground.MoveToImmutable();
        DamageOffsets = NativeChocoboWorldPresentationReader.ReadSectionData(pe, 0xF1A8, 12);
    }

    public ReadOnlySpan<byte> Bank(uint bank) => banks.GetValueOrDefault(bank).AsSpan();
}

public sealed partial class ChocoboWorldPresentationAssets
{
    public ChocoboWorldDisplayData? DisplayData { get; internal init; }
    public string? CompanionDirectory { get; internal init; }

    public void DrawSprite(Span<uint> rows, int id, int x, int y)
    {
        DrawSprite(rows, id, x, y, default);
    }

    /// <summary>Draws the sprite and accumulates its set and cleared LCD pixels in the supplied mask.</summary>
    public void DrawSprite(Span<uint> rows, int id, int x, int y, Span<uint> written)
    {
        if (!TryGetFrame(id, out var sprite))
        {
            return;
        }
        if (!sprite.Tiles.IsDefault)
        {
            foreach (var tile in sprite.Tiles)
            {
                int left = x + tile.X;
                int top = y + tile.Y;
                if (left <= -8 || left >= 32)
                {
                    continue;
                }
                for (int row = Math.Max(0, -top); row < Math.Min(8, 32 - top); row++)
                {
                    uint ink = (byte)(tile.Ink >> (8 * row));
                    uint clear = (byte)(tile.Clear >> (8 * row));
                    rows[top + row] = (rows[top + row] & ~Shift(clear, left)) | Shift(ink, left);
                    if (!written.IsEmpty)
                    {
                        written[top + row] |= Shift(ink | clear, left);
                    }
                }
            }
            return;
        }
        if (x <= -32 || x >= 32)
        {
            return;
        }
        bool glyph = id >= ChocoboWorldPresentationResource.FirstHexGlyphId;
        int height = glyph ? 6 : sprite.Height;
        uint mask = glyph ? Shift(15, x) : 0;
        for (int row = Math.Max(0, -y); row < Math.Min(height, 32 - y); row++)
        {
            uint ink = Shift(sprite.Rows[row], x);
            rows[y + row] = (rows[y + row] & ~mask) | ink;
            if (!written.IsEmpty)
            {
                written[y + row] |= mask | ink;
            }
        }
    }

    /// <summary>Returns the silhouette of a sprite or an ordered group of its tiles at the given LCD position.</summary>
    public void SpriteSilhouette(Span<uint> coverage, int id, int x, int y, int firstTile = 0, int tileCount = int.MaxValue)
    {
        if (!TryGetFrame(id, out var sprite))
        {
            return;
        }
        if (sprite.Tiles.IsDefaultOrEmpty)
        {
            // A replacement mono32 image has no tile boundaries to identify actors in a composite frame.
            if (firstTile != 0 || tileCount != int.MaxValue)
            {
                return;
            }
            Span<uint> inkRows = stackalloc uint[sprite.Height];
            sprite.Rows.AsSpan().CopyTo(inkRows);
            FillSpriteSilhouette(inkRows);
            if (x is > -32 and < 32)
            {
                for (int row = Math.Max(0, -y); row < Math.Min(inkRows.Length, 32 - y); row++)
                {
                    coverage[y + row] |= Shift(inkRows[row], x);
                }
            }
            return;
        }
        if (firstTile >= sprite.Tiles.Length || tileCount <= 0)
        {
            return;
        }
        var tiles = sprite.Tiles.AsSpan(firstTile, Math.Min(tileCount, sprite.Tiles.Length - firstTile));
        int left = int.MaxValue;
        int top = int.MaxValue;
        int right = int.MinValue;
        int bottom = int.MinValue;
        foreach (var tile in tiles)
        {
            left = Math.Min(left, tile.X - 1);
            top = Math.Min(top, tile.Y - 1);
            right = Math.Max(right, tile.X + 8);
            bottom = Math.Max(bottom, tile.Y + 8);
        }
        int width = right - left + 1;
        if (width > 128)
        {
            throw new InvalidDataException("A Chocobo World sprite exceeds the supported silhouette width.");
        }
        Span<UInt128> ink = stackalloc UInt128[bottom - top + 1];
        ink.Clear();
        foreach (var tile in tiles)
        {
            int shift = tile.X - left;
            for (int row = 0; row < 8; row++)
            {
                UInt128 value = (byte)(tile.Ink >> (8 * row));
                UInt128 clear = (byte)(tile.Clear >> (8 * row));
                ref UInt128 line = ref ink[tile.Y - top + row];
                line = (line & ~(clear << shift)) | (value << shift);
            }
        }
        FillEnclosedPixels(ink, width);
        for (int row = 1; row < ink.Length - 1; row++)
        {
            int destination = y + top + row;
            int shift = x + left;
            if ((uint)destination < 32 && shift is > -128 and < 32)
            {
                coverage[destination] |= (uint)(shift < 0 ? ink[row] >> -shift : ink[row] << shift);
            }
        }
    }

    /// <summary>Fills the enclosed interior of ink outlines and leaves exterior gaps transparent.</summary>
    public static void FillSpriteSilhouette(Span<uint> rows)
    {
        Span<UInt128> ink = stackalloc UInt128[rows.Length + 2];
        ink[0] = 0;
        ink[^1] = 0;
        for (int row = 0; row < rows.Length; row++)
        {
            ink[row + 1] = (UInt128)rows[row] << 1;
        }
        FillEnclosedPixels(ink, 34);
        for (int row = 0; row < rows.Length; row++)
        {
            rows[row] = (uint)(ink[row + 1] >> 1);
        }
    }

    private static void FillEnclosedPixels(Span<UInt128> ink, int width)
    {
        UInt128 full = width == 128 ? UInt128.MaxValue : ((UInt128)1 << width) - 1;
        Span<UInt128> exterior = stackalloc UInt128[ink.Length];
        exterior.Fill(1 | ((UInt128)1 << (width - 1)));
        exterior[0] = full;
        exterior[^1] = full;
        // Four-neighbor connectivity preserves the interior of a diagonal one-pixel outline.
        bool changed;
        do
        {
            changed = false;
            for (int row = 1; row < ink.Length - 1; row++)
            {
                UInt128 previous = exterior[row];
                UInt128 neighbors = previous | (previous << 1) | (previous >> 1) | exterior[row - 1] | exterior[row + 1];
                exterior[row] = neighbors & full & ~ink[row];
                changed |= exterior[row] != previous;
            }
        }
        while (changed);
        for (int row = 1; row < ink.Length - 1; row++)
        {
            ink[row] = full & ~exterior[row];
        }
    }

    private static uint Shift(uint bits, int x) => x < 0 ? bits >> -x : bits << x;
}
