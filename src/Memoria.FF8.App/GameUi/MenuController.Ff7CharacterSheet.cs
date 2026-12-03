using Memoria.FF8.Ui;

namespace Memoria.FF8.GameUi;

internal sealed record Ff7CharacterSheet(MenuCharacter Character, IReadOnlyList<Ff7CharacterSheetSection> Sections)
{
    public int? MaximumHp { get; init; }
    public IReadOnlyList<string> Notes { get; init; } = [];
}

internal sealed record Ff7CharacterSheetSection(string Id, string Heading, IReadOnlyList<Ff7CharacterSheetRow> Rows);

internal sealed record Ff7CharacterSheetRow(string Id, string Label, string Value, int? NumericValue = null)
{
    public string? AbsentValue { get; init; }
}

public sealed partial class MenuController
{
    private const string Ff7SheetScroll = "ff7-sheet-scroll";

    private bool IsFf7CharacterSheetScreen => ScreenId is "ff7-status" or "ff7-equip" or "ff7-equip-character" or "ff7-equip-choice" or "ff7-equip-review";
    internal bool UsesFf7CharacterSheetTheme => IsFf7CharacterSheetScreen && PresentationProvider is ClassicMenuPresentation;

    internal UiElement BuildFf7CharacterSheet(Ff7CharacterSheet? sheet, bool comparison = false, Ff7CharacterSheet? preview = null)
    {
        UiGrid page = new() { Id = "ff7-character-sheet", Gap = 8 };
        page.ColumnDefinitions.Add(UiGridLength.Star());
        MenuEntry? selected = SelectedEntry;
        bool showSelectedGear = selected is not null && ScreenId is "ff7-equip-character" or "ff7-equip-choice";
        page.RowDefinitions.Add(UiGridLength.Pixel((showSelectedGear ? 82 : 62) * TextScale));
        page.RowDefinitions.Add(UiGridLength.Star(1));
        UiGrid header = Grid([1], [1, 3], 8);
        Place(header, CenteredSheetLabel(CurrentScreen.Title, 25), 0);
        string help = ScreenId == "ff7-status" ? CurrentScreen.Help : selected?.DisabledReason ?? selected?.Help ?? CurrentScreen.Help;
        if (Message.Length > 0)
        {
            help = Message;
        }
        if (showSelectedGear)
        {
            help = $"{selected!.Label}\n{help}";
        }
        Place(header, CenteredSheetLabel(help, 18), 0, 1);
        Place(page, Panel(null, header), 0);

        UiGrid body = Grid([1], [1.1f, 2.5f], 8);
        Place(page, body, 1);
        UiList commands = Commands(36, 20);
        Place(body, Panel(null, commands), 0);
        if (sheet is null)
        {
            string unavailable = selected is null ? SystemText("ff7.sheet.no-party", "No party members.")
                : selected.DisabledReason ?? SystemText("status.stats.unavailable", "Character stats unavailable.");
            Place(body, Panel(null, Label(unavailable, 20, UiTextFlow.Wrap)), 0, 1);
            return page;
        }

        UiGrid detail = new() { Gap = 8 };
        detail.ColumnDefinitions.Add(UiGridLength.Star());
        detail.RowDefinitions.Add(UiGridLength.Pixel(98 * TextScale));
        detail.RowDefinitions.Add(UiGridLength.Star(1));
        Place(body, detail, 0, 1);
        Place(detail, Panel(null, BuildFf7SheetSummary(sheet)), 0);

        UiScrollPanel scroll = new() { Id = Ff7SheetScroll, MeasureContent = true };
        scroll.Children.Add(comparison ? BuildFf7EquipmentComparison(sheet, preview) : BuildFf7SheetSections(sheet));
        Place(detail, Panel(null, scroll), 1);
        return page;
    }

    private UiElement BuildFf7SheetSummary(Ff7CharacterSheet sheet)
    {
        MenuCharacter character = sheet.Character;
        UiGrid summary = Grid([1, 1], [1, 4], 5);
        Place(summary, Portrait(character), 0, 0, 2);
        Place(summary, CenteredSheetLabel(Ff7SheetCharacterName(character), 25), 0, 1);
        Place(summary, CenteredSheetLabel(string.Join("   ·   ", Ff7SheetReadouts(character, sheet.MaximumHp)), 17), 1, 1);
        return summary;
    }

    internal string Ff7SheetCharacterName(MenuCharacter character)
    {
        return character.Level is int level ? $"{character.Name}   {FormatSystemText("ff7.sheet.level", "Lv {0}", level)}" : character.Name;
    }

