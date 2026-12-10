using Memoria.FF8.Ui;

namespace Memoria.FF8.GameUi;

public sealed partial class MenuController
{
    private string pendingAngeloOwner = "";

    private bool PendingAngeloIsValid()
    {
        return Character?.Id == pendingAngeloOwner && (IsDemo || Data.SupportedActions.Contains("angelo-learn") && MenuCatalog.VisibleLimitMoves(this, MenuCatalog.LimitCharacter(this, "Combine")).Any(move => move.Id == PendingAngeloMove && move.Learned == true));
    }

    private void RefreshStatusSelection(string? selected, int previousIndex)
    {
        if (ScreenId == "status-angelo-warning" && !PendingAngeloIsValid() || MenuCatalog.LimitFamilyForScreen(ScreenId) is not null && !MenuCatalog.HasStatusRoute(this, ScreenId))
        {
            ReconcileStatusSubject();
            return;
        }
        int index = Entries.ToList().FindIndex(entry => entry.Id == selected);
        _selections[ScreenId] = index >= 0 ? index : Math.Clamp(previousIndex, 0, Math.Max(0, Entries.Count - 1));
    }

    private void ReconcileStatusSubject()
    {
        if (!ScreenId.StartsWith("status", StringComparison.Ordinal))
        {
            return;
        }
        Message = "";
        PendingAngeloMove = "";
        pendingAngeloOwner = "";
        if (ScreenId == "status-angelo-warning" || MenuCatalog.LimitFamilyForScreen(ScreenId) is not null && !MenuCatalog.HasStatusRoute(this, ScreenId))
        {
            while (_history.Count > 0 && _history.Peek().StartsWith("status-", StringComparison.Ordinal) && _history.Peek() != "status-limit")
            {
                _history.Pop();
            }
            if (_history.Count > 0 && _history.Peek() == "status-limit")
            {
                _history.Pop();
            }
            ScreenId = "status-limit";
            ScreenOpened?.Invoke(ScreenId);
        }
        _selections[ScreenId] = Math.Clamp(SelectedIndex, 0, Math.Max(0, Entries.Count - 1));
    }

    private UiElement BuildNativeStatus()
    {
        bool root = ScreenId == "status";
        bool stats = ScreenId == "status-stats";
        bool information = ScreenId == "status-info";
        string title = root ? SystemText("ui.buildnativestatus.nativecollectionpage.status", "Status") : stats ? SystemText("ui.register.entry.help.stats", "Stats") : information ? SystemText("ui.register.entry.help.information", "Information") : MenuCatalog.StatusPageTitle(this);
        var page = new UiGrid { Columns = 1, Gap = 8 };
        page.RowDefinitions.Add(UiGridLength.Auto);
        page.RowDefinitions.Add(UiGridLength.Pixel(56));
        page.RowDefinitions.Add(UiGridLength.Star());
        string help = Message.Length > 0 ? Message : ScreenId == "status-angel-wing" ? string.Join("\n", MenuCatalog.AngelWingDetails(this)) : SelectedEntry?.Help ?? SystemText("status.help.browse", "View recorded character information.");
        if (Message.Length == 0 && SelectedEntry is null)
        {
            help = stats ? SystemText("ui.register.entry.help.view.stats.and.equipped.junctions", "View stats and equipped junctions.") : information ? SystemText("ui.register.entry.help.weapon.experience.and.conditions", "Weapon, experience and conditions.") : ScreenId == "status-angel-wing" ? help : SystemText("status.limit.no-known-techniques", "No known techniques.");
        }
        if (ScreenId == "status-angelo-warning")
        {
            help = CurrentScreen.Help + "\n" + help;
        }
        UiLabel description = Label(help, 21, UiTextFlow.Wrap);
        description.Id = "status-help";
        UiScrollPanel helpScroll = new() { Id = "status-help-scroll", MeasureContent = true };
        helpScroll.Children.Add(description);
        UiPanel helpPanel = Panel(SystemText("ui.nativecollectionpage.panel.help", "HELP"), helpScroll);
        UiLabel titleLabel = Label(title, 27, UiTextFlow.Wrap);
        titleLabel.Id = "status-title";
        UiLabel[] referenceTitles =
        [
            Label(SystemText("ui.buildnativestatus.nativecollectionpage.status", "Status"), 27),
            Label(SystemText("ui.register.entry.help.stats", "Stats"), 27),
            Label(SystemText("ui.register.entry.help.information", "Information"), 27),
            Label(SystemText("ui.buildnativestatus.panel.limit.break", "Limit Break"), 27)
        ];
        Place(page, new StatusHeader(helpPanel, Panel(null, titleLabel), titleLabel, referenceTitles, Math.Max(84, 72 * TextScale)), 0);
        Place(page, BuildStatusIdentity(), 1);
        if (root)
        {
            var body = Grid([1, 5], [1.1f, 1], 8);
            Place(body, NativePageCommands(true, 34, 23), 0, 0, 1, 2);
            Place(body, BuildStatusStats(), 1);
            Place(body, BuildStatusInformation(), 1, 1);
            Place(page, body, 2);
        }
        else if (stats)
        {
            Place(page, BuildStatusStats(), 2);
        }
        else if (information)
        {
            Place(page, BuildStatusInformation(), 2);
        }
        else
        {
            Place(page, BuildStatusTechniques(), 2);
        }
        return page;
    }

