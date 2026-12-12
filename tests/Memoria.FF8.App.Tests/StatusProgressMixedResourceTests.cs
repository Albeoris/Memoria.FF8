using System.Reflection;
using System.Text.Json;
using Memoria.FF8.Assets;
using Memoria.FF8.GameUi;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class StatusProgressMixedResourceTests
{
    [Fact]
    public void AssignedMixedAngeloUsesNativeHostTrainingAndProjectionRefreshKeepsLocalIds()
    {
        string game = TestResources.GameDirectory;
        Assert.SkipUnless(Directory.Exists(game), "Installed native menu resources are required.");
        using GameAssets assets = new(game);
        LiveMenuCatalog catalog = LiveMenuCatalog.ReadInstalled(assets);
        NativeLimitProgress initial = assets.ReadNewGameLimitProgress() with { AngeloFlags = 1, PetPalsFlags = 0x16, TrainingSelection = 1, Options978 = 0 };
        BattleLoadoutOverrides loadouts = new()
        {
            Characters = new BattleLoadoutOverrides().Characters.Add(0, new BattleCharacterLoadoutOverride { LimitFamilies = [BattleLimitFamily.Combine, BattleLimitFamily.Duel, BattleLimitFamily.AngelWing, BattleLimitFamily.Renzokuken] })
        };
        GameSession session = new(new GameState { Scene = SceneKind.Field, FieldId = 74, CharacterVitals = assets.ReadNewGameCharacterVitals(), LimitProgress = initial, BattleLoadouts = loadouts });
        DirectoryInfo directory = Directory.CreateTempSubdirectory("memoria-status-progress-");
        try
        {
            LaunchOptions options = new() { GameDirectory = game, MuteAudio = true, AchievementsLocalOnly = true, SettingsDirectory = directory.FullName };
            using RecreateGame host = new(options, session);
            MethodInfo apply = typeof(RecreateGame).GetMethod("ApplyLiveMenuAction", BindingFlags.Instance | BindingFlags.NonPublic)!;
            MenuController menu = new(() =>
            {
                MenuData projection = LiveMenuData.Build(session.State, catalog: catalog, visibleCharacterRows: new HashSet<int> { 0 });
                projection.SupportedActions.Add("limit-setting");
                return projection;
            }, action => apply.Invoke(host, [action]));
            menu.Open("status-limit");
            Assert.Single(menu.Entries, entry => entry.Destination == "status-angelo");
            Assert.DoesNotContain(menu.Entries, entry => entry.Destination == "status-angel-wing");
            menu.SelectEntry("status-limit", "status-angelo");
            menu.Navigate(MenuInput.Confirm);
            Assert.All(menu.Entries, entry => Assert.StartsWith("limit-", entry.Id));
            menu.SelectEntry("status-angelo", "limit-2");
            menu.Navigate(MenuInput.Confirm);
            Assert.Equal((byte)2, session.LimitProgress!.TrainingSelection);
            Assert.Equal(JsonSerializer.Serialize(initial with { TrainingSelection = 2 }), JsonSerializer.Serialize(session.LimitProgress));
            menu.Navigate(MenuInput.Cancel);
            menu.SelectEntry("status-limit", "status-renzokuken");
            menu.Navigate(MenuInput.Confirm);
            bool originalAuto = session.LimitProgress!.ReadRenzokukenOption(NativeRenzokukenOption.Auto)!.Value;
            menu.SelectEntry("status-renzokuken", "Auto");
            menu.Navigate(MenuInput.Confirm);
            Assert.Equal(!originalAuto, session.LimitProgress!.ReadRenzokukenOption(NativeRenzokukenOption.Auto));
            Assert.Equal((byte)2, session.LimitProgress.TrainingSelection);
            MenuCharacter reused = new() { Id = "owner", NativeId = 0 };
            catalog.ProjectLimit(reused, 0, session.State);
            Assert.Equal(4, reused.LimitSources.Count);
            Assert.Contains(reused.LimitMoves, move => move.Id == "Combine/limit-2");
            Assert.Contains(reused.LimitSources.Single(source => source.LimitFamily == BattleLimitFamily.Combine).LimitMoves, move => move.Id == "limit-2");
            catalog.ProjectLimit(reused, 0, session.State with { BattleLoadouts = null });
            Assert.Empty(reused.LimitSources);
            Assert.Equal(4, reused.LimitMoves.Count);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

}
