using Memoria.FF7.Runtime;
using Memoria.FF8.GameUi;
using Memoria.FF8.Ui;

namespace Memoria.FF8.App.Tests;

public sealed class Ff7CharacterSheetTests
{
    [Theory]
    [InlineData("ff7-magic")]
    [InlineData("ff7-limit")]
    [InlineData("ff7-materia")]
    [InlineData("ff7-order")]
    [InlineData("ff7-order-character")]
    [InlineData("ff7-phs")]
    [InlineData("ff7-item-target")]
    [InlineData("ff7-magic-target")]
    public void PartyCardsPreserveEmptySlotsAndRejectDisabledEntriesByKeyboardAndPointer(string screen)
    {
        MenuData data = new();
        MenuCharacter first = new() { Id = "ff7-character/0", Name = "First", InParty = true, Ff7PartySlot = 0, CurrentHp = 100, MaximumHp = 250 };
        MenuCharacter last = new() { Id = "ff7-character/1", Name = "Last", InParty = true, Ff7PartySlot = 2, Ff7BackRow = true };
        data.Characters.Add(first);
        data.Characters.Add(last);
        MenuController menu = new(() => data);
        menu.Register(new()
        {
            Id = screen,
            Title = "Party",
            Help = "Pick a character.",
            Entries = _ => [new(first.Id, first.Name, "Locked", "done", Enabled: false), new(last.Id, last.Name, "Ready", "done")],
            BuildContent = (controller, panel) => panel.Children.Add(controller.BuildFf7PartySelection(screen == "ff7-order-character" ? first.Id : null))
        });
        menu.Register(new() { Id = "done", Title = "Selected", Help = "" });
        menu.Open(screen);
        menu.SelectEntry(screen, first.Id, allowDisabled: true);
        menu.Navigate(MenuInput.Confirm);
        Assert.Equal(screen, menu.ScreenId);
        Assert.Equal("Locked", menu.Message);
        menu.Navigate(MenuInput.Down);
        Assert.Equal(last.Id, menu.BuildView().FocusedElement?.Id);
        Assert.Empty(menu.Message);
        Assert.DoesNotContain("Locked", Labels(menu));
        menu.Navigate(MenuInput.Confirm);
        Assert.Equal("done", menu.ScreenId);
        menu.Back();

        UiView view = menu.BuildView();
        view.ToDesignPoint(0, 0);
        UiElement[] elements = Elements(view.Root).ToArray();
        UiButton top = Assert.Single(elements.OfType<UiButton>(), button => button.Id == first.Id);
        UiButton bottom = Assert.Single(elements.OfType<UiButton>(), button => button.Id == last.Id);
        Assert.True(bottom.Bounds.Y >= top.Bounds.Bottom + top.Bounds.Height);
        Assert.Contains(elements, element => element.Id == "ff7-gauge-hp");
        if (screen == "ff7-order-character")
        {
            Assert.Contains(elements, element => element.Id == "ff7-order-source");
            Assert.Contains("Back", Labels(menu));
        }
        Click(top);
        Assert.Equal(screen, menu.ScreenId);
        Assert.Equal("Locked", menu.Message);
        Click(bottom);
        Assert.Equal("done", menu.ScreenId);

        void Click(UiElement element)
        {
            UiRect bounds = element.Bounds;
            menu.BuildView().Pointer(bounds.X + bounds.Width / 2, bounds.Y + bounds.Height / 2, true);
        }
    }

    [Fact]
    public void ReserveComparisonKeepsTheOutgoingMemberAndFollowsTheHighlightedReplacement()
    {
        MenuData data = new();
        MenuCharacter active = new() { Id = "active", Name = "Outgoing", InParty = true };
        data.Characters.Add(active);
        data.Characters.Add(new() { Id = "reserve1", Name = "First reserve" });
        data.Characters.Add(new() { Id = "reserve2", Name = "Second reserve" });
        MenuController menu = new(() => data);
        menu.Register(new()
        {
            Id = "ff7-phs-reserve",
            Title = "PHS",
            Help = "Pick a character.",
            Entries = controller => controller.Data.Characters.Where(member => !member.InParty).Select(member => new MenuEntry(member.Id, member.Name, "Replace")).ToArray(),
            BuildContent = (controller, panel) => panel.Children.Add(controller.BuildFf7ReserveSelection(active))
        });
        menu.Open("ff7-phs-reserve");
        Assert.Contains("Outgoing", Labels(menu));
        Assert.Contains("First reserve", Labels(menu));
        menu.Navigate(MenuInput.Down);
        Assert.Contains("Outgoing", Labels(menu));
        Assert.Contains("Second reserve", Labels(menu));
        Assert.DoesNotContain("First reserve", Labels(menu));
    }

