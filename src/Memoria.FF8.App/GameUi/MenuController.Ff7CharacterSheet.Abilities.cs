using Memoria.FF8.Ui;

namespace Memoria.FF8.GameUi;

public sealed partial class MenuController
{
    internal UiElement BuildFf7Magic(MenuCharacter caster, IReadOnlyList<(string Name, ushort Cost)> spells, string description)
    {
        UiGrid page = Ff7CharacterPage(Ff7EntryHelp());
        UiGrid body = Grid([1], [1, 1.4f], 6);
        UiList choices = Commands(40, 20);
        choices.TextFlow = UiTextFlow.Wrap;
        if (spells.Count > 0)
        {
            choices.Items = spells.Select(spell => spell.Name).ToArray();
            choices.SecondaryItems = spells.Select(spell => FormatSystemText("ff7.magic.cost", "{0} MP", spell.Cost)).ToArray();
            choices.SecondaryAlignment = UiAlignment.End;
            choices.AutoSecondaryWidth = true;
        }
        Place(body, Panel(null, choices), 0);
        UiGrid detail = Grid([1, 1.25f], [1], 6);
        Place(detail, Panel(null, Ff7PartyCard(caster, compact: true)), 0);
        UiGrid spellInfo = Grid([1, 3], [1], 6);
        Place(spellInfo, Ff7Readout(SelectedEntry?.Label ?? "", 24), 0);
        Place(spellInfo, Ff7Readout(description, 20), 1);
        Place(detail, Panel(null, spellInfo), 1);
        Place(body, detail, 0, 1);
        Place(page, body, 1);
        return page;
    }

    internal UiElement BuildFf7Limits(MenuCharacter member, IReadOnlyList<MenuEntry> levels, string? highlighted)
    {
        UiGrid page = Ff7CharacterPage(Ff7EntryHelp());
        UiGrid body = Grid([1, 2.4f], [1], 6);
        Place(body, Panel(null, Ff7PartyCard(member)), 0);
        UiGrid options = Grid([1], [1, 2.3f], 6);
        UiList choices = Commands(49, 21);
        choices.TextFlow = UiTextFlow.Wrap;
        Place(options, Panel(null, choices), 0);
        UiGrid techniques = Grid(Enumerable.Repeat(1f, levels.Count).ToArray(), [1, 2.2f], 8);
        for (int index = 0; index < levels.Count; index++)
        {
            MenuEntry level = levels[index];
            UiLabel title = Ff7Readout(level.Label, 19);
            if (level.Id == highlighted)
            {
                title.Color = CreateTheme().ReadableAccent(new UiColor(116, 255, 253));
            }
            Place(techniques, title, index);
            Place(techniques, Ff7Readout(level.Help, 20), index, 1);
        }
        Place(options, Panel(null, techniques), 0, 1);
        Place(body, options, 1);
        Place(page, body, 1);
        return page;
    }
}
