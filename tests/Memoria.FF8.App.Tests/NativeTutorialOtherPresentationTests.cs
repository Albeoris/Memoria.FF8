using System.Text.Json;
using Memoria.FF8.Assets;
using Memoria.FF8.Events;
using Memoria.FF8.GameUi;
using Memoria.FF8.Resources;
using Memoria.FF8.Resources.Localization;
using Memoria.FF8.Runtime;
using Memoria.FF8.Ui;

namespace Memoria.FF8.App.Tests;

public sealed class NativeTutorialOtherPresentationTests
{
    [Theory]
    [InlineData(MenuPresentation.Classic)]
    [InlineData(MenuPresentation.Vector)]
    public void SwitchLessonUsesRegularActionsAndRestoresThePendingExchange(MenuPresentation presentation)
    {
        using GameAssets assets = ReadInstalledAssets();
        NativeTutorialCatalog catalog = assets.ReadNativeTutorialCatalog();
        LiveMenuCatalog menus = LiveMenuCatalog.ReadInstalled(assets);
        NativeTutorialPlayer player = new(catalog, menus, 8);
        MenuController menu = player.Menu;
        menu.Presentation = presentation;

        PlayThrough(player, 53);
        Assert.Equal("switch-party-target", menu.ScreenId);
        Assert.Equal("character-1", menu.BuildView().FocusedElement?.Id);
        Assert.Equal("party-switch", menu.SelectedEntry?.Action?.Kind);
        PlayThrough(player, 55);
        Assert.Equal("character-0", menu.BuildView().FocusedElement?.Id);
        PlayThrough(player, 63);
        Assert.Equal(new byte[] { 3, 0, 5 }, player.Party.CombatParty);

        PlayThrough(player, 166);
        Assert.Equal("switch-junction-target", menu.ScreenId);
        Assert.Equal("character-3", menu.BuildView().FocusedElement?.Id);
        Assert.Equal("junction-exchange", menu.SelectedEntry?.Action?.Kind);
        PlayThrough(player, 180);
        UiView view = menu.BuildView();
        Assert.Equal("switch-junction-confirm", menu.ScreenId);
        UiList commands = Assert.IsType<UiList>(view.FocusedElement);
        Assert.Equal(new[] { "No", "Yes" }, commands.Items);
        Assert.Equal("No", commands.Items[commands.SelectedIndex]);
        string prompt = menu.SystemText("junction.exchange.hp-warning", "Current HP will be reduced to the new maximum. Exchange junctions?");
        Assert.Contains(Descendants(view.Root).OfType<UiLabel>(), label => label.Text == prompt && !label.Bounds.IsEmpty);
        PlayThrough(player, 182);
        commands = Assert.IsType<UiList>(menu.BuildView().FocusedElement);
        Assert.Equal("Yes", commands.Items[commands.SelectedIndex]);
        Assert.Equal("switch-junction-confirm", menu.SelectedEntry?.Action?.Kind);

        JsonElement checkpoint = player.Capture();
        NativeTutorialPlayer restored = new(catalog, menus, 8, checkpoint);
        Assert.True(JsonElement.DeepEquals(checkpoint, restored.Capture()));

        NativeTutorialSnapshot saved = checkpoint.Deserialize<NativeTutorialSnapshot>()!;
        var originalRoster = catalog.CreateIsolatedParty(8);
        var oldParty = saved.Party with { Records = saved.Party.Records.Select((record, row) => record with { MemberFlags = originalRoster.Records[row].MemberFlags }).ToArray() };
        saved.Navigation.Selections["switch-junction-confirm"] = 0;
        saved.Settings.Add("Exchange source", "character-1");
        saved.Settings.Add("Exchange target", "character-3");
        NativeTutorialSnapshot legacy = saved with { Party = oldParty, Navigation = saved.Navigation with { History = saved.Navigation.History[1..] } };
        NativeTutorialPlayer restoredLegacy = new(catalog, menus, 8, JsonSerializer.SerializeToElement(legacy));
        Assert.True(JsonElement.DeepEquals(checkpoint, restoredLegacy.Capture()));

        JsonElement expectedParty = JsonSerializer.SerializeToElement(player.Party.ExchangeJunctions(1, 3));
        foreach (NativeTutorialPlayer continuation in new[] { player, restored, restoredLegacy })
        {
            PlayThrough(continuation, 184);
            Assert.Equal("switch-junction", continuation.Menu.ScreenId);
            Assert.True(JsonElement.DeepEquals(expectedParty, JsonSerializer.SerializeToElement(continuation.Party)));
        }
        JsonElement afterExchange = player.Capture();
        Assert.True(JsonElement.DeepEquals(afterExchange, new NativeTutorialPlayer(catalog, menus, 8, afterExchange).Capture()));
    }

