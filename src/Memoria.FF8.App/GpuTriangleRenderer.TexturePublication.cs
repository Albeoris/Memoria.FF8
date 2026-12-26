using System.Collections.Concurrent;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF8.Resources;
using Microsoft.Xna.Framework.Graphics;

namespace Memoria.FF8;

public sealed partial class GpuTriangleRenderer
{
    private readonly ConcurrentQueue<Texture2D> discardedPublicationTextures = new();

    internal bool ContainsTexture(PixelImage image) => textures.TryGetValue(image, out _) || FindVersionedBlockTexture(ImageBlocks(image)) is not null;

    /// <summary>Allocate and upload a complete candidate without evicting any usable current texture.</summary>
    internal TexturePublication PrepareTexturePublication(IEnumerable<PixelImage> images, IEnumerable<PixelImage>? retiredImages = null)
    {
        if (active)
        {
            throw new InvalidOperationException("Publish textures between rendered frames.");
        }
        CancelBattleTexturePreload();
        DrainDiscardedPublicationTextures();
        PixelImage[] required = images.Distinct<PixelImage>(ReferenceEqualityComparer.Instance).ToArray();
        PixelImage[] candidates = required.Where(image => !ContainsTexture(image)).ToArray();
        HashSet<PixelImage> retained = new(PresentedTextureImages, ReferenceEqualityComparer.Instance);
        retained.ExceptWith(retiredImages ?? []);
        retained.UnionWith(required);
        if (retained.Count > maximumCachedTextures || retained.Sum(RgbaTextureBytes) > maximumCachedTextureBytes)
        {
            throw new InvalidDataException("The active texture update exceeds the graphics publication budget. Import a smaller coherent selection or reduce image resolution.");
        }
        HashSet<VersionedBlockKey> retainedBlocks = [];
        foreach (PixelImage image in retained)
        {
            if (GetVersionedBlockKey(ImageBlocks(image)) is { } key)
            {
                retainedBlocks.Add(key);
            }
        }
        HashSet<VersionedBlockKey> preparedBlocks = [];
        List<(PixelImage Image, Texture2D Texture, long Bytes, Bc7TextureLevel? Blocks)> prepared = [];
        try
        {
            foreach (PixelImage image in candidates)
            {
                Bc7TextureLevel? source = ImageBlocks(image);
                VersionedBlockKey? key = GetVersionedBlockKey(source);
                if (key is { } existing && preparedBlocks.Contains(existing))
                {
                    continue;
                }
                if (source is not null && CreateBlockTexture(image, source) is { } compressed)
                {
                    prepared.Add((image, compressed, source.Blocks.Length, source));
                    if (key is { } versioned)
                    {
                        preparedBlocks.Add(versioned);
                    }
                }
                else
                {
                    Texture2D texture = CreateRgbaTexture(image);
                    prepared.Add((image, texture, RgbaTextureBytes(image), null));
                    texture.SetData(image.Pixels);
                    UploadMipmaps(texture, image);
                }
            }
        }
        catch
        {
            foreach (var item in prepared)
            {
                item.Texture.Dispose();
            }
            throw;
        }
        return new TexturePublication(() =>
        {
            foreach ((PixelImage image, Texture2D texture, long bytes, Bc7TextureLevel? blocks) in prepared)
            {
                if (FindVersionedBlockTexture(blocks) is not null)
                {
                    texture.Dispose();
                }
                else
                {
                    RememberTexture(image, texture, bytes, blocks);
                }
            }
            for (LinkedListNode<CachedTexture>? node = recentTextures.First; node is not null && (recentTextures.Count > maximumCachedTextures || cachedTextureBytes > maximumCachedTextureBytes);)
            {
                LinkedListNode<CachedTexture>? next = node.Next;
                bool requiredTexture = node.Value.BlockKey is { } key ? retainedBlocks.Contains(key) : node.Value.Image.TryGetTarget(out PixelImage? image) && retained.Contains(image);
                if (!requiredTexture)
                {
                    RemoveCachedTexture(node);
                }
                node = next;
            }
        }, () =>
        {
            foreach (var item in prepared)
            {
                discardedPublicationTextures.Enqueue(item.Texture);
            }
        });
    }

    private void DrainDiscardedPublicationTextures()
    {
        while (discardedPublicationTextures.TryDequeue(out Texture2D? texture))
        {
            texture.Dispose();
        }
    }
}

internal sealed class TexturePublication(Action commit, Action discard) : IDisposable
{
    private bool completed;

    public void Commit()
    {
        if (completed)
        {
            throw new InvalidOperationException("Texture publication was already completed.");
        }
        commit();
        completed = true;
    }

    public void Dispose()
    {
        if (!completed)
        {
            completed = true;
            discard();
        }
    }
}
