using System.Collections.Immutable;
using Memoria.FF8.Assets;
using Memoria.FF8.Mods;
using Memoria.FF8.Resources;

namespace Memoria.FF8;

internal sealed record BattleGfAtlasPreparationSource(ResourceService Resources, long CatalogGeneration, INativeBattleGfAtlasSource AtlasSource, DemasterTextureResolver Resolver)
{
    private const long MaximumDecodedBytes = 32L * 1024 * 1024;
    private const int MaximumAtlases = 16;

    internal bool IsCurrent => Resources.CatalogGeneration == CatalogGeneration && ReferenceEquals(Resources.GetSource<INativeBattleGfAtlasSource>(), AtlasSource);

    internal PreparedBattleGfAtlases? Prepare(IReadOnlySet<int> effectIdentities)
    {
        if (effectIdentities.Count == 0 || !IsCurrent)
        {
            return null;
        }

        ImmutableArray<DecodedModImage>.Builder atlases = ImmutableArray.CreateBuilder<DecodedModImage>();
        long remaining = MaximumDecodedBytes;
        foreach (TextureSourceAtlasAddress address in AtlasSource.GetGfAtlasPreparationAddresses(effectIdentities))
        {
            if (!IsCurrent)
            {
                return null;
            }
            if (atlases.Count >= MaximumAtlases || remaining == 0)
            {
                break;
            }
            TextureKey key = new(new("battle/native-gf-atlas"), $"preload/{address.Name}/{address.FirstImage}{address.Variant}");
            TextureBuildContext context = new(key, Resources.Source, CatalogGeneration, "native-battle-gf-atlas", address.CanvasWidth, address.CanvasHeight, static () => throw new InvalidOperationException("GF atlas preparation does not sample the live texture.")) { NativeAtlas = address };
            try
            {
                if (Resolver.PrepareGfAtlas(context, remaining) is { } atlas)
                {
                    atlases.Add(atlas);
                    remaining -= atlas.MipLevels.Sum(image => image.Pixels.LongLength * 4);
                }
            }
            catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException or NotSupportedException)
            {
                // Live texture resolution retains its ordinary validation and fallback.
            }
        }
        return atlases.Count == 0 || !IsCurrent ? null : new(this, atlases.ToImmutable());
    }
}

internal sealed record PreparedBattleGfAtlases(BattleGfAtlasPreparationSource Source, ImmutableArray<DecodedModImage> Atlases);