    [Fact]
    public void StatusLessonOpensRegularStatsAndRenzokukenMoves()
    {
        using GameAssets assets = ReadInstalledAssets();
        NativeTutorialCatalog catalog = assets.ReadNativeTutorialCatalog();
        LiveMenuCatalog menus = LiveMenuCatalog.ReadInstalled(assets);
        NativeTutorialPlayer player = new(catalog, menus, 5);
        Assert.Equal(new[] { "21", "22", "23" }, player.Menu.Character!.CommandIds);
        Assert.Equal(new[] { "Attack", "GF", "Draw", "Item" }, player.Menu.Character.Commands);
        JsonElement lessonParty = JsonSerializer.SerializeToElement(player.Party);

        NativeTutorialSnapshot earlier = player.Capture().Deserialize<NativeTutorialSnapshot>()! with { Party = catalog.CreateIsolatedParty(5) };
        NativeTutorialPlayer restored = new(catalog, menus, 5, JsonSerializer.SerializeToElement(earlier));
        Assert.Equal(player.Menu.Character.Commands, restored.Menu.Character!.Commands);
        Assert.True(JsonElement.DeepEquals(player.Capture(), restored.Capture()));

        Assert.Equal(new[] { "status-stats", "status-info", "status-limit" }, player.Menu.Entries.Select(entry => entry.Id));
        PlayThrough(player, 19);
        Assert.Equal("status-stats", player.Menu.ScreenId);
        PlayThrough(player, 28);
        Assert.Equal("status", player.Menu.ScreenId);
        PlayThrough(player, 39);
        Assert.Equal("status-limit", player.Menu.ScreenId);
        PlayThrough(player, 75);
        Assert.Equal("status-renzokuken", player.Menu.ScreenId);
        Assert.All(player.Menu.Entries, entry => Assert.Null(entry.Action));
        NativeCharacterVitals nativeParty = catalog.CreateIsolatedParty(5);
        byte nativeWeapon = nativeParty.GetBattleWeapon(0);
        byte nativeFinishers = catalog.ReadStatusKernel().Weapons[nativeWeapon].RenzokukenFinishers;
        MenuData ordinaryData = LiveMenuData.Build(new GameState { Scene = SceneKind.Field, CharacterVitals = nativeParty, LimitProgress = catalog.CreateIsolatedLimitProgress(5) }, catalog: menus);
        MenuController ordinary = new(() => ordinaryData);
        ordinary.Open("status-renzokuken");
        string[] known = Enumerable.Range(0, catalog.ReadStatusKernel().SquallLimits.Count).Where(index => (nativeFinishers & (1 << index)) != 0).Select(index => $"finisher-{index}").ToArray();
        Assert.Equal(known, ordinary.Entries.Where(entry => entry.Id.StartsWith("finisher-", StringComparison.Ordinal)).Select(entry => entry.Id));
        Assert.Equal(known, player.Menu.Entries.Where(entry => entry.Id.StartsWith("finisher-", StringComparison.Ordinal)).Select(entry => entry.Id));
        Assert.Equal("Auto", ordinary.SelectedEntry?.Id);
        Assert.Equal(known[0], player.Menu.SelectedEntry?.Id);
        Assert.Equal(known[0], player.Menu.BuildView().FocusedElement?.Id);
        UiLabel finisherHelp = Assert.Single(Descendants(player.Menu.BuildView().Root).OfType<UiLabel>(), label => label.Id == "status-help");
        Assert.Equal(player.Menu.SelectedEntry!.Help, finisherHelp.Text);
        Assert.Equal(new[] { "Auto", "Indicator" }, player.Menu.Entries.Where(entry => !entry.Id.StartsWith("finisher-", StringComparison.Ordinal)).Select(entry => entry.Id));
        Assert.All(player.Menu.Entries.Where(entry => entry.Id is "Auto" or "Indicator"), entry =>
        {
            Assert.Null(entry.Action);
            Assert.Null(entry.Destination);
        });
        AssertNoHiddenFinisherNames();
        Assert.Equal(nativeWeapon, player.Party.GetBattleWeapon(0));
        string Nearest(int requested) => known.OrderBy(id => Math.Abs(int.Parse(id.AsSpan("finisher-".Length)) - requested)).ThenBy(id => id, StringComparer.Ordinal).First();
        PlayThrough(player, 91);
        Assert.Equal(Nearest(1), player.Menu.SelectedEntry?.Id);
        MenuController regular = new(() => player.Menu.Data);
        regular.Open("status-renzokuken");
        regular.SelectEntry("status-renzokuken", Nearest(1));
        Assert.Equal(regular.Entries, player.Menu.Entries);
        Assert.Equal(regular.CurrentScreen.Details(regular), player.Menu.CurrentScreen.Details(player.Menu));
        JsonElement boundary = player.Capture();
        restored = new(catalog, menus, 5, boundary);
        Assert.True(JsonElement.DeepEquals(boundary, restored.Capture()));
        foreach ((int position, int requested) in new[] { (107, 2), (116, 3), (130, 2), (132, 1) })
        {
            PlayThrough(player, position);
            PlayThrough(restored, position);
            Assert.Equal(Nearest(requested), player.Menu.SelectedEntry?.Id);
            Assert.Equal(known, player.Menu.Entries.Where(entry => entry.Id.StartsWith("finisher-", StringComparison.Ordinal)).Select(entry => entry.Id));
            AssertNoHiddenFinisherNames();
            Assert.Equal(nativeWeapon, player.Party.GetBattleWeapon(0));
            Assert.True(JsonElement.DeepEquals(player.Capture(), restored.Capture()));
        }
        CompleteLesson(player);
        CompleteLesson(restored);
        Assert.True(JsonElement.DeepEquals(player.Capture(), restored.Capture()));
        Assert.Equal(nativeWeapon, player.Party.GetBattleWeapon(0));
        Assert.True(JsonElement.DeepEquals(lessonParty, JsonSerializer.SerializeToElement(player.Party)));

        void AssertNoHiddenFinisherNames()
        {
            string[] hidden = player.Menu.Character!.LimitMoves.Where(move => move.Learned != true).Select(move => move.Name).ToArray();
            BattleUiTests.TestCanvas canvas = new();
            player.Menu.BuildView().Draw(canvas, player.Menu.CreateTheme());
            Assert.DoesNotContain(canvas.Texts, text => hidden.Any(name => text.Contains(name, StringComparison.Ordinal)));
        }
    }

