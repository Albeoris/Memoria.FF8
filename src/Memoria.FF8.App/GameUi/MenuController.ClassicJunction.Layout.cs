using Memoria.FF8.Ui;

namespace Memoria.FF8.GameUi;

public sealed partial class MenuController
{
    internal const int ClassicJunctionDesignWidth = 960;
    internal const int ClassicJunctionDesignHeight = 720;
    internal const float ClassicJunctionCursorSize = 31;
    private const float ClassicJunctionCursorInset = 51;
    private const float ClassicJunctionContentWidth = 840;
    private const float ClassicJunctionContentHeight = 630;

    private UiElement BuildClassicJunctionStage()
    {
        UiAnchorPanel page = new() { Id = "classic-junction" };
        BuildClassicJunctionHeader(page);
        switch (ScreenId)
        {
            case "junction-command":
            case "junction-command-choice":
            case "junction-ability":
            case "junction-ability-choice":
                BuildClassicJunctionAbilities(page);
                break;
            case "junction-magic":
            case "junction-element":
            case "junction-status":
            case "junction-stock":
                BuildClassicJunctionMagic(page);
                break;
            case "gf-abilities":
                AddClassicJunctionSection(page, "classic-junction-stats", BuildClassicJunctionStats(), 0, 414, 840, 216);
                BuildClassicJunctionGuardianForces(page);
                BuildClassicJunctionGuardianInspection(page);
                break;
            default:
                bool showGuardianDefense = ScreenId == "junction-gf" && Data.GuardianForces.FirstOrDefault(force => force.Id == SelectedEntry?.Id) is { ElementalDefense.IsDefault: false };
                AddClassicJunctionSection(page, "classic-junction-stats", BuildClassicJunctionStats(), 0, 414, showGuardianDefense ? 523 : 840, 216);
                if (ScreenId is "junction-gf" or "junction-gf-confirm")
                {
                    BuildClassicJunctionGuardianForces(page);
                }
                else
                {
                    BuildClassicJunctionCharacter(page);
                    BuildClassicJunctionCommands(page);
                }
                if (ScreenId is "junction-gf-confirm" or "junction-off-confirm" or "junction-hp-confirm")
                {
                    BuildClassicJunctionConfirmation(page);
                }
                break;
        }
        return page;
    }

    private void FocusClassicJunctionStage(UiView view)
    {
        string selectedId = ClassicJunctionChoiceId(SelectedIndex);
        UiElement? target = FocusableDescendants(view.Root).FirstOrDefault(element => element.Enabled && element.Id == selectedId);
        view.Focus(target);
    }

    private void BuildClassicJunctionHeader(UiAnchorPanel page)
    {
        BuildClassicJunctionHeaderStrip(page);
        string junction = ClassicJunctionText(0, SystemText("ui.buildjunction.nativemenuheader.junction", "Junction"));
        AddClassicJunctionSection(page, "classic-junction-title", ClassicJunctionDisplay(junction, 30), 615, 0, 225, 66);
        string help = Message.Length > 0 ? Message : SelectedEntry?.Help ?? CurrentScreen.Help;
        UiLabel helpText = ClassicJunctionDisplay(help, 27, UiTextFlow.Wrap);
        AddClassicJunctionSection(page, "classic-junction-help", helpText, 15, 69, 810, 78, SystemText("ui.buildnativecard.panel.help", "HELP"));
    }

