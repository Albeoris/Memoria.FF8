using Memoria.FF8.Runtime;
using Memoria.FF8.Ui;

namespace Memoria.FF8.GameUi;

public sealed partial class MenuController
{
    private UiElement BuildStatusOverview(IReadOnlyList<MenuEntry> entries)
    {
        UiStack choices = new() { UseMeasuredSizes = true, Gap = 14 * TextScale, VerticalAlignment = UiAlignment.Center };
        for (int index = 0; index < entries.Count; index++)
        {
            int selected = index;
            MenuEntry entry = entries[index];
            string summary = StatusOverviewSummary(entry.Id);
            UiStack text = new() { UseMeasuredSizes = true, Gap = 3 * TextScale, Margin = new UiThickness(28 * TextScale, 8 * TextScale, 8 * TextScale, 8 * TextScale) };
            text.Children.Add(Label(entry.Label, 28, UiTextFlow.Wrap));
            if (!string.IsNullOrEmpty(summary))
            {
                text.Children.Add(Label(summary, 21, UiTextFlow.Wrap));
            }
            UiButton button = StatusEntryButton(entry, selected, entries.Count);
            button.Children.Add(text);
            choices.Children.Add(new StatusOverviewChoice(button, text));
        }
        return StatusContentScroll(choices);
    }

    private string StatusOverviewSummary(string destination)
    {
        if (destination == "status-limit")
        {
            return MenuCatalog.StatusLimitTitle(this);
        }
        if (Character is not { } character)
        {
            return "";
        }
        List<string> parts = [];
        if (destination == "status-stats")
        {
            foreach (string key in new[] { "Str", "Mag" })
            {
                if (character.Stats.TryGetValue(key, out int value))
                {
                    parts.Add($"{StatText(key)} {value}");
                }
            }
            if (character.MaximumHp is int hp)
            {
                parts.Add($"{StatText("HP")} {hp}");
            }
        }
        else if (destination == "status-info")
        {
            parts.Add(character.Weapon);
            parts.AddRange(StatusEquippedValues(character.Commands, character.CommandIds, commands: true));
        }
        return string.Join(" · ", parts.Where(value => !string.IsNullOrEmpty(value)));
    }

    private UiElement BuildStatusStats()
    {
        string[] keys = ["HP", "Str", "Vit", "Mag", "Spr", "Spd", "Luck", "Eva", "Hit"];
        var stats = Grid(Enumerable.Repeat(1f, keys.Length + 1).ToArray(), [1, 0.6f, 1.8f], 6 * TextScale);
        stats.Id = "status-stat-table";
        for (int index = 0; index < stats.RowDefinitions.Count; index++)
        {
            stats.RowDefinitions[index] = UiGridLength.Auto;
        }
        Place(stats, Label(SystemText("status.stats.attribute", "Attribute"), 22, UiTextFlow.Wrap), 0);
        UiLabel valueHeading = Label(SystemText("status.stats.value", "Value"), 22, UiTextFlow.Wrap);
        valueHeading.HorizontalAlignment = UiAlignment.End;
        Place(stats, valueHeading, 0, 1);
        UiLabel junctionHeading = Label(SystemText("status.stats.junction", "Junction"), 22, UiTextFlow.Wrap);
        junctionHeading.Margin = new UiThickness(14 * TextScale, 0, 0, 0);
        Place(stats, junctionHeading, 0, 2);
        for (int index = 0; index < keys.Length; index++)
        {
            string key = keys[index];
            Place(stats, Label(StatText(key), 22, UiTextFlow.Wrap), index + 1);
            int? value = StatusStatValue(key);
            UiLabel valueLabel = Label(value.HasValue ? value.Value.ToString() + (key is "Eva" or "Hit" ? "%" : "") : "--", 24);
            valueLabel.HorizontalAlignment = UiAlignment.End;
            Place(stats, valueLabel, index + 1, 1);
            UiLabel junctionLabel = Label(StatusJunctionText(key), 22, UiTextFlow.Wrap);
            junctionLabel.Margin = junctionHeading.Margin;
            Place(stats, junctionLabel, index + 1, 2);
        }
        return StatusContentScroll(new StatusStatsTable(stats) { VerticalAlignment = UiAlignment.Center });
    }