    [Fact]
    public void DuelLessonShowsLearnedMovesInTheRegularStatusMenu()
    {
        using GameAssets assets = ReadInstalledAssets();
        NativeTutorialCatalog catalog = assets.ReadNativeTutorialCatalog();
        NativeTutorialPlayer player = new(catalog, LiveMenuCatalog.ReadInstalled(assets), 6);
        PlayThrough(player, 32);
        Assert.Equal("status-duel", player.Menu.ScreenId);
        Assert.Equal(System.Numerics.BitOperations.PopCount(catalog.CreateIsolatedLimitProgress(6).DuelFlags), player.Menu.Character!.LimitMoves.Count(move => move.Learned == true));
        Assert.All(player.Menu.Entries, entry => Assert.Null(entry.Action));
    }

    [Fact]
    public void AngeloLessonUsesRegularTrainingAndRestoresItsPendingConfirmation()
    {
        using GameAssets assets = ReadInstalledAssets();
        NativeTutorialCatalog catalog = assets.ReadNativeTutorialCatalog();
        LiveMenuCatalog menus = LiveMenuCatalog.ReadInstalled(assets);
        NativeTutorialPlayer player = new(catalog, menus, 7);
        PlayThrough(player, 46);
        Assert.Equal("status-angelo", player.Menu.ScreenId);
        Assert.Equal(new[] { "limit-0", "limit-1", "limit-4" }, player.Menu.Entries.Select(entry => entry.Id));
        AssertAngeloRow(player, "limit-1", learning: false);
        PlayThrough(player, 69);
        Assert.Equal("limit-1", player.Menu.SelectedEntry?.Id);
        Assert.Equal("limit-1", player.Menu.BuildView().FocusedElement?.Id);
        Assert.Equal("Angelo Recover", player.Menu.Character!.LimitMoves.Single(move => move.Id == "limit-1").Name);
        AssertAngeloRow(player, "limit-1", learning: true);

        PlayThrough(player, 87);
        Assert.Equal("status-angelo-warning", player.Menu.ScreenId);
        Assert.Equal("no", player.Menu.SelectedEntry?.Id);
        JsonElement saved = player.Capture();
        NativeTutorialPlayer restored = new(catalog, menus, 7, saved);
        Assert.True(JsonElement.DeepEquals(saved, restored.Capture()));
        PlayThrough(restored, 105);
        Assert.Equal("status-angelo", restored.Menu.ScreenId);
        Assert.DoesNotContain(restored.Menu.Character!.LimitMoves, move => move.IsLearning);
        PlayThrough(restored, 109);
        Assert.Equal("limit-1", Assert.Single(restored.Menu.Character!.LimitMoves, move => move.IsLearning).Id);
        AssertAngeloRow(restored, "limit-1", learning: true);
        CompleteLesson(restored);
        Assert.True(restored.IsComplete);
    }

