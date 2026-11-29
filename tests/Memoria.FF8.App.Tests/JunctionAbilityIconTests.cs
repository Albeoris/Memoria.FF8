using Memoria.FF8.GameUi;
using Memoria.FF8.Ui;

namespace Memoria.FF8.App.Tests;

public sealed class JunctionAbilityIconTests
{
    [Theory]
    [InlineData("junction-command")]
    [InlineData("junction-command-choice")]
    [InlineData("junction-ability")]
    [InlineData("junction-ability-choice")]
    public void AssignedSlotsAndCandidatesKeepNativeCategoryIconsInEverySelectionState(string screen)
    {
        MenuData data = new();
        MenuCharacter character = new() { Id = "character-0", Name = "Squall", InParty = true, AbilitySlots = 4 };
        character.Commands.AddRange(["Attack", "Magic", "GF", "--"]);
        character.CommandIds.AddRange(["21", "22", "0"]);
        character.Abilities.AddRange(["HP+20%", "Mug", "Alert", "--"]);
        character.AbilityIds.AddRange(["39", "58", "78", "0"]);
        character.AvailableCommands.Add(new MenuAbilityChoice("21", "Magic", true) { Icon = NativeAbilityMenuMetadata.Icon(21) });
        character.AvailableCommands.Add(new MenuAbilityChoice("22", "GF", true) { Icon = NativeAbilityMenuMetadata.Icon(22) });
        character.AvailableAbilities.Add(new MenuAbilityChoice("39", "HP+20%", true) { Icon = NativeAbilityMenuMetadata.Icon(39) });
        character.AvailableAbilities.Add(new MenuAbilityChoice("58", "Mug", true) { Icon = NativeAbilityMenuMetadata.Icon(58) });
        character.AvailableAbilities.Add(new MenuAbilityChoice("78", "Alert", true) { Icon = NativeAbilityMenuMetadata.Icon(78) });
        data.Characters.Add(character);
        data.SupportedActions.UnionWith(["junction-command", "junction-ability"]);
        MenuController menus = new(() => data);
        menus.Open(screen);
        UiImageSource commandIcon = new(UiImageKind.Icon, 217);
        UiImageSource characterIcon = new(UiImageKind.Icon, 218);
        UiImageSource partyIcon = new(UiImageKind.Icon, 219);
        UiImageSource guardianForceIcon = new(UiImageKind.Icon, 220);
        UiImageSource?[] commandIcons = [commandIcon, commandIcon, null];
        UiImageSource?[] passiveIcons = [characterIcon, partyIcon, guardianForceIcon, null];
        AssertSlots(menus.BuildView().Root, commandIcons, passiveIcons);
        menus.Navigate(MenuInput.Confirm);
        bool command = screen is "junction-command" or "junction-command-choice";
        (string Id, string Name, UiImageSource? Icon)[] expected = command
            ? [("0", "Empty", null), ("21", "Magic", commandIcon), ("22", "GF", commandIcon)]
            : [("0", "Empty", null), ("39", "HP+20%", characterIcon), ("58", "Mug", partyIcon), ("78", "Alert", guardianForceIcon)];
        foreach (var candidate in expected)
        {
            AssertCandidate(menus, candidate.Id, candidate.Name, candidate.Icon);
            AssertSlots(menus.BuildView().Root, commandIcons, passiveIcons);
        }
    }

    [Theory]
    [InlineData("junction-command")]
    [InlineData("junction-command-choice")]
    [InlineData("junction-ability")]
    [InlineData("junction-ability-choice")]
    public void DemoCandidatesAndAssignedSlotsRetainIconsInEverySelectionState(string screen)
    {
        MenuController menus = new();
        menus.Open(screen, demo: true);
        MenuCharacter character = Assert.IsType<MenuCharacter>(menus.Character);
        UiImageSource?[] commandIcons = [new(UiImageKind.Icon, 217), new(UiImageKind.Icon, 217), new(UiImageKind.Icon, 217)];
        UiImageSource?[] passiveIcons = [new(UiImageKind.Icon, 218), new(UiImageKind.Icon, 218), new(UiImageKind.Icon, 219), null];
        AssertSlots(menus.BuildView().Root, commandIcons, passiveIcons);
        menus.Navigate(MenuInput.Confirm);
        bool command = screen is "junction-command" or "junction-command-choice";
        AssertCandidate(menus, "0", "Empty", null);
        foreach (MenuAbilityChoice candidate in command ? character.AvailableCommands : character.AvailableAbilities)
        {
            AssertCandidate(menus, candidate.Id, candidate.Name, candidate.Icon);
            AssertSlots(menus.BuildView().Root, commandIcons, passiveIcons);
        }
    }

    private static void AssertSlots(UiElement root, UiImageSource?[] commandIcons, UiImageSource?[] passiveIcons)
    {
        UiButton basic = FindButton(root, "basic-action");
        Assert.StartsWith("Attack", basic.Text);
        Assert.Null(SlotIcon(basic));
        Assert.Equal(commandIcons, Enumerable.Range(0, commandIcons.Length).Select(index => SlotIcon(FindButton(root, "command-" + index))));
        Assert.Equal(passiveIcons, Enumerable.Range(0, passiveIcons.Length).Select(index => SlotIcon(FindButton(root, "passive-" + index))));
    }

    private static void AssertCandidate(MenuController menus, string id, string name, UiImageSource? icon)
    {
        string control = "candidate-" + id;
        menus.SelectEntry("junction-dashboard", control);
        UiView view = menus.BuildView();
        UiColumnPicker candidates = Assert.Single(Descendants(view.Root).OfType<UiColumnPicker>(), picker => picker.Id == "junction-ability-columns");
        UiButton row = FindButton(candidates, control);
        Assert.Same(row, view.FocusedElement);
        Assert.Equal(name, row.Children.OfType<UiLabel>().First().Text);
        Assert.Equal(icon, SlotIcon(row));
    }

    private static UiButton FindButton(UiElement root, string id) => Assert.Single(Descendants(root).OfType<UiButton>(), button => button.Id == id);

    private static UiImageSource? SlotIcon(UiButton button)
    {
        return Descendants(button).OfType<UiImage>().SingleOrDefault()?.Source;
    }

    private static IEnumerable<UiElement> Descendants(UiElement root)
    {
        yield return root;
        foreach (UiElement child in root.Children)
        {
            foreach (UiElement descendant in Descendants(child))
            {
                yield return descendant;
            }
        }
    }
}
