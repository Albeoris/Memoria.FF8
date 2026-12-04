using System.Text.Json;
using Memoria.FF8.Assets;
using Memoria.FF8.Events;
using Memoria.FF8.GameUi;
using Memoria.FF8.Ui;
using SkiaSharp;

namespace Memoria.FF8.App.Tests;

public sealed class NativeTutorialJunctionPlaybackTests
{
    [Fact]
    public void ClassicInstalledLessonsRenderTheirActualJunctionPartyAndOriginalVoice()
    {
        string gameDirectory = TestResources.GameDirectory;
        using GameAssets assets = new(gameDirectory);
        NativeTutorialCatalog catalog = assets.ReadNativeTutorialCatalog();
        LiveMenuCatalog menus = LiveMenuCatalog.ReadInstalled(assets);
        LocalizationBattlePresentation localization = new(assets.Resources);
        MenuArtworkProvider artwork = new(gameDirectory, assets.Resources);
        UiPreferences preferences = new() { MenuPresentation = MenuPresentation.Classic, CustomJunctionLayout = JunctionMenuLayout.Classic };
        string? renderDirectory = Environment.GetEnvironmentVariable("MEMORIA_FF8_CLASSIC_JUNCTION_RENDER_DIR");

        NativeTutorialPlayer junction = Lesson(0);
        UiView initial = Stage(0, junction, 0, "junction", "start");
        UiImage portrait = Assert.IsType<UiImage>(Find(initial, "classic-junction-portrait"));
        Assert.Equal(junction.Menu.Character?.NativeId, portrait.Source?.Id);
        var image = artwork.Read(portrait.Source!.Value);
        Assert.NotNull(image);
        Assert.Contains(image.Pixels, pixel => pixel.A > 0);
        Assert.Empty(junction.Menu.Character!.GuardianForceIds);

        UiView pool = Stage(0, junction, 13, "junction-gf", "gf-pool");
        string guardianName = menus.GuardianForceName(0)!;
        Assert.Contains(Descendants(Find(pool, "classic-junction-gf-available")).OfType<UiLabel>(), label => label.Text == guardianName);
        Assert.Equal("gf-0", junction.Menu.SelectedEntry?.Id);

        UiView inspection = Stage(0, junction, 14, "gf-abilities", "gf-inspect");
        var abilityNames = Descendants(Find(inspection, "gf-abilities-panel")).OfType<UiLabel>().Select(label => label.Text).ToHashSet(StringComparer.Ordinal);
        MenuAbilityChoice[] learned = junction.Menu.GuardianForce!.LearningChoices.Where(ability => ability.Learned).ToArray();
        Assert.NotEmpty(learned);
        Assert.All(learned, ability => Assert.Contains(ability.Name, abilityNames));

        NativeTutorialPlayer elemental = Lesson(2);
        UiView stock = Stage(2, elemental, 11, "junction-stock", "elemental-stock");
        int row = catalog.Get(2).Descriptor.CharacterId;
        int incompatibleSpell = elemental.Party.Records[row].MagicInventory[3].SpellId;
        Assert.Equal($"magic-{row}-{incompatibleSpell}", elemental.Menu.SelectedEntry?.Id);
        Assert.False(elemental.Menu.SelectedEntry!.Enabled);
        Assert.Contains(Descendants(Find(stock, "classic-junction-stock")).OfType<UiLabel>(), label => label.Text == menus.MagicName(incompatibleSpell));

        UiView defense = Stage(2, elemental, 21, "junction-element", "elemental-defense");
        MenuJunctionPercentage fire = elemental.Menu.Character!.JunctionEffects!.Elements[0];
        Assert.Equal(150, fire.Defense);
        Assert.Equal("150%", Assert.IsType<UiLabel>(Find(defense, "junction-Elem-defense-0")).Text);

        NativeTutorialPlayer Lesson(int id, JsonElement? snapshot = null)
        {
            NativeTutorialPlayer player = new(catalog, menus, id, snapshot, readPreferences: () => preferences);
            player.Menu.ConfigureNativeTutorialLocalization(localization.Table, localization.BoundTable);
            player.RefreshPresentation();
            return player;
        }

        UiView Stage(int id, NativeTutorialPlayer player, int message, string screen, string name)
        {
            AdvanceUntil(player, () => player.WaitingForInput && JsonSerializer.SerializeToElement(player.Status).GetProperty("TextId").GetInt32() == message);
            NativeTutorialPlayer restored = Lesson(id, player.Capture());
            Assert.Equal(screen, restored.Menu.ScreenId);
            Assert.Equal(player.Menu.SelectedEntry?.Id, restored.Menu.SelectedEntry?.Id);
            restored.Menu.PrepareViewport(1280, 720);
            UiView view = restored.Menu.BuildView();
            view.Resize(1280, 720);
            var popup = Assert.IsAssignableFrom<UiTextPopup>(Find(view, "native-tutorial-message"));
            NativeTutorialDefinition definition = catalog.Get(id);
            string source = definition.Texts[message].Value;
            string selected = localization.Table($"mngrp_slot{definition.Descriptor.TextResource:000}_table", message, source);
            Assert.Equal(restored.Menu.FormatNativeTutorialText(selected), popup.Text);
            Assert.Equal(Find(view, "classic-junction").Bounds, popup.Bounds);
            if (!string.IsNullOrEmpty(renderDirectory))
            {
                Directory.CreateDirectory(renderDirectory);
                using SKBitmap bitmap = new(1280, 720);
                using BattlePreviewCanvas canvas = new(bitmap, gameDirectory, assets.Resources, artwork);
                canvas.BeginFrame(TimeSpan.Zero);
                view.Draw(canvas, restored.Menu.CreateTheme());
                bitmap.SavePng(Path.Combine(renderDirectory, $"classic-tutorial-{id}-{name}-1280x720.png"));
            }
            return view;
        }

        static UiElement Find(UiView view, string id) => Assert.Single(Descendants(view.Root), element => element.Id == id);
        static IEnumerable<UiElement> Descendants(UiElement element)
        {
            yield return element;
            foreach (UiElement descendant in element.Children.SelectMany(Descendants))
            {
                yield return descendant;
            }
        }
    }

