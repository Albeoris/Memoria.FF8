using Memoria.FF8.Assets;
using Memoria.FF8.Assets.Localization;
using Memoria.FF8.GameUi;
using Memoria.FF8.Resources;
using Memoria.FF8.Resources.Localization;
using Memoria.FF8.Runtime;
using Memoria.FF8.Ui;

namespace Memoria.FF8.App.Tests;

public sealed class BattleTextTagTests
{
    [Theory]
    [InlineData("{Char Angelo1}", "Comet")]
    [InlineData("{Char Angelo2}", "Comet")]
    [InlineData("{Name Angelo}", "Comet")]
    [InlineData("{Char Rinoa}", "Current Rinoa")]
    [InlineData("{Name Shiva}", "Current Shiva")]
    [InlineData("{Color Red}{Char Angelo2}{Color White} Rush", "Comet Rush")]
    public void ActionListsAndTargetCaptionsResolveNativeTags(string encoded, string expected)
    {
        BattleActionDefinition action = BattleHudTestActions.WithNativeRecord(new(BattleAbility.Magic, 2, encoded, BattleActionEffect.Damage, 10, false));
        BattleSession battle = new(new BattleDefinition
        {
            Combatants =
            [
                new() { Id = "caster", Name = "Current Rinoa", ModelId = 4, IsPlayer = true, InitialAtb = BattleSession.AtbMaximum, Abilities = [BattleAbility.Magic], MagicStocks = [new(2, 10)] },
                new() { Id = "enemy", Name = "Enemy" }
            ],
            ActionDefinitions = [action],
            NativeActions = [action.NativeAction!]
        }, BattleAtbMode.TurnBased);
        BattleHudController hud = new(battle, (_, _) => { }, () => { }, () => { }, guardianForceName: id => id == 1 ? "Current Shiva" : "GF", battleNames: new Dictionary<int, string> { [2] = "Comet" }, readPresentationUi: BattleHudTestPresentation.Visible);
        hud.Choose(hud.Commands.ToList().IndexOf(BattleAbility.Magic));
        Assert.Equal(expected, Assert.Single(hud.ChoiceLabels));
        hud.Choose(0);
        Assert.Equal(expected, hud.TargetActionCaption);
        Assert.Equal(encoded, action.Name);
    }

    [Theory]
    [InlineData("Моё имя 😀")]
    [InlineData("{Char Squall}")]
    public void TargetRowsUseSavedNamesAndLeavePlayerNamesLiteral(string savedName)
    {
        BattleSession battle = TargetBattle("{Color Red}{Name Rinoa}{Color White}{End}");
        string? confirmedTarget = null;
        BattleHudController hud = new(battle, (_, target) => confirmedTarget = target, () => { }, () => { }, battleNames: new Dictionary<int, string> { [1] = savedName }, readPresentationUi: BattleHudTestPresentation.Visible);
        hud.Navigate(MenuInput.Confirm);

        string[] drawn = DrawLabels(hud);
        Assert.Contains(savedName, drawn);
        Assert.Contains("{Char Zell}", drawn);
        Assert.DoesNotContain(battle.Combatants[1].Name, drawn);

        hud.Navigate(MenuInput.Confirm);
        Assert.Equal("enemy", confirmedTarget);
        Assert.EndsWith($" → {savedName}", hud.Message);
        Assert.Equal("{Color Red}{Name Rinoa}{Color White}{End}", battle.Combatants[1].Name);
    }

    [Fact]
    public void TargetRowsResolveLocalizedTagsAndUseCurrentCharacterDefaults()
    {
        using InMemoryResourceSource source = new(new("test", GameDataEdition.Classic, [], "en"));
        ResourceService resources = new(source);
        BattleSession battle = TargetBattle("Original name");
        BattleHudController hud = new(battle, (_, _) => { }, () => { }, () => { }, readPresentationUi: BattleHudTestPresentation.Visible);
        hud.ConfigureLocalization(new LocalizationBattlePresentation(resources));
        hud.Navigate(MenuInput.Confirm);
        Assert.Contains("Original name", DrawLabels(hud));

        Dictionary<string, LocalizationValue> values = new()
        {
            [LocalizationSourceExporter.IndexedKey("en", "c0m113_names", 0)] = new("{Char Rinoa}{End}", "test", "test"),
            [LocalizationSourceExporter.IndexedKey("en", "kernel_characters_name", 4)] = new("Риноа{End}", "test", "test")
        };
        resources.Prepare(null, localization: new(values)).Commit();
        Assert.Contains("Риноа", DrawLabels(hud));

        values[LocalizationSourceExporter.IndexedKey("en", "kernel_characters_name", 4)] = new("Риноа Хартилли{End}", "test", "test");
        resources.Prepare(null, localization: new(values)).Commit();
        Assert.Contains("Риноа Хартилли", DrawLabels(hud));
        Assert.Equal("Original name", battle.Combatants[1].Name);
    }

    [Fact]
    public void AdelFormationDrawsTheAttachedOriginalName()
    {
        string directory = TestResources.GameDirectory;
        using BattleAssets assets = new(directory);
        var rinoa = Assert.Single(assets.LoadEncounter(796).Enemies, enemy => enemy.ModelId == 113);
        string encoded = assets.ReadEnemyName(rinoa.ModelId);
        BattleSession battle = TargetBattle(encoded);
        BattleHudController hud = new(battle, (_, _) => { }, () => { }, () => { }, battleNames: new Dictionary<int, string> { [1] = "Риноа" }, readPresentationUi: BattleHudTestPresentation.Visible);
        hud.Navigate(MenuInput.Confirm);

        Assert.Contains("{Char Rinoa}", encoded);
        Assert.Contains("Риноа", DrawLabels(hud));
    }

    private static BattleSession TargetBattle(string enemyName)
    {
        return new(new BattleDefinition
        {
            Combatants =
            [
                new() { Id = "player", Name = "{Char Zell}", IsPlayer = true, InitialAtb = BattleSession.AtbMaximum, Abilities = [BattleAbility.Attack] },
                new() { Id = "enemy", Name = enemyName, ModelId = 113 }
            ]
        }, BattleAtbMode.TurnBased);
    }

    private static string[] DrawLabels(BattleHudController hud)
    {
        Assert.True(hud.SelectingTarget);
        BattleUiTests.TestCanvas canvas = new();
        hud.BuildView().Draw(canvas, new UiTheme());
        return canvas.TextDraws.Select(draw => draw.Text).ToArray();
    }
}