    [Fact]
    public void AngeloLessonRestoresAnEarlierSnapshotAtTheSameScriptPosition()
    {
        using GameAssets assets = ReadInstalledAssets();
        NativeTutorialCatalog catalog = assets.ReadNativeTutorialCatalog();
        LiveMenuCatalog menus = LiveMenuCatalog.ReadInstalled(assets);
        NativeTutorialPlayer player = new(catalog, menus, 7);
        PlayThrough(player, 87);
        NativeTutorialSnapshot current = player.Capture().Deserialize<NativeTutorialSnapshot>()!;
        NativeTutorialSnapshot earlier = current with
        {
            StatusProgress = null,
            Navigation = current.Navigation with { ScreenId = "status-angelo", History = ["status", "status-elements", "status-gf"], PendingAngeloMove = null },
            Settings = new(StringComparer.Ordinal) { ["Auto"] = "Off", ["Indicator"] = "On", ["Duel-Auto"] = "Off", ["Angelo learning"] = "1" }
        };

        NativeTutorialPlayer restored = new(catalog, menus, 7, JsonSerializer.SerializeToElement(earlier));
        Assert.Equal(current.ProgramCounter, restored.Capture().Deserialize<NativeTutorialSnapshot>()!.ProgramCounter);
        Assert.Equal("status-angelo-warning", restored.Menu.ScreenId);
        Assert.Equal("limit-1", Assert.Single(restored.Menu.Character!.LimitMoves, move => move.IsLearning).Id);
        PlayThrough(restored, 105);
        Assert.Equal("status-angelo", restored.Menu.ScreenId);
        Assert.DoesNotContain(restored.Menu.Character!.LimitMoves, move => move.IsLearning);
    }

    [Fact]
    public void GuardianForceLessonLocalizesInstructionsForTheSharedLearnScreen()
    {
        using GameAssets assets = ReadInstalledAssets();
        NativeTutorialPlayer player = new(assets.ReadNativeTutorialCatalog(), LiveMenuCatalog.ReadInstalled(assets), 4);
        const string translated = "Translated current GF instructions";
        player.Menu.ConnectLocalizationText((key, fallback) => key == SystemTextCatalog.Key("tutorial.gf.learning-screen") ? translated : fallback);

        PlayThrough(player, 94);
        UiView view = player.Menu.BuildView();
        Assert.Equal("gf-learn", player.Menu.ScreenId);
        Assert.Equal("gf-1", player.Menu.GuardianForce?.Id);
        Assert.Equal(translated, Assert.Single(Descendants(view.Root).OfType<UiTextPopup>()).Text);
    }