    [Theory]
    [InlineData(0, 321)]
    [InlineData(1, 209)]
    [InlineData(2, 111)]
    [InlineData(3, 108)]
    public void ChangingLayoutRestoresAPathWithoutReapplyingItsJunctionEdits(int id, int inputPc)
    {
        using GameAssets assets = OpenInstalledAssets();
        NativeTutorialCatalog catalog = assets.ReadNativeTutorialCatalog();
        LiveMenuCatalog menus = LiveMenuCatalog.ReadInstalled(assets);
        UiPreferences classic = new() { MenuPresentation = MenuPresentation.Classic, CustomJunctionLayout = JunctionMenuLayout.Classic };
        UiPreferences dashboard = classic with { CustomJunctionLayout = JunctionMenuLayout.Dashboard };
        foreach (UiPreferences preferred in new[] { classic, dashboard })
        {
            UiPreferences other = preferred == classic ? dashboard : classic;
            NativeTutorialPlayer player = new(catalog, menus, id, readPreferences: () => preferred);
            AssertLayoutSwitch(player, other);

            AdvanceUntil(player, () => player.WaitingForInput);
            AssertLayoutSwitch(player, other);

            AdvanceUntil(player, () =>
            {
                JsonElement status = JsonSerializer.SerializeToElement(player.Status);
                return status.GetProperty("ProgramCounter").GetInt32() == inputPc && status.GetProperty("ActionDelay").GetInt32() > 0;
            });
            AssertLayoutSwitch(player, other);

            void AssertLayoutSwitch(NativeTutorialPlayer source, UiPreferences next)
            {
                NativeTutorialSnapshot before = source.Capture().Deserialize<NativeTutorialSnapshot>()!;
                NativeTutorialSnapshot compatible = before;
                if (before.ActionDelay > 0)
                {
                    compatible = before with { Version = source.Menu.IsJunctionDashboard ? 2 : 1 };
                }
                NativeTutorialPlayer restored = new(catalog, menus, id, JsonSerializer.SerializeToElement(compatible), readPreferences: () => next);
                NativeTutorialSnapshot after = restored.Capture().Deserialize<NativeTutorialSnapshot>()!;
                Assert.Equal(next == dashboard, restored.Menu.IsJunctionDashboard);
                Assert.Equal(before.ProgramCounter, after.ProgramCounter);
                Assert.Equal(before.Frame, after.Frame);
                Assert.Equal(before.Delay, after.Delay);
                Assert.Equal(before.ActionDelay, after.ActionDelay);
                Assert.Equal(before.TextId, after.TextId);
                Assert.Equal(source.WaitingForInput, restored.WaitingForInput);
                Assert.True(JsonElement.DeepEquals(JsonSerializer.SerializeToElement(before.Party), JsonSerializer.SerializeToElement(after.Party)));

                if (before.ActionDelay > 0)
                {
                    // Finish the prepared input on its original schedule in the new layout.
                    Assert.True(restored.Apply(new PlayerAction(PlayerActionKind.Wait, Frames: before.ActionDelay)));
                    Assert.Equal(before.ProgramCounter + 1, restored.Capture().Deserialize<NativeTutorialSnapshot>()!.ProgramCounter);
                }
            }
        }
    }

