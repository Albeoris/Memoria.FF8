using System.Collections.Immutable;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF8.Assets;
using Memoria.FF8.Mods;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal sealed record BattleEffectTexturePreparationSource(ResourceService Resources, long CatalogGeneration, INativeBattleGfAtlasSource? AtlasSource, DemasterTextureResolver? Resolver)
{
    private static readonly ImmutableHashSet<int> StockOdinAtlas = [NativeBattleEffectIdentity.IndexFromBindingEffect(NativeBattleEffect187Profile.Effect)];
    private const long MaximumDecodedBytes = 32L * 1024 * 1024;
    private const int MaximumImages = 16;
    private const long MaximumOpeningEncodedBytes = 8L * 1024 * 1024;
    private const long MaximumEdenOpeningEncodedBytes = 24L * 1024 * 1024;
    private const long MaximumEdenFirstScrollEncodedBytes = 32L * 1024 * 1024;
    private const long MaximumEdenSecondScrollEncodedBytes = 52L * 1024 * 1024;
    private const long MaximumEdenLaterScrollEncodedBytes = 88L * 1024 * 1024;
    private const long MaximumEdenArchiveEncodedBytes = 58L * 1024 * 1024;
    private const long MaximumEdenCompoundEncodedBytes = 122L * 1024 * 1024;
    private const long MaximumOpeningMaterializationBytes = 24L * 1024 * 1024;
    private const int MaximumGilgameshOpeningImages = 2;
    private const long MaximumGilgameshOpeningBytes = 32L * 1024 * 1024;
#if MEMORIA_DX12
    private const long MaximumAtlasEncodedBytes = 12L * 1024 * 1024;
    private const long MaximumAtlasMaterializationBytes = 48L * 1024 * 1024;
#endif

    internal bool IsCurrent => HasCurrentCatalog && ReferenceEquals(Resources.GetSource<INativeBattleGfAtlasSource>(), AtlasSource);
    internal bool HasCurrentCatalog => Resources.CatalogGeneration == CatalogGeneration;

    internal DemasterTextureResolver.BattleContentRetention? CreateBattleContentRetention() => HasCurrentCatalog ? Resolver?.BeginBattleContentRetention(Resources.Source) : null;

    internal void PrepareEdenOpening(DemasterTextureResolver.BattleContentRetention retention, NativeBattleEffectBinding binding, ImmutableArray<byte> edge)
    {
        if (!HasCurrentCatalog || !retention.IsActive)
        {
            return;
        }
        try
        {
            PrepareUploads(NativeBattlePcTextureUploadSource.EdenOpeningPages(binding, edge), MaximumEdenOpeningEncodedBytes);
            if (HasCurrentCatalog && retention.IsActive)
            {
                PrepareUploads(NativeBattlePcTextureUploadSource.EdenFirstScrollPages(binding), MaximumEdenFirstScrollEncodedBytes);
            }
            if (HasCurrentCatalog && retention.IsActive)
            {
                PrepareUploads(NativeBattlePcTextureUploadSource.EdenSecondScrollPages(binding), MaximumEdenSecondScrollEncodedBytes, prepareCompressed: true);
            }
            if (HasCurrentCatalog && retention.IsActive)
            {
                PrepareUploads(NativeBattlePcTextureUploadSource.EdenLaterScrollPages(binding), MaximumEdenLaterScrollEncodedBytes, prepareCompressed: true);
            }
            if (HasCurrentCatalog && retention.IsActive)
            {
                PrepareUploads(NativeBattlePcTextureUploadSource.EdenCompleteArchivePages(binding), MaximumEdenArchiveEncodedBytes, prepareCompressed: true);
            }
            if (HasCurrentCatalog && retention.IsActive)
            {
                PrepareUploads(NativeBattlePcTextureUploadSource.EdenCompoundPages(binding), MaximumEdenCompoundEncodedBytes, prepareCompressed: true);
            }
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException or NotSupportedException or ArgumentOutOfRangeException or OverflowException)
        {
            // A missing file or an unsupported opening can still use the ordinary live source.
        }

        void PrepareUploads(IEnumerable<TextureSourceUpload> uploads, long remaining, bool prepareCompressed = false)
        {
            foreach (TextureSourceUpload upload in uploads)
            {
                if (!HasCurrentCatalog || !retention.IsActive || remaining == 0)
                {
                    return;
                }
                remaining -= prepareCompressed ? retention.PrepareCompressedUpload(Resources.Source, upload, remaining) : retention.PrepareUpload(Resources.Source, upload, remaining);
            }
        }
    }

    internal PreparedBattleEffectImages? Prepare(IReadOnlySet<int> effectIdentities, NativeBattleEffectInitializerAsset? commonTexture = null, GameAssets? game = null, bool hasNativeGilgameshSupport = false)
    {
        if (!IsCurrent)
        {
            return null;
        }
        if (Resolver is not { } resolver)
        {
            return PrepareStockOdin(effectIdentities);
        }

        ImmutableArray<DecodedModImage>.Builder images = ImmutableArray.CreateBuilder<DecodedModImage>();
        HashSet<PixelImage> seen = new(ReferenceEqualityComparer.Instance);
        long remaining = MaximumDecodedBytes;
        long gilgameshBytes = 0;
        int gilgameshImages = 0;
        if (commonTexture is not null && resolver.CanPrepareContentUploads(Resources.Source))
        {
            PrepareCommon(commonTexture);
        }
        IReadOnlyList<TextureSourceAtlasAddress> addresses = effectIdentities.Count > 0 && AtlasSource is not null ? AtlasSource.GetGfAtlasPreparationAddresses(effectIdentities) : [];
#if MEMORIA_DX12
        long atlasEncodedRemaining = addresses.Count > 0 && GpuTriangleRenderer.SupportsDx12BlockTextures ? MaximumAtlasEncodedBytes : 0;
        long atlasMaterializationRemaining = MaximumAtlasMaterializationBytes;
#endif
        foreach (TextureSourceAtlasAddress address in addresses)
        {
            if (!IsCurrent)
            {
                return null;
            }
            if (images.Count >= MaximumImages)
            {
                break;
            }
            TextureKey key = new(new("battle/native-gf-atlas"), $"preload/{address.Name}/{address.FirstImage}{address.Variant}");
            TextureBuildContext context = new(key, Resources.Source, CatalogGeneration, "native-battle-gf-atlas", address.CanvasWidth, address.CanvasHeight, static () => throw new InvalidOperationException("GF atlas preparation does not sample the live texture.")) { NativeAtlas = address };
            try
            {
#if MEMORIA_DX12
                if (resolver.PrepareCompressedGfAtlas(context, atlasEncodedRemaining, atlasMaterializationRemaining) is { } compressed && GpuTriangleRenderer.CanPreloadDx12BlockTexture(compressed.Image.Image))
                {
                    if (seen.Add(compressed.Image.Image))
                    {
                        images.Add(compressed.Image);
                        atlasEncodedRemaining -= compressed.EncodedBytes;
                        atlasMaterializationRemaining -= compressed.MaterializationBytes;
                    }
                    continue;
                }
#endif
                if (remaining > 0)
                {
                    Add(resolver.PrepareGfAtlas(context, remaining));
                }
            }
            catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException or NotSupportedException)
            {
                // Live texture resolution retains its ordinary validation and fallback.
            }
        }
        if (game is not null && effectIdentities.Contains(NativeBattleEffectIdentity.IndexFromBindingEffect(NativeBattlePcTextureUploadSource.BahamutEffect)) && resolver.CanPrepareContentUploads(Resources.Source))
        {
            PrepareCompressedOpening(game);
        }
        if (hasNativeGilgameshSupport && game is not null && resolver.CanPrepareContentUploads(Resources.Source))
        {
            PrepareGilgameshOpening(game);
        }
        return images.Count == 0 || !IsCurrent ? null : new(this, images.ToImmutable(), gilgameshBytes, gilgameshImages);

        void PrepareCommon(NativeBattleEffectInitializerAsset texture)
        {
            try
            {
                foreach (TextureSourceUpload upload in NativeBattlePcTextureUploadSource.CommonBattlePages(texture))
                {
                    if (!IsCurrent || images.Count >= MaximumImages || remaining == 0)
                    {
                        return;
                    }
                    Add(resolver.PrepareContentUpload(Resources.Source, upload, remaining));
                }
            }
            catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException or NotSupportedException)
            {
                // Live texture resolution retains its ordinary validation and fallback.
            }
        }

        void Add(DecodedModImage? image)
        {
            if (image is not null && seen.Add(image.Image))
            {
                images.Add(image);
                remaining -= image.MipLevels.Sum(level => (long)level.Width * level.Height * 4);
            }
        }

        void PrepareGilgameshOpening(GameAssets selectedGame)
        {
            try
            {
                foreach (TextureSourceUpload upload in NativeBattlePcTextureUploadSource.GilgameshOpeningPages(selectedGame))
                {
                    if (!IsCurrent || gilgameshImages == MaximumGilgameshOpeningImages || gilgameshBytes >= MaximumGilgameshOpeningBytes)
                    {
                        break;
                    }
                    DecodedModImage? image = resolver.PrepareContentUpload(Resources.Source, upload, MaximumGilgameshOpeningBytes - gilgameshBytes);
                    if (image is not null && seen.Add(image.Image))
                    {
                        images.Add(image);
                        gilgameshBytes += image.MipLevels.Sum(level => (long)level.Width * level.Height * 4);
                        gilgameshImages++;
                    }
                }
            }
            catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException or NotSupportedException)
            {
                // Live texture resolution retains its ordinary validation and fallback.
            }
        }

        void PrepareCompressedOpening(GameAssets selectedGame)
        {
            if (!IsCurrent)
            {
                return;
            }
            long encodedRemaining = MaximumOpeningEncodedBytes;
            long materializationRemaining = MaximumOpeningMaterializationBytes;
            try
            {
                NativeBattleEffectBinding binding = selectedGame.ReadBattleEffectBinding(NativeBattlePcTextureUploadSource.BahamutEffect);
                foreach (TextureSourceUpload upload in NativeBattlePcTextureUploadSource.BahamutOpeningPages(binding))
                {
                    if (!IsCurrent)
                    {
                        break;
                    }
                    var prepared = resolver.PrepareCompressedContentUpload(Resources.Source, upload, encodedRemaining, materializationRemaining);
                    if (prepared is { } ready && seen.Add(ready.Image.Image))
                    {
                        images.Add(ready.Image);
                        encodedRemaining -= ready.EncodedBytes;
                        materializationRemaining -= ready.MaterializationBytes;
                    }
                }
            }
            catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException or NotSupportedException)
            {
                // Live texture resolution retains its ordinary validation and fallback.
            }
        }
    }

    private PreparedBattleEffectImages? PrepareStockOdin(IReadOnlySet<int> effectIdentities)
    {
        if (AtlasSource is not { } atlas || !StockOdinAtlas.Overlaps(effectIdentities))
        {
            return null;
        }
        ImmutableArray<DecodedModImage>.Builder images = ImmutableArray.CreateBuilder<DecodedModImage>();
        long remaining = MaximumDecodedBytes;
        foreach (TextureSourceAtlasAddress address in atlas.GetGfAtlasPreparationAddresses(StockOdinAtlas))
        {
            if (!IsCurrent)
            {
                return null;
            }
            if (images.Count == MaximumImages || remaining <= 0)
            {
                break;
            }
            try
            {
                if (atlas.PrepareInstalledGfAtlas(address, remaining) is { } image && !images.Any(prepared => ReferenceEquals(prepared.Image, image)))
                {
                    images.Add(new(image, [image]));
                    remaining -= (long)image.Width * image.Height * 4;
                }
            }
            catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException or NotSupportedException or ObjectDisposedException)
            {
                // Live lookup can still use the original game texture.
            }
        }
        return images.Count == 0 || !IsCurrent ? null : new(this, images.ToImmutable(), 0, 0);
    }
}

