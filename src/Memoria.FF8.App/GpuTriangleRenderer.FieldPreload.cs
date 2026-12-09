using Albeoris.Games.FF8.Imaging;
using Memoria.FF8.Rendering;
using Microsoft.Xna.Framework.Graphics;

namespace Memoria.FF8;

public sealed partial class GpuTriangleRenderer
{
    internal const int FieldBackgroundUploadBudget = 4 * 1024 * 1024;
    private IReadOnlyList<PixelImage> fieldBackgroundPreload = [];
    private int fieldBackgroundIndex;
    private int fieldBackgroundRows;
    private Texture2D? fieldBackgroundPending;

    internal void BeginFieldBackgroundPreload(IReadOnlyList<PixelImage> images)
    {
        CancelFieldBackgroundPreload();
        fieldBackgroundPreload = images;
    }

    internal long AdvanceFieldBackgroundPreload()
    {
        if (active)
        {
            throw new InvalidOperationException("Field background preload must run between triangle scenes.");
        }
        while (fieldBackgroundIndex < fieldBackgroundPreload.Count)
        {
            PixelImage image = fieldBackgroundPreload[fieldBackgroundIndex];
            long bytes = RgbaTextureBytes(image);
            if (ContainsTexture(image) || ImageBlocks(image) is not null || TextureRegionUpdates.Find(image) is not null ||
                recentTextures.Count >= maximumCachedTextures || bytes > maximumCachedTextureBytes - cachedTextureBytes)
            {
                AdvanceFieldBackgroundImage();
                continue;
            }
            int rowBytes = checked(image.Width * 4);
            int rows = Math.Min(image.Height - fieldBackgroundRows, FieldBackgroundUploadBudget / rowBytes);
            if (rows == 0)
            {
                AdvanceFieldBackgroundImage();
                continue;
            }
            try
            {
                fieldBackgroundPending ??= new(device, image.Width, image.Height, false, SurfaceFormat.Color);
                UploadTextureRegions(fieldBackgroundPending, image, [new TexturePixelRegion(0, fieldBackgroundRows, image.Width, rows)]);
                fieldBackgroundRows += rows;
                if (fieldBackgroundRows == image.Height)
                {
                    RememberTexture(image, fieldBackgroundPending, bytes);
                    fieldBackgroundPending = null;
                    AdvanceFieldBackgroundImage();
                }
            }
            catch
            {
                CancelFieldBackgroundPreload();
                throw;
            }
            return (long)rows * rowBytes;
        }
        return 0;
    }

    internal void CancelFieldBackgroundPreload()
    {
        fieldBackgroundPending?.Dispose();
        fieldBackgroundPending = null;
        fieldBackgroundRows = 0;
        fieldBackgroundIndex = 0;
        fieldBackgroundPreload = [];
    }

    private void AdvanceFieldBackgroundImage()
    {
        fieldBackgroundPending?.Dispose();
        fieldBackgroundPending = null;
        fieldBackgroundRows = 0;
        fieldBackgroundIndex++;
        if (fieldBackgroundIndex == fieldBackgroundPreload.Count)
        {
            CancelFieldBackgroundPreload();
        }
    }
}