    private void BuildClassicJunctionHeaderStrip(UiAnchorPanel page)
    {
        bool ability = ScreenId is "junction-command" or "junction-command-choice" or "junction-ability" or "junction-ability-choice";
        if (ScreenId == "junction" && ClassicJunctionPreviousStage is null or "junction-command" or "junction-ability")
        {
            AddClassicJunctionSection(page, "classic-junction-top", BuildClassicJunctionStrip(Entries, topLevel: true), 0, 12, 610, 54);
            return;
        }

        string mode = ScreenId switch
        {
            "junction" => ClassicJunctionPreviousStage ?? ScreenId,
            "junction-gf" or "junction-gf-confirm" or "gf-abilities" => "junction-options",
            "junction-magic" or "junction-element" or "junction-status" or "junction-stock" => "junction-options",
            "junction-off-confirm" => "junction-off",
            _ => ScreenId
        };
        if (ability || ScreenId == "junction-hp-confirm")
        {
            var tabs = new ClassicJunctionHeaderChoices(topLevel: true);
            for (int index = 0; index < 4; index++)
            {
                UiLabel tab = ClassicJunctionDisplay(ClassicJunctionTabText(index), 27);
                tab.Muted = ability ? index != 3 : index != _selections.GetValueOrDefault("junction");
                tabs.Children.Add(tab);
            }
            AddClassicJunctionSection(page, "classic-junction-top", tabs, 0, 12, 610, 54);
            return;
        }

        int category = mode == "junction-off" ? 1 : mode == "junction-auto" ? 2 : 0;
        IReadOnlyList<MenuEntry> entries = _screens[mode].Entries(this);
        float finalWidth = category == 0 ? 206 : 161;
        float progress = ClassicJunctionPreviousStage is null ? 1 : ClassicJunctionTransitionProgress;
        bool returning = ScreenId == "junction";
        float collapse = returning ? 1 - progress : progress;
        float width = 610 + (finalWidth - 610) * collapse;
        UiLabel modeLabel = ClassicJunctionDisplay(ClassicJunctionTabText(category), 27);
        modeLabel.HorizontalAlignment = UiAlignment.Center;
        UiElement categoryLabel = returning ? BuildClassicJunctionStrip(Entries, topLevel: true) : modeLabel;
        AddClassicJunctionSection(page, "classic-junction-mode", categoryLabel, 0, 12, width, 54);
        float optionsWidth = 606 - width;
        if (optionsWidth <= 0)
        {
            return;
        }
        UiElement options;
        if (!returning && ScreenId == mode)
        {
            options = BuildClassicJunctionStrip(entries);
        }
        else
        {
            int active = returning ? _selections.GetValueOrDefault(mode) : mode == "junction-options" && ScreenId is not ("junction-gf" or "junction-gf-confirm" or "gf-abilities") ? 1 : _selections.GetValueOrDefault(mode);
            var tabs = new ClassicJunctionHeaderChoices(topLevel: false);
            for (int index = 0; index < entries.Count; index++)
            {
                UiLabel option = ClassicJunctionDisplay(entries[index].Label, 27);
                option.Muted = index != active;
                tabs.Children.Add(option);
            }
            options = tabs;
        }
        AddClassicJunctionSection(page, "classic-junction-top", options, width + 4, 12, optionsWidth, 54);
    }

    private UiElement BuildClassicJunctionStrip(IReadOnlyList<MenuEntry> entries, bool topLevel = false)
    {
        ClassicJunctionHeaderChoices strip = new(topLevel);
        for (int index = 0; index < entries.Count; index++)
        {
            strip.Children.Add(ClassicJunctionChoice(entries[index], index, inlineCursor: false));
        }
        return strip;
    }

    private sealed class ClassicJunctionHeaderChoices(bool topLevel) : UiElement
    {
        private const float CursorLead = ClassicJunctionCursorSize * 1.5f + 6;
        private static readonly float[] TopLevelMinimumWidths = [136, 76, 92, 0];

        public override void Arrange(UiRect bounds)
        {
            Bounds = bounds;
            float x = bounds.X + (topLevel ? 56 : CursorLead);
            for (int index = 0; index < Children.Count; index++)
            {
                UiElement child = Children[index];
                UiSize available = new(Math.Max(0, bounds.Right - x), bounds.Height);
                UiElement text = child is UiButton ? child.Children[0] : child;
                float minimum = topLevel ? TopLevelMinimumWidths.ElementAtOrDefault(index) : 114;
                float spacing = index < Children.Count - 1 ? CursorLead : 18;
                float width = Math.Min(available.Width, Math.Max(minimum, text.Measure(available).Width + spacing));
                child.Arrange(new UiRect(x, bounds.Y, width, bounds.Height));
                x += width;
            }
        }

        protected override void DrawSelf(IUiCanvas canvas, UiTheme theme)
        {
            UiElement? focused = Children.FirstOrDefault(child => child.IsFocused);
            if (focused is not null && !focused.Bounds.IsEmpty)
            {
                theme.Pointer(canvas, focused.Bounds.X - CursorLead, focused.Bounds.Y + (focused.Bounds.Height - ClassicJunctionCursorSize) / 2, ClassicJunctionCursorSize);
            }
        }
    }

