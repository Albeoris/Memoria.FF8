using System.Reflection;
using System.Runtime.CompilerServices;
using Memoria.FF8.Assets;
using Memoria.FF8.GameUi;
using Memoria.FF8.Resources.Localization;
using Memoria.FF8.Runtime;
using Memoria.FF8.Ui;

namespace Memoria.FF8.App.Tests;

public sealed class NativeTutorialStatusHintsTests
{
    private const BindingFlags InstanceFields = BindingFlags.Instance | BindingFlags.NonPublic;

    [Theory]
    [InlineData("en")]
    [InlineData("fr")]
    [InlineData("de")]
    [InlineData("it")]
    [InlineData("es")]
    [InlineData("ja")]
    [InlineData("ru")]
    [Trait("Category", "GameplayRegression")]
    public void CurrentStatusHintsUseTheirExactLocalizedKeysAndRenderTheActiveLocale(string language)
    {
        MenuData data = new();
        data.Characters.Add(new MenuCharacter { Id = "character-4", NativeId = 4, Name = "Rinoa", InParty = true, Level = 10, CurrentHp = 600, MaximumHp = 600 });
        MenuController menu = new(() => data);
        menu.Open("status");
        List<string> keys = [];
        menu.ConnectLocalizationText((key, original) =>
        {
            keys.Add(key);
            return original;
        }, () => language);
        (int Lesson, int Text, string Key)[] hints =
        [
            (5, 0, "tutorial.status.current.pages"),
            (5, 1, "tutorial.status.current.categories"),
            (5, 2, "tutorial.status.current.attribute-table"),
            (5, 8, "tutorial.status.current.finisher-help-above"),
            (5, 9, "tutorial.status.current.browse-known"),
            (5, 11, "tutorial.status.current.weapon-unlocked-list"),
            (5, 12, "tutorial.status.current.gunblade-unlocks"),
            (5, 13, "tutorial.status.current.known-finishers"),
            (5, 14, "tutorial.status.current.compare-descriptions"),
            (6, 3, "tutorial.duel.current.move-help-above"),
            (6, 4, "tutorial.duel.current.learned-list"),
            (7, 5, "tutorial.angelo.current.progress-column"),
            (7, 8, "tutorial.angelo.current.training-marker")
        ];
        foreach ((int lesson, int text, string key) in hints)
        {
            NativeTutorialPlayer player = Player(lesson, menu);
            typeof(NativeTutorialPlayer).GetField("textId", InstanceFields)!.SetValue(player, text);
            keys.Clear();
            string rendered = Assert.IsType<string>(typeof(NativeTutorialPlayer).GetMethod("StatusLessonMessage", InstanceFields)!.Invoke(player, null));
            Assert.Contains(SystemTextCatalog.Key(key), keys);
            string english = SystemTextCatalog.Defaults[key];
            string translated = SystemTextCatalog.Translate(null, key, english, language);
            if (language != "en")
            {
                Assert.NotEqual(english, translated);
            }
            string expected = key == "tutorial.angelo.current.training-marker" ? SystemTextCatalog.Format(translated, english, "Rinoa") : translated;
            Assert.Equal(expected, rendered);
            menu.ShowTutorialMessage(rendered, 192, 104);
            UiView view = menu.BuildView();
            Assert.Equal(expected, Assert.Single(Descendants(view.Root).OfType<UiTextPopup>()).Text);
        }
    }

    [Theory]
    [InlineData(1, 1, "finisher-0")]
    [InlineData(1, 3, "finisher-0")]
    [InlineData(5, 1, "finisher-0")]
    [InlineData(5, 2, "finisher-2")]
    [InlineData(5, 3, "finisher-2")]
    [Trait("Category", "GameplayRegression")]
    public void RenzokukenBrowseStepsUseTheNearestKnownMoveWithoutExposingHiddenNames(int learned, int requested, string expected)
    {
        MenuData data = new();
        MenuCharacter owner = new() { Id = "character-0", NativeId = 0, Name = "Squall", InParty = true, LimitBreak = "Renzokuken", NativeLimitCommand = 5, LimitFamily = BattleLimitFamily.Renzokuken };
        for (int index = 0; index < 4; index++)
        {
            owner.LimitMoves.Add(new MenuLimitMove { Id = $"finisher-{index}", Name = $"Move {index}", Learned = (learned & (1 << index)) != 0 });
        }
        data.Characters.Add(owner);
        MenuController menu = new(() => data);
        menu.Open("status-renzokuken");
        NativeTutorialPlayer player = Player(5, menu);
        MethodInfo resolve = typeof(NativeTutorialPlayer).GetMethod("ResolveStatusLessonStep", InstanceFields)!;
        NativeTutorialMenuStep step = new("status-renzokuken", $"finisher-{requested}");
        NativeTutorialMenuStep resolved = Assert.IsType<NativeTutorialMenuStep>(resolve.Invoke(player, [step]));
        Assert.Equal(expected, resolved.EntryId);
        Assert.Equal(step with { EntryId = expected }, resolved);
        menu.SelectEntry(resolved.ScreenId, resolved.EntryId!);
        Assert.Equal(expected, menu.SelectedEntry?.Id);
        Assert.Equal(expected, menu.BuildView().FocusedElement?.Id);
        Assert.All(menu.Entries.Where(entry => entry.Id.StartsWith("finisher-", StringComparison.Ordinal)), entry => Assert.True(owner.LimitMoves.Single(move => move.Id == entry.Id).Learned));
        MenuEntry[] options = menu.Entries.Where(entry => !entry.Id.StartsWith("finisher-", StringComparison.Ordinal)).ToArray();
        Assert.Equal(new[] { "Auto", "Indicator" }, options.Select(entry => entry.Id));
        Assert.All(options, entry =>
        {
            Assert.Null(entry.Action);
            Assert.Null(entry.Destination);
        });
        NativeTutorialMenuStep execution = step with { Press = NativeTutorialPress.Confirm };
        Assert.Same(execution, resolve.Invoke(player, [execution]));
        Assert.Same(step, resolve.Invoke(Player(6, menu), [step]));
    }

    private static NativeTutorialPlayer Player(int lesson, MenuController menu)
    {
        NativeTutorialPlayer player = (NativeTutorialPlayer)RuntimeHelpers.GetUninitializedObject(typeof(NativeTutorialPlayer));
        NativeTutorialDefinition definition = new(new NativeTutorialDescriptor(lesson, 0, 28, 0, 0, 0, 0, 0, 0, 0), [], [], [], [], [], []);
        typeof(NativeTutorialPlayer).GetField("definition", InstanceFields)!.SetValue(player, definition);
        typeof(NativeTutorialPlayer).GetField("<Menu>k__BackingField", InstanceFields)!.SetValue(player, menu);
        return player;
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
