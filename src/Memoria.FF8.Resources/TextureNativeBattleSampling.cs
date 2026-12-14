using Albeoris.Games.FF8.Imaging;

namespace Memoria.FF8.Resources;

/// <summary>The native allocation that owns a replacement, and the sampled rectangle within it in physical pixels.</summary>
public sealed record TextureNativeBattleSampling(TextureNativeBattleAllocation Allocation, Lazy<PixelImage> Image, int X, int Y, int Width, int Height)
{
    public int? DescriptorPage { get; init; }
    public int? FileCategory { get; init; }
    public int? AlternateXOffset { get; init; }
    public TextureNativeBattleResident? Resident { get; init; }
}

public readonly record struct TextureNativeBattleResident(int Slot, int Variant, int Identity);

/// <summary>Logical coordinates in the shared character texture page, before HD scaling.</summary>
public static class NativeBattleCharacterAtlas
{
    public const int WeaponHeight = 32;
    public const int WeaponY = 256 - WeaponHeight;
}

public enum TextureNativeBattleAllocation
{
    CharacterAtlas,
    MonsterAtlas,
    EffectAtlas,
    PngRepeat,
    PngClampToEdge
}
