#if MEMORIA_DX12
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF8.Resources;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Memoria.FF8;

public sealed partial class GpuTriangleRenderer
{
    private static readonly Lazy<SurfaceFormat?> dx12Bc7Format = new(ReadDx12Bc7Format);

    internal static bool SupportsDx12BlockTextures => dx12Bc7Format.Value.HasValue;

    internal static bool CanPreloadDx12BlockTexture(PixelImage image, bool allowMultipleTransfers = false)
    {
        return Dx12BlockFormatFor(image).HasValue && ImageBlocks(image) is { } source &&
            (source.Blocks.Length <= BattlePreloadUploadBytes || allowMultipleTransfers && TryGetDx12PreloadBlocks(image, source, out _));
    }

    private static SurfaceFormat? Dx12BlockFormatFor(PixelImage image)
    {
        return (image.Width & 3) == 0 && (image.Height & 3) == 0 ? dx12Bc7Format.Value : null;
    }

    private Texture2D? CreateDx12BlockTexture(PixelImage image, Bc7TextureLevel source)
    {
        if (Dx12BlockFormatFor(image) is not { } format ||
            !MemoryMarshal.TryGetArray(source.EncodedLevel, out ArraySegment<byte> blocks) || blocks.Array is null)
        {
            return null;
        }

        using BattleRenderTraceTiming.Scope timing = BattleTrace?.Measure(BattleRenderTracePhase.TextureUpload) ?? default;
        Texture2D texture = new(device, image.Width, image.Height, false, format);
        try
        {
            SetDx12NativeTextureData(texture, 0, blocks.Array, blocks.Offset, blocks.Count);
        }
        catch
        {
            texture.Dispose();
            throw;
        }
        RecordTextureUpload(blocks.Count);
        return texture;
    }

    private bool AdvanceDx12StageBlockPreload(PixelImage image, Bc7TextureLevel source)
    {
        if (Dx12BlockFormatFor(image) is not { } format || !TryGetDx12PreloadBlocks(image, source, out ArraySegment<byte> blocks) || source.Blocks.Length > maximumCachedTextureBytes)
        {
            return false;
        }

        long bytes = blocks.Count;
        long versionedBytes = GetVersionedBlockKey(source) is null ? 0 : bytes;
        if (battlePreloadTexture is null)
        {
            MakeTextureCacheRoom(bytes, versionedBytes);
            battlePreloadTexture = new(device, image.Width, image.Height, false, format);
            battlePreloadBlocks = source;
        }

        // The native copy footprint aligns each BC7 block row to 256 bytes.
        int alignedPitch = (source.RowPitch + 255) & ~255;
        int blockRows = Math.Min((image.Height - battlePreloadRows) / 4, BattlePreloadUploadBytes / alignedPitch);
        int count = blockRows * source.RowPitch;
        int offset = blocks.Offset + battlePreloadRows / 4 * source.RowPitch;
        using (BattleRenderTraceTiming.Scope timing = BattleTrace?.Measure(BattleRenderTracePhase.TextureUpload) ?? default)
        {
            SetDx12NativeTextureData(battlePreloadTexture, 0, 0, new Rectangle(0, battlePreloadRows, image.Width, blockRows * 4), blocks.Array!, offset, count);
        }
        RecordTextureUpload(count);
        battlePreloadRows += blockRows * 4;
        if (battlePreloadRows == image.Height)
        {
            MakeTextureCacheRoom(bytes, versionedBytes);
            RememberTexture(image, battlePreloadTexture, bytes, source);
            battlePreloadTexture = null;
            SkipBattlePreloadImage();
        }
        return true;
    }

    private static bool TryGetDx12PreloadBlocks(PixelImage image, Bc7TextureLevel source, out ArraySegment<byte> blocks)
    {
        return MemoryMarshal.TryGetArray(source.EncodedLevel, out blocks) && blocks.Array is not null &&
            source.RowPitch == (long)image.Width * 4 && source.RowPitch <= BattlePreloadUploadBytes &&
            blocks.Count == (long)source.RowPitch * (image.Height / 4);
    }

    private static SurfaceFormat? ReadDx12Bc7Format()
    {
        try
        {
            int format = GetBc7SurfaceFormat();
            return format > 0 ? (SurfaceFormat)format : null;
        }
        catch (Exception failure) when (failure is EntryPointNotFoundException or DllNotFoundException)
        {
            return null;
        }
    }

    [DllImport("mgruntime", EntryPoint = "MGG_Texture_GetBc7SurfaceFormat", ExactSpelling = true, CallingConvention = CallingConvention.Cdecl)]
    private static extern int GetBc7SurfaceFormat();

    // The pinned MonoGame managed enum predates BC7. Upload validated blocks via native SetData.
    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "PlatformSetData")]
    private static extern void SetDx12NativeTextureData<T>(Texture2D texture, int level, T[] data, int startIndex, int elementCount) where T : struct;

    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "PlatformSetData")]
    private static extern void SetDx12NativeTextureData<T>(Texture2D texture, int level, int arraySlice, Rectangle rectangle, T[] data, int startIndex, int elementCount) where T : struct;
}
#endif