    private void BuildClassicJunctionCharacter(UiAnchorPanel page, bool showVitals = true)
    {
        UiImage portrait = Portrait(Character);
        portrait.Id = "classic-junction-portrait";
        PlaceClassicJunction(page, portrait, 32, 153, 96, 144);
        PlaceClassicJunction(page, ClassicJunctionDisplay(Character?.Name ?? "--", 30), 137, 153, 280, 39);
        if (!showVitals)
        {
            return;
        }
        PlaceClassicJunction(page, ClassicJunctionDisplay("LV", 31), 137, 202, 104, 41);
        UiStack level = new() { Orientation = UiOrientation.Horizontal, UseMeasuredSizes = true, Gap = 7 };
        level.Children.Add(ClassicJunctionDisplay(Number(Character?.Level), 31));
        if (Character?.InParty == true)
        {
            float size = ClassicJunctionFontSize(40);
            level.Children.Add(new UiImage { Id = "classic-junction-in-party", Source = new UiImageSource(UiImageKind.Icon, 214), Width = size, Height = size, VerticalAlignment = UiAlignment.Center });
        }
        PlaceClassicJunction(page, level, 270, 202, 126, 41);
        PlaceClassicJunction(page, ClassicJunctionDisplay(StatText("HP"), 31), 137, 253, 104, 41);
        if (Character is { CurrentHp: int current, MaximumHp: int maximum } person)
        {
            UiLabel health = ClassicJunctionNumber(person.HpDisplay ?? Number(current), 31);
            health.Color = HitPointColor(person);
            PlaceClassicJunction(page, health, 213, 253, 94, 41);
            PlaceClassicJunction(page, ClassicJunctionDisplay("/", 28), 315, 253, 20, 41);
            PlaceClassicJunction(page, ClassicJunctionNumber(Number(maximum), 31), 336, 253, 73, 41);
        }
        else
        {
            PlaceClassicJunction(page, ClassicJunctionDisplay(Character is null ? "--" : Hp(Character), 31), 218, 253, 200, 41);
        }
        if (Character?.JunctionRank is int rank)
        {
            PlaceClassicJunction(page, ClassicJunctionDisplay(SystemText("ff7.sheet.bracelet-rank", "Bracelet rank"), 24), 20, 299, 316, 35);
            PlaceClassicJunction(page, ClassicJunctionNumber(Number(rank), 24), 336, 299, 73, 35);
        }
        PlaceExperience(SystemText("ui.buildjunction.label.current.exp", "Current EXP"), Character?.Experience, 340);
        PlaceExperience(SystemText("ui.buildjunction.label.next.level", "Next LEVEL"), Character?.NextLevelExperience, 377);

        void PlaceExperience(string caption, long? value, float y)
        {
            PlaceClassicJunction(page, ClassicJunctionDisplay(caption, 27), 20, y, 254, 35);
            string amount = FormatSystemText("ui.buildjunction.label.p.template", "{0}p", Number(value));
            PlaceClassicJunction(page, ClassicJunctionNumber(amount, 27), 278, y, 136, 35);
        }
    }

    private void BuildClassicJunctionCommands(UiAnchorPanel page)
    {
        string[] commands = Character?.Commands.Take(4).ToArray() ?? [];
        IReadOnlyList<MenuEntry> entries = commands.Select((command, index) => new MenuEntry(index.ToString(), command, "")).ToArray();
        AddClassicJunctionSection(page, "classic-junction-commands", BuildClassicJunctionRows(entries, 0, 4, interactive: false, fontSize: 28), 615, 150, 210, 192, SystemText("ui.buildjunction.panel.command", "COMMAND"));
    }

    private void BuildClassicJunctionGuardianForces(UiAnchorPanel page)
    {
        bool picking = ScreenId == "junction-gf";
        IReadOnlyList<MenuEntry> entries = picking ? Entries : _screens["junction-gf"].Entries(this);
        int selected = Math.Clamp(picking ? SelectedIndex : _selections.GetValueOrDefault("junction-gf"), 0, Math.Max(0, entries.Count - 1));
        MenuGuardianForce[] junctioned = Data.GuardianForces.Where(force => Character?.GuardianForceIds.Contains(force.Id) == true).ToArray();
        int columns = junctioned.Length > 16 ? 3 : 2;
        int rows = Math.Max(8, (junctioned.Length + columns - 1) / columns);
        var equipped = Grid(Enumerable.Repeat(1f, rows).ToArray(), Enumerable.Repeat(1f, columns).ToArray(), 1);
        for (int index = 0; index < junctioned.Length; index++)
        {
            Place(equipped, ClassicJunctionDisplay(junctioned[index].Name, columns == 2 ? 27 : 18), index % rows, index / rows);
        }
        AddClassicJunctionSection(page, "classic-junction-gf", equipped, 0, 141, 440, 282);

        const int pageSize = ClassicJunctionGuardianForcePageSize;
        int start = selected / pageSize * pageSize;
        var available = Grid([4, 1], [1], 0);
        Place(available, BuildClassicJunctionRows(entries, start, pageSize, picking), 0);
        Place(available, BuildClassicJunctionPageControls(start, pageSize, entries.Count, picking), 1);
        AddClassicJunctionSection(page, "classic-junction-gf-available", available, 440, 149, 385, 193, ClassicJunctionText(48, SystemText("ui.register.entry.help.gf", "GF")));
        MenuGuardianForce? selectedForce = Data.GuardianForces.FirstOrDefault(force => force.Id == entries.ElementAtOrDefault(selected)?.Id);
        string owner = selectedForce is not null && GuardianForceOwner(selectedForce.Id) is { } partyMember ? ClassicJunctionOwnerText(partyMember.Name) : "";
        AddClassicJunctionSection(page, "classic-junction-gf-owner", ClassicJunctionDisplay(owner, 26), 440, 345, 385, 66);
        if (picking && BuildGuardianForceElementalDefense(selectedForce, compact: true) is { } elementalDefense)
        {
            AddClassicJunctionSection(page, "classic-junction-gf-elemental-defense", elementalDefense, 525, 414, 315, 216, ElementalDefenseTitle());
        }
    }

