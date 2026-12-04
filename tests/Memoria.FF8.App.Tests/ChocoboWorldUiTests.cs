using System.Collections.Immutable;
using Memoria.FF8.GameUi;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;
using Memoria.FF8.Ui;

namespace Memoria.FF8.App.Tests;

public sealed class ChocoboWorldUiTests
{
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void Title_and_fixture_can_choose_a_provider_without_calling_live_transfer_owners(bool title, bool fixture)
    {
        MenuController menus = CreateMenus(() => throw new InvalidOperationException("The transfer owner must not run."));
        menus.IsSettingsTitle = () => title;
        menus.ConnectChocoboWorld(() => throw new InvalidOperationException(), () => throw new InvalidOperationException(), _ => throw new InvalidOperationException(), () => throw new InvalidOperationException(), () => throw new InvalidOperationException(), () => throw new InvalidOperationException());
        menus.Open("config-chocobo", demo: fixture);
        Assert.Contains(menus.Entries, entry => entry.Id == "Chocobo World");
        Assert.DoesNotContain(menus.Entries, entry => entry.Id is "chocobo-claim" or "chocobo-import");
        menus.Execute(new("chocobo-import-open"));
        menus.Execute(new("chocobo-claim-open"));
        Assert.Equal("config-chocobo", menus.ScreenId);
    }

    [Theory]
    [InlineData(GameDataEdition.Classic, ChocoboWorldMode.NativeImport)]
    [InlineData(GameDataEdition.Remastered, ChocoboWorldMode.AngeloSearch)]
    public void Legacy_mode_is_initialized_once_from_assets(GameDataEdition edition, ChocoboWorldMode expected)
    {
        GameState legacy = new();
        GameState migrated = ChocoboWorldSettings.Migrate(legacy, edition);
        Assert.Null(legacy.GameplayPreferences.ChocoboWorldMode);
        Assert.Equal(expected, migrated.GameplayPreferences.ChocoboWorldMode);
        Assert.Equal(expected, ChocoboWorldSettings.Migrate(migrated, edition == GameDataEdition.Classic ? GameDataEdition.Remastered : GameDataEdition.Classic).GameplayPreferences.ChocoboWorldMode);
    }