internal sealed record PreparedBattleEffectImages(BattleEffectTexturePreparationSource Source, ImmutableArray<DecodedModImage> Images, long GilgameshOpeningBytes, int GilgameshOpeningImageCount)
{
    // Gilgamesh can start from the native entry callback before any player command.
    internal IEnumerable<PixelImage> PreloadOrder => Images.TakeLast(GilgameshOpeningImageCount).Concat(Images.SkipLast(GilgameshOpeningImageCount)).Select(image => image.Image);
}

internal sealed record PreparedBc7Upload(Bc7TextureLevel Source, Rgba32[] Pixels)
{
#if MEMORIA_DX12
    internal const long MaximumDecodedBytes = 32L * 1024 * 1024;

    internal static Dictionary<PixelImage, PreparedBc7Upload>? Prepare(IEnumerable<PixelImage> images, long byteBudget = MaximumDecodedBytes)
    {
        Dictionary<PixelImage, PreparedBc7Upload> uploads = new(ReferenceEqualityComparer.Instance);
        foreach (PixelImage image in images)
        {
            long bytes = (long)image.Width * image.Height * 4;
            if (bytes > byteBudget || uploads.ContainsKey(image) || Bc7TextureLevel.Find(image) is not { FileVersion: not null } source)
            {
                continue;
            }
            uploads.Add(image, new(source, source.DecodePixels()));
            byteBudget -= bytes;
        }
        return uploads.Count == 0 ? null : uploads;
    }
#endif
}