    [Fact]
    public void GuardianForceLearningLessonRestoresAndCompletesWithTheSelectedCatalogue()
    {
        string directory = TestResources.GameDirectory;
        DirectoryInfo settings = Directory.CreateTempSubdirectory("memoria-gf-learning-lesson-");
        try
        {
            using IResourceSource installed = GameDataSourceFactory.Open(directory);
            ResourceKey kernelKey = new("main/kernel.bin");
            byte[] kernel = new ResourceService(installed).Read(kernelKey).ToArray();
            int shivaLearning = NativeKernelDirectory.Read(kernel)[2] + 132 + 28;
            // Reproduce a selected catalogue with one right-column row by omitting Boost from Shiva's 21 learning slots.
            foreach (int slot in Enumerable.Range(0, 21).Where(slot => kernel[shivaLearning + slot * 4 + 2] == 91))
            {
                kernel.AsSpan(shivaLearning + slot * 4, 4).Clear();
            }
            ResourceService resources = new(installed);
            resources.Prepare(null, encodedResources: [new EncodedResource(kernelKey, "bin", 1, "selected-gf-catalogue", kernel)]).Commit();
            using GameAssets assets = new(directory, resources: resources);
            string checkpoint = Path.Combine(settings.FullName, "field159-gf-learning-dialog.json");
            GameSession original = new(NativeTutorialWorldTests.CreateField159Source(assets));
            JsonElement expectedPlayback;
            using (GameWorld source = new(original, directory, resources: resources, sharedAssets: assets, validateWorldPresentation: false))
            {
                source.EnsureField();
                source.Events.Step();
                NativeTutorialWorldTests.FocusOriginalRequest(source, 4);
                NativeTutorialPlayer pending = Assert.IsType<NativeTutorialPlayer>(source.Tutorial);
                for (int callback = 0; ; callback++)
                {
                    if (pending.WaitingForInput && pending.Capture().GetProperty("TextId").GetInt32() == 1)
                    {
                        break;
                    }
                    Assert.True(callback < 3000);
                    Assert.True(source.Apply(new PlayerAction(pending.WaitingForInput ? PlayerActionKind.Confirm : PlayerActionKind.Wait)).Accepted);
                }
                expectedPlayback = pending.Capture();
                original.SetEventState(source.Events.Capture());
                original.Save(checkpoint, compact: true);
            }
            GameState saved = GameSession.Load(checkpoint);
            GameSession session = new(saved);
            using GameWorld world = new(session, directory, resources: resources, sharedAssets: assets, validateWorldPresentation: false);
            world.EnsureField();
            Assert.Equal<byte?>(4, world.Events.Scene.NativeTutorial?.TutorialId);
            NativeTutorialPlayer player = Assert.IsType<NativeTutorialPlayer>(world.Tutorial);
            Assert.True(JsonElement.DeepEquals(expectedPlayback, player.Capture()));
            NativeGuardianForceAbility[] learnedChoices = player.Party.GuardianForceAbilities(1).OrderBy(ability => ability.Ability).ToArray();
            string secondColumnLast = learnedChoices[^1].Ability.ToString(System.Globalization.CultureInfo.InvariantCulture);
            Assert.Equal(new[] { 2, 3, 5, 10, 20, 21, 22, 23, 51, 83, 87, 98 }, learnedChoices.Select(ability => ability.Ability));
            int selectedLearning = 0;
            List<string> rightColumn = [];
            player.OperationExecuted += (position, _) =>
            {
                if (position is 133 or 135 or 137 or 139 or 141)
                {
                    rightColumn.Add(player.Menu.SelectedEntry!.Id);
                }
                if (position == 213)
                {
                    selectedLearning = player.Party.GuardianForces[1].Learning;
                }
            };
            for (int tick = 0; world.Tutorial is { } active; tick++)
            {
                Assert.True(tick < 10000);
                Assert.True(world.Apply(new PlayerAction(active.WaitingForInput ? PlayerActionKind.Confirm : PlayerActionKind.Wait)).Accepted);
            }
            Assert.Equal(Enumerable.Repeat(secondColumnLast, 5), rightColumn);
            Assert.Equal(10, selectedLearning);
            Assert.True(world.Apply(new PlayerAction(PlayerActionKind.Wait)).Accepted);
            Assert.Null(world.Events.Scene.NativeTutorial);
            Assert.Null(world.Events.LastFault);
            Assert.Equal(saved.FieldId, session.State.FieldId);
            Assert.Equal(saved.AppliedBattleResultIds, session.State.AppliedBattleResultIds);
            Assert.True(JsonElement.DeepEquals(JsonSerializer.SerializeToElement(saved.CharacterVitals!.GuardianForces), JsonSerializer.SerializeToElement(session.State.CharacterVitals!.GuardianForces)));
        }
        finally
        {
            settings.Delete(recursive: true);
        }
    }

