using System.Text.Json;
using Memoria.FF8.Ui;
using Memoria.FF8.Assets;
using Memoria.FF8.GameUi;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class StatusProgressResourceTests
{
    public static IEnumerable<object[]> CaptureCases()
    {
        foreach (int scale in new[] { 100, 150 })
        {
            foreach (bool allLearned in new[] { false, true })
            {
                foreach (string screen in new[] { "status-blue-magic", "status-stats", "status-info" })
                {
                    foreach (MenuPresentation presentation in new[] { MenuPresentation.Classic, MenuPresentation.Vector })
                    {
                        yield return [scale, allLearned, screen, presentation];
                    }
                }
            }
        }
    }

    [Theory]
    [MemberData(nameof(CaptureCases))]
    public void NativeProgressRendersRecordedBlueMagicAndDistinctStatusPages(int textScale, bool allLearned, string screen, MenuPresentation presentation)
    {
        string game = TestResources.GameDirectory;
        Assert.SkipUnless(Directory.Exists(game), "Installed native menu resources are required.");
        using GameAssets assets = new(game);
        LiveMenuCatalog catalog = LiveMenuCatalog.ReadInstalled(assets);
        GameState state = new()
        {
            Scene = SceneKind.Field,
            FieldId = 74,
            CharacterVitals = assets.ReadNewGameCharacterVitals().WithMemberFlags(3, true).Rest(),
            LimitProgress = assets.ReadNewGameLimitProgress() with { BlueMagicFlags = allLearned ? ushort.MaxValue : (ushort)1 }
        };
        string before = JsonSerializer.Serialize(state);
        MenuData data = LiveMenuData.Build(state, new Dictionary<int, string> { [0] = "Captain", [3] = "Archivist", [2] = "Comet" }, catalog);
        data.Settings["Text scale"] = textScale + "%";
        MenuCharacter owner = data.Characters.Single(character => character.NativeId == 3);
        Assert.True(state.CharacterVitals!.IsRosterMember(3));
        Assert.NotNull(owner.CurrentHp);
        Assert.NotNull(owner.MaximumHp);
        Assert.InRange(owner.CurrentHp!.Value, 1, owner.MaximumHp!.Value);
        Assert.Equal(owner.CurrentHp.Value.ToString(System.Globalization.CultureInfo.InvariantCulture), owner.HpDisplay);
        Assert.Equal($"{owner.CurrentHp.Value} / {owner.MaximumHp.Value}", MenuController.Hp(owner));
        MenuController menu = new(() => data) { Presentation = presentation };
        menu.Open(screen);
        menu.Execute(new MenuAction("select-character", owner.Id));
        UiView view = menu.BuildView();
        view.Resize(1280, 896);
        using SkiaSharp.SKBitmap bitmap = new(1280, 896);
        using BattlePreviewCanvas canvas = new(bitmap, game);
        view.Draw(canvas, menu.CreateTheme());
        if (Environment.GetEnvironmentVariable("MEMORIA_FF8_STATUS_LIMIT_OUTPUT") is string output)
        {
            Directory.CreateDirectory(output);
            bitmap.Save(Path.Combine(output, $"{presentation.ToString().ToLowerInvariant()}-{screen}-{(allLearned ? "all-learned" : "partial")}-{textScale}.png"));
        }
        UiPanel title = Assert.Single(Descendants(view.Root).OfType<UiPanel>(), panel => panel.Id == "status-title");
        UiElement header = Assert.Single(Descendants(view.Root), element => element.Id == "status-header");
        UiElement hero = Assert.Single(Descendants(view.Root), element => element.Id == "status-hero");
        UiElement footer = Assert.Single(Descendants(view.Root), element => element.Id == "status-footer");
        Assert.Equal(header.Bounds.X, title.Bounds.X, 3);
        Assert.Equal(header.Bounds.Y, title.Bounds.Y, 3);
        Assert.Equal(footer.Bounds.Right, hero.Bounds.Right, 3);
        UiSize titleSize = canvas.MeasureText(title.Caption!, title.CaptionFontSize, float.PositiveInfinity);
        Assert.True(titleSize.Width <= title.Bounds.Width - 16 + 0.01f, title.Caption);
        Assert.True(titleSize.Height <= title.ContentCaptionHeight + 0.01f, title.Caption);
        if (screen == "status-blue-magic" && allLearned)
        {
            UiColumnPicker picker = Assert.Single(Descendants(view.Root).OfType<UiColumnPicker>());
            Assert.Equal(16, picker.Children.Count);
            Assert.All(picker.Children, row => Assert.True(row.Visible && !row.Bounds.IsEmpty && row.Bounds.Right <= picker.Bounds.Right + 0.01f));
            foreach (UiLabel name in Descendants(picker).OfType<UiLabel>().Where(label => owner.LimitMoves.Any(move => move.Name == label.Text)))
            {
                Assert.True(name.Measure(new UiSize(float.PositiveInfinity, float.PositiveInfinity)).Width <= name.Bounds.Width + 0.01f, name.Text);
            }
        }
        BattleUiTests.TestCanvas recorded = new();
        view.Draw(recorded, menu.CreateTheme());
        foreach (MenuLimitMove hidden in owner.LimitMoves.Where(move => move.Learned != true))
        {
            Assert.DoesNotContain(recorded.Texts, text => text.Contains(hidden.Name, StringComparison.Ordinal));
            bool descriptionIsKnown = owner.LimitMoves.Any(move => move.Learned == true && move.Description.Contains(hidden.Description, StringComparison.Ordinal));
            if (!string.IsNullOrEmpty(hidden.Description) && !descriptionIsKnown)
            {
                Assert.DoesNotContain(recorded.Texts, text => text.Contains(hidden.Description, StringComparison.Ordinal));
            }
        }
        if (screen == "status-blue-magic")
        {
            Assert.All(owner.LimitMoves.Where(move => move.Learned == true), move => Assert.Contains(move.Name, recorded.Texts));
            Assert.Equal(allLearned ? 16 : 1, menu.Entries.Count);
            MenuLimitMove selected = owner.LimitMoves.Single(move => move.Id == menu.SelectedEntry!.Id);
            Assert.Equal(selected.Description, menu.SelectedEntry!.Help);
            Assert.Contains(recorded.Texts, text => text.Contains(selected.Description, StringComparison.Ordinal));
        }
        if (allLearned && screen == "status-blue-magic" && textScale == 150)
        {
            MenuLimitMove longest = owner.LimitMoves.MaxBy(move => move.Description.Length)!;
            while (menu.SelectedEntry?.Id != longest.Id)
            {
                menu.Navigate(MenuInput.Down);
            }
            view = menu.BuildView();
            view.Resize(1280, 896);
            bitmap.Erase(SkiaSharp.SKColors.Black);
            view.Draw(canvas, menu.CreateTheme());
            if (Environment.GetEnvironmentVariable("MEMORIA_FF8_STATUS_LIMIT_OUTPUT") is string longOutput)
            {
                bitmap.Save(Path.Combine(longOutput, $"{presentation.ToString().ToLowerInvariant()}-status-blue-magic-long-description-{textScale}.png"));
            }
            UiLabel text = Assert.Single(Descendants(view.Root).OfType<UiLabel>(), label => label.Id == "status-help");
            Assert.Equal(string.Join(' ', longest.Description.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)), text.Text);
            UiElement context = Assert.Single(Descendants(view.Root), panel => panel.Id == "status-context");
            Assert.False(context.Focusable);
            IUiCanvas measurements = Assert.IsAssignableFrom<IUiCanvas>(typeof(UiLabel).GetProperty("MeasurementCanvas", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(text));
            StatusHelpFitTests.MeasuringCanvas measured = new(measurements);
            text.Draw(measured, menu.CreateTheme());
            var drawn = Assert.Single(measured.Texts, draw => draw.Text == text.Text);
            Assert.True(measured.MeasureText(drawn.Text, drawn.Size, drawn.Bounds.Width).Height <= drawn.Bounds.Height + 0.01f);
            Assert.InRange(MathF.Abs(text.Bounds.Height - text.Bounds.Intersect(context.Bounds).Height), 0, 0.01f);
            UiColumnPicker picker = Assert.Single(Descendants(view.Root).OfType<UiColumnPicker>());
            Assert.All(picker.Children, row => Assert.True(row.Visible && !row.Bounds.IsEmpty));
        }
        Assert.Equal(before, JsonSerializer.Serialize(state));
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
