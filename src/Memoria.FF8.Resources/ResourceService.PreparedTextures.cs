using Albeoris.Games.FF8.Imaging;

namespace Memoria.FF8.Resources;

public sealed partial class ResourceService
{
    internal sealed record PreparedContent(string Format, long Revision, string Provenance);

    internal sealed record PreparedTexture(long Revision, string Layout, string? Variant, PixelImage Original, TextureValue Value, PreparedContent? Content)
    {
        internal bool Matches(TextureBuildContext context)
        {
            return Revision == context.Revision && Layout == context.Layout && Variant == context.RequestedVariant && ReferenceEquals(Original, context.Original);
        }
    }

    internal IReadOnlyDictionary<TextureKey, PreparedTexture> CapturePreparedTextures(IEnumerable<TextureKey> keys)
    {
        Dictionary<ResourceKey, PreparedContent> contents = [];
        Dictionary<TextureKey, PreparedTexture> prepared = [];
        foreach (TextureKey key in keys)
        {
            if (contexts.TryGetValue(key, out TextureBuildContext? context) && published.Values.TryGetValue(key, out TextureValue? value))
            {
                prepared.Add(key, new(context.Revision, context.Layout, context.RequestedVariant, context.Original, value, CaptureContent(context.EncodedSource)));
            }
        }
        return prepared;

        PreparedContent? CaptureContent(ResourceContent? encoded)
        {
            if (encoded is null)
            {
                return null;
            }
            if (!contents.TryGetValue(encoded.Key, out PreparedContent? content))
            {
                content = new(encoded.Format, encoded.Revision, encoded.Provenance);
                contents.Add(encoded.Key, content);
            }
            return content;
        }
    }

    internal AssetHandle<TextureValue> GetPreparedTexture(TextureBuildContext context, bool retain, PreparedTexture? prepared)
    {
        return GetTextureCore(context, retain, false, false, out _, prepared)!;
    }

    internal ResourceKey[] CaptureConsumedResources()
    {
        lock (encodedGate)
        {
            return [.. consumedResources];
        }
    }

    internal void RecordConsumedResources(IEnumerable<ResourceKey> keys)
    {
        lock (encodedGate)
        {
            consumedResources.UnionWith(keys);
        }
    }
}