    internal IReadOnlyList<string> Ff7SheetReadouts(MenuCharacter character, int? maximumHp = null)
    {
        return new[] { Ff7SheetHitPoints(character, maximumHp), Ff7SheetMagicPoints(character), Ff7SheetExperience(character) }.OfType<string>().ToArray();
    }

    internal string Ff7SheetHitPoints(MenuCharacter character, int? maximumHp = null)
    {
        string value = character.CurrentHp is int hp ? FormatFf7SheetVital(hp, maximumHp ?? character.MaximumHp) : SystemText("common.unavailable", "Unavailable");
        return FormatSystemText("ff7.sheet.hp", "HP {0}", value);
    }

    internal string? Ff7SheetMagicPoints(MenuCharacter character)
    {
        if (!character.Stats.TryGetValue("MP", out int mp))
        {
            return null;
        }
        int? maxMp = character.Stats.TryGetValue("Max MP", out int maximum) ? maximum : null;
        return FormatSystemText("ff7.sheet.mp", "MP {0}", FormatFf7SheetVital(mp, maxMp));
    }

    internal string? Ff7SheetExperience(MenuCharacter character)
    {
        return character.Experience is long experience ? FormatSystemText("ff7.sheet.exp", "EXP {0}", Number(experience)) : null;
    }

    private static string FormatFf7SheetVital(int current, int? maximum)
    {
        return maximum is int limit ? $"{Number(current)}/{Number(limit)}" : Number(current);
    }

    private UiElement BuildFf7SheetSections(Ff7CharacterSheet sheet)
    {
        UiGrid sections = NewFf7SheetTable(1, 1);
        Ff7CharacterSheetSection[] visible = sheet.Sections.Where(section => section.Rows.Count > 0).ToArray();
        for (int index = 0; index < visible.Length; index++)
        {
            Ff7CharacterSheetSection section = visible[index];
            bool compact = index < 2 && visible.Length > 1;
            UiGrid table = compact ? NewFf7SheetTable(3, 1) : NewFf7SheetTable(1, 1.8f);
            AddFf7SheetHeading(table, section.Heading);
            foreach (Ff7CharacterSheetRow row in section.Rows)
            {
                AddFf7SheetRow(table, row.Label, row.Value);
            }
            if (compact)
            {
                if (index == 0)
                {
                    sections.RowDefinitions.Add(UiGridLength.Auto);
                }
                Place(sections, table, 0, index);
            }
            else
            {
                int row = sections.RowDefinitions.Count;
                sections.RowDefinitions.Add(UiGridLength.Auto);
                Place(sections, table, row, 0, 1, 2);
            }
        }
        foreach (string note in sheet.Notes)
        {
            AddFf7SheetHeading(sections, note);
        }
        return sections;
    }

    private UiElement BuildFf7EquipmentComparison(Ff7CharacterSheet sheet, Ff7CharacterSheet? preview)
    {
        if (preview is null)
        {
            return Label(SystemText("ff7.equip.preview.unavailable", "No comparison available for this choice."), 19, UiTextFlow.Wrap);
        }
        UiGrid table = NewFf7SheetTable(1, 1.1f, 1.1f);
        AddFf7SheetRow(table, "", SystemText("ff7.equip.before", "Before"), SystemText("ff7.equip.after", "After"));
        int headings = table.RowDefinitions.Count;
        string absent = "—";
        foreach (string sectionId in sheet.Sections.Select(section => section.Id).Concat(preview.Sections.Select(section => section.Id)).Distinct())
        {
            Ff7CharacterSheetSection? beforeSection = sheet.Sections.FirstOrDefault(section => section.Id == sectionId);
            Ff7CharacterSheetSection? afterSection = preview.Sections.FirstOrDefault(section => section.Id == sectionId);
            IReadOnlyList<Ff7CharacterSheetRow> beforeRows = beforeSection?.Rows ?? [];
            IReadOnlyList<Ff7CharacterSheetRow> afterRows = afterSection?.Rows ?? [];
            bool sectionStarted = false;
            foreach (string id in beforeRows.Select(row => row.Id).Concat(afterRows.Select(row => row.Id)).Distinct())
            {
                Ff7CharacterSheetRow? before = beforeRows.FirstOrDefault(row => row.Id == id);
                Ff7CharacterSheetRow? after = afterRows.FirstOrDefault(row => row.Id == id);
                if (before == after)
                {
                    continue;
                }
                if (!sectionStarted)
                {
                    AddFf7SheetHeading(table, (afterSection ?? beforeSection)!.Heading);
                    sectionStarted = true;
                }
                UiColor? color = null;
                if (before?.NumericValue is int oldValue && after?.NumericValue is int newValue && oldValue != newValue)
                {
                    color = CreateTheme().ReadableAccent(newValue > oldValue ? new UiColor(112, 232, 144) : new UiColor(232, 184, 96));
                }
                AddFf7SheetRow(table, (after ?? before)!.Label, before?.Value ?? after?.AbsentValue ?? absent, after?.Value ?? before?.AbsentValue ?? absent, color);
            }
        }
        if (table.RowDefinitions.Count == headings)
        {
            table = NewFf7SheetTable(1);
            AddFf7SheetHeading(table, SystemText("ff7.equip.preview.no-changes", "No displayed values change."));
        }
        foreach (string note in sheet.Notes.Concat(preview.Notes).Distinct())
        {
            AddFf7SheetHeading(table, note);
        }
        return table;
    }

