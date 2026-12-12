using Memoria.FF8.GameUi;
using Memoria.FF8.Events;
using Memoria.FF8.Runtime;
using Memoria.FF8.Ui;

namespace Memoria.FF8.App.Tests;

public sealed class ClassicJunctionNavigationTests
{
    [Fact]
    public void MainMenuRoutesTheChosenCharacterToTheConfiguredJunctionLayout()
    {
        Fixture fixture = new();
        MenuController menu = fixture.Menu;
        menu.Open();
        menu.SelectEntry("main", "junction");
        menu.Navigate(MenuInput.Confirm);
        Assert.True(menu.IsSelectingCharacter);
        menu.ChooseCharacter("character-1");

        Assert.Equal("junction", menu.ScreenId);
        Assert.Equal("character-1", menu.Character?.Id);
        Assert.Equal(new[] { "junction-options", "junction-off", "junction-auto", "junction-command" }, menu.Entries.Select(entry => entry.Id));
        Assert.All(menu.Entries.Skip(1), entry => Assert.False(entry.Enabled));
        menu.Navigate(MenuInput.PageLeft);
        Assert.Equal("character-0", menu.Character?.Id);
        Assert.All(menu.Entries, entry => Assert.True(entry.Enabled));

        menu.Presentation = MenuPresentation.Vector;
        Assert.Equal("junction-dashboard", menu.ScreenId);
        menu.Presentation = MenuPresentation.Classic;
        Assert.Equal("junction", menu.ScreenId);
        menu.Navigate(MenuInput.Cancel);
        Assert.Equal("main", menu.ScreenId);
        Assert.Equal("junction", menu.SelectedEntry?.Id);
    }

    [Fact]
    public void MagicPreservesColumnRowAndPageWhenBrowsingAndAssigningStock()
    {
        Fixture fixture = new();
        MenuController menu = fixture.Menu;
        menu.Open("junction");
        menu.Navigate(MenuInput.Confirm);
        Assert.Equal(new[] { "junction-gf", "junction-magic" }, menu.Entries.Select(entry => entry.Id));
        menu.AdvanceClassicJunctionTransition(TimeSpan.FromSeconds(8d / 60));
        Assert.Equal(1f, menu.ClassicJunctionTransitionProgress);
        menu.Navigate(MenuInput.Right);
        menu.Navigate(MenuInput.Confirm);

        menu.Navigate(MenuInput.Right);
        Assert.Equal("Spd", menu.SelectedEntry?.Id);
        menu.Navigate(MenuInput.Right);
        menu.Navigate(MenuInput.Up);
        Assert.Equal("Luck", menu.SelectedEntry?.Id);
        menu.Navigate(MenuInput.Down);
        menu.Navigate(MenuInput.Left);
        Assert.Equal("Str", menu.SelectedEntry?.Id);
        menu.Navigate(MenuInput.Left);
        Assert.Equal("Elem-Def 1", menu.SelectedEntry?.Id);
        Assert.Equal("junction-magic", menu.ClassicJunctionPreviousMagicPage);
        Assert.Equal(-1, menu.ClassicJunctionMagicPageDirection);
        menu.AdvanceClassicJunctionTransition(TimeSpan.FromSeconds(8d / 60));
        Assert.Equal(0.5f, menu.ClassicJunctionTransitionProgress);

        menu.Navigate(MenuInput.Left);
        menu.Navigate(MenuInput.Left);
        Assert.Equal("junction-status", menu.ScreenId);
        Assert.Equal("ST-Def 1", menu.SelectedEntry?.Id);
        menu.Navigate(MenuInput.Confirm);
        Assert.Equal("junction-stock", menu.ScreenId);
        Assert.Equal("junction-status", menu.ClassicJunctionMagicPage);
        menu.Navigate(MenuInput.Up);
        Assert.Equal("magic-0-4", menu.SelectedEntry?.Id);
        menu.Navigate(MenuInput.Down);
        menu.Navigate(MenuInput.Down);
        menu.Navigate(MenuInput.Right);
        Assert.Equal("magic-0-6", menu.SelectedEntry?.Id);
        menu.Navigate(MenuInput.Cancel);
        Assert.Equal("ST-Def 1", menu.SelectedEntry?.Id);
        Assert.Empty(fixture.Actions);

        menu.Navigate(MenuInput.Confirm);
        Assert.Equal("magic-0-6", menu.SelectedEntry?.Id);
        menu.Navigate(MenuInput.Confirm);
        Assert.Equal("junction-status", menu.ScreenId);
        Assert.Equal("ST-Def 1", menu.SelectedEntry?.Id);
        Assert.Equal(new MenuAction("junction-magic", "magic-0-6", "character-0", "ST-Def 1"), Assert.Single(fixture.Actions));
        menu.Navigate(MenuInput.Cancel);
        Assert.Equal("junction-magic", menu.SelectedEntry?.Id);
        menu.Navigate(MenuInput.Cancel);
        Assert.Equal("junction-options", menu.SelectedEntry?.Id);
    }