    private UiElement BuildStatusIdentity()
    {
        bool angelo = ScreenId == "status-angelo" && MenuCatalog.VisibleLimitMoves(this, MenuCatalog.LimitCharacter(this, "Combine")).Any();
        var identity = Grid([1], angelo ? [0.55f, 2, 1.4f, 0.6f] : [0.55f, 2, 1.4f], 10);
        Place(identity, Portrait(Character), 0);
        Place(identity, Label(Character?.Name ?? "--", 25), 0, 1);
        Place(identity, Label(FormatSystemText("status.identity.level-hp", "Lv {0}   HP {1}", Number(Character?.Level), Character is null ? "--" : Hp(Character)), 22), 0, 2);
        if (angelo)
        {
            Place(identity, Artwork(UiImageKind.AngeloPortrait, 0), 0, 3);
        }
        return identity;
    }

    private UiElement BuildStatusStats()
    {
        string[] keys = ["HP", "Str", "Vit", "Mag", "Spr", "Spd", "Luck", "Eva", "Hit"];
        var stats = Grid(Enumerable.Repeat(1f, keys.Length + 1).ToArray(), [1, 0.6f, 1.8f], 3);
        Place(stats, Label(SystemText("status.stats.attribute", "Attribute"), 22), 0);
        Place(stats, Label(SystemText("status.stats.value", "Value"), 22), 0, 1);
        Place(stats, Label(SystemText("status.stats.junction", "Junction"), 22), 0, 2);
        for (int index = 0; index < keys.Length; index++)
        {
            string key = keys[index];
            Place(stats, Label(StatText(key), 24), index + 1);
            Place(stats, Label(key == "HP" && Character?.MaximumHp is int hp ? hp.ToString() : Character?.Stats.TryGetValue(key, out int value) == true ? value.ToString() : "--", 24), index + 1, 1);
            Place(stats, Label(Character?.Junctions.TryGetValue(key, out string? junction) == true ? junction : Character?.JunctionIds.GetValueOrDefault(key) == "0" ? SystemText("status.stats.no-junction", "None") : SystemText("status.stats.unknown", "Unknown"), 22), index + 1, 2);
        }
        return Panel(SystemText("ui.register.entry.help.stats", "Stats"), stats);
    }

    private UiElement BuildStatusInformation()
    {
        var rows = Grid([1, 1, 1, 1, 1.5f, 1.5f], [1], 5);
        UiPanel weapon = Panel(null, Label(Character?.Weapon ?? "--", 25));
        weapon.Id = "status-weapon";
        Place(rows, weapon, 0);
        Place(rows, Label(FormatSystemText("ui.buildnativestatus.details.current.exp", "Current EXP    {0}", Number(Character?.Experience)), 23), 1);
        Place(rows, Label(FormatSystemText("ui.buildnativestatus.details.next.level", "Next LEVEL    {0}", Number(Character?.NextLevelExperience)), 23), 2);
        Place(rows, Label(Character?.Conditions.Count > 0 ? string.Join(" / ", Character.Conditions) : SystemText("status.conditions.none", "No conditions"), 23, UiTextFlow.Wrap), 3);
        Place(rows, Panel(SystemText("ui.buildnativestatus.panel.ability", "ABILITY"), Label(Character is null ? "--" : string.Join(" / ", Character.Abilities), 22, UiTextFlow.Wrap)), 4);
        Place(rows, Panel(SystemText("ui.buildnativestatus.panel.command", "COMMAND"), Label(Character is null ? "--" : string.Join(" / ", Character.Commands.Take(4)), 22, UiTextFlow.Wrap)), 5);
        return Panel(SystemText("ui.register.entry.help.information", "Information"), rows);
    }

