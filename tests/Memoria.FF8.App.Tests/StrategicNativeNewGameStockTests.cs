using System.Security.Cryptography;
using System.Text.Json;
using Memoria.FF8.Assets;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Tests;

public sealed class StrategicNativeNewGameStockTests
{
    [Fact]
    public void StandaloneNativeBeginningPreservesStockThroughFirstPreparationAndResume()
    {
        string directory = TestResources.GameDirectory;
        DirectoryInfo output = Directory.CreateTempSubdirectory("memoria-native-strategic-stock-");
        try
        {
            string? source = Environment.GetEnvironmentVariable("MEMORIA_FF8_NATIVE_NEW_GAME_SAVE");
            if (source is null)
            {
                GameSession cold = GameWorld.CreateColdProcess(directory);
                cold.StartNewGame();
                source = Path.Combine(output.FullName, "native-new-game.ffsave");
                cold.Save(source, compact: true);
            }
            byte[] sourceHash = SHA256.HashData(File.ReadAllBytes(source));
            string isolated = Path.Combine(output.FullName, "mods");
            Directory.CreateDirectory(isolated);
            using GameResourceHost host = new(directory, watch: false, modLocations: new(isolated, [isolated], isolated, isolated));
            using GameAssets assets = new(directory, resources: host.Resources, modelOverrides: host);
            GameState initial = GameSession.Load(source!);
            Assert.Equal(SceneKind.Field, initial.Scene);
            Assert.Equal(74, initial.FieldId);
            Assert.Null(initial.EventState);
            Assert.Equal(NativeSavedWorldOriginKind.NativeNewGame, initial.SavedWorld!.Origin.Kind);
            Assert.Empty(initial.AppliedBattleResultIds);
            Assert.Equal(BattleDifficulty.Normal, initial.GameplayPreferences.Difficulty);
            Assert.Equal(BattleAssistMode.Off, initial.GameplayPreferences.BattleAssist);

            GameWorld? resumedWorld = null;
            try
            {
                GameSession session = new(initial);
                using GameWorld world = new(session, directory, sharedAssets: assets, validateWorldPresentation: false);
                NativeCharacterVitals native = assets.ReadNewGameCharacterVitals();
                string stock = MagicStock(native);
                AssertStock(session.State, stock, assets.ReadNewGameEconomy());
                using AutoPlayController controller = new(session, () => world, session.Restore, Path.Combine(output.FullName, "first"))
                {
                    StrategicCombat = true,
                    PlayMovies = true
                };
                controller.StartFromCurrentState();
                Assert.True(controller.State.StrategicScanSeeded);
                controller.Advance(1);
                Assert.Null(controller.Error);
                AssertStock(session.State, stock, assets.ReadNewGameEconomy());
                Assert.True(world.PrepareStrategicAutoPlayParty(seedScan: !controller.State.StrategicScanSeeded));
                AssertStock(session.State, stock, assets.ReadNewGameEconomy());
                Assert.True(controller.State.Steps > 0);
                Assert.True(world.Events.Frame > 0);
                controller.SaveAndStop();
                Assert.False(controller.Running);
                string manifest = controller.LatestCheckpoint!;
                Assert.True(File.Exists(manifest));

                GameSession resumed = new(GameSession.CreateColdProcess().State);
                using AutoPlayController next = new(resumed, () => resumedWorld ??= new(resumed, directory, sharedAssets: assets, validateWorldPresentation: false), resumed.Restore, Path.Combine(output.FullName, "resumed"))
                {
                    PlayMovies = true
                };
                next.ResumeFrom(manifest);
                Assert.True(next.State.StrategicCombat);
                Assert.True(next.State.StrategicScanSeeded);
                AssertStock(resumed.State, stock, assets.ReadNewGameEconomy());
                next.Advance(1);
                Assert.Null(next.Error);
                AssertStock(resumed.State, stock, assets.ReadNewGameEconomy());
                next.SaveAndStop();
                Assert.Equal(sourceHash, SHA256.HashData(File.ReadAllBytes(source!)));
            }
            finally
            {
                resumedWorld?.Dispose();
            }
        }
        finally
        {
            output.Delete(recursive: true);
        }
    }

    private static string MagicStock(NativeCharacterVitals vitals) => JsonSerializer.Serialize(vitals.Records.Select(record => record.MagicInventory));

    private static void AssertStock(GameState state, string magic, NativeEconomy native)
    {
        Assert.Equal(magic, MagicStock(state.CharacterVitals!));
        Assert.Equal(JsonSerializer.Serialize(native.Items), JsonSerializer.Serialize(state.Economy!.Items));
        Assert.Equal(native.Gil, state.Economy.Gil);
        Assert.Empty(state.AppliedBattleResultIds);
    }
}
