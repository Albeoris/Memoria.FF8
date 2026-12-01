using System.Buffers.Binary;
using Memoria.FF8.Assets.Remastered;
using Memoria.FF8.Resources;

namespace Memoria.FF8.Assets.Tests;

public sealed class RemasteredBattleModelTextureTailTests
{
    [Fact]
    public void Loose_formation_194_preserves_model_bytes_and_completes_only_the_matching_terminal_texture_pack()
    {
        string directory = TestResources.GameDirectory;
        string root = Path.Combine(directory, "DEMASTER_EXP");
        string[] paths = ["data/lang-en/battle.fl", "data/lang-en/battle.fi", "data/lang-en/battle.fs"];
        Assert.SkipUnless(paths.All(path => File.Exists(Path.Combine(root, path))), "Select an installed Remastered game with a loose English battle archive.");
        using RemasteredGameDataSource embedded = new(directory);
        using RemasteredGameDataSource mounted = new(directory);
        mounted.PrepareLooseData(paths.Select(path => new RemasteredLooseDataFile(path, path, 1, () => File.OpenRead(Path.Combine(root, path)))));
        mounted.SealLooseData();
        ResourceService resources = new(mounted, "en");
        using BattleAssets battle = new(directory, resources);
        Assert.Equal(102, Assert.Single(battle.LoadEncounter(194).Enemies).ModelId);
        ResourceKey key = new("battle/c0m102.dat");
        byte[] selected = resources.Read(key);
        byte[] original = new ResourceService(embedded, "en").Read(key);
        Assert.True(NativeBattleTextureSelection.TryReadTerminalTextureExtent(selected, out int start, out int extent));
        Assert.SkipUnless(selected.Length - start < extent, "The installed loose model already contains its complete texture pack.");
        Assert.Equal(280, start + extent - selected.Length);
        Assert.Equal(5, battle.LoadEnemy(102).Textures.Count);
        var native = battle.ReadEnemyNativeGraphicsResource(102);
        var dat = Assert.Single(native.ModelLoadSources!.Value);
        Assert.Equal(selected, dat.Bytes.AsSpan(0, selected.Length).ToArray());
        Assert.Equal(original.AsSpan(original.Length - extent).ToArray(), dat.Bytes.AsSpan()[start..].ToArray());
        Assert.Equal(dat.Bytes.AsSpan()[start..].ToArray(), native.BodyTexturePack!.Data.ToArray());
        Assert.Equal(selected, resources.Read(key));

        byte[] changedPrefix = selected.ToArray();
        changedPrefix[^1] ^= 1;
        Assert.Same(changedPrefix, mounted.SelectBattleModelBytes(key, changedPrefix));
        Assert.Throws<InvalidDataException>(() => mounted.ReadModel(key, changedPrefix));

        byte[] badPointer = selected.ToArray();
        BinaryPrimitives.WriteInt32LittleEndian(badPointer.AsSpan(start + 20), selected.Length);
        Assert.Same(badPointer, mounted.SelectBattleModelBytes(key, badPointer));
        Assert.Throws<InvalidDataException>(() => mounted.ReadModel(key, badPointer));
    }
}
