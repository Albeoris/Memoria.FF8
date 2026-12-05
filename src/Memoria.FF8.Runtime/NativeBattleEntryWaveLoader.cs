using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Runtime.InteropServices;

namespace Memoria.FF8.Runtime;

public sealed record NativeBattleEntryWaveStep(byte Phase, byte Completion, bool Completed, bool RequestFile, uint? TimAddress, uint? SoundSourceAddress);

/// <summary>500AC0's command9 task, including the PC5011A0 completion-only stub.</summary>
public static class NativeBattleEntryWaveLoader
{
    public const ushort FileId = 0xA5;
    public const uint Destination = NativeBattleFileStaging.Address + 0x900;
    private const int TimOffsetField = 4;

    public static NativeBattleEntryWaveStep Advance500AC0(byte phase, byte completion, int? ioResult, NativeBattleFileStaging? staging)
    {
        if (phase == 0)
        {
            return new(1, completion, false, true, null, null);
        }
        if (phase == 1)
        {
            int result = ioResult ?? throw new NotSupportedException("Native500AC0 requires its current signed1D999C8 IO result.");
            if (result < 0)
            {
                return new(phase, completion, false, false, null, null);
            }
            NativeBattleFileStaging current = staging ?? throw new NotSupportedException("Native500AC0 requires its current199B018 staging allocation.");
            uint tim = unchecked(Destination + BinaryPrimitives.ReadUInt32LittleEndian(current.Read(Destination + TimOffsetField, 4)));
            uint sound = unchecked(Destination + BinaryPrimitives.ReadUInt32LittleEndian(current.Read(Destination + 12, 4)));
            //5011A0 ignores its source operand and writes BYTE[completion]=1 on this PC build.
            return new(2, 1, true, false, tim, sound);
        }
        return new(phase, completion, phase == 2 && completion != 0, false, null, null);
    }

    /// <summary>Reads one complete indexed page and its CLUT from the initial wave upload.</summary>
    public static bool TryReadInitialTexturePage(NativeBattleArchiveFile wave, NativeBattleEffectInitializerAsset common, ushort page, ushort clut, out NativeBattleEffectTextureState paletteState, out NativeBattlePcTextureWindowPixels pixels)
    {
        paletteState = null!;
        pixels = null!;
        NativeBattleTextureFileIdentity shared = NativeBattleSharedEffectTexture.File;
        if (wave is not { FileId: FileId, Name: "b0wave.dat", Bytes.Length: >= 16 } || common.Name != shared.Name || (page & 0x1C0) != 0)
        {
            return false;
        }

        ReadOnlySpan<byte> data = wave.Bytes.AsSpan();
        uint offset = BinaryPrimitives.ReadUInt32LittleEndian(data[TimOffsetField..]);
        if (offset < 16 || offset > data.Length || !TryReadIndexedTim(data[(int)offset..], out var image, out var palette, out var imageBytes, out var paletteBytes) ||
            !TryReadIndexedTim(common.Data.AsSpan(), out var commonImage, out var commonPalette, out _, out _) || image != commonImage || palette != commonPalette)
        {
            return false;
        }

        const int wordWidth = 64;
        int x = (page & 15) * wordWidth;
        int y = (page & 16) * 16;
        int paletteX = (clut & 63) * 16;
        int paletteY = (clut & 0x7FFF) >> 6;
        int imageColumn = x - image.X;
        if (imageColumn < 0 || imageColumn >= image.Width || y != image.Y || paletteX != palette.X || paletteY < palette.Y || paletteY >= palette.Y + palette.Height)
        {
            return false;
        }

        byte[] rawWords = new byte[2 * wordWidth * image.Height];
        for (int row = 0; row < image.Height; row++)
        {
            imageBytes.Slice(2 * (image.Width * row + imageColumn), 2 * wordWidth).CopyTo(rawWords.AsSpan(2 * wordWidth * row));
        }
        byte[] paletteRow = paletteBytes.Slice(2 * palette.Width * (paletteY - palette.Y), 2 * palette.Width).ToArray();

        NativeBattleTextureOrigin origin = new(shared.Name, 0, NativeBattleTextureRole.Pixels, 4, image.Width, image.Height)
        {
            Domain = shared.Domain,
            Kind = NativeBattleTextureSourceKind.Tim,
            PaletteRectangle = palette,
            SourceOwner = wave.Name,
            SourceOffset = (int)offset
        };
        NativeBattleTextureOrigin paletteOrigin = origin with { Role = NativeBattleTextureRole.Clut, WidthWords = palette.Width, Height = palette.Height };
        var sources = NativeBattleTextureProvenance.Overwrite(null, palette.X, palette.Y, palette.Width, palette.Height, paletteOrigin);
        sources = NativeBattleTextureProvenance.Overwrite(sources, image.X, image.Y, image.Width, image.Height, origin);

        // The three disjoint page uploads each assign the shared CLUT to the latest owner.
        var registrations = ImmutableArray.CreateBuilder<NativeBattleTextureRegistration>(3);
        for (int part = 0; part < 3; part++)
        {
            NativeBattleTextureSourceRegion source = sources!.Value[part + 1];
            registrations.Add(new(source.Origin, source.X, source.Y, source.WidthWords, source.Height, [])
            {
                CopyHistoryKnown = true,
                CopyOrder = [],
                PaletteOwnedSpans = part == 2 ? [new(palette.X, palette.Y, palette.Width, palette.Height)] : []
            });
        }

        var owners = registrations.MoveToImmutable();
        NativeBattleEffectMemoryRegion paletteRegion = new(2 * (1024 * paletteY + paletteX), ImmutableCollectionsMarshal.AsImmutableArray(paletteRow));
        paletteState = new(ImmutableArray.CreateRange(new NativeBattleEffectTimUpload?[32]), 0, null, [paletteRegion]) { LiveTextureSources = sources, TextureRegistrations = owners };
        pixels = new(x, y, wordWidth, image.Height, ImmutableCollectionsMarshal.AsImmutableArray(rawWords)) { LiveTextureSources = sources, TextureRegistrations = owners };
        return true;
    }

