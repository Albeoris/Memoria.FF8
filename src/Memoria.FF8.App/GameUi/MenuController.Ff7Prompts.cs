using Memoria.FF8.Ui;

namespace Memoria.FF8.GameUi;

public sealed partial class MenuController
{
    internal UiElement BuildFf7Reform(IReadOnlyList<MenuCharacter?> members, int? selectedSlot)
    {
        UiGrid page = Ff7CharacterPage(Ff7EntryHelp());
        UiGrid body = Grid([1], [2, 1], 6);
        UiGrid party = Grid([1, 1, 1], [1], 0);
        for (int slot = 0; slot < members.Count; slot++)
        {
            UiElement card = members[slot] is { } member ? Ff7PartyCard(member) : Ff7Caption(SystemText("ff7.reform.empty", "Empty slot"), 21);
            card.Id = $"ff7-reform-slot-{slot}";
            card.Margin = new UiThickness(30, 7, 4, 7);
            Place(party, card, slot);
            if (slot == selectedSlot)
            {
                Place(party, new MainPartySourceMarker { Margin = card.Margin }, slot);
            }
        }
        Place(body, Panel(null, party), 0);
        UiList actions = Commands(49, 21);
        actions.TextFlow = UiTextFlow.Wrap;
        if (ScreenId == "ff7-story-party-reserve")
        {
            actions.Images = Entries.Select(entry => Data.Characters.SingleOrDefault(member => member.Id == entry.Id)?.Portrait).ToArray();
        }
        Place(body, Panel(null, actions), 0, 1);
        Place(page, body, 1);
        return page;
    }

    internal UiElement BuildFf7SavePrompt()
    {
        UiGrid page = Ff7CharacterPage(Ff7EntryHelp());
        UiGrid body = Grid([1], [2, 1], 6);
        Place(body, Panel(null, Ff7ActiveParty(compact: false)), 0);
        UiGrid options = Grid([1, 1.15f, 1], [1], 6);
        Place(options, Panel(null, Ff7Readout(Data.Location, 22)), 0);
        UiList actions = Commands(54, 23);
        actions.TextFlow = UiTextFlow.Wrap;
        Place(options, Panel(null, actions), 1);
        UiGrid gil = Grid([1], [1, 1.6f], 6);
        Place(gil, Ff7Caption(SystemText("ff7.menu.gil", "Gil"), 21), 0);
        Place(gil, Ff7Readout(Number(Data.Currency), 23), 0, 1);
        Place(options, Panel(null, gil), 2);
        Place(body, options, 0, 1);
        Place(page, body, 1);
        return page;
    }
}