    private static void AssertAngeloRow(NativeTutorialPlayer player, string id, bool learning)
    {
        UiView view = player.Menu.BuildView();
        BattleUiTests.TestCanvas canvas = new();
        view.Draw(canvas, player.Menu.CreateTheme());
        MenuLimitMove move = player.Menu.Character!.LimitMoves.Single(move => move.Id == id);
        Assert.Equal(learning, move.IsLearning);
        UiButton row = Assert.Single(Descendants(view.Root).OfType<UiButton>(), button => button.Id == id);
        var name = Assert.Single(canvas.TextDraws, draw => draw.Text == move.Name && draw.Bounds.Y == row.Bounds.Y);
        var progress = Assert.Single(canvas.TextDraws, draw => draw.Text.StartsWith("0%", StringComparison.Ordinal) && draw.Bounds.Y == name.Bounds.Y);
        Assert.True(name.Bounds.Right <= progress.Bounds.X);
        Assert.True(progress.Bounds.Right <= row.Bounds.Right);
        var markers = canvas.Images.Where(image => image.Source.Kind == UiImageKind.Icon && image.Source.Id == 207 && image.Bounds.Y >= row.Bounds.Y && image.Bounds.Bottom <= row.Bounds.Bottom).ToArray();
        if (learning)
        {
            var marker = Assert.Single(markers);
            Assert.True(marker.Bounds.Right <= name.Bounds.X);
        }
        else
        {
            Assert.Empty(markers);
        }
    }

    private static void CompleteLesson(NativeTutorialPlayer player)
    {
        for (int tick = 0; tick < 30000 && !player.IsComplete; tick++)
        {
            player.Apply(new PlayerAction(player.WaitingForInput ? PlayerActionKind.Confirm : PlayerActionKind.Wait));
        }
        Assert.True(player.IsComplete);
    }

    private static GameAssets ReadInstalledAssets()
    {
        string directory = TestResources.GameDirectory;
        Assert.SkipUnless(Directory.Exists(directory), "Installed original tutorial resources are required.");
        return new GameAssets(directory);
    }

    private static void PlayThrough(NativeTutorialPlayer player, int position)
    {
        bool reached = false;
        void OnOperation(int pc, ushort word)
        {
            reached |= pc == position;
        }
        player.OperationExecuted += OnOperation;
        try
        {
            for (int tick = 0; tick < 10000 && !reached && !player.IsComplete; tick++)
            {
                player.Apply(new PlayerAction(player.WaitingForInput ? PlayerActionKind.Confirm : PlayerActionKind.Wait));
            }
            Assert.True(reached, $"The lesson did not execute instruction {position}.");
        }
        finally
        {
            player.OperationExecuted -= OnOperation;
        }
    }

    private static IEnumerable<UiElement> Descendants(UiElement element)
    {
        yield return element;
        foreach (UiElement child in element.Children)
        {
            foreach (UiElement descendant in Descendants(child))
            {
                yield return descendant;
            }
        }
    }
}
