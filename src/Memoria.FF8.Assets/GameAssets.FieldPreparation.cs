using Memoria.FF8.Resources;

namespace Memoria.FF8.Assets;

public sealed partial class GameAssets
{
    internal readonly record struct DecodedBackgroundTexture(TextureKey Key, TextureSourceRegion Region, TextureSourceAddress Alias, TextureSourceAddress Atlas);
    internal sealed record DecodedField(FieldAssets Field, IReadOnlyList<DecodedBackgroundTexture> BackgroundTextures);

    internal sealed record PreparedField(long CatalogGeneration, DecodedField Decoded, FieldAssets? Presentation = null, IReadOnlyDictionary<TextureKey, ResourceService.PreparedTexture>? Textures = null, IReadOnlyList<ResourceKey>? ConsumedResources = null);

    internal PreparedField? CaptureCachedField(int fieldId)
    {
        return overrides is null && fields.TryGetValue(fieldId, out var node) && node.Value.DecodedCatalogGeneration == resources.CatalogGeneration
            ? new(resources.CatalogGeneration, node.Value.Decoded, Textures: node.Value.Textures.CapturePreparedTextures()) : null;
    }

    private static long EstimatePreparedFieldBytes(FieldAssets field)
    {
        // The source and bound records share their decoded payloads and texture addressing data.
        return EstimateFieldBytes(field) + field.Background.Count * 176L + field.Models.Count * 224L;
    }

    internal bool CanPrepareField(int fieldId)
    {
        return overrides is null && (uint)fieldId < fieldNames.Length && !string.IsNullOrWhiteSpace(fieldNames[fieldId]) && !HasCachedField(fieldId);
    }

    // Call on a detached owner. Only decoded data and resolved images cross back to the live owner.
    internal PreparedField? PrepareField(int fieldId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        bool replacementFailed = false;
        void ObserveReplacementFailure(TextureKey _, Exception __) => replacementFailed = true;
        resources.ReplacementFailed += ObserveReplacementFailure;
        try
        {
            using AssetTextureScope textures = new(resources, measure: true);
            DecodedField decoded = DecodeFieldSource(fieldId, cancellationToken: cancellationToken);
            FieldAssets bound = BindFieldTextures(decoded, textures, cancellationToken);
            if (replacementFailed || EstimatePreparedFieldBytes(bound) + textures.EstimateBytes() > RevisitableFieldByteLimit)
            {
                return null;
            }
            FieldAssets presentation = ApplyModelOverrides(bound);
            return new(resources.CatalogGeneration, decoded, presentation, textures.CapturePreparedTextures(), resources.CaptureConsumedResources());
        }
        finally
        {
            resources.ReplacementFailed -= ObserveReplacementFailure;
        }
    }
}
