using Albeoris.Games.FF8.Imaging;
using Memoria.FF8.Rendering;
using Memoria.FF8.Resources;
using Microsoft.Xna.Framework.Graphics;
#if !MEMORIA_NATIVE
using SharpDX;
using SharpDX.Direct3D11;
using Direct3DDevice = SharpDX.Direct3D11.Device;
using Texture2D = Microsoft.Xna.Framework.Graphics.Texture2D;
#endif

namespace Memoria.FF8;

public sealed partial class GpuTriangleRenderer
{
#if !MEMORIA_NATIVE
    private bool? canImportBlockTextures;
#endif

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
#elif MEMORIA_NATIVE
        return null;
#else
        if ((image.Width & 3) != 0 || (image.Height & 3) != 0 || device.Handle is not Direct3DDevice native)
        {
            return null;
        }
        SharpDX.DXGI.Format format = SharpDX.DXGI.Format.BC7_UNorm;
        const FormatSupport required = FormatSupport.Texture2D | FormatSupport.ShaderSample;
        canImportBlockTextures ??= (native.CheckFormatSupport(format) & required) == required;
        if (canImportBlockTextures != true)
        {
            return null;
        }

        using BattleRenderTraceTiming.Scope timing = BattleTrace?.Measure(BattleRenderTracePhase.TextureUpload) ?? default;
        Texture2DDescription descriptor = new()
        {
            Width = image.Width,
            Height = image.Height,
            MipLevels = 1,
            ArraySize = 1,
            Format = format,
            SampleDescription = new(1, 0),
            Usage = ResourceUsage.Default,
            BindFlags = BindFlags.ShaderResource,
            OptionFlags = ResourceOptionFlags.Shared
        };
        try
        {
            using SharpDX.Direct3D11.Texture2D compressed = new(native, descriptor);
            using SharpDX.DXGI.Resource shared = compressed.QueryInterface<SharpDX.DXGI.Resource>();
            if (shared.SharedHandle == IntPtr.Zero)
            {
                canImportBlockTextures = false;
                return null;
            }
            // MonoGame imports the actual DXGI resource and builds its shader view from that resource.
            // The renderer binds one selected image level. Color supplies the public wrapper metadata.
            Texture2D texture = Texture2D.FromSharedHandle(device, shared.SharedHandle, image.Width, image.Height, SurfaceFormat.Color);
            try
            {
                // Creation-time data can be lost when a hardware driver reopens a shared BC7 texture.
                // Populate the shared resource on the same immediate context used for the draw.
                source.WithPinnedBlocks(address =>
                {
                    native.ImmediateContext.UpdateSubresource(new DataBox(address, source.RowPitch, source.Blocks.Length), compressed, 0);
                    return true;
                });
            }
            catch
            {
                texture.Dispose();
                throw;
            }
            RecordTextureUpload(source.Blocks.Length);
            return texture;
        }
        catch (SharpDXException failure) when (failure.ResultCode == Result.InvalidArg || failure.ResultCode == SharpDX.DXGI.ResultCode.Unsupported)
        {
            canImportBlockTextures = false;
            return null;
        }
#endif
    }

    private void ResetEncodedTextureUploads()
    {
#if !MEMORIA_NATIVE
        canImportBlockTextures = null;
#endif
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
