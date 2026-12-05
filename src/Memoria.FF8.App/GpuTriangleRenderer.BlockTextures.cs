using Albeoris.Games.FF8.Imaging;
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

    private Texture2D? CreateBlockTexture(PixelImage image, Bc7TextureLevel source)
    {
#if MEMORIA_NATIVE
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
            using SharpDX.Direct3D11.Texture2D compressed = source.WithPinnedBlocks(address => new SharpDX.Direct3D11.Texture2D(native, descriptor, new DataRectangle(address, source.RowPitch)));
            using SharpDX.DXGI.Resource shared = compressed.QueryInterface<SharpDX.DXGI.Resource>();
            if (shared.SharedHandle == IntPtr.Zero)
            {
                canImportBlockTextures = false;
                return null;
            }
            // MonoGame imports the actual DXGI resource and builds its shader view from that resource.
            // The renderer binds one selected image level. Color supplies the public wrapper metadata.
            Texture2D texture = Texture2D.FromSharedHandle(device, shared.SharedHandle, image.Width, image.Height, SurfaceFormat.Color);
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

    private void ResetBlockTextureImports()
    {
#if !MEMORIA_NATIVE
        canImportBlockTextures = null;
        for (LinkedListNode<CachedTexture>? node = recentTextures.First; node is not null;)
        {
            LinkedListNode<CachedTexture>? next = node.Next;
            if (node.Value.BlockCompressed)
            {
                RemoveCachedTexture(node);
            }
            node = next;
        }
#endif
    }
}