    [Fact]
    public void Config_and_live_main_menu_use_one_journey_entry()
    {
        MenuController menus = CreateMenus(() => "");
        List<string?> entered = [];
        ChocoboJourneyMenuStatus status = new(false, false, false, "Find Boko");
        menus.ConnectChocoboJourney(() => status, path =>
        {
            entered.Add(path);
            return null;
        }, () => ChocoboText.Create("chocobo.literal", ""));
        menus.Open("main");
        Assert.DoesNotContain(menus.Entries, entry => entry.Id == "chocobo-journey");
        menus.Open("config-chocobo");
        MenuEntry entry = Assert.Single(menus.Entries, entry => entry.Id == "chocobo-play");
        Assert.False(entry.Enabled);
        Assert.Equal("Find Boko", entry.DisabledReason);

        status = new(true, false, false, null);
        menus.Open("main");
        Assert.Equal("chocobo-journey", Assert.Single(menus.Entries, entry => entry.Id == "chocobo-journey").Destination);
        menus.Open("config-chocobo");
        Assert.Equal("chocobo-journey", Assert.Single(menus.Entries, entry => entry.Id == "chocobo-play").Destination);
        menus.Push("chocobo-journey");
        menus.Execute(new("chocobo-journey-enter"));
        Assert.Null(Assert.Single(entered));

        status = new(true, true, false, null);
        menus.InvalidateLiveData();
        Assert.Equal("Resume journey", Assert.Single(menus.Entries).Label);
        status = new(true, false, true, null);
        menus.InvalidateLiveData();
        Assert.Equal("chocobo-journey-attach", Assert.Single(menus.Entries).Id);
        menus.Execute(new("chocobo-journey-enter"));
        Assert.Single(entered);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void Missing_companion_resources_are_disclosed_before_the_journey_without_disabling_it(bool resume, bool attach)
    {
        MenuController menus = CreateMenus(() => "");
        ChocoboJourneyMenuStatus status = new(true, resume, attach, null);
        menus.ConnectChocoboJourney(() => status, _ => null, () => ChocoboText.Create("chocobo.literal", ""));

        menus.Open("config-chocobo");
        Assert.Equal("Open Boko's journey.", Assert.Single(menus.Entries, entry => entry.Id == "chocobo-play").Help);
        menus.Push("chocobo-journey");
        Assert.Equal(attach ? "Boko is already away. Choose the companion save for this journey." : "Open Boko's journey.", Assert.Single(menus.Entries).Help);

        status = status with { FallbackPresentation = true };
        menus.InvalidateLiveData();
        MenuEntry start = Assert.Single(menus.Entries);
        Assert.True(start.Enabled);
        Assert.Null(start.DisabledReason);
        Assert.Contains("Simplified graphics without original music.", start.Help);
        Assert.Contains("MEMORIA_FF8_CHOCOBO_WORLD_EXE", start.Help);
        menus.Back();
        MenuEntry play = Assert.Single(menus.Entries, entry => entry.Id == "chocobo-play");
        Assert.True(play.Enabled);
        Assert.Equal(start.Help, play.Help);

        status = status with { UnavailableReason = "Find Boko" };
        menus.InvalidateLiveData();
        play = Assert.Single(menus.Entries, entry => entry.Id == "chocobo-play");
        Assert.False(play.Enabled);
        Assert.Equal("Find Boko", play.Help);
    }

    [Theory]
    [InlineData(640, 480)]
    [InlineData(420, 480)]
    public void Missing_companion_help_fits_in_the_prelaunch_help_at_small_viewports(int width, int height)
    {
        MenuController menus = CreateMenus(() => "");
        menus.ConnectChocoboJourney(() => new(true, false, false, null, FallbackPresentation: true), _ => null, () => ChocoboText.Create("chocobo.literal", ""));
        menus.PrepareViewport(width, height);
        foreach (MenuPresentation presentation in Enum.GetValues<MenuPresentation>())
        {
            menus.Presentation = presentation;
            foreach (string screen in new[] { "config-chocobo", "chocobo-journey" })
            {
                menus.Open(screen);
                if (screen == "config-chocobo")
                {
                    menus.SelectEntry(screen, "chocobo-play");
                }
                UiView view = menus.BuildView();
                view.Resize(width, height);
                if (Descendants(view.Root).OfType<UiSettingsWorkspace>().SingleOrDefault() is { CompactInspector: true })
                {
                    menus.Navigate(MenuInput.FocusRight);
                    view = menus.BuildView();
                    view.Resize(width, height);
                }
                using SkiaSharp.SKBitmap bitmap = new(width, height);
                using BattlePreviewCanvas canvas = new(bitmap, gameDirectory: "");
                UiTheme theme = menus.CreateTheme();
                view.Draw(canvas, theme);
                UiLabel help = Assert.Single(Descendants(view.Root).OfType<UiLabel>(), label => label.Text.Contains("MEMORIA_FF8_CHOCOBO_WORLD_EXE", StringComparison.Ordinal));
                float scale = Math.Min(width / view.DesignWidth, height / view.DesignHeight);
                UiSize measured = canvas.MeasureText(help.Text, help.FontSize * scale, help.Bounds.Width * scale, theme.FontFamily);
                float heightInPixels = help.Bounds.Height * scale;
                Assert.True(measured.Height <= heightInPixels + 0.01f, $"{presentation} {screen} {width}x{height}: {measured.Height} > {heightInPixels}");
            }
        }
    }

    [Fact]
    public void Journey_home_requires_a_confirmable_preview()
    {
        MenuController menus = CreateMenus(() => "");
        menus.ConnectChocoboWorld(() => [], () => null, _ => new([], [], false), () => "", () => new([], false), () => "", lastResultText: () => ChocoboText.Create("chocobo.literal", "Previous reward claim"));
        int commits = 0;
        menus.ConnectChocoboJourney(() => new(true, true, false, null), _ => null, () =>
        {
            commits++;
            return ChocoboText.Create("chocobo.literal", "Boko is home");
        });
        menus.Open("chocobo-journey");
        menus.ShowChocoboJourneyHome(new(["Boko"], [], false, "Inventory full"));
        Assert.False(menus.Entries.Single(entry => entry.Id == "home").Enabled);
        menus.Execute(new("chocobo-journey-home-commit"));
        Assert.Equal(0, commits);
        menus.Navigate(MenuInput.Cancel);
        Assert.Equal("chocobo-journey", menus.ScreenId);
        menus.ShowChocoboJourneyHome(new(["Boko"], [], true));
        Assert.Equal("cancel", menus.SelectedEntry!.Id);
        menus.Navigate(MenuInput.Down);
        menus.Navigate(MenuInput.Confirm);
        Assert.Equal(1, commits);
        Assert.Equal("chocobo-journey-home-result", menus.ScreenId);
        Assert.Equal("Boko is home", menus.Message);
        menus.Execute(new("chocobo-journey-home-commit"));
        Assert.Equal(1, commits);
    }

    [Fact]
    public void Rejected_companion_keeps_the_attach_entry_available()
    {
        MenuController menus = CreateMenus(() => "");
        menus.ConnectChocoboWorld(() => [], () => "companion", _ => new([], [], false), () => "", () => new([], false), () => "");
        menus.ConnectChocoboJourney(() => new(true, false, true, null), _ => throw new InvalidDataException("Invalid companion save."), () => ChocoboText.Create("chocobo.literal", ""));
        menus.Open("chocobo-journey");
        menus.Navigate(MenuInput.Confirm);
        Assert.Equal("chocobo-journey", menus.ScreenId);
        Assert.Equal("Invalid companion save.", menus.Message);
        Assert.True(Assert.Single(menus.Entries).Enabled);
    }

    [Fact]
    public void Companion_id_review_shows_both_ids_and_requires_explicit_confirmation()
    {
        MenuController menus = CreateMenus(() => "");
        menus.ConnectChocoboWorld(() => [], () => "companion", _ => new([], [], false), () => "", () => new([], false), () => "");
        int confirmed = 0;
        menus.ConnectChocoboJourney(() => new(true, false, true, null), _ => new(12, 34, () => confirmed++), () => ChocoboText.Create("chocobo.literal", ""));
        menus.Open("chocobo-journey");
        menus.Navigate(MenuInput.Confirm);
        Assert.Equal(MenuController.ChocoboAttachmentReviewScreen, menus.ScreenId);
        Assert.Contains("Source Boko 0034 / current Boko 0012", menus.CurrentScreen.Details(menus));
        Assert.Equal("cancel", menus.SelectedEntry?.Id);
        menus.Navigate(MenuInput.Confirm);
        Assert.Equal("chocobo-journey", menus.ScreenId);
        Assert.Equal(0, confirmed);

        menus.Push(MenuController.ChocoboAttachmentReviewScreen);
        menus.Execute(new("chocobo-journey-attach-confirm"));
        Assert.Equal(0, confirmed);
        menus.Back();
        menus.Navigate(MenuInput.Confirm);
        menus.SelectEntry(MenuController.ChocoboAttachmentReviewScreen, "attach");
        menus.Navigate(MenuInput.Confirm);
        Assert.Equal(1, confirmed);
        Assert.Equal("chocobo-journey", menus.ScreenId);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void Completed_picker_cannot_reopen_a_departed_screen_or_supersede_a_newer_request(bool attachment, bool leaveScreen)
    {
        MenuController menus = CreateMenus(() => "");
        TaskCompletionSource<string?> older = new();
        TaskCompletionSource<string?> newer = new();
        Queue<TaskCompletionSource<string?>> selections = new([older, newer]);
        List<string?> accepted = [];
        menus.ConnectChocoboWorldAsync(() => [], () => selections.Dequeue().Task, path =>
        {
            accepted.Add(path);
            return new([], [], false);
        }, () => "", () => new([], false), () => "");
        menus.ConnectChocoboJourney(() => new(true, false, true, null), path =>
        {
            accepted.Add(path);
            return null;
        }, () => ChocoboText.Create("chocobo.literal", ""));
        menus.Open("config-chocobo");
        string source = attachment ? "chocobo-journey" : "chocobo-sources";
        string action = attachment ? "chocobo-journey-attach" : "chocobo-import-browse";
        menus.Push(source);
        using GameDialogContext context = new();
        SynchronizationContext? previous = SynchronizationContext.Current;
        try
        {
            SynchronizationContext.SetSynchronizationContext(context);
            menus.Execute(new(action));
            if (leaveScreen)
            {
                menus.Back();
                menus.Push(source);
            }
            else
            {
                menus.Execute(new(action));
            }
            older.SetResult("older");
            context.Drain();
            Assert.Empty(accepted);
            Assert.Equal(source, menus.ScreenId);
            if (leaveScreen)
            {
                menus.Execute(new(action));
            }
            newer.SetResult("newer");
            context.Drain();
            Assert.Equal("newer", Assert.Single(accepted));
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previous);
        }
    }

    [Fact]
    public void Enum_choice_is_independent_of_hardcore_boolean_rules()
    {
        Assert.Contains("Chocobo World", NewGameSettings.Ids);
        Assert.False(NewGameSettings.IsLocked("Chocobo World", BattleDifficulty.Hardcore));
        Assert.Equal(ChocoboWorldMode.Memoria, (new GameplayPreferences { Difficulty = BattleDifficulty.Hardcore, ChocoboWorldMode = ChocoboWorldMode.Memoria }).NormalizeForDifficulty().ChocoboWorldMode);
    }

    [Fact]
    public void Native_export_refuses_mode_and_reward_history()
    {
        Assert.True(PlayerSaveStore.RequiresMemoriaFormat(new GameState { GameplayPreferences = new() { ChocoboWorldMode = ChocoboWorldMode.NativeImport } }));
        Assert.True(PlayerSaveStore.RequiresMemoriaFormat(new GameState { ChocoboRewards = new() { AcquiredUniqueRewardIds = ImmutableHashSet.Create("ribbon") } }));
    }

    [Fact]
    public void Declining_claim_and_back_are_no_ops_and_offer_remains_available()
    {
        int claims = 0;
        MenuController menus = CreateMenus(() =>
        {
            claims++;
            return "Added";
        });
        menus.Open("chocobo-journey");
        menus.ShowChocoboClaim();
        Assert.Equal("no", menus.SelectedEntry!.Id);
        menus.Navigate(MenuInput.Confirm);
        Assert.Equal("chocobo-journey", menus.ScreenId);
        Assert.Equal(0, claims);
        menus.ShowChocoboClaim();
        menus.Navigate(MenuInput.Cancel);
        Assert.Equal(0, claims);
        menus.ShowChocoboClaim();
        menus.Navigate(MenuInput.Down);
        menus.Navigate(MenuInput.Confirm);
        Assert.Equal(1, claims);
        Assert.Equal("chocobo-claim-result", menus.ScreenId);
        menus.Execute(new("chocobo-claim-commit"));
        Assert.Equal(1, claims);
    }

    [Fact]
    public void Completed_claim_has_close_instead_of_yes()
    {
        MenuController menus = CreateMenus(() => throw new InvalidOperationException(), obtained: true);
        menus.Open("chocobo-journey");
        menus.ShowChocoboClaim();
        Assert.Equal("close", Assert.Single(menus.Entries).Id);
        Assert.Contains("All exclusive items have already been obtained.", menus.CurrentScreen.Details(menus));
    }

    [Fact]
    public void Import_preview_cancel_and_empty_discovery_are_safe()
    {
        int commits = 0;
        MenuController menus = CreateMenus(() => "");
        menus.ConnectChocoboWorld(() => [], () => "source", _ => new(["Boko level 10 → 12"], [new("Potion", "Class D · 2 incoming")], true), () =>
        {
            commits++;
            return "Added 2 Potions";
        }, () => new([], false), () => "");
        menus.Open("config-chocobo");
        menus.Execute(new("chocobo-import-open"));
        Assert.Contains("No saves found. Use Browse to choose a file.", menus.CurrentScreen.Details(menus));
        menus.Execute(new("chocobo-import-browse"));
        Assert.Equal("cancel", menus.SelectedEntry!.Id);
        menus.Navigate(MenuInput.Cancel);
        Assert.Equal(0, commits);
        menus.Execute(new("chocobo-import-preview", "source"));
        menus.Navigate(MenuInput.Down);
        menus.Navigate(MenuInput.Confirm);
        Assert.Equal(1, commits);
        menus.Execute(new("chocobo-import-commit"));
        Assert.Equal(1, commits);
    }

    [Fact]
    public void Corrupt_source_shows_result_and_does_not_commit()
    {
        MenuController menus = CreateMenus(() => "");
        menus.ConnectChocoboWorld(() => [], () => "source", _ => throw new InvalidDataException("Both banks are invalid."), () => throw new InvalidOperationException(), () => new([], false), () => "");
        menus.Open("config-chocobo");
        menus.Execute(new("chocobo-import-preview", "source"));
        Assert.Equal("chocobo-result", menus.ScreenId);
        Assert.Equal("Both banks are invalid.", menus.Message);
    }

    [Fact]
    public void Foreign_association_requires_distinct_review_with_safe_default()
    {
        int reviews = 0;
        int commits = 0;
        MenuController menus = CreateMenus(() => "");
        menus.ConnectChocoboWorld(() => [], () => null, _ => new(["Current world: 1", "Source world: 2"], [], false, "World identities differ.", true), () =>
        {
            commits++;
            return "Added";
        }, () => new([], false), () => "", () =>
        {
            reviews++;
            return new(["Reviewed source world: 2"], [], true);
        });
        menus.Open("config-chocobo");
        menus.Execute(new("chocobo-import-preview", "foreign"));
        Assert.False(menus.Entries.Single(entry => entry.Id == "import").Enabled);
        menus.Execute(new("chocobo-association-open"));
        Assert.Equal("no", menus.SelectedEntry!.Id);
        menus.Navigate(MenuInput.Confirm);
        Assert.Equal(0, reviews);
        menus.Execute(new("chocobo-association-open"));
        menus.Navigate(MenuInput.Down);
        menus.Navigate(MenuInput.Confirm);
        Assert.Equal(1, reviews);
        Assert.Equal(0, commits);
        Assert.Equal("chocobo-import-preview", menus.ScreenId);
        Assert.True(menus.Entries.Single(entry => entry.Id == "import").Enabled);
    }

    [Fact]
    public void Item_preview_keeps_icons_and_keyboard_page_navigation()
    {
        MenuController menus = CreateMenus(() => "");
        ChocoboRewardRow[] rows = Enumerable.Range(0, 30).Select(index => new ChocoboRewardRow("Item " + index, "Ordinary · Class D · Added 1 · Already imported 0 · Overflow 0", new(UiImageKind.Icon, 223))).ToArray();
        menus.ConnectChocoboWorld(() => [], () => null, _ => new(["Boko"], rows, true), () => "Added", () => new([], false), () => "");
        menus.Open("config-chocobo");
        menus.Execute(new("chocobo-import-preview", "source"));
        UiView view = menus.BuildView();
        UiList items = Descendants(view.Root).OfType<UiList>().Single(list => list.Id == "chocobo-items");
        Assert.Equal(rows.Length, items.Images.Count);
        Assert.True(items.PageCount > 1);
        for (int index = 0; index < 3 && view.FocusedElement != items; index++)
        {
            menus.Navigate(MenuInput.Tab);
        }
        Assert.Same(items, view.FocusedElement);
        menus.Navigate(MenuInput.PageDown);
        Assert.True(items.CurrentPage > 0);
    }

    [Fact]
    public void Ordinary_config_and_closed_menu_cannot_open_the_reward_cheat()
    {
        MenuController menus = CreateMenus(() => throw new InvalidOperationException());
        Assert.False(menus.IsOpen);
        menus.ShowChocoboClaim();
        Assert.False(menus.IsOpen);
        menus.Open("config-chocobo");
        Assert.DoesNotContain(menus.Entries, entry => entry.Id == "chocobo-claim");
        menus.ShowChocoboClaim();
        menus.Execute(new("chocobo-claim-open"));
        Assert.Equal("config-chocobo", menus.ScreenId);
    }

    [Theory]
    [InlineData(MenuPresentation.Classic, true)]
    [InlineData(MenuPresentation.Vector, true)]
    [InlineData(MenuPresentation.Classic, false)]
    [InlineData(MenuPresentation.Vector, false)]
    public void Claim_uses_compact_item_rows_with_enlarged_text(MenuPresentation presentation, bool completed)
    {
        MenuController menus = CreateMenus(() => "");
        UiImageSource icon = new(UiImageKind.Icon, 223);
        ChocoboRewardRow[] rows = ChocoboRewardCatalog.Entries.Select((entry, index) => new ChocoboRewardRow(entry.DisplayName, entry.Description, icon, Obtained: completed || index == 0)).ToArray();
        menus.ConnectChocoboWorld(() => [], () => null, _ => new([], [], false), () => "", () => new(rows, !completed), () => "");
        menus.Open("chocobo-journey");
        menus.Presentation = presentation;
        menus.Data.Settings["Text scale"] = "150%";
        menus.ShowChocoboClaim();
        UiView view = menus.BuildView();
        UiList rewards = Descendants(view.Root).OfType<UiList>().Single(list => list.Id == "chocobo-claim-items");
        Assert.Equal(rows.Skip(completed ? 0 : 1).Select(row => row.Name), rewards.Items);
        Assert.Equal("commands", view.FocusedElement?.Id);

        BattleUiTests.TestCanvas layout = new();
        UiTheme theme = menus.CreateTheme();
        view.Draw(layout, theme);
        Assert.Equal(37 * menus.TextScale + theme.RowSpacing, rewards.RowHeight);
        Assert.Equal(25 * menus.TextScale, rewards.FontSize);
        UiRect[] icons = layout.Images.Where(image => image.Source == icon).Select(image => image.Bounds).ToArray();
        Assert.Equal(completed ? 4 : 3, icons.Length);
        Assert.All(icons, bounds =>
        {
            Assert.Equal(rewards.RowHeight - 4, bounds.Width);
            Assert.Equal(bounds.Width, bounds.Height);
        });
        Assert.Equal(rewards.RowHeight, icons[1].Y - icons[0].Y, precision: 3);
        Assert.DoesNotContain(layout.Texts, text => text.Contains("· Obtained"));
        Assert.Equal(completed ? 1 : 0, layout.Texts.Count(text => text.Contains("All exclusive items have already been obtained.")));
        using SkiaSharp.SKBitmap bitmap = new(1280, 896);
        using BattlePreviewCanvas canvas = new(bitmap, gameDirectory: "");
        view.Draw(canvas, theme);
        foreach (UiLabel label in Descendants(view.Root).OfType<UiLabel>())
        {
            UiSize measured = canvas.MeasureText(label.Text, label.FontSize, label.Bounds.Width, theme.FontFamily);
            Assert.True(measured.Height <= label.Bounds.Height, $"{label.Text}: {measured.Height} > {label.Bounds.Height}");
        }
    }

    private static IEnumerable<UiElement> Descendants(UiElement root)
    {
        yield return root;
        foreach (UiElement child in root.Children)
        {
            foreach (UiElement nested in Descendants(child))
            {
                yield return nested;
            }
        }
    }

    private static MenuController CreateMenus(Func<string> claim, bool obtained = false)
    {
        MenuData data = new();
        data.SupportedActions.Add("config");
        data.Settings["Chocobo World"] = "Memoria";
        MenuController menus = new(() => data);
        menus.ConnectChocoboWorld(() => [], () => null, _ => new([], [], false), () => "", () => new([new("Ribbon", "Teaches Ribbon", Obtained: obtained)], !obtained), claim);
        return menus;
    }
}
