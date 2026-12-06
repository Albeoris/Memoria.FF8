using Memoria.FF8.Events;
using Memoria.FF8.GameUi;
using Memoria.FF8.Ui;

namespace Memoria.FF8.App.Tests;

public sealed class MainPartyReorderTests
{
    [Theory]
    [InlineData(MenuPresentation.Classic, false)]
    [InlineData(MenuPresentation.Vector, false)]
    [InlineData(MenuPresentation.Classic, true)]
    [InlineData(MenuPresentation.Vector, true)]
    public void RootMenuSwapsPhysicalSlotsAndRestoresCommandFocus(MenuPresentation presentation, bool pointer)
    {
        byte[] slots = [0, 255, 1];
        MenuData data = new() { MainPartySlots = slots };
        data.Characters.AddRange([new() { Id = "character-0", Name = "Squall", InParty = true }, new() { Id = "character-1", Name = "Zell", InParty = true }, new() { Id = "character-2", Name = "Irvine" }]);
        List<PlayerAction> inputs = [];
        MenuController menu = new(() => data, action =>
        {
            Assert.Equal(MenuController.PartyReorderAction, action.Kind);
            PlayerAction input = MenuController.MainPartyReorderInput(action);
            inputs.Add(input);
            int target = input.Quantity!.Value;
            (slots[input.Value], slots[target]) = (slots[target], slots[input.Value]);
        }) { Presentation = presentation };
        menu.Open();
        menu.SelectEntry("main", "status");
        Assert.Equal("commands", menu.BuildView().FocusedElement?.Id);

        if (pointer)
        {
            ClickSlot(0);
            ClickSlot(1);
        }
        else
        {
            menu.Navigate(MenuInput.Left);
            Assert.Equal("party-reorder-slot-0", menu.BuildView().FocusedElement?.Id);
            menu.Navigate(MenuInput.Confirm);
            menu.Navigate(MenuInput.Down);
            Assert.Equal("party-reorder-slot-1", menu.BuildView().FocusedElement?.Id);
            menu.Navigate(MenuInput.Cancel);
            Assert.Equal("party-reorder-slot-0", menu.BuildView().FocusedElement?.Id);
            Assert.Empty(inputs);
            menu.Navigate(MenuInput.Confirm);
            menu.Navigate(MenuInput.Down);
            menu.Navigate(MenuInput.Confirm);
        }

        Assert.Equal(new PlayerAction(PlayerActionKind.ReorderPartySlots, 0, Quantity: 1), Assert.Single(inputs));
        Assert.Equal(new byte[] { 255, 0, 1 }, slots);
        Assert.Equal("party-reorder-slot-1", menu.BuildView().FocusedElement?.Id);
        menu.Navigate(MenuInput.Right);
        Assert.Equal("commands", menu.BuildView().FocusedElement?.Id);
        Assert.Equal("status", menu.SelectedEntry?.Id);
        menu.Navigate(MenuInput.Confirm);
        Assert.True(menu.IsSelectingCharacter);
        Assert.Equal("status", menu.CharacterSelectionDestination);

        void ClickSlot(int slot)
        {
            UiView view = menu.BuildView();
            UiElement card = Assert.Single(Descendants(view.Root), element => element.Id == $"party-reorder-slot-{slot}");
            Assert.False(card.Bounds.IsEmpty);
            view.Pointer(card.Bounds.X + card.Bounds.Width / 2, card.Bounds.Y + card.Bounds.Height / 2, true);
        }
    }

    private static IEnumerable<UiElement> Descendants(UiElement element)
    {
        yield return element;
        foreach (UiElement child in element.Children.SelectMany(Descendants))
        {
            yield return child;
        }
    }
}
