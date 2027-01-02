using Memoria.FF9.Formats;

namespace Memoria.FF9.Resources;

public sealed partial class WorldResources
{
    public WorldModelIndex ModelIndex { get; }

    /// <summary>Reads the sector image independently of the standalone files.</summary>
    public byte[] ReadDiscImage(bool mirror = false)
    {
        string name = mirror ? "discmr" : "disc";
        return archive.ReadTextAsset(Asset($"wmap/disc{Disc}/{name}.img.bytes"));
    }

    /// <summary>Reads an unpacked image entry from the selected world archive.</summary>
    public byte[] ReadDiscFile(WorldDiscFile file)
    {
        string key = file switch
        {
            WorldDiscFile.AnimatedTextures => $"disc{Disc}/anmtex.ntp",
            WorldDiscFile.CommonData => $"disc{Disc}/fx.ntp",
            WorldDiscFile.HorizontalIndex => $"disc{Disc}/model_h.hed",
            WorldDiscFile.VerticalIndex => $"disc{Disc}/model_v.hed",
            WorldDiscFile.Map => "map.bin",
            WorldDiscFile.SystemTextures => "common/systex.ntp",
            WorldDiscFile.Navigation => "common/navi.ntp",
            WorldDiscFile.HintMap => "common/hintmap.ntp",
            WorldDiscFile.StaticTextures => $"disc{Disc}/static.ntp",
            WorldDiscFile.DynamicTextures => $"disc{Disc}/dyna4.ntp",
            WorldDiscFile.SpriteTextures => "common/effect/fx.tcb",
            _ => throw new ArgumentOutOfRangeException(nameof(file))
        };
        return archive.ReadTextAsset(Asset($"wmap/{key}.bytes"));
    }

    public WorldModelArchive ReadModelArchive(bool vertical = false)
    {
        string name = vertical ? "model_vm" : "model_hm";
        return new WorldModelArchive(archive.ReadTextAsset(Asset($"wmap/disc{Disc}/{name}.nwp.bytes")), vertical);
    }
}
