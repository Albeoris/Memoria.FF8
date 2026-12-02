using System.Buffers.Binary;
using Memoria.FF8.Assets.Remastered;
using Memoria.FF8.Resources;

namespace Memoria.FF8.Assets.Tests;

public sealed class RemasteredBattleModelTextureTailTests
{
    [Fact]
    public void AuthoredEnemyTextureWinsOverInstalledHdProjectionAtItsOwnOrdinal()
    {
        string directory = TestResources.GameDirectory;
        Assert.SkipUnless(File.Exists(Path.Combine(directory, "main.zzz")), "Select an installed Remastered game.");
        using RemasteredGameDataSource source = new(directory);
        ResourceService installed = new(source);
        const int modelId = 102;
        ResourceKey key = new("battle/c0m102.dat");
        byte[] selected = installed.Read(key);
        using BattleAssets stockAssets = new(directory, installed);
        BattleModel stock = stockAssets.LoadEnemy(modelId);
        Assert.SkipUnless(stock.Textures[0].Width > stock.TextureRegions[0].CanvasWidth, "Select an installed source with the original high-resolution enemy texture.");
        Assert.True(NativeBattleTextureSelection.TryReadTerminalTextureExtent(selected, out int start, out _));
        int image = start + BinaryPrimitives.ReadInt32LittleEndian(selected.AsSpan(start + 4)) + 8;
        image += BinaryPrimitives.ReadInt32LittleEndian(selected.AsSpan(image));
        selected[image + 12] ^= 0x7F;
        BattleModel expected = BattleResourceReader.ReadModel("c0m102.dat", selected);

        ResourceService resources = new(source);
        resources.Prepare(null, encodedResources: [new EncodedResource(key, "dat", 2, "authored", selected)]).Commit();
        using BattleAssets assets = new(directory, resources);
        BattleModel result = assets.LoadEnemy(modelId);
        Assert.Equal(expected.Textures[0].Width, result.Textures[0].Width);
        Assert.Equal(expected.Textures[0].Pixels, result.Textures[0].Pixels);
        Assert.Equal(stock.Textures[1].Width, result.Textures[1].Width);
        Assert.Equal(stock.Textures[1].Pixels, result.Textures[1].Pixels);
    }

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
