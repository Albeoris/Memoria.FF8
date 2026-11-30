using System.Numerics;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF7.Formats;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7FieldRenderer
{
    private PcFieldTile[]? backgroundTiles;
    private readonly ushort[] backgroundParameterBits = new ushort[256];
    private readonly ushort[] observedBackgroundParameters = new ushort[256];
    private byte[] backgroundParametersUsed = [];
    private readonly List<PcFieldTile> visibleTiles = [];
    private readonly List<(PcFieldTile Tile, BackgroundAtlasRegion Region)> visibleOpaque = [];
    private readonly List<(PcFieldTile Tile, BackgroundAtlasRegion Region)> visibleBlended = [];
    private Dictionary<PcFieldTile, BackgroundAtlasRegion> backgroundAtlas = [];
    private bool backgroundVisibilityValid;
    private long paletteVersion;
    private IReadOnlyList<ushort[]>? paletteRows;

    private void PrepareBackground(Ff7FieldRenderFrame frame)
    {
        if (backgroundTiles is null)
        {
            // Stable partition of file order. Atlas placement and submissions share this order.
            backgroundTiles = field.Background.Layers.SelectMany(layer => layer).OrderBy(tile => tile.UsesFxPage).ToArray();
            foreach (PcFieldTile tile in backgroundTiles)
            {
                if (tile.Layer != 0 && tile.State != 0)
                {
                    backgroundParameterBits[tile.Parameter] |= tile.State;
                }
            }
            backgroundParametersUsed = Enumerable.Range(0, 256).Where(index => backgroundParameterBits[index] != 0).Select(index => (byte)index).ToArray();
        }

        bool visibilityChanged = !backgroundVisibilityValid;
        foreach (byte parameter in backgroundParametersUsed)
        {
            ushort selectedBits = (ushort)(frame.BackgroundParameters[parameter] & backgroundParameterBits[parameter]);
            visibilityChanged |= selectedBits != observedBackgroundParameters[parameter];
            observedBackgroundParameters[parameter] = selectedBits;
        }
        IReadOnlyList<ushort[]>? liveRows = frame.PaletteRows is { Count: > 0 } ? frame.PaletteRows : null;
        bool samePalette = backgroundVisibilityValid && ReferenceEquals(paletteRows, liveRows) && (liveRows is null || paletteVersion == frame.PaletteVersion);
        if (!visibilityChanged && samePalette)
        {
            return;
        }

        backgroundVisibilityValid = false;
        bool atlasChanged = !samePalette;
        if (visibilityChanged)
        {
            visibleTiles.Clear();
            foreach (PcFieldTile tile in backgroundTiles)
            {
                if (IsBackgroundTileVisible(tile))
                {
                    visibleTiles.Add(tile);
                    atlasChanged |= !backgroundAtlas.ContainsKey(tile);
                }
            }
        }
        if (atlasChanged)
        {
            RebuildBackgroundAtlas(liveRows, samePalette);
        }

        visibleOpaque.Clear();
        visibleBlended.Clear();
        foreach (PcFieldTile tile in visibleTiles)
        {
            (tile.UsesFxPage ? visibleBlended : visibleOpaque).Add((tile, backgroundAtlas[tile]));
        }
        paletteRows = liveRows;
        paletteVersion = frame.PaletteVersion;
        backgroundVisibilityValid = true;
    }

    private void RebuildBackgroundAtlas(IReadOnlyList<ushort[]>? liveRows, bool samePalette)
    {
        PcFieldPalettes palettes = field.Palettes;
        if (liveRows is not null)
        {
            if (liveRows.Count != palettes.Palettes.Count || liveRows.Any(row => row.Length != palettes.ColorsPerPalette))
            {
                throw new InvalidDataException("FFVII presented palette dimensions differ from the selected field.");
            }
            palettes = palettes with { Palettes = liveRows };
        }

        // Decode conditional tiles on first visibility. Keep previously admitted tiles
        // in the same palette so toggling an already loaded layer preserves the atlas.
        PcFieldTile[] tiles = samePalette ? Array.FindAll(backgroundTiles!, tile => IsBackgroundTileVisible(tile) || backgroundAtlas.ContainsKey(tile)) : visibleTiles.ToArray();
        PixelImage[] images = Array.ConvertAll(tiles, tile => DecodeTile(field.Background, palettes, tile, liveRows is not null));
        Dictionary<PixelImage, BackgroundAtlasRegion> regions = BackgroundTextureAtlas.Build(images);
        Dictionary<PcFieldTile, BackgroundAtlasRegion> atlas = new(tiles.Length);
        for (int index = 0; index < tiles.Length; index++)
        {
            atlas.Add(tiles[index], regions[images[index]]);
        }
        backgroundAtlas = atlas;
    }

    private bool IsBackgroundTileVisible(PcFieldTile tile)
    {
        return tile.Layer == 0 || tile.State == 0 || (observedBackgroundParameters[tile.Parameter] & tile.State) != 0;
    }

    private void DrawBackground(ITriangleRenderer renderer, int width, int height, Ff7FieldRenderFrame frame, bool blended)
    {
        foreach (var (tile, region) in blended ? visibleBlended : visibleOpaque)
        {
            float z = tile.Layer switch
            {
                0 => 0.9997f,
                2 => frame.Layer2Depth >= 4095 ? 0.9998f : projection.ProjectBackground(frame.Layer2Depth),
                3 => projection.ProjectBackground(frame.Layer3Depth),
                _ => tile.Z / 10000000f
            };
            if (!float.IsFinite(z) || z < 0 || z > 1)
            {
                throw new InvalidDataException($"FF7 tile {tile.Layer}/{tile.Index} has invalid persisted normalized depth.");
            }
            TriangleBlend blend = blended ? tile.BlendMode switch
            {
                0 => TriangleBlend.HalfAdd,
                1 => TriangleBlend.Add,
                2 => TriangleBlend.Subtract,
                3 => TriangleBlend.QuarterAdd,
                _ => throw new NotSupportedException($"FF7 tile blend {tile.BlendMode} is unsupported.")
            } : TriangleBlend.Replace;
            TriangleMaterial material = TriangleSamplingProfile.PixelExact.Apply(new(region.Image, blend, TriangleDepthComparison.LessEqual, !blended) { PreserveTargetAlpha = false, ClipRectangle = FieldClip(width, height) });
            Vector2 origin = BackgroundTileOrigin(tile, frame);
            TrianglePrimitives.Quad(renderer, FieldPoint(origin, width, height), new Vector2(tile.PixelSize * (height / 240f)), z, FieldColor(frame), material, region.End, region.Start, pointSampleRectangle: true);
        }
    }

    private Vector2 BackgroundTileOrigin(PcFieldTile tile, Ff7FieldRenderFrame frame)
    {
        if (tile.Layer is not (2 or 3))
        {
            return new(160 + tile.DestinationX + frame.CameraOffsetPixels.X, 120 + tile.DestinationY + frame.CameraOffsetPixels.Y);
        }
        int index = (tile.Layer - 2) * 2;
        IReadOnlyList<short> dimensions = field.Triggers.LayerDimensions;
        IReadOnlyList<short> factors = field.Triggers.LayerCameraFactors;
        if (factors.Count is not (0 or 4))
        {
            throw new InvalidDataException("FFVII background camera factors require four native signed words.");
        }
        short factorX = factors.Count == 0 ? (short)256 : factors[index];
        short factorY = factors.Count == 0 ? (short)256 : factors[index + 1];
        short phaseX = tile.Layer == 2 ? frame.Layer2ScrollX16 : frame.Layer3ScrollX16;
        short phaseY = tile.Layer == 2 ? frame.Layer2ScrollY16 : frame.Layer3ScrollY16;
        float cameraX = BackgroundCameraAxis(frame.CameraOffsetPixels.X - frame.BackgroundCameraShakePixels.X, factorX, phaseX, dimensions.Count > index ? dimensions[index] : 0) - frame.BackgroundCameraShakePixels.X;
        float cameraY = BackgroundCameraAxis(frame.CameraOffsetPixels.Y - frame.BackgroundCameraShakePixels.Y, factorY, phaseY, dimensions.Count > index + 1 ? dimensions[index + 1] : 0) - frame.BackgroundCameraShakePixels.Y;
        int x = tile.DestinationX;
        int y = tile.DestinationY;
        if (dimensions.Count > index && dimensions[index] > 0)
        {
            float originX = 160 + cameraX;
            if (x <= originX - 352 || x >= originX)
            {
                x = unchecked((short)(x + (x < originX - 160 ? dimensions[index] : -dimensions[index])));
            }
        }
        if (dimensions.Count > index + 1 && dimensions[index + 1] > 0)
        {
            float originY = 112 + cameraY;
            if (y <= originY - 256 || y >= originY)
            {
                float threshold = tile.Layer == 2 ? originY - 112 : originY;
                y = unchecked((short)(y + (y < threshold ? dimensions[index + 1] : -dimensions[index + 1])));
            }
        }
        return new(160 + x - cameraX, 120 + y - cameraY);
    }

    private static float BackgroundCameraAxis(float screenOffset, short factor, short phase, int dimension)
    {
        float nativeCamera = -screenOffset;
        int lower = checked((int)MathF.Floor(nativeCamera));
        int first = unchecked((short)((lower * factor) >> 8));
        int next = unchecked((short)(((lower + 1) * factor) >> 8));
        float scaled = first + (next - first) * (nativeCamera - lower) + (phase >> 4);
        scaled -= MathF.Floor((scaled + 32768) / 65536) * 65536;
        return dimension > 0 ? scaled % dimension : scaled;
    }
}