    private void BuildClassicJunctionGuardianInspection(UiAnchorPanel page)
    {
        MenuAbilityChoice[] learned = GuardianForce?.LearningChoices.Where(ability => ability.Learned).ToArray() ?? [];
        int columns = learned.Length <= 22 ? 2 : 3;
        int rowsPerColumn = Math.Max(11, (learned.Length + columns - 1) / columns);
        var grid = Grid(Enumerable.Repeat(1f, rowsPerColumn).ToArray(), Enumerable.Repeat(1f, columns).ToArray(), 3);
        for (int index = 0; index < learned.Length; index++)
        {
            MenuAbilityChoice ability = learned[index];
            Place(grid, ClassicJunctionRow(ability.Name, ability.Icon, null), index % rowsPerColumn, index / rowsPerColumn);
        }
        string title = GuardianForce?.Name ?? SystemText("ui.buildnativeguardianforce.label.abilities", "Abilities");
        UiElement? elementalDefense = BuildGuardianForceElementalDefense(GuardianForce, compact: true);
        AddClassicJunctionSection(page, "gf-abilities-panel", grid, 0, 150, elementalDefense is null ? 840 : 600, 480, title);
        if (elementalDefense is not null)
        {
            AddClassicJunctionSection(page, "classic-junction-gf-elemental-defense", elementalDefense, 603, 150, 237, 199, ElementalDefenseTitle());
        }
    }

    private void BuildClassicJunctionConfirmation(UiAnchorPanel page)
    {
        var dialog = Grid([1.3f, 1], [1], 3);
        string? removal = ScreenId == "junction-off-confirm" ? _screens["junction-off"].Entries(this).ElementAtOrDefault(_selections.GetValueOrDefault("junction-off"))?.Id : null;
        string prompt = removal switch
        {
            "magic" => ClassicJunctionText(72, CurrentScreen.Help),
            "all" => ClassicJunctionText(70, CurrentScreen.Help),
            _ when ScreenId == "junction-hp-confirm" => ClassicJunctionGeneralText(116, CurrentScreen.Help),
            _ => CurrentScreen.Help
        };
        Place(dialog, ClassicJunctionDisplay(prompt, 26, UiTextFlow.Wrap), 0);
        Place(dialog, BuildClassicJunctionRows(Entries, 0, Math.Max(1, Entries.Count)), 1);
        (float left, float width) = removal switch
        {
            "magic" => (180, 477),
            "all" => (170, 583),
            _ when ScreenId == "junction-hp-confirm" => (280, 367),
            _ => (172, 496)
        };
        AddClassicJunctionSection(page, "classic-junction-confirmation", dialog, left, 174, width, 216);
        UiImage notice = new() { Id = "classic-junction-notice", Source = new UiImageSource(UiImageKind.Icon, 86) };
        PlaceClassicJunction(page, notice, left + 10, 164, 92, 23);
    }

    private UiElement BuildClassicJunctionRows(IReadOnlyList<MenuEntry> entries, int start, int count, bool interactive = true, float fontSize = 26, bool reserveCursorSpace = false)
    {
        var rows = Grid(Enumerable.Repeat(1f, count).ToArray(), [1], 0);
        for (int index = start; index < Math.Min(entries.Count, start + count); index++)
        {
            MenuEntry entry = entries[index];
            UiElement row = ClassicJunctionRow(entry.Label, EntryImage(entry), null, muted: !entry.Enabled, fontSize: fontSize);
            if (!interactive)
            {
                row.Margin = new UiThickness(reserveCursorSpace ? ClassicJunctionCursorInset : 8, 0, 4, 0);
            }
            Place(rows, interactive ? ClassicJunctionChoice(entry, index, row) : row, index - start);
        }
        return rows;
    }

