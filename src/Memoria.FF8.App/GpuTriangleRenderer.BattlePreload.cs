using Albeoris.Games.FF8.Imaging;
using Memoria.FF8.Rendering;
using Microsoft.Xna.Framework.Graphics;

namespace Memoria.FF8;

public sealed partial class GpuTriangleRenderer
{
    private const int BattlePreloadUploadBytes = 4 * 1024 * 1024;
    private IReadOnlyList<PixelImage> battlePreloadImages = [];
    private int battlePreloadIndex;
    private Texture2D? battlePreloadTexture;
    private int battlePreloadRows;

    internal bool HasBattleTexturePreload => battlePreloadIndex < battlePreloadImages.Count;
    private long BattlePreloadPendingBytes => battlePreloadTexture is null ? 0 : (long)battlePreloadImages[battlePreloadIndex].Pixels.Length * 4;

    internal void BeginBattleTexturePreload(IReadOnlyList<PixelImage> images)
    {
        CancelBattleTexturePreload();
        battlePreloadImages = images;
    }

    internal void AdvanceBattleTexturePreload()
    {
        if (active)
        {
            throw new InvalidOperationException("Battle preload must run between triangle scenes.");
        }
        while (HasBattleTexturePreload)
        {
            PixelImage image = battlePreloadImages[battlePreloadIndex];
            long bytes = (long)image.Pixels.Length * 4;
            if (textures.TryGetValue(image, out _) || bytes > maximumCachedTextureBytes)
            {
                SkipBattlePreloadImage();
                continue;
            }
            try
            {
                if (battlePreloadTexture is null)
                {
                    MakeTextureCacheRoom(bytes);
                    battlePreloadTexture = new(device, image.Width, image.Height, false, SurfaceFormat.Color);
                }
                int rows = Math.Min(image.Height - battlePreloadRows, Math.Max(1, BattlePreloadUploadBytes / (image.Width * 4)));
                UploadTextureRegions(battlePreloadTexture, image, [new TexturePixelRegion(0, battlePreloadRows, image.Width, rows)]);
                battlePreloadRows += rows;
                if (battlePreloadRows == image.Height)
                {
                    MakeTextureCacheRoom(bytes);
                    textures.Add(image, recentTextures.AddLast(new CachedTexture(new(image), battlePreloadTexture, bytes)));
                    cachedTextureBytes += bytes;
                    battlePreloadTexture = null;
                    SkipBattlePreloadImage();
                }
            }
            catch
            {
                CancelBattleTexturePreload();
                throw;
            }
            return;
        }
    }

    internal void CancelBattleTexturePreload()
    {
        battlePreloadTexture?.Dispose();
        battlePreloadTexture = null;
        battlePreloadImages = [];
        battlePreloadIndex = 0;
        battlePreloadRows = 0;
    }

    private void SkipBattlePreloadImage()
    {
        battlePreloadTexture?.Dispose();
        battlePreloadTexture = null;
        battlePreloadRows = 0;
        battlePreloadIndex++;
        if (!HasBattleTexturePreload)
        {
            battlePreloadImages = [];
            battlePreloadIndex = 0;
        }
    }
}