    [Theory]
    [InlineData(2, 3, 100, 111, "Elem-Atk")]
    [InlineData(3, 0, 97, 108, "ST-Atk")]
    public void DemonstrationUsesRegularMagicChoicesAndCancelKeepsTheAssignment(int id, int inventoryIndex, int reopenPc, int cancelPc, string slot)
    {
        using GameAssets assets = OpenInstalledAssets();
        NativeTutorialCatalog catalog = assets.ReadNativeTutorialCatalog();
        LiveMenuCatalog menus = LiveMenuCatalog.ReadInstalled(assets);
        NativeTutorialPlayer player = new(catalog, menus, id);
        int row = catalog.Get(id).Descriptor.CharacterId;
        int spell = player.Party.Records[row].MagicInventory[inventoryIndex].SpellId;
        string candidate = $"candidate-magic-{row}-{spell}";
        bool reopened = false;
        bool canceled = false;
        player.OperationExecuted += (pc, _) =>
        {
            reopened |= pc == reopenPc;
            canceled |= pc == cancelPc;
        };
        AdvanceUntil(player, () => reopened && player.WaitingForInput);

        MenuController ordinary = new(() => player.Menu.Data);
        ordinary.Open("junction");
        ordinary.Execute(new MenuAction("select-character", $"character-{row}"));
        ordinary.SelectEntry("junction-dashboard", "slot-" + slot);
        ordinary.Navigate(MenuInput.Confirm);

        UiButton focused = Assert.IsType<UiButton>(player.Menu.BuildView().FocusedElement);
        Assert.True(focused.IsFocused);
        Assert.False(focused.Bounds.IsEmpty);
        Assert.Equal(ordinary.BuildView().FocusedElement?.Id, focused.Id);
        Assert.Equal(ordinary.BuildView().FocusedElement?.Bounds, focused.Bounds);
        Assert.Equal(ordinary.Entries.Select(entry => entry.Id), player.Menu.Entries.Select(entry => entry.Id));
        Assert.Equal(ordinary.Entries.Where(entry => entry.Id.StartsWith("candidate-", StringComparison.Ordinal)), player.Menu.Entries.Where(entry => entry.Id.StartsWith("candidate-", StringComparison.Ordinal)));
        Assert.DoesNotContain(player.Menu.Entries, entry => entry.Id == candidate);

        NativeTutorialSnapshot saved = player.Capture().Deserialize<NativeTutorialSnapshot>()!;
        JunctionDashboardNavigationState oldPicker = saved.Navigation.JunctionDashboard! with { Candidate = candidate[10..], Focus = candidate };
        NativeTutorialSnapshot earlier = saved with { Navigation = saved.Navigation with { JunctionDashboard = oldPicker } };
        NativeTutorialPlayer restored = new(catalog, menus, id, JsonSerializer.SerializeToElement(earlier));
        Assert.Equal(focused.Id, restored.Menu.BuildView().FocusedElement?.Id);
        Assert.Equal(saved.ProgramCounter, restored.Capture().Deserialize<NativeTutorialSnapshot>()!.ProgramCounter);
        Assert.Equal(player.Party.Records[row].Junction.MagicJunctions, restored.Party.Records[row].Junction.MagicJunctions);

        NativeTutorialSnapshot legacy = saved with { Version = 1, Navigation = saved.Navigation with { ScreenId = "junction-stock", MagicId = candidate[10..], JunctionSlot = slot, JunctionDashboard = null } };
        NativeTutorialPlayer restoredLegacy = new(catalog, menus, id, JsonSerializer.SerializeToElement(legacy));
        Assert.Equal(focused.Id, restoredLegacy.Menu.BuildView().FocusedElement?.Id);
        Assert.Equal(saved.ProgramCounter, restoredLegacy.Capture().Deserialize<NativeTutorialSnapshot>()!.ProgramCounter);
        Assert.Equal(player.Party.Records[row].Junction.MagicJunctions, restoredLegacy.Party.Records[row].Junction.MagicJunctions);

        byte[] assigned = player.Party.Records[row].Junction.MagicJunctions.ToArray();
        AdvanceUntil(player, () => canceled);

        Assert.Equal("", player.Menu.CaptureJunctionDashboard().Editor);
        Assert.Equal("slot-" + slot, player.Menu.BuildView().FocusedElement?.Id);
        Assert.Equal(assigned, player.Party.Records[row].Junction.MagicJunctions);
    }