    private static bool TryReadIndexedTim(ReadOnlySpan<byte> tim, out NativeBattleEffectTextureRectangle image, out NativeBattleEffectTextureRectangle palette, out ReadOnlySpan<byte> imageBytes, out ReadOnlySpan<byte> paletteBytes)
    {
        image = null!;
        palette = null!;
        imageBytes = default;
        paletteBytes = default;
        return tim.Length >= 8 && BinaryPrimitives.ReadUInt32LittleEndian(tim) == 16 && BinaryPrimitives.ReadUInt32LittleEndian(tim[4..]) == 8 &&
            TryReadTimBlock(tim[8..], out palette, out paletteBytes, out int paletteLength) && palette is { Width: 16, Height: > 0 and <= 32 } && (palette.X & 15) == 0 &&
            TryReadTimBlock(tim[(8 + paletteLength)..], out image, out imageBytes, out _) && image is { Width: 192, Height: 256 } && (image.X & 63) == 0 && (image.Y & 255) == 0 &&
            (image.X >= palette.X + palette.Width || palette.X >= image.X + image.Width || image.Y >= palette.Y + palette.Height || palette.Y >= image.Y + image.Height);
    }

    private static bool TryReadTimBlock(ReadOnlySpan<byte> data, out NativeBattleEffectTextureRectangle rectangle, out ReadOnlySpan<byte> pixels, out int length)
    {
        rectangle = null!;
        pixels = default;
        length = 0;
        if (data.Length < 12)
        {
            return false;
        }
        uint blockLength = BinaryPrimitives.ReadUInt32LittleEndian(data);
        int x = BinaryPrimitives.ReadInt16LittleEndian(data[4..]);
        int y = BinaryPrimitives.ReadInt16LittleEndian(data[6..]);
        int width = BinaryPrimitives.ReadInt16LittleEndian(data[8..]);
        int height = BinaryPrimitives.ReadInt16LittleEndian(data[10..]);
        if (x < 0 || y < 0 || width <= 0 || height <= 0 || x + width > 1024 || y + height > 512 || blockLength > data.Length || blockLength != 12 + 2 * width * height)
        {
            return false;
        }
        length = (int)blockLength;
        rectangle = new((short)x, (short)y, (short)width, (short)height);
        pixels = data[12..length];
        return true;
    }
}