    private int? StatusStatValue(string key)
    {
        if (key == "HP" && Character?.MaximumHp is int hp)
        {
            return hp;
        }
        if (Character?.Stats.TryGetValue(key, out int value) == true)
        {
            return value;
        }
        return null;
    }

    private string StatusJunctionText(string key)
    {
        if (Character?.Junctions.TryGetValue(key, out string? junction) == true)
        {
            return junction;
        }
        if (Character?.JunctionIds.GetValueOrDefault(key) == "0")
        {
            return SystemText("status.stats.no-junction", "None");
        }
        return SystemText("status.stats.unknown", "Unknown");
    }

    private UiElement BuildStatusInformation()
    {
        UiStack rows = new() { UseMeasuredSizes = true, Gap = 14 * TextScale };
        UiElement weapon = Label(Character?.Weapon ?? "--", 25, UiTextFlow.Wrap);
        weapon.Id = "status-weapon";
        rows.Children.Add(weapon);
        rows.Children.Add(Label(FormatSystemText("ui.buildnativestatus.details.current.exp", "Current EXP    {0}", Number(Character?.Experience)), 23, UiTextFlow.Wrap));
        rows.Children.Add(Label(FormatSystemText("ui.buildnativestatus.details.next.level", "Next LEVEL    {0}", Number(Character?.NextLevelExperience)), 23, UiTextFlow.Wrap));
        rows.Children.Add(Label(Character?.Conditions.Count > 0 ? string.Join(" / ", Character.Conditions) : SystemText("status.conditions.none", "No conditions"), 23, UiTextFlow.Wrap));
        AddStatusInformationSection(rows, SystemText("ui.buildnativestatus.panel.command", "COMMAND"), Character?.Commands, Character?.CommandIds, commands: true);
        AddStatusInformationSection(rows, SystemText("ui.buildnativestatus.panel.ability", "ABILITY"), Character?.Abilities, Character?.AbilityIds, commands: false);
        return StatusContentScroll(rows);
    }

    private void AddStatusInformationSection(UiStack rows, string title, IReadOnlyList<string>? values, IReadOnlyList<string>? slots, bool commands)
    {
        UiStack section = new() { UseMeasuredSizes = true, Gap = 2 * TextScale };
        section.Children.Add(Label(title, 20, UiTextFlow.Wrap));
        IReadOnlyList<string> equipped = StatusEquippedValues(values, slots, commands);
        string empty = slots is { Count: > 0 } ? SystemText("status.equipment.none", "None equipped") : SystemText("status.stats.unknown", "Unknown");
        section.Children.Add(Label(equipped.Count > 0 ? string.Join(" / ", equipped) : empty, 23, UiTextFlow.Wrap));
        rows.Children.Add(section);
    }

    private static IReadOnlyList<string> StatusEquippedValues(IReadOnlyList<string>? values, IReadOnlyList<string>? slots, bool commands)
    {
        if (values is null)
        {
            return [];
        }
        if (slots is null)
        {
            return values;
        }
        int offset = commands && values.Count == slots.Count + 1 ? 1 : 0;
        bool mapped = commands ? offset == 1 : slots.Count >= values.Count;
        List<string> equipped = [];
        for (int index = 0; index < values.Count; index++)
        {
            if (mapped && index >= offset && slots[index - offset] == "0")
            {
                continue;
            }
            equipped.Add(values[index]);
        }
        return equipped;
    }

    private static UiScrollPanel StatusContentScroll(UiElement content)
    {
        UiScrollPanel scroll = new() { Id = "status-content-scroll", MeasureContent = true };
        scroll.Children.Add(content);
        return scroll;
    }

