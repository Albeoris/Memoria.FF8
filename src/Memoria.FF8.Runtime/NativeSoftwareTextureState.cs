using System.Text.Json.Serialization;

namespace Memoria.FF8.Runtime;

public sealed record NativeSoftwareTextureState([property: JsonRequired] uint? LastTPage, [property: JsonRequired] ushort? EncodedClut, [property: JsonRequired] int? TextureX, [property: JsonRequired] int? TextureY, [property: JsonRequired] int? TextureByteOffset, [property: JsonRequired] int? PaletteByteOffset, [property: JsonRequired] int? Depth, [property: JsonRequired] byte? Abr, [property: JsonRequired] int? PageId)
{
    [JsonRequired]
    public bool? TexturePointerIsNull { get; init; }
    [JsonRequired]
    public bool? PalettePointerIsNull { get; init; }
    public static NativeSoftwareTextureState FromColdProcess() => new(0, 0, 0, 0, null, null, 0, 0, 0) { TexturePointerIsNull = true, PalettePointerIsNull = true };

    public static NativeSoftwareTextureState Unknown() => new(null, null, null, null, null, null, null, null, null);
}
public sealed record NativeSoftwareTexturePagePreparation(NativeSoftwareTextureState State, bool Depth3Diagnostic);

public static class NativeSoftwareTexturePreparation
{
    public static NativeSoftwareTexturePagePreparation PrepareTPage45B960(NativeSoftwareTextureState state, ushort page)
    {
        NativeSoftwareTextureState prepared = PrepareTPageState45B960(state, page, out bool diagnostic);
        return new(prepared, diagnostic);
    }

    internal static NativeSoftwareTextureState PrepareTPageState45B960(NativeSoftwareTextureState state, ushort page, out bool depth3Diagnostic)
    {
        return PrepareTPageState45B960(state, page, null, out depth3Diagnostic);
    }

    internal static NativeSoftwareTextureState PrepareNormalTexture(NativeSoftwareTextureState state, ushort page, ushort clut)
    {
        return PrepareTPageState45B960(state, page, (ushort)(clut & 0x7FFF), out _);
    }

    private static NativeSoftwareTextureState PrepareTPageState45B960(NativeSoftwareTextureState state, ushort page, ushort? encodedClut, out bool depth3Diagnostic)
    {
        ArgumentNullException.ThrowIfNull(state);
        uint previousPage = state.LastTPage ?? throw new NotSupportedException("Native texture page preparation requires its retained cached page comparison owner.");
        if (previousPage == page)
        {
            depth3Diagnostic = false;
            return encodedClut is ushort clut ? PrepareEncodedClut(state, clut) : state;
        }
        int x = (page & 15) << 6;
        int y = (page & 0x10) << 4;
        int depth = (page >> 7) & 3;
        depth3Diagnostic = depth == 3;
        // The polygon dispatch publishes both registers before any consumer can read the pair.
        return state with
        {
            LastTPage = page,
            TextureX = x,
            TextureY = y,
            TextureByteOffset = 2 * (y * 1024 + x),
            TexturePointerIsNull = false,
            Depth = depth3Diagnostic ? 1 : depth,
            Abr = (byte)((page >> 5) & 3),
            PageId = y / 256 * 16 + x / 64,
            EncodedClut = encodedClut ?? state.EncodedClut,
            PaletteByteOffset = encodedClut is ushort clutWord ? clutWord * 32 : state.PaletteByteOffset,
            PalettePointerIsNull = encodedClut.HasValue ? false : state.PalettePointerIsNull
        };
    }

    public static NativeSoftwareTextureState PrepareClut45B920(NativeSoftwareTextureState state, ushort clut, int imageLength)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentOutOfRangeException.ThrowIfNegative(imageLength);
        return PrepareEncodedClut(state, (ushort)(clut & 0x7FFF));
    }

    private static NativeSoftwareTextureState PrepareEncodedClut(NativeSoftwareTextureState state, ushort encoded)
    {
        int offset = encoded * 32;
        // Pointer preparation does not read palette entries; indexed spans validate their actual reads.
        if (state.EncodedClut == encoded && state.PaletteByteOffset == offset && state.PalettePointerIsNull == false)
        {
            return state;
        }
        return state with { EncodedClut = encoded, PaletteByteOffset = offset, PalettePointerIsNull = false };
    }
}
