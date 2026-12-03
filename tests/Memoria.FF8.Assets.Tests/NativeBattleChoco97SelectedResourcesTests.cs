using Memoria.FF8.Assets.Remastered;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets.Tests;

public sealed class NativeBattleChoco97SelectedResourcesTests
{
    [Fact]
    public void SelectedGysahlGreensBindChoco97AndItsCompleteNativeResources()
    {
        string directory = TestResources.GameDirectory;
        string root = Path.Combine(directory, "DEMASTER_EXP");
        string[] paths = ["data/lang-en/battle.fl", "data/lang-en/battle.fi", "data/lang-en/battle.fs", "data/lang-en/main.fl", "data/lang-en/main.fi", "data/lang-en/main.fs"];
        Assert.SkipUnless(paths.All(path => File.Exists(Path.Combine(root, path))), "Select an installed Remastered game with loose English battle and main archives.");
        using RemasteredGameDataSource source = new(directory);
        source.PrepareLooseData(paths.Select(path => new RemasteredLooseDataFile(path, path, 1, () => File.OpenRead(Path.Combine(root, path)))));
        source.SealLooseData();
        ResourceService selected = new(source, "en");
        using BattleAssets battle = new(directory, selected);
        Assert.Equal(new[] { 46, 46 }, battle.LoadEncounter(548).Enemies.Select(enemy => enemy.ModelId));
        BattleNativeAction item = Assert.Single(battle.NativeActions, action => action.Command == 4 && action.ActionId == 30);
        Assert.Equal(14, item.AttackType);
        Assert.Equal(2, item.MagicId);
        BattleNativeAction choco = Assert.Single(battle.NativeActions, action => action.Command == 244 && action.ActionId == item.MagicId);
        Assert.Equal(97, choco.MagicId);

        using GameAssets game = new(directory, resources: selected);
        NativeBattleEffectBinding binding = Assert.Single(game.ReadNativeEffectCatalogForEffects([97]), entry => entry.Effect == 97);
        Assert.Equal(0x729A60u, binding.Entry);
        Assert.Equal(0x729A40u, binding.Initializer);
        NativeBattleChoco97Resources effect = Assert.IsType<NativeBattleChoco97Resources>(binding.Choco97Resources);
        Assert.Same(game.ReadNativeChoco97Resources(), effect);
        Assert.Equal(NativeFieldRuntimeProfile.RemasteredEnImageHash, effect.Vibration.Bank.SourceHash);
        effect.Vibration.Bank.Validate();
        Assert.Equal(Enumerable.Range(442, 12).Select(value => (short)value), effect.Io.Files.Select(file => file.FileId));
        Assert.All(effect.Io.Files, file => Assert.NotEmpty(file.Data));
        Assert.Equal(2, effect.Nodes.Length);
        Assert.Equal(0x2884, effect.ProgramSource.Data.Length);
        Assert.Equal(4, effect.Camera.Sources.Length);
        Assert.Equal(34, effect.Model.Model.PoseSource.BoneCount);
        Assert.Equal(0x368, effect.Sprite.Bytes.Length);
    }
}
