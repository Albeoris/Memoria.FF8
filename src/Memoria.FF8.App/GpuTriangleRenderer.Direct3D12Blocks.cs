#if MEMORIA_DX12
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF8.Resources;
using Microsoft.Xna.Framework.Graphics;

namespace Memoria.FF8;

public sealed partial class GpuTriangleRenderer
{
    private static readonly Lazy<SurfaceFormat?> dx12Bc7Format = new(ReadDx12Bc7Format);

    internal static bool SupportsDx12BlockTextures => dx12Bc7Format.Value.HasValue;

    internal static bool CanPreloadDx12BlockTexture(PixelImage image)
    {
        return Dx12BlockFormatFor(image).HasValue && ImageBlocks(image) is { } source && source.Blocks.Length <= BattlePreloadUploadBytes;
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

    // The pinned MonoGame managed enum predates BC7. Upload via its synchronous native SetData
    // entry after validating the whole block level, before its public enum-based validation.
    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "PlatformSetData")]
    private static extern void SetDx12NativeTextureData<T>(Texture2D texture, int level, T[] data, int startIndex, int elementCount) where T : struct;
}
#endif