    private UiElement BuildStatusTechniques()
    {
        IReadOnlyList<MenuEntry> entries = Entries;
        MenuCharacter? angelo = ScreenId == "status-angelo" && !IsDemo ? MenuCatalog.LimitCharacter(this, "Combine") : null;
        UiColumnPicker picker = new()
        {
            Id = angelo is null ? "status-techniques" : "angelo-abilities",
            InitialIndex = SelectedIndex,
            MaximumRows = entries.Count > 8 ? Math.Min(8, (entries.Count + 1) / 2) : Math.Max(1, entries.Count),
            StretchColumns = true,
            RowHeight = 36 * TextScale,
            ColumnGap = 24 * TextScale,
            HorizontalPadding = 35 * TextScale,
            NameQuantityGap = 12 * TextScale,
            ImageSize = 20 * TextScale,
            ImageNameGap = 6 * TextScale,
            ItemTextColor = angelo is null ? null : index => index < entries.Count ? AngeloLearnedAbilityColor(entries[index].Id) : null
        };
        for (int index = 0; index < entries.Count; index++)
        {
            int selected = index;
            MenuEntry entry = entries[index];
            UiButton row = new() { Id = entry.Id, DrawBackground = false, HighlightSelection = false, PointerSize = 20 * TextScale, Click = () => Activate(selected) };
            void SelectMove()
            {
                if (SelectedIndex != selected)
                {
                    Message = "";
                    Select(selected, entries.Count);
                }
            }
            row.Hover = SelectMove;
            row.FocusChanged = focused =>
            {
                if (focused)
                {
                    SelectMove();
                }
            };
            MenuCharacter? source = angelo ?? MenuCatalog.LimitCharacter(this, MenuCatalog.LimitFamilyForScreen(ScreenId) ?? "");
            MenuLimitMove? move = source?.LimitMoves.FirstOrDefault(move => move.Id == entry.Id);
            string quantity = angelo is null ? move?.Stock?.ToString() ?? "" : move is null ? "" : move.Learned == true ? SystemText("guardian.learning.complete", "Complete!") : move.TrainingProgress is int progress ? $"{progress * 100 / 64}%{(move.IsLearning ? SystemText("guardian.learning.active", " · Learning") : "")}" : "?";
            UiLabel name = Label(move?.Name ?? entry.Label, 24);
            name.Muted = !entry.Enabled;
            UiImage? icon = move?.IsLearning == true ? new UiImage { Source = new UiImageSource(UiImageKind.Icon, 207) } : null;
            picker.Add(row, name, Label(quantity, 22), icon);
        }
        return picker;
    }
    private sealed class StatusHeader : UiElement
    {
        private readonly UiPanel help;
        private readonly UiPanel title;
        private readonly UiLabel titleText;
        private readonly UiLabel[] referenceTitles;
        private readonly float minimumHeight;
        private const float Gap = 6;

        public StatusHeader(UiPanel help, UiPanel title, UiLabel titleText, UiLabel[] referenceTitles, float minimumHeight)
        {
            this.help = help;
            this.title = title;
            this.titleText = titleText;
            this.referenceTitles = referenceTitles;
            this.minimumHeight = minimumHeight;
            Children.Add(help);
            Children.Add(title);
            foreach (UiLabel reference in referenceTitles)
            {
                reference.Visible = false;
                Children.Add(reference);
            }
        }

        private float TitleWidth(float width)
        {
            float natural = referenceTitles.Append(titleText).Max(label => label.Measure(new UiSize(float.PositiveInfinity, float.PositiveInfinity)).Width);
            return Math.Clamp(MathF.Ceiling(natural + title.Padding.Horizontal), Math.Max(0, width - Gap) / 4, Math.Max(0, width - Gap) * 2 / 3);
        }

        public override UiSize Measure(UiSize available)
        {
            float width = TitleWidth(available.Width);
            UiSize measured = title.Measure(new UiSize(width, float.PositiveInfinity));
            return ResolveDesiredSize(available.Width, Math.Max(minimumHeight, measured.Height), available);
        }

        public override void Arrange(UiRect bounds)
        {
            Bounds = bounds;
            float width = TitleWidth(bounds.Width);
            help.Arrange(new UiRect(bounds.X, bounds.Y, Math.Max(0, bounds.Width - width - Gap), bounds.Height));
            title.Arrange(new UiRect(bounds.Right - width, bounds.Y, width, bounds.Height));
        }
    }

}