    [Fact]
    [Trait("Category", "GameplayRegression")]
    public void GuardianForceInspectionAndTransferReturnToTheSameGuardianForce()
    {
        Fixture fixture = new();
        MenuController menu = fixture.Menu;
        fixture.Other.GuardianForceIds.Add("gf-4");
        menu.Open("junction-gf");
        menu.Navigate(MenuInput.Up);
        Assert.Equal("gf-3", menu.SelectedEntry?.Id);
        menu.Navigate(MenuInput.Right);
        Assert.Equal("gf-4", menu.SelectedEntry?.Id);
        menu.Navigate(MenuInput.Alternate);
        Assert.Equal("gf-abilities", menu.ScreenId);
        Assert.True(menu.IsClassicJunctionGuardianInspection);
        Assert.Equal("gf-4", menu.GuardianForce?.Id);
        menu.Navigate(MenuInput.Confirm);
        Assert.Empty(fixture.Actions);
        Assert.Equal("gf-4", menu.SelectedEntry?.Id);
        menu.Navigate(MenuInput.Alternate);
        menu.Navigate(MenuInput.Cancel);
        Assert.Equal("gf-4", menu.SelectedEntry?.Id);

        menu.Navigate(MenuInput.Confirm);
        Assert.Equal("junction-gf-confirm", menu.ScreenId);
        Assert.Equal("no", menu.SelectedEntry?.Id);
        menu.Navigate(MenuInput.Cancel);
        Assert.Equal("gf-4", menu.SelectedEntry?.Id);
        Assert.Empty(fixture.Actions);
        menu.Navigate(MenuInput.Confirm);
        menu.Navigate(MenuInput.Down);
        List<MenuSound> sounds = [];
        menu.SoundRequested += sounds.Add;
        menu.Navigate(MenuInput.Confirm);
        Assert.Equal("gf-4", menu.SelectedEntry?.Id);
        Assert.Equal(MenuSound.Junction, Assert.Single(sounds));
        Assert.Equal(new MenuAction("junction-gf-reassign", "gf-4", "character-0", "character-1"), Assert.Single(fixture.Actions));
    }

    [Theory]
    [InlineData(true, true, "junction-magic")]
    [InlineData(false, true, "junction-command")]
    [InlineData(false, false, "junction")]
    public void LeavingChangedGuardianForceSelectionOpensTheNextAvailableStage(bool hasStock, bool unlocksCommand, string destination)
    {
        MenuData data = new();
        MenuCharacter character = new() { Id = "character-0", Name = "Squall", InParty = true };
        data.Characters.Add(character);
        data.GuardianForces.Add(new MenuGuardianForce { Id = "gf-0", Name = "Quezacotl" });
        data.SupportedActions.UnionWith(["junction-gf", "junction-magic", "junction-command", "junction-ability"]);
        if (hasStock)
        {
            data.Magic.Add(new MenuMagic { Id = "magic-0-1", CharacterId = character.Id, Name = "Fire", Quantity = 10, SpellId = 1 });
        }
        MenuController menu = new(() => data, action =>
        {
            character.GuardianForceIds.Add(action.SubjectId);
            character.AvailableJunctionSlots.Add("HP");
            if (unlocksCommand)
            {
                character.AvailableCommands.Add(new MenuAbilityChoice("21", "GF", true));
            }
        }) { Presentation = MenuPresentation.Classic };
        menu.ConnectPreferences(() => new UiPreferences { CustomJunctionLayout = JunctionMenuLayout.Classic });
        menu.Open("junction");
        menu.Navigate(MenuInput.Confirm);
        Assert.False(menu.Entries[1].Enabled);
        menu.Navigate(MenuInput.Confirm);
        menu.Navigate(MenuInput.Confirm);
        menu.Navigate(MenuInput.Cancel);
        menu.Navigate(MenuInput.Cancel);
        Assert.Equal(destination, menu.ScreenId);
        if (hasStock)
        {
            menu.Navigate(MenuInput.Cancel);
            Assert.Equal("junction-options", menu.ScreenId);
            menu.Navigate(MenuInput.Cancel);
            Assert.Equal("junction", menu.ScreenId);
        }
    }

