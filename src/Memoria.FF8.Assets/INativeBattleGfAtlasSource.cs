using System.Collections.Immutable;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets;

/// <summary>Publishes the primary runtime's native GF page authority independently of model-resource selection.</summary>
public interface INativeBattleGfAtlasSource
{
    /// <summary>Whether equal registration and sample inputs select the same address for this mounted source.</summary>
    bool HasStableAddresses => false;
    TextureSourceAtlasAddress? TryGetGfAtlasAddress(ImmutableArray<NativeBattleTextureRegistration> registrations, ushort page, ushort clut, int x, int y, int width, int height, TexturePrimitiveSample? sample = null);
    ImmutableArray<TextureSourceAtlasAddress> GetGfAtlasPreparationAddresses(IReadOnlySet<int> effectIdentities) => [];

    /// <summary>Prepares the installed allocation used later by live material resolution within the decoded byte budget.</summary>
    PixelImage? PrepareInstalledGfAtlas(TextureSourceAtlasAddress address, long byteBudget) => null;
}