    [Fact]
    public void StatOptimizationDisplaysApplyReviewBeforeCommitting()
    {
        using GameAssets assets = OpenInstalledAssets();
        NativeTutorialCatalog catalog = assets.ReadNativeTutorialCatalog();
        NativeTutorialPlayer player = new(catalog, LiveMenuCatalog.ReadInstalled(assets), 1);
        int row = catalog.Get(1).Descriptor.CharacterId;
        AdvanceUntil(player, () => player.Menu.BuildView().FocusedElement?.Id == "junction-apply");

        Assert.True(player.Menu.CaptureJunctionDashboard().Review);
        byte[] assigned = player.Party.Records[row].Junction.MagicJunctions.ToArray();
        player.Apply(new PlayerAction(PlayerActionKind.Wait));
        Assert.Equal("junction-apply", player.Menu.BuildView().FocusedElement?.Id);
        Assert.Equal(assigned, player.Party.Records[row].Junction.MagicJunctions);

        AdvanceUntil(player, () => !player.Menu.CaptureJunctionDashboard().Review);
        Assert.False(assigned.SequenceEqual(player.Party.Records[row].Junction.MagicJunctions));
    }

    private static GameAssets OpenInstalledAssets()
    {
        string directory = TestResources.GameDirectory;
        Assert.SkipUnless(Directory.Exists(directory), "Installed original tutorial resources are required.");
        return new GameAssets(directory);
    }

    private static void AdvanceUntil(NativeTutorialPlayer player, Func<bool> condition)
    {
        for (int tick = 0; tick < 30000 && !player.IsComplete; tick++)
        {
            if (condition())
            {
                return;
            }
            player.Apply(new PlayerAction(player.WaitingForInput ? PlayerActionKind.Confirm : PlayerActionKind.Wait));
        }
        Assert.Fail($"The Junction lesson did not reach the expected presentation boundary: {player.Status}.");
    }
}
