using Albeoris.Games.FF8.Imaging;
using Memoria.FF8.Rendering;
using Memoria.FF8.Resources;
using Microsoft.Xna.Framework.Graphics;

namespace Memoria.FF8;

public sealed partial class GpuTriangleRenderer
{

    private static long RgbaTextureBytes(PixelImage image) => (long)image.Width * image.Height * 4;

    private static Bc7TextureLevel? ImageBlocks(PixelImage image) => TextureRegionUpdates.Find(image) is null ? Bc7TextureLevel.Find(image) : null;

    private VersionedBlockKey? GetVersionedBlockKey(Bc7TextureLevel? source)
    {
        return retainVersionedBlocks && source?.FileVersion is { } version ? new VersionedBlockKey(version, source.MipIndex) : null;
    }

    private LinkedListNode<CachedTexture>? FindVersionedBlockTexture(Bc7TextureLevel? source)
    {
        return GetVersionedBlockKey(source) is { } key && versionedBlockTextures.TryGetValue(key, out LinkedListNode<CachedTexture>? node) ? node : null;
    }

    private void RememberTexture(PixelImage image, Texture2D texture, long bytes, Bc7TextureLevel? blocks = null, TextureRegionUpdates? changes = null, bool blockCompressed = true)
    {
        VersionedBlockKey? blockKey = GetVersionedBlockKey(blocks);
        LinkedListNode<CachedTexture> node = recentTextures.AddLast(new CachedTexture(new(image), texture, bytes, Updates: changes, Revision: changes?.Revision ?? 0, BlockCompressed: blocks is not null && blockCompressed, BlockKey: blockKey));
        if (blockKey is { } key)
        {
            versionedBlockTextures.Add(key, node);
            cachedVersionedBlockBytes += bytes;
        }
        else
        {
            textures.Add(image, node);
        }
        cachedTextureBytes += bytes;
    }

    private LinkedListNode<CachedTexture> FindTextureCacheVictim(long incomingVersionedBlockBytes)
    {
        // Live native uploads can cycle through new images every frame. Reserve a share of the
        // existing battle cache for repeatable immutable files while leaving room for native work.
        bool evictBlock = versionedBlockTextures.Count + (incomingVersionedBlockBytes == 0 ? 0 : 1) > maximumCachedTextures - maximumCachedTextures / 4
            || cachedVersionedBlockBytes > maximumCachedTextureBytes / 8 * 5 - incomingVersionedBlockBytes;
        LinkedListNode<CachedTexture>? oldestPreferred = null;
        for (LinkedListNode<CachedTexture>? node = recentTextures.First; node is not null; node = node.Next)
        {
            if (node.Value.BlockKey.HasValue == evictBlock)
            {
                oldestPreferred ??= node;
                if (evictBlock || !node.Value.Image.TryGetTarget(out _))
                {
                    return node;
                }
            }
        }
        return oldestPreferred ?? recentTextures.First!;
    }

    private Texture2D? CreateBlockTexture(PixelImage image, Bc7TextureLevel source)
    {
#if MEMORIA_DX12
        return CreateDx12BlockTexture(image, source);
#else
        return null;
#endif
    }

    private void ResetEncodedTextureUploads()
    {
        for (LinkedListNode<CachedTexture>? node = recentTextures.First; node is not null;)
        {
            LinkedListNode<CachedTexture>? next = node.Next;
            if (node.Value.BlockCompressed || node.Value.BlockKey.HasValue)
            {
                RemoveCachedTexture(node);
            }
            node = next;
        }
    }
}
