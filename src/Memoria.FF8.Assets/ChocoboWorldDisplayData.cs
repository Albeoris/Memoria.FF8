using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Reflection.PortableExecutable;
using Memoria.FF8.Resources;

namespace Memoria.FF8.Assets;

public sealed class ChocoboWorldDisplayData
{
    private readonly Dictionary<uint, ImmutableArray<byte>> banks = [];
    private readonly Dictionary<(int Event, int Scene), int> sceneFlags = [];
    public int EventFlags(int kind, int scene) => sceneFlags.GetValueOrDefault((kind, scene));
    public ImmutableArray<uint> Ground { get; }
    public ImmutableArray<byte> DamageOffsets { get; }

    internal ChocoboWorldDisplayData(PEReader pe)
    {
        foreach (uint bank in new uint[] { 0x4167FC, 0x416810, 0x416CC4, 0x417248, 0x417324 })
        {
            ReadOnlySpan<byte> table = NativeChocoboWorldAnimationState.ReadClips(pe, bank);
            banks.Add(bank, table.ToArray().ToImmutableArray());
        }
        for (int kind = 0; kind < 14; kind++)
        {
            uint script = BinaryPrimitives.ReadUInt32LittleEndian(NativeChocoboWorldPresentationReader.ReadSectionData(pe, 0xF380 + kind * 8, 4).AsSpan());
            if (script == 0)
            {
                continue;
            }
            for (int scene = 1; ; scene++)
            {
                var instruction = NativeChocoboWorldPresentationReader.ReadSectionData(pe, checked((int)script - 0x400000 + (scene - 1) * 8), 8).AsSpan();
                if (BinaryPrimitives.ReadUInt16LittleEndian(instruction) == 255)
                {
                    break;
                }
                sceneFlags.Add((kind, scene), instruction[4]);
            }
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
            rows[y + row] = (rows[y + row] & ~mask) | Shift(sprite.Rows[row], x);
        }
    }

    private static uint Shift(uint bits, int x) => x < 0 ? bits >> -x : bits << x;
}
