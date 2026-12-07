using Albeoris.Games.FF8.Imaging;
using Memoria.FF8.Rendering;
using Memoria.FF8.Resources;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Memoria.FF8;

public sealed partial class GpuTriangleRenderer
{
    private const int BattlePreloadUploadBytes = 4 * 1024 * 1024;
    private IReadOnlyList<PixelImage> battlePreloadImages = [];
    private Dictionary<PixelImage, PreparedBc7Upload>? battlePreloadDecodedUploads;
    private int battlePreloadIndex;
    private int battlePreloadStageImageCount;
    private Texture2D? battlePreloadTexture;
    private Bc7TextureLevel? battlePreloadBlocks;
    private int battlePreloadRows;

    internal bool HasBattleTexturePreload => battlePreloadIndex < battlePreloadImages.Count;
    internal bool HasBattleStageTexturePreload => battlePreloadIndex < battlePreloadStageImageCount;
    private long BattlePreloadPendingBytes => battlePreloadTexture is null ? 0 : battlePreloadBlocks is { } blocks ? blocks.Blocks.Length : RgbaTextureBytes(battlePreloadImages[battlePreloadIndex]);

    internal void BeginBattleTexturePreload(IReadOnlyList<PixelImage> images, Dictionary<PixelImage, PreparedBc7Upload>? decodedUploads = null, int stageImageCount = 0)
    {
        CancelBattleTexturePreload();
        battlePreloadImages = images;
        battlePreloadDecodedUploads = decodedUploads;
        battlePreloadStageImageCount = stageImageCount;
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
            if (ContainsTexture(image))
            {
                SkipBattlePreloadImage();
                continue;
            }
            try
            {
                Bc7TextureLevel? source = ImageBlocks(image);
                if (battlePreloadBlocks is { } pending && !ReferenceEquals(pending, source))
                {
                    ReleasePendingBattlePreloadTexture();
                }
                PreparedBc7Upload? prepared = null;
                if (battlePreloadDecodedUploads?.TryGetValue(image, out prepared) == true)
                {
                    if (!ReferenceEquals(prepared.Source, source) || GetVersionedBlockKey(source) is null)
                    {
                        SkipBattlePreloadImage();
                        continue;
                    }
                }
                else if (source is not null)
                {
                    int encodedBytes = source.Blocks.Length;
#if MEMORIA_DX12
                    if (encodedBytes > BattlePreloadUploadBytes && HasBattleStageTexturePreload && AdvanceDx12StageBlockPreload(image, source))
                    {
                        return;
                    }
#endif
                    if (encodedBytes <= BattlePreloadUploadBytes && encodedBytes <= maximumCachedTextureBytes && CreateBlockTexture(image, source) is { } compressed)
                    {
                        MakeTextureCacheRoom(encodedBytes, GetVersionedBlockKey(source) is null ? 0 : encodedBytes);
                        RememberTexture(image, compressed, encodedBytes, source);
                        SkipBattlePreloadImage();
                        return;
                    }
                    // Keep the CPU fallback lazy when entry cannot import the encoded image within its budget.
                    SkipBattlePreloadImage();
                    continue;
                }
                long bytes = RgbaTextureBytes(image);
                if (bytes > maximumCachedTextureBytes)
                {
                    SkipBattlePreloadImage();
                    continue;
                }
                if (battlePreloadTexture is null)
                {
                    MakeTextureCacheRoom(bytes, prepared is null ? 0 : bytes);
                    battlePreloadTexture = new(device, image.Width, image.Height, false, SurfaceFormat.Color);
                }
                int rows = Math.Min(image.Height - battlePreloadRows, Math.Max(1, BattlePreloadUploadBytes / (image.Width * 4)));
                if (prepared is null)
                {
                    UploadTextureRegions(battlePreloadTexture, image, [new TexturePixelRegion(0, battlePreloadRows, image.Width, rows)]);
                }
                else
                {
                    using BattleRenderTraceTiming.Scope timing = BattleTrace?.Measure(BattleRenderTracePhase.TextureUpload) ?? default;
                    int count = image.Width * rows;
                    battlePreloadTexture.SetData(0, new Rectangle(0, battlePreloadRows, image.Width, rows), prepared.Pixels, battlePreloadRows * image.Width, count);
                    RecordTextureUpload((long)count * 4);
                }
                battlePreloadRows += rows;
                if (battlePreloadRows == image.Height)
                {
                    MakeTextureCacheRoom(bytes, prepared is null ? 0 : bytes);
                    RememberTexture(image, battlePreloadTexture, bytes, prepared?.Source, blockCompressed: false);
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
        ReleasePendingBattlePreloadTexture();
        battlePreloadImages = [];
        battlePreloadDecodedUploads?.Clear();
        battlePreloadDecodedUploads = null;
        battlePreloadIndex = 0;
        battlePreloadStageImageCount = 0;
    }

    private void SkipBattlePreloadImage()
    {
        ReleasePendingBattlePreloadTexture();
        battlePreloadDecodedUploads?.Remove(battlePreloadImages[battlePreloadIndex]);
        battlePreloadIndex++;
        if (!HasBattleTexturePreload)
        {
            battlePreloadImages = [];
            battlePreloadDecodedUploads = null;
            battlePreloadIndex = 0;
            battlePreloadStageImageCount = 0;
        }
    }

    private void ReleasePendingBattlePreloadTexture()
    {
        battlePreloadTexture?.Dispose();
        battlePreloadTexture = null;
        battlePreloadBlocks = null;
        battlePreloadRows = 0;
    }
}