    [Fact]
    public void MagicAlignsSpellCostsAndKeepsFieldRestrictionsOnTheSameRows()
    {
        MenuCharacter caster = new() { Name = "Caster", CurrentHp = 75, MaximumHp = 100 };
        caster.Stats["MP"] = 20;
        caster.Stats["Max MP"] = 25;
        MenuController menu = new();
        menu.Register(new()
        {
            Id = "ff7-magic-character",
            Title = "Magic",
            Help = "Pick a spell.",
            Entries = _ => [new("spell-0", "Restore   5 MP", "Current MP 20"), new("spell-1", "Strike   8 MP", "Battle only", Enabled: false)],
            BuildContent = (controller, panel) => panel.Children.Add(controller.BuildFf7Magic(caster, [("Restore", 5), ("Strike", 8)], "Spell effect"))
        });
        menu.Open("ff7-magic-character");
        UiList spells = Assert.IsType<UiList>(menu.BuildView().FocusedElement);
        Assert.Equal(["Restore", "Strike"], spells.Items);
        Assert.Equal(["5 MP", "8 MP"], spells.SecondaryItems);
        Assert.Contains("Spell effect", Labels(menu));
        Assert.Contains("MP 20/25", Labels(menu));
        menu.Navigate(MenuInput.Down);
        Assert.Contains("Battle only", Labels(menu));
        menu.Navigate(MenuInput.Confirm);
        Assert.Equal("Battle only", menu.Message);
    }

    [Fact]
    public void LimitConfirmationKeepsCurrentGaugeAndLearnedMovesVisible()
    {
        MenuCharacter member = new() { Name = "Member", Ff7LimitGauge = 84, Ff7LimitLevel = 1 };
        MenuEntry[] levels = [new("level-1", "Level 1", "First move"), new("level-2", "Level 2", "Next move")];
        MenuController menu = new();
        menu.Register(new()
        {
            Id = "ff7-limit-confirm",
            Title = "Limit",
            Help = "Confirm",
            Entries = _ => [new("no", "No", "Reset the gauge?"), new("yes", "Yes", "Reset the gauge?")],
            BuildContent = (controller, panel) => panel.Children.Add(controller.BuildFf7Limits(member, levels, "level-2"))
        });
        menu.Open("ff7-limit-confirm");
        Assert.Contains("Reset the gauge?", Labels(menu));
        Assert.Contains("First move", Labels(menu));
        Assert.Contains("Next move", Labels(menu));
        Assert.Contains(Elements(menu.BuildView().Root), element => element.Id == "ff7-gauge-limit");
        Assert.Equal((byte)84, member.Ff7LimitGauge);
    }

    [Fact]
    public void EquipmentReviewDrawsSeparateSlotLayoutsBeforeAndAfter()
    {
        MenuCharacter member = new() { Name = "Member", CurrentHp = 91, MaximumHp = 120 };
        Ff7CharacterSheet before = new(member, [new("equipment", "Equipment", [new("weapon", "Weapon", "Old")])])
        {
            MateriaSlots = [new(0, true, 1, 0) { MateriaClass = Ff7MateriaClass.Magic }, new(1, true, byte.MaxValue, 0)]
        };
        Ff7CharacterSheet after = new(member, [new("equipment", "Equipment", [new("weapon", "Weapon", "New")])])
        {
            MateriaSlots = [new(0, false, 1, 0) { MateriaClass = Ff7MateriaClass.Magic }]
        };
        MenuController menu = new();
        menu.Register(new()
        {
            Id = "ff7-equip-review",
            Title = "Equip",
            Help = "Review",
            BuildContent = (controller, panel) => panel.Children.Add(controller.BuildFf7CharacterSheet(before, true, after))
        });
        menu.Open("ff7-equip-review");
        UiView view = menu.BuildView();
        view.ToDesignPoint(0, 0);
        UiElement[] elements = Elements(view.Root).ToArray();
        UiElement left = Assert.Single(elements, item => item.Id == "ff7-weapon-slots");
        UiElement right = Assert.Single(elements, item => item.Id == "ff7-weapon-preview");
        Assert.False(left.Bounds.IsEmpty);
        Assert.False(right.Bounds.IsEmpty);
        Assert.True(left.Bounds.Right <= right.Bounds.X);
        Assert.Equal(left.Bounds.Y, right.Bounds.Y);
    }

    private static IEnumerable<string> Labels(MenuController menu) => Elements(menu.BuildView().Root).OfType<UiLabel>().Select(label => label.Text);

    private static IEnumerable<UiElement> Elements(UiElement element)
    {
        yield return element;
        foreach (UiElement child in element.Children.SelectMany(Elements))
        {
            yield return child;
        }
    }
}
