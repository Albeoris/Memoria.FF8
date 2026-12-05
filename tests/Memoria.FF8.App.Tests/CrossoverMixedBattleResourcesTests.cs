using Memoria.FF8.Assets;

namespace Memoria.FF8.App.Tests;

public sealed class CrossoverMixedBattleResourcesTests
{
    [Fact]
    public void Formation_leases_reuse_original_cast_resources_until_the_selected_profile_changes()
    {
        string directory = TestResources.GameDirectory;
        int readersOpened = 0;
        using CrossoverMixedBattleResources profile = new(directory, OpenReader, null);
        using CrossoverMixedBattleResources.Lease initial = profile.Acquire();
        using CrossoverMixedBattleResources.Lease next = profile.Acquire();
        BattleAssets firstBattleAssets = initial.Battle;
        Assert.Same(firstBattleAssets, initial.Battle);
        BattleAssets nextBattleAssets = next.Battle;
        Assert.NotSame(firstBattleAssets, nextBattleAssets);
        Assert.Same(initial.Game, next.Game);
        Assert.Equal(1, readersOpened);

        GameAssets game = initial.Game;
        ClassicGameDataSource originalReader = Assert.IsType<ClassicGameDataSource>(game.Resources.GetSource<ClassicGameDataSource>());
        var meshes = game.ReadNativeEffectMeshes();
        var defensive = game.ReadNativeBattleDefensiveResources();
        var texture = game.ReadNativeCommonEffectTexture();
        var sprites = game.ReadNativeBattleModuleResources();
        Assert.NotEmpty(meshes);
        Assert.NotEmpty(defensive);
        Assert.NotEmpty(sprites);

        initial.Dispose();
        Assert.Throws<ObjectDisposedException>(() => initial.Battle);
        Assert.True(meshes == next.Game.ReadNativeEffectMeshes());
        Assert.True(defensive == next.Game.ReadNativeBattleDefensiveResources());
        Assert.Same(texture, next.Game.ReadNativeCommonEffectTexture());
        Assert.True(sprites == next.Game.ReadNativeBattleModuleResources());

        profile.Dispose();
        Assert.Throws<ObjectDisposedException>(() => profile.Acquire());
        using CrossoverMixedBattleResources replacement = new(directory, OpenReader, null);
        using CrossoverMixedBattleResources.Lease replacementBattle = replacement.Acquire();
        Assert.Equal(2, readersOpened);
        Assert.NotSame(game, replacementBattle.Game);
        Assert.False(meshes == replacementBattle.Game.ReadNativeEffectMeshes());
        Assert.NotSame(texture, replacementBattle.Game.ReadNativeCommonEffectTexture());

        using (var stillOpen = originalReader.OpenArchive("battle"))
        {
            Assert.NotEmpty(stillOpen.Entries);
        }
        next.Dispose();
        Assert.Throws<ObjectDisposedException>(() => next.Battle);
        Assert.Throws<ObjectDisposedException>(() => originalReader.OpenArchive("battle"));

        ClassicGameDataSource OpenReader()
        {
            readersOpened++;
            return Assert.IsType<ClassicGameDataSource>(GameDataSourceFactory.Open(directory));
        }
    }
}
