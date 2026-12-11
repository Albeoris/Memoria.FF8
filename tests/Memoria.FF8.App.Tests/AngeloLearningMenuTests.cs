using Memoria.FF8.GameUi;
using Memoria.FF8.Runtime;
using Memoria.FF8.Ui;

namespace Memoria.FF8.App.Tests;

[Trait("Category", "GameplayRegression")]
public sealed class AngeloLearningMenuTests
{
    private static NativeLimitProgress Progress(byte flags) => new(new string('A', 64), 0, 0, flags, 2, [0, 0, 0, 100, 0, 0, 0, 0]);

    [Theory]
    [InlineData(MenuPresentation.Classic)]
    [InlineData(MenuPresentation.Vector)]
    public void CompletionSelectsRinoaAndTheNewMoveAndKeepsHighlightWhenCursorMoves(MenuPresentation presentation)
    {
        MenuController menu = CreateMenu();
        menu.Presentation = presentation;
        menu.Open("status");
        menu.Execute(new MenuAction("select-character", "character-0"));

        Assert.True(menu.PresentAngeloLearning(Progress(1), Progress(5)));

        Assert.Equal("status-angelo", menu.ScreenId);
        Assert.Equal("character-4", menu.Character!.Id);
        Assert.Equal("limit-2", menu.SelectedEntry!.Id);
        AssertLearningColor(menu, highlighted: true);
        menu.Navigate(MenuInput.Down);
        Assert.Equal("limit-3", menu.SelectedEntry!.Id);
        AssertLearningColor(menu, highlighted: true);
        menu.Navigate(MenuInput.Cancel);
        Assert.False(menu.IsOpen);
        menu.Open("status-angelo");
        AssertLearningColor(menu, highlighted: false);
    }

    [Theory]
    [InlineData(MenuPresentation.Classic, false)]
    [InlineData(MenuPresentation.Vector, false)]
    [InlineData(MenuPresentation.Classic, true)]
    [InlineData(MenuPresentation.Vector, true)]
    public void AssignedCombineSelectsItsActualOwnerAndKeepsTheRenderedHighlight(MenuPresentation presentation, bool mixed)
    {
        MenuController menu = CreateMenu(configure: data =>
        {
            MenuCharacter rinoa = data.Characters.Single(character => character.NativeId == 4);
            MenuCharacter squall = data.Characters[0];
            AssignCombine(squall, rinoa.LimitMoves, mixed);
            data.Characters.Remove(rinoa);
            MenuCharacter zell = new() { Id = "character-1", NativeId = 1, Name = "Zell", InParty = true };
            AssignCombine(zell, rinoa.LimitMoves, mixed);
            data.Characters.Add(zell);
        });
        menu.Presentation = presentation;
        menu.Open("status");
        menu.Execute(new MenuAction("select-character", "character-0"));

        Assert.True(menu.PresentAngeloLearning(Progress(1), Progress(5)));

        Assert.Equal("character-0", menu.Character?.Id);
        Assert.Equal("limit-2", menu.SelectedEntry?.Id);
        AssertLearningColor(menu, highlighted: true);
        menu.Navigate(MenuInput.Down);
        AssertLearningColor(menu, highlighted: true);
        menu.Execute(new MenuAction("select-character", "character-1"));
        AssertLearningColor(menu, highlighted: false);
        menu.Close();
        menu.Open("status-angelo");
        menu.Execute(new MenuAction("select-character", "character-0"));
        AssertLearningColor(menu, highlighted: false);
    }

    [Fact]
    public void EligibleNativeRinoaIsPreferredOverAnAssignedCurrentOwner()
    {
        MenuController menu = CreateMenu(configure: data => AssignCombine(data.Characters[0], data.Characters[1].LimitMoves, mixed: false));
        menu.Open("status");
        menu.Execute(new MenuAction("select-character", "character-0"));

        Assert.True(menu.PresentAngeloLearning(Progress(1), Progress(5)));

        Assert.Equal("character-4", menu.Character?.Id);
    }

    [Theory]
    [InlineData("absent")]
    [InlineData("other-family")]
    [InlineData("unlearned")]
    [InlineData("missing-move")]
    public void NoVisibleLearnedCombineOwnerLeavesTheCurrentMenuUnchanged(string missing)
    {
        MenuController menu = CreateMenu(configure: data =>
        {
            MenuCharacter rinoa = data.Characters[1];
            if (missing == "absent")
            {
                data.Characters.Remove(rinoa);
            }
            else if (missing == "other-family")
            {
                rinoa.NativeLimitCommand = 15;
            }
            else if (missing == "missing-move")
            {
                rinoa.LimitMoves.RemoveAll(move => move.Id == "limit-2");
            }
            else
            {
                rinoa.LimitMoves.Single(move => move.Id == "limit-2").Learned = false;
            }
        });
        menu.Open("status");
        menu.Execute(new MenuAction("select-character", "character-0"));
        string? selected = menu.SelectedEntry?.Id;

        Assert.False(menu.PresentAngeloLearning(Progress(1), Progress(5)));

        Assert.True(menu.IsOpen);
        Assert.Equal("status", menu.ScreenId);
        Assert.Equal("character-0", menu.Character?.Id);
        Assert.Equal(selected, menu.SelectedEntry?.Id);
    }