    private static UiGrid NewFf7SheetTable(params float[] columns)
    {
        UiGrid table = new() { Gap = 5, VerticalAlignment = UiAlignment.Start };
        foreach (float column in columns)
        {
            table.ColumnDefinitions.Add(UiGridLength.Star(column));
        }
        return table;
    }

    private void AddFf7SheetHeading(UiGrid table, string heading)
    {
        int row = table.RowDefinitions.Count;
        table.RowDefinitions.Add(UiGridLength.Auto);
        UiLabel label = Label(heading, 20, UiTextFlow.Wrap);
        label.Margin = new UiThickness(0, 7 * TextScale, 0, 1);
        Place(table, label, row, 0, 1, table.ColumnDefinitions.Count);
    }

    private void AddFf7SheetRow(UiGrid table, string label, string first, string? second = null, UiColor? comparisonColor = null)
    {
        int row = table.RowDefinitions.Count;
        table.RowDefinitions.Add(UiGridLength.Auto);
        UiLabel name = Label(label, 17, UiTextFlow.Wrap);
        name.Muted = true;
        Place(table, name, row);
        Place(table, Label(first, 17, UiTextFlow.Wrap), row, 1);
        if (second is not null)
        {
            UiLabel value = Label(second, 17, UiTextFlow.Wrap);
            value.Color = comparisonColor;
            Place(table, value, row, 2);
        }
    }

    private UiLabel CenteredSheetLabel(string text, float size)
    {
        UiLabel label = Label(text, size, UiTextFlow.Wrap);
        label.VerticalTextAlignment = UiAlignment.Center;
        return label;
    }

    private bool NavigateFf7CharacterSheet(MenuInput input)
    {
        if (!IsFf7CharacterSheetScreen)
        {
            return false;
        }
        if (input is MenuInput.Left or MenuInput.Right or MenuInput.Tab or MenuInput.ReverseTab or MenuInput.FocusLeft or MenuInput.FocusRight)
        {
            UiView view = BuildView();
            string target = input switch
            {
                MenuInput.Left or MenuInput.FocusLeft => "commands",
                MenuInput.Right or MenuInput.FocusRight => Ff7SheetScroll,
                _ => view.FocusedElement?.Id == Ff7SheetScroll ? "commands" : Ff7SheetScroll
            };
            UiElement? focus = FocusableDescendants(view.Root).FirstOrDefault(element => element.Id == target);
            if (focus is not null)
            {
                view.Focus(focus);
            }
            return true;
        }
        if (input is MenuInput.Up or MenuInput.Down or MenuInput.Confirm && BuildView().FocusedElement is UiScrollPanel { Id: Ff7SheetScroll } scroll)
        {
            if (input != MenuInput.Confirm)
            {
                scroll.ScrollBy((input == MenuInput.Up ? -1 : 1) * 46 * TextScale);
            }
            return true;
        }
        return false;
    }

    private void HandleFf7CharacterSheetWheel(int x, int y, int delta)
    {
        UiView view = BuildView();
        (float pointX, float pointY) = view.ToDesignPoint(x, y);
        UiElement? hovered = FocusableDescendants(view.Root).FirstOrDefault(element => element.Bounds.Contains(pointX, pointY) && element.Id is Ff7SheetScroll or "commands");
        if (hovered is UiScrollPanel scroll)
        {
            scroll.ScrollBy(-delta / 120f * 66 * TextScale);
        }
        else if (hovered is UiList commands)
        {
            commands.Key(delta > 0 ? UiKey.Up : UiKey.Down);
        }
    }
}