    private bool NavigateStatusContent(MenuInput input)
    {
        if (ScreenId is not ("status-stats" or "status-info") || input is not (MenuInput.Up or MenuInput.Down or MenuInput.Confirm))
        {
            return false;
        }
        UiView view = BuildView();
        UiScrollPanel? scroll = FocusableDescendants(view.Root).OfType<UiScrollPanel>().FirstOrDefault(element => element.Id == "status-content-scroll");
        if (scroll is null)
        {
            return false;
        }
        view.Focus(scroll);
        if (input != MenuInput.Confirm)
        {
            scroll.ScrollBy((input == MenuInput.Up ? -1 : 1) * 44 * TextScale);
        }
        return true;
    }

    private bool HandleStatusContentWheel(int x, int y, int delta)
    {
        if (!ScreenId.StartsWith("status", StringComparison.Ordinal))
        {
            return false;
        }
        UiView view = BuildView();
        (float pointX, float pointY) = view.ToDesignPoint(x, y);
        UiScrollPanel? scroll = FocusableDescendants(view.Root).OfType<UiScrollPanel>().FirstOrDefault(element => element.Bounds.Contains(pointX, pointY));
        if (scroll is not null)
        {
            scroll.ScrollBy(-delta / 120f * 66 * TextScale);
            return true;
        }
        UiColumnPicker? picker = DescendantsStatusContent(view.Root).OfType<UiColumnPicker>().FirstOrDefault(element => element.Bounds.Contains(pointX, pointY));
        if (picker is not null)
        {
            view.Focus(picker.Children.ElementAtOrDefault(SelectedIndex));
            view.Key(delta > 0 ? UiKey.Up : UiKey.Down);
        }
        return true;
    }

    private static IEnumerable<UiElement> DescendantsStatusContent(UiElement element)
    {
        yield return element;
        foreach (UiElement child in element.Children)
        {
            foreach (UiElement descendant in DescendantsStatusContent(child))
            {
                yield return descendant;
            }
        }
    }

    private UiButton StatusEntryButton(MenuEntry entry, int selected, int count)
    {
        UiButton button = new() { Id = entry.Id, DrawBackground = false, HighlightSelection = true, PointerSize = 20 * TextScale, Click = () => Activate(selected) };
        void SelectEntry()
        {
            if (SelectedIndex != selected)
            {
                Message = "";
                Select(selected, count);
            }
        }
        button.Hover = SelectEntry;
        button.FocusChanged = focused =>
        {
            if (focused)
            {
                SelectEntry();
            }
        };
        return button;
    }

    private sealed class StatusOverviewChoice : UiElement
    {
        private readonly UiButton button;
        private readonly UiStack text;

        public StatusOverviewChoice(UiButton button, UiStack text)
        {
            this.button = button;
            this.text = text;
            Children.Add(button);
        }

        public override UiSize Measure(UiSize available)
        {
            UiSize content = text.Measure(new UiSize(Math.Max(0, available.Width - text.Margin.Horizontal), available.Height));
            return ResolveDesiredSize(content.Width + text.Margin.Horizontal, content.Height + text.Margin.Vertical, available);
        }

        public override void Arrange(UiRect bounds)
        {
            Bounds = bounds;
            button.Arrange(bounds);
        }

        protected override void DrawSelf(IUiCanvas canvas, UiTheme theme)
        {
            canvas.Line(Bounds.X, Bounds.Bottom - 1, Bounds.Right, Bounds.Bottom - 1, theme.BorderLight with { A = 55 }, 1);
        }
    }

    private sealed class StatusStatsTable : UiElement
    {
        private readonly UiGrid table;

        public StatusStatsTable(UiGrid table)
        {
            this.table = table;
            Children.Add(table);
        }