    [Theory]
    [InlineData(SceneKind.Field)]
    [InlineData(SceneKind.WorldMap)]
    public void ClosingReviewPreservesTheUnderlyingSceneAndSavedProgress(SceneKind scene)
    {
        GameState state = new() { Scene = scene, WorldArrival = scene == SceneKind.WorldMap ? new WorldTransition(0, 0, 0) : null, LimitProgress = Progress(5) };
        GameSession session = new(state);
        MenuController menu = CreateMenu();

        Assert.True(menu.PresentAngeloLearning(Progress(1), session.LimitProgress));
        menu.Back();

        Assert.False(menu.IsOpen);
        Assert.Same(state, session.State);
        Assert.False(menu.PresentAngeloLearning(session.LimitProgress, session.LimitProgress));
    }

    [Fact]
    public void CounterProgressExistingLearningAndAbsentOwnersDoNotOpenReview()
    {
        MenuController menu = CreateMenu();
        Assert.False(menu.PresentAngeloLearning(null, Progress(5)));
        Assert.False(menu.PresentAngeloLearning(Progress(1), null));
        Assert.False(menu.PresentAngeloLearning(Progress(1), Progress(1) with { TrainingCounters = [0, 0, 0, 99, 0, 0, 0, 0] }));
        Assert.False(menu.PresentAngeloLearning(Progress(5), Progress(1)));
        Assert.False(menu.IsOpen);
    }

    [Fact]
    public void NextTrainingCanBeSelectedBeforeClosingReview()
    {
        List<MenuAction> actions = [];
        MenuController menu = CreateMenu(actions.Add);
        menu.PresentAngeloLearning(Progress(1), Progress(5));
        menu.Navigate(MenuInput.Down);
        menu.Navigate(MenuInput.Confirm);
        Assert.Equal(new MenuAction("angelo-learn", "limit-3", "character-4"), Assert.Single(actions));
        Assert.True(menu.IsOpen);
        menu.Back();
        Assert.False(menu.IsOpen);
    }

    private static void AssertLearningColor(MenuController menu, bool highlighted)
    {
        UiView view = menu.BuildView();
        view.Resize(960, 672);
        UiColumnPicker picker = Assert.Single(Descendants(view.Root).OfType<UiColumnPicker>(), picker => picker.Id == "angelo-abilities");
        BattleUiTests.TestCanvas canvas = new();
        UiTheme theme = menu.CreateTheme();
        view.Draw(canvas, theme);
        BattleUiTests.TestCanvas rows = new();
        picker.Draw(rows, theme);
        UiColor learned = RowColor("limit-2", "New");
        if (highlighted)
        {
            Assert.NotEqual(theme.Foreground, learned);
            Assert.NotEqual(theme.Muted, learned);
        }
        else
        {
            Assert.Equal(theme.Foreground, learned);
        }
        Assert.Equal(theme.Foreground, RowColor("limit-0", "Old"));
        Assert.Equal(theme.Foreground, RowColor("limit-3", "Next"));

        UiColor RowColor(string id, string name)
        {
            UiButton row = Assert.Single(picker.Children.OfType<UiButton>(), button => button.Id == id);
            UiLabel label = Assert.Single(row.Children.OfType<UiLabel>(), label => label.Text == name);
            Assert.True(row.Visible);
            return Assert.Single(rows.TextDraws, draw => draw.Text == name && draw.Bounds == label.Bounds).Color;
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

    private static void AssignCombine(MenuCharacter character, IEnumerable<MenuLimitMove> moves, bool mixed)
    {
        character.InParty = true;
        if (mixed)
        {
            character.NativeLimitCommand = 5;
            character.LimitSources.Add(new() { Id = character.Id, NativeLimitCommand = 5, LimitFamily = BattleLimitFamily.Renzokuken });
            MenuCharacter source = new() { Id = character.Id, NativeLimitCommand = 19, LimitFamily = BattleLimitFamily.Combine };
            source.LimitMoves.AddRange(moves);
            character.LimitSources.Add(source);
        }
        else
        {
            character.NativeLimitCommand = 19;
            character.LimitMoves.AddRange(moves);
        }
    }

    private static MenuController CreateMenu(Action<MenuAction>? action = null, Action<MenuData>? configure = null)
    {
        MenuData data = new();
        data.SupportedActions.Add("angelo-learn");
        data.Characters.Add(new MenuCharacter { Id = "character-0", NativeId = 0, Name = "Squall" });
        MenuCharacter rinoa = new() { Id = "character-4", NativeId = 4, Name = "Rinoa", NativeLimitCommand = 19 };
        rinoa.LimitMoves.AddRange([
            new() { Id = "limit-0", Name = "Old", Learned = true },
            new() { Id = "limit-2", Name = "New", Learned = true },
            new() { Id = "limit-3", Name = "Next", Learned = false, TrainingAvailable = true }
        ]);
        data.Characters.Add(rinoa);
        configure?.Invoke(data);
        return new MenuController(() => data, action);
    }
}