    [Fact]
    public void AbilityChoicesAndRemovalConfirmationsPreserveTheirOrigin()
    {
        Fixture fixture = new();
        MenuController menu = fixture.Menu;
        menu.Open("junction");
        menu.Navigate(MenuInput.Left);
        Assert.Equal("junction-command", menu.SelectedEntry?.Id);
        menu.Navigate(MenuInput.Confirm);
        Assert.Equal("1", menu.SelectedEntry?.Id);
        menu.Navigate(MenuInput.Down);
        menu.Navigate(MenuInput.Down);
        menu.Navigate(MenuInput.Down);
        Assert.Equal("junction-ability", menu.ScreenId);
        Assert.Equal("0", menu.SelectedEntry?.Id);
        menu.Navigate(MenuInput.Up);
        Assert.Equal("junction-command", menu.ScreenId);
        Assert.Equal("3", menu.SelectedEntry?.Id);
        menu.Navigate(MenuInput.Confirm);
        Assert.Equal("21", menu.SelectedEntry?.Id);
        menu.Navigate(MenuInput.Confirm);
        Assert.Equal("3", menu.SelectedEntry?.Id);
        Assert.Equal(new MenuAction("junction-command", "21", "character-0", "2"), Assert.Single(fixture.Actions));
        menu.Navigate(MenuInput.Cancel);
        Assert.Equal("junction-command", menu.SelectedEntry?.Id);

        menu.Navigate(MenuInput.Left);
        menu.Navigate(MenuInput.Confirm);
        menu.Navigate(MenuInput.Left);
        menu.Navigate(MenuInput.Confirm);
        Assert.Equal("junction", menu.ScreenId);
        Assert.Equal("junction-auto", menu.SelectedEntry?.Id);
        Assert.Equal(new MenuAction("junction-auto", TargetId: "character-0", Value: "Defense"), fixture.Actions[1]);

        menu.Navigate(MenuInput.Left);
        menu.Navigate(MenuInput.Confirm);
        menu.Navigate(MenuInput.Right);
        menu.Navigate(MenuInput.Confirm);
        Assert.Equal("junction-off-confirm", menu.ScreenId);
        Assert.Equal("no", menu.SelectedEntry?.Id);
        menu.Navigate(MenuInput.Cancel);
        Assert.Equal("all", menu.SelectedEntry?.Id);
        Assert.Equal(2, fixture.Actions.Count);
        menu.Navigate(MenuInput.Confirm);
        menu.Navigate(MenuInput.Down);
        menu.Navigate(MenuInput.Confirm);
        Assert.Equal("junction-off", menu.ScreenId);
        Assert.Equal("all", menu.SelectedEntry?.Id);
        Assert.Equal(new MenuAction("junction-off", TargetId: "character-0", Value: "All"), fixture.Actions[2]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CurrentHpReviewCanBeCancelledAndResolvesTheSessionBeforeLeaving(bool keepPrevious)
    {
        NativeCharacterVitals vitals = GuardianForceAbilityEditorTests.Source().TeachGuardianForceAbility(0, 1).ToggleGuardianForceJunction(0, 0);
        vitals = vitals.ChangeMagicStock(0, 1, 100, MagicOperationReason.ScriptReward, out _).SetJunctionMagic(0, 0, 1);
        ushort originalHp = vitals.GetMagicMaximumHitPoints(0);
        vitals = vitals.WithSavedHitPoints(0, originalHp);
        GameSession session = new(new GameState { Scene = SceneKind.Field, CharacterVitals = vitals });
        MenuController menu = new(() => LiveMenuData.Build(session.State), action => session.SetCharacterVitals(NativeJunctionMenuInput.Apply(session.State.CharacterVitals!, NativeJunctionMenuProjection.PlayerAction(action)), updateFieldCheckpoints: true)) { Presentation = MenuPresentation.Classic };
        menu.ConnectPreferences(() => new UiPreferences { CustomJunctionLayout = JunctionMenuLayout.Classic });
        menu.ConnectClassicJunctionVisit(() => session.State.CharacterVitals, next => session.SetCharacterVitals(next, updateFieldCheckpoints: true));

        menu.Open("junction");
        menu.Navigate(MenuInput.Right);
        menu.Navigate(MenuInput.Confirm);
        menu.Navigate(MenuInput.Confirm);
        menu.Navigate(MenuInput.Down);
        menu.Navigate(MenuInput.Confirm);
        menu.Navigate(MenuInput.Cancel);
        ushort reducedHp = session.State.CharacterVitals!.Records[0].HitPoints.Maximum;
        Assert.True(reducedHp < originalHp);

        menu.Navigate(MenuInput.Cancel);
        Assert.Equal("junction-hp-confirm", menu.ScreenId);
        Assert.Equal("keep", menu.SelectedEntry?.Id);
        menu.Navigate(MenuInput.Cancel);
        Assert.Equal("junction", menu.ScreenId);
        Assert.Equal(reducedHp, session.State.CharacterVitals!.Records[0].HitPoints.Maximum);
        menu.Navigate(MenuInput.Cancel);
        if (!keepPrevious)
        {
            menu.Navigate(MenuInput.Up);
        }
        menu.Navigate(MenuInput.Confirm);

        Assert.False(menu.IsOpen);
        NativeCharacterVitals result = session.State.CharacterVitals!;
        Assert.Equal(keepPrevious ? originalHp : reducedHp, result.Records[0].HitPoints.Maximum);
        Assert.Equal((byte)(keepPrevious ? 1 : 0), result.Records[0].Junction.MagicJunctions[0]);
        Assert.Equal(100, result.GetMagicCount(0, 1));
    }

    private sealed class Fixture
    {
        private readonly MenuData data = new();
        public readonly MenuCharacter Other = new() { Id = "character-1", Name = "Zell", InParty = true };
        public List<MenuAction> Actions { get; } = [];
        public MenuController Menu { get; }

        public Fixture()
        {
            MenuCharacter character = new() { Id = "character-0", Name = "Squall", InParty = true };
            character.GuardianForceIds.Add("gf-0");
            character.AvailableJunctionSlots.UnionWith(["HP", "Str", "Vit", "Mag", "Spr", "Spd", "Eva", "Hit", "Luck", "Elem-Atk", "Elem-Def 1", "ST-Atk", "ST-Def 1"]);
            character.AvailableCommands.Add(new MenuAbilityChoice("21", "GF", true));
            data.Characters.AddRange([character, Other]);
            for (int id = 0; id < 5; id++)
            {
                MenuGuardianForce force = new() { Id = $"gf-{id}", Name = $"Guardian Force {id}" };
                force.LearningChoices.Add(new MenuAbilityChoice("84", "SumMag+10%", true) { IsPassive = true });
                data.GuardianForces.Add(force);
            }
            for (int id = 1; id <= 10; id++)
            {
                data.Magic.Add(new MenuMagic { Id = $"magic-0-{id}", CharacterId = character.Id, Name = $"Magic {id}", Quantity = 10, SpellId = id });
            }
            data.SupportedActions.UnionWith(["junction-gf", "junction-gf-reassign", "junction-magic", "junction-command", "junction-ability", "junction-off", "junction-auto"]);
            Menu = new MenuController(() => data, Actions.Add) { Presentation = MenuPresentation.Classic };
            Menu.ConnectPreferences(() => new UiPreferences { CustomJunctionLayout = JunctionMenuLayout.Classic });
        }
    }
}