    private UiButton ClassicJunctionChoice(MenuEntry entry, int index, UiElement? content = null, Action<bool>? select = null, string? id = null, bool inlineCursor = true)
    {
        void Choose(bool confirm)
        {
            if (select is null)
            {
                SelectClassicJunctionEntry(index, confirm);
            }
            else
            {
                select(confirm);
            }
        }

        UiButton button = new()
        {
            Id = id ?? ClassicJunctionChoiceId(index),
            FontSize = ClassicJunctionFontSize(22),
            PointerSize = 0,
            TextInset = 0,
            DrawBackground = false,
            HighlightSelection = false,
            SuppressSelection = true,
            Click = () => Choose(true),
            Hover = () => Choose(false)
        };
        // Unavailable native choices can own the cursor. The action gate still rejects confirmation.
        if (content is null)
        {
            UiLabel label = ClassicJunctionDisplay(entry.Label, 27);
            label.Muted = !entry.Enabled;
            content = label;
        }
        if (inlineCursor)
        {
            content.Margin = new UiThickness(ClassicJunctionCursorInset, 0, 4, 0);
            button.Children.Add(new ClassicJunctionCursor(button));
        }
        button.Children.Add(content);
        return button;
    }

    private sealed class ClassicJunctionCursor(UiButton button) : UiElement
    {
        public override UiElement? HitTest(float x, float y) => null;

        protected override void DrawSelf(IUiCanvas canvas, UiTheme theme)
        {
            if (button.IsFocused)
            {
                theme.Pointer(canvas, Bounds.X, Bounds.Y + (Bounds.Height - ClassicJunctionCursorSize) / 2, ClassicJunctionCursorSize);
            }
        }
    }

    private static string ClassicJunctionChoiceId(int index) => $"classic-junction-choice-{index}";

    private UiElement ClassicJunctionRow(string text, UiImageSource? icon, string? value, bool muted = false, float fontSize = 26, bool fitText = false)
    {
        var row = Grid([1], value is null ? [1] : [3, 1], 4);
        int textColumn = icon is null ? 0 : 1;
        if (icon is { } source)
        {
            float size = ClassicJunctionFontSize(fontSize * 1.5f);
            row.ColumnDefinitions.Insert(0, UiGridLength.Pixel(size));
            Place(row, new UiImage { Source = source, Width = size, Height = size, HorizontalAlignment = UiAlignment.Center, VerticalAlignment = UiAlignment.Center }, 0);
        }
        UiLabel label = ClassicJunctionDisplay(text, fontSize);
        label.Muted = muted;
        Place(row, fitText ? new ClassicJunctionFittedLabel(label) : label, 0, textColumn);
        if (value is not null)
        {
            UiLabel valueLabel = ClassicJunctionNumber(value, fontSize);
            valueLabel.Muted = muted;
            Place(row, valueLabel, 0, textColumn + 1);
        }
        return row;
    }

    private UiLabel ClassicJunctionDisplay(string text, float size, UiTextFlow flow = UiTextFlow.SingleLine)
    {
        return new UiLabel { Text = text, FontSize = ClassicJunctionFontSize(size), VerticalTextAlignment = UiAlignment.Center, TextFlow = flow };
    }

    private UiLabel ClassicJunctionNumber(string text, float size)
    {
        UiLabel number = ClassicJunctionDisplay(text, size);
        number.HorizontalAlignment = UiAlignment.End;
        return number;
    }

    private float ClassicJunctionFontSize(float size) => size * Math.Min(TextScale, 1.4f);

    private void AddClassicJunctionSection(UiAnchorPanel page, string id, UiElement content, float x, float y, float width, float height, string? caption = null)
    {
        UiPanel section = new() { Id = id, Caption = caption, Padding = new UiThickness(8, 3), CaptionHeight = 12, CaptionFontSize = ClassicJunctionFontSize(14) };
        section.Children.Add(content);
        PlaceClassicJunction(page, section, x, y, width, height);
    }

    private static void PlaceClassicJunction(UiAnchorPanel page, UiElement element, float x, float y, float width, float height)
    {
        element.Anchors = new UiAnchors(x / ClassicJunctionContentWidth, y / ClassicJunctionContentHeight, (x + width) / ClassicJunctionContentWidth, (y + height) / ClassicJunctionContentHeight);
        page.Children.Add(element);
    }
}
