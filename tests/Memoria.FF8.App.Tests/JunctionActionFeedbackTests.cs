using Memoria.FF8.GameUi;
using Memoria.FF8.Ui;

namespace Memoria.FF8.App.Tests;

public sealed class JunctionActionFeedbackTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    [Trait("Category", "GameplayRegression")]
    public void PlayerSelectedClassicJunctionUsesCommittedActionFeedback(bool pointer, bool reject)
    {
        MenuData data = new();
        MenuCharacter character = new() { Id = "character-0", Name = "Character", InParty = true };
        data.Characters.Add(character);
        data.GuardianForces.Add(new() { Id = "gf-0", Name = "Guardian Force" });
        data.SupportedActions.Add("junction-gf");
        MenuController menu = null!;
        int actions = 0;
        menu = new(() => data, action =>
        {
            Assert.Equal(new MenuAction("junction-gf", "gf-0", "character-0"), action);
            actions++;
            if (reject)
            {
                menu.PresentActionRejection("Rejected by owner.");
            }
            else if (!character.GuardianForceIds.Remove("gf-0"))
            {
                character.GuardianForceIds.Add("gf-0");
            }
        });
        menu.Presentation = MenuPresentation.Classic;
        menu.ConnectPreferences(() => new UiPreferences { CustomJunctionLayout = JunctionMenuLayout.Classic });
        menu.Open();
        menu.Navigate(MenuInput.Confirm);
        menu.ChooseCharacter("character-0");
        menu.Navigate(MenuInput.Confirm);
        menu.Navigate(MenuInput.Confirm);
        Assert.Equal("junction-gf", menu.ScreenId);
        List<MenuSound> sounds = [];
        menu.SoundRequested += sounds.Add;
        menu.BuildView();
        Assert.Empty(sounds);
        if (pointer)
        {
            UiView view = menu.BuildView();
            view.Resize(1280, 720);
            UiRect bounds = Descendants(view.Root).Single(element => element.Id == "classic-junction-choice-0").Bounds;
            view.Pointer(bounds.X + bounds.Width / 2, bounds.Y + bounds.Height / 2, true);
            view.Pointer(bounds.X + bounds.Width / 2, bounds.Y + bounds.Height / 2, false);
        }
        else
        {
            menu.Navigate(MenuInput.Confirm);
        }
        Assert.Equal(1, actions);
        Assert.Equal(reject ? MenuSound.Error : MenuSound.Junction, Assert.Single(sounds));
        Assert.Equal(!reject, character.GuardianForceIds.Contains("gf-0"));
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