        protected override void DrawSelf(IUiCanvas canvas, UiTheme theme)
        {
            foreach (int row in new[] { 0, 1 })
            {
                float y = table.Children.Where(child => child.GridRow == row).Max(child => child.Bounds.Bottom) + table.Gap / 2;
                canvas.Line(Bounds.X, y, Bounds.Right, y, theme.BorderLight with { A = 65 }, 1);
            }
        }
    }

    private UiElement BuildStatusTechniques(IReadOnlyList<MenuEntry> entries)
    {
        MenuCharacter? angelo = ScreenId == "status-angelo" && !IsDemo ? MenuCatalog.LimitCharacter(this, BattleLimitFamily.Combine) : null;
        BattleLimitFamily? family = MenuCatalog.LimitFamilyForScreen(ScreenId);
        MenuCharacter? source = angelo ?? MenuCatalog.LimitCharacter(this, family);
        Dictionary<string, MenuLimitMove> moves = new(StringComparer.Ordinal);
        foreach (MenuLimitMove move in source?.LimitMoves ?? [])
        {
            moves.TryAdd(move.Id, move);
        }
        bool quantities = angelo is not null || source?.LimitMoves.Any(move => move.Stock.HasValue) == true;
        UiColumnPicker picker = new()
        {
            Id = angelo is null ? "status-techniques" : "angelo-abilities",
            InitialIndex = SelectedIndex,
            MaximumRows = Math.Min(4, Math.Max(1, entries.Count)),
            FitAllColumns = true,
            MinimumRowHeight = 28 * TextScale,
            StretchColumns = true,
            RowHeight = 48 * TextScale,
            ColumnGap = 8 * TextScale,
            HorizontalPadding = 8 * TextScale,
            NameQuantityGap = quantities ? 8 * TextScale : 0,
            ImageSize = 20 * TextScale,
            ImageNameGap = 6 * TextScale,
            ItemTextColor = angelo is null ? null : index => index < entries.Count ? AngeloLearnedAbilityColor(entries[index].Id) : null
        };
        for (int index = 0; index < entries.Count; index++)
        {
            int selected = index;
            MenuEntry entry = entries[index];
            UiButton row = StatusEntryButton(entry, selected, entries.Count);
            MenuLimitMove? move = moves.GetValueOrDefault(entry.Id);
            string quantity = StatusTechniqueQuantity(move, angelo is not null);
            UiLabel name = Label(move?.Name ?? entry.Label, 22);
            name.Muted = !entry.Enabled;
            UiImage? icon = move?.IsLearning == true ? new UiImage { Source = new UiImageSource(UiImageKind.Icon, 207) } : null;
            picker.Add(row, name, Label(quantity, 20), icon);
        }
        if (entries.Count == 0 || source is null || family is not (BattleLimitFamily.BlueMagic or BattleLimitFamily.Duel or BattleLimitFamily.Slot or BattleLimitFamily.Combine))
        {
            return picker;
        }
        int learned = MenuCatalog.VisibleLimitMoves(this, source).Count(move => move.Learned == true);
        UiLabel count = Label(FormatSystemText("status.limit.learned-count", "{0} learned", learned), 20, UiTextFlow.Wrap);
        count.Id = "status-learned-count";
        UiGrid body = new() { Columns = 1, Gap = 10 * TextScale };
        body.RowDefinitions.Add(UiGridLength.Auto);
        body.RowDefinitions.Add(UiGridLength.Star());
        Place(body, count, 0);
        Place(body, picker, 1);
        return body;
    }

    private string StatusTechniqueQuantity(MenuLimitMove? move, bool training)
    {
        if (move is null)
        {
            return "";
        }
        if (!training)
        {
            return move.Stock?.ToString() ?? "";
        }
        if (move.Learned == true)
        {
            return SystemText("guardian.learning.complete", "Complete!");
        }
        if (move.TrainingProgress is int progress)
        {
            string marker = move.IsLearning ? SystemText("guardian.learning.active", " · Learning") : "";
            return $"{progress * 100 / 64}%{marker}";
        }
        return "?";
    }
}
