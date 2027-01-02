using Memoria.FF8.Ui;

namespace Memoria.FF8.GameUi;

public sealed partial class MenuController
{
    private bool IsFf7PartySelection => ScreenId is "ff7-magic" or "ff7-materia" or "ff7-limit" or "ff7-order" or "ff7-order-character" or "ff7-phs" or "ff7-item-target" or "ff7-magic-target";

    private UiGrid Ff7CharacterPage(string help, bool expanded = false)
    {
        UiGrid page = new() { Id = ScreenId + "-page", Gap = 6 };
        page.ColumnDefinitions.Add(UiGridLength.Star());
        page.RowDefinitions.Add(UiGridLength.Pixel((expanded ? 92 : 72) * TextScale));
        page.RowDefinitions.Add(UiGridLength.Star());
        UiGrid header = Grid([1], [3, 1], 6);
        Place(header, Panel(null, Ff7Readout(Message.Length > 0 ? Message : help, 18)), 0);
        Place(header, Panel(null, Ff7Caption(CurrentScreen.Title, 23)), 0, 1);
        Place(page, header, 0);
        return page;
    }

    private string Ff7EntryHelp()
    {
        MenuEntry? selected = SelectedEntry;
        return selected?.DisabledReason ?? selected?.Help ?? CurrentScreen.Help;
    }

    internal UiElement BuildFf7PartySelection(string? sourceId = null)
    {
        IReadOnlyList<MenuEntry> entries = Entries;
        bool explainChoice = SelectedEntry is { Enabled: false } || ScreenId is "ff7-order-character" or "ff7-item-target" or "ff7-magic-target";
        UiGrid page = Ff7CharacterPage(explainChoice ? Ff7EntryHelp() : CurrentScreen.Help);
        if (entries.Count == 0)
        {
            Place(page, Panel(null, Label(SystemText("ff7.sheet.no-party", "No party members."), 20)), 1);
            return page;
        }

        UiGrid members = Grid(Enumerable.Repeat(1f, Math.Max(3, entries.Count)).ToArray(), [1], 4);
        for (int index = 0; index < entries.Count; index++)
        {
            int target = index;
            MenuEntry entry = entries[index];
            MenuCharacter member = Data.Characters.Single(character => character.Id == entry.Id);
            bool order = ScreenId is "ff7-order" or "ff7-order-character";
            UiGrid content = Grid([1], order || !entry.Enabled ? [5, 1] : [1], 8);
            content.Margin = new UiThickness(36, 4, 8, 4);
            Place(content, Ff7PartyCard(member), 0);
            if (order || !entry.Enabled)
            {
                string state = !entry.Enabled ? SystemText("common.unavailable", "Unavailable")
                    : !member.Ff7BackRow ? SystemText("ff7.sheet.front", "Front") : SystemText("ff7.sheet.back", "Back");
                UiLabel label = Ff7Readout(state, 18);
                label.Muted = !entry.Enabled;
                Place(content, label, 0, 1);
            }
            UiButton choice = new()
            {
                Id = entry.Id,
                DrawBackground = false,
                PointerSize = 16,
                Hover = () => Select(target, entries.Count),
                Click = () => Activate(target)
            };
            choice.Children.Add(content);
            if (entry.Id == sourceId)
            {
                UiElement marker = new MainPartySourceMarker { Id = "ff7-order-source", Margin = new UiThickness(28, 0, 0, 0) };
                Place(members, marker, member.Ff7PartySlot ?? index);
                content.Margin = content.Margin with { Left = content.Margin.Left + 26 };
            }
            Place(members, choice, member.Ff7PartySlot ?? index);
        }
        Place(page, Panel(null, members), 1);
        return page;
    }

    internal UiElement BuildFf7ReserveSelection(MenuCharacter active)
    {
        UiGrid page = Ff7CharacterPage(Ff7EntryHelp());
        UiGrid body = Grid([1], [2, 1], 6);
        UiGrid pair = Grid([1, 1], [1], 6);
        Place(pair, Panel(null, Ff7PartyCard(active)), 0);
        string? selected = SelectedEntry?.Id;
        if (Data.Characters.FirstOrDefault(member => member.Id == selected) is { } reserve)
        {
            Place(pair, Panel(null, Ff7PartyCard(reserve)), 1);
        }
        else
        {
            Place(pair, Panel(null, Ff7Readout(SystemText("common.unavailable", "Unavailable"), 20)), 1);
        }
        Place(body, pair, 0);
        UiList choices = Commands(49, 21);
        choices.Images = Entries.Select(entry => Data.Characters.Single(member => member.Id == entry.Id).Portrait).ToArray();
        Place(body, Panel(null, choices), 0, 1);
        Place(page, body, 1);
        return page;
    }
}
