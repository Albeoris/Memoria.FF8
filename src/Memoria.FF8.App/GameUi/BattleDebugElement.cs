using Memoria.FF8.Runtime;
using Memoria.FF8.Ui;

namespace Memoria.FF8.GameUi;

internal enum BattleDebugRegion { Navigation, Content, Inspector, Header, Footer }

internal sealed class BattleDebugElement : UiElement
{
    private readonly BattleDebugController controller;
    private readonly BattleDebugRegion region;
    private int revision = -1;
    private float scale;
    private float? pendingOffset;
    private UiScrollPanel? scroll;
    private UiElement? selectedControl;
    private int previousSelectedIndex = -1;

    public BattleDebugElement(BattleDebugController controller, BattleDebugRegion region)
    {
        this.controller = controller;
        this.region = region;
        Id = region == BattleDebugRegion.Content ? "battle-debug" : $"battle-debug-{region.ToString().ToLowerInvariant()}";
    }

    protected override void DrawSelf(IUiCanvas canvas, UiTheme theme)
    {
        theme.Panel(canvas, Bounds);
    }

    internal bool Refresh()
    {
        if (revision == controller.Revision && scale == controller.TextScale)
        {
            return false;
        }
        revision = controller.Revision;
        scale = controller.TextScale;
        float offset = scroll?.Offset ?? 0;
        scroll = null;
        selectedControl = null;
        Children.Clear();
        Children.Add(region switch
        {
            BattleDebugRegion.Navigation => Scroll(BuildNavigation()),
            BattleDebugRegion.Content => Scroll(BuildRows()),
            BattleDebugRegion.Inspector => Scroll(BuildInspector()),
            BattleDebugRegion.Header => BuildHeader(),
            _ => Label(controller.Message, 16)
        });
        if (scroll is not null)
        {
            pendingOffset = region == BattleDebugRegion.Inspector && previousSelectedIndex != controller.SelectedIndex ? 0 : offset;
        }
        previousSelectedIndex = controller.SelectedIndex;
        return true;
    }



    public override void Arrange(UiRect bounds)
    {
        UiRect inner = bounds.Inset(8);
        Bounds = bounds;
        if (!bounds.IsEmpty)
        {
            foreach (UiElement child in Children)
            {
                child.Arrange(inner);
            }
        }
        if (scroll is not null && pendingOffset is { } offset)
        {
            scroll.Offset = offset;
            pendingOffset = null;
        }
    }

    internal UiElement? FocusedRow()
    {
        if (scroll is not null && selectedControl is not null)
        {
            scroll.EnsureVisible(selectedControl);
        }
        return selectedControl;
    }

    internal void ScrollInspector(MenuInput input)
    {
        if (region != BattleDebugRegion.Inspector || scroll is null || scroll.Bounds.IsEmpty)
        {
            return;
        }
        float step = input is MenuInput.PageUp or MenuInput.PageDown ? scroll.Bounds.Height * 0.8f : 40 * scale;
        scroll.ScrollBy(input is MenuInput.Up or MenuInput.PageUp ? -step : step);
    }

    private UiElement BuildHeader()
    {
        UiGrid header = new() { Gap = 6 };
        header.RowDefinitions.Add(UiGridLength.Auto);
        header.ColumnDefinitions.Add(UiGridLength.Star(5));
        header.ColumnDefinitions.Add(UiGridLength.Star(1.35f));
        header.ColumnDefinitions.Add(UiGridLength.Star(1.35f));
        header.Children.Add(Label(controller.SystemText("debug.laboratory.title", "Battle laboratory"), 24));
        header.Children.Add(Command(controller.SystemText("debug.ff7.sections", "Sections"), controller.ShowNavigation, "laboratory-sections", 17, column: 1));
        header.Children.Add(Command(controller.SystemText("debug.ff7.details", "Details"), controller.ShowInspector, "laboratory-details", 17, column: 2));
        return header;
    }

    private UiStack BuildNavigation()
    {
        UiStack navigation = Stack();
        string[] labels = controller.PanelLabels;
        for (int index = 0; index < labels.Length; index++)
        {
            int tab = index;
            navigation.Children.Add(Command(labels[index], () => controller.OpenPanel(tab), $"laboratory-tab-{tab}", value: index == controller.ActivePanel ? "›" : ""));
        }
        if (controller.IsNavigationOpen)
        {
            navigation.Children.Add(Command(controller.SystemText("common.back", "Back"), controller.HideNavigation, "laboratory-close-sections"));
        }
        return navigation;
    }

    private UiStack BuildRows()
    {
        UiStack body = Stack();
        body.Children.Add(Label(controller.PageTitle, 21));
        if (controller.IsEditingActor)
        {
            body.Children.Add(Command(controller.SystemText("debug.laboratory.choose-actor", "Choose participant"), () => controller.Navigate(MenuInput.Cancel), "laboratory-actor-roster"));
            body.Children.Add(new UiChoiceRow
            {
                Id = "laboratory-property",
                Text = controller.SystemText("debug.laboratory.property-group", "Property group"),
                Items = controller.GroupLabels,
                SelectedIndex = controller.ActiveGroup,
                SelectionChanged = controller.OpenGroup,
                ContentMeasured = true,
                FontSize = 17 * scale
            });
        }
        else if (controller.IsEditingPresets)
        {
            body.Children.Add(Label(controller.SystemText("debug.rebuildrows.label.preset.slot", "Preset slot"), 17));
            AddChoices(controller.PresetLabels, controller.PresetSlot, controller.ChoosePreset, "laboratory-preset-");
        }

        IReadOnlyList<BattleDebugRow> rows = controller.Rows;
        foreach (int index in controller.VisibleRowIndices)
        {
            BattleDebugRow row = rows[index];
            UiSettingRow item = row.ToggleValue is { } current
                ? new UiToggleSettingRow
                {
                    Value = current,
                    OnText = controller.SystemText("debug.addactor.value.on", "On"),
                    OffText = controller.SystemText("debug.addactor.value.off", "Off"),
                    ReadOnly = row.ReadOnly,
                    LabelLocked = row.ReadOnly,
                    ValueChanged = _ => controller.Select(index, true)
                }
                : new BattleDebugValueRow(controller, index, row);
            item.Id = $"laboratory-row-{index}";
            item.Text = controller.DisplayRowLabel(row.Label);
            item.FontSize = 18 * scale;
            item.ContentMeasured = true;
            body.Children.Add(item);
            if (index == controller.SelectedIndex)
            {
                selectedControl = item;
            }
        }
        return body;

        void AddChoices(string[] labels, int active, Action<int> select, string id)
        {
            UiGrid choices = new() { Gap = 5 };
            choices.RowDefinitions.Add(UiGridLength.Auto);
            for (int index = 0; index < labels.Length; index++)
            {
                int choice = index;
                choices.ColumnDefinitions.Add(UiGridLength.Star());
                choices.Children.Add(Command(labels[index], () => select(choice), id + index, 15, index == active ? "›" : "", index));
            }
            body.Children.Add(choices);
        }
    }

    private UiStack BuildInspector()
    {
        UiStack details = Stack();
        if (controller.IsInspectorOpen)
        {
            details.Children.Add(Command(controller.SystemText("common.back", "Back"), controller.ShowInspector, "laboratory-close-details"));
        }
        BattleDebugRow selected = controller.Rows[controller.SelectedIndex];
        details.Children.Add(Label(controller.DisplayRowLabel(selected.Label), 21));
        details.Children.Add(Label(selected.Help, 17));
        details.Children.Add(Label(controller.SystemText("debug.laboratory.owner", "Scenario draft · Applied when you start the battle"), 16));
        if (controller.PreviewActor is { } actor)
        {
            details.Children.Add(Label(actor.Name, 20));
            details.Children.Add(Label(controller.FormatSystemText("debug.laboratory.hp-preview", "HP at battle start  {0} / {1}", actor.CurrentHp, actor.MaximumHp), 17));
            details.Children.Add(new UiProgressBar { Id = "laboratory-starting-hp", Min = 0, Max = Math.Max(1, actor.MaximumHp), Value = actor.CurrentHp, Height = 7 });
            details.Children.Add(Label(controller.FormatSystemText("debug.laboratory.stats-preview", "Speed {0}  ·  Attack {1}  ·  Defense {2}", actor.Speed, actor.Attack, actor.Defense), 16));
            details.Children.Add(Label(controller.FormatSystemText("debug.laboratory.atb-preview", "Starting ATB {0} / {1}", actor.InitialAtb, BattleSession.AtbMaximum), 16));
            if (controller.OpeningPreviewActor is { } opening && (opening.Name != actor.Name || opening.CurrentHp != actor.CurrentHp || opening.MaximumHp != actor.MaximumHp))
            {
                details.Children.Add(Label(controller.FormatSystemText("debug.laboratory.opening-hp", "At editor open · {0} · HP {1} / {2}", opening.Name, opening.CurrentHp, opening.MaximumHp), 16));
            }
        }
        return details;
    }

    private UiLabel Label(string text, float fontSize) => new() { Text = text, FontSize = fontSize * scale, TextFlow = UiTextFlow.Wrap };
    private static UiStack Stack() => new() { Gap = 6, UseMeasuredSizes = true, Padding = 3 };

    private UiActionSettingRow Command(string text, Action click, string id, float fontSize = 18, string value = "", int column = 0) => new()
    {
        Id = id,
        Text = text,
        Value = value,
        FontSize = fontSize * scale,
        GridColumn = column,
        ContentMeasured = true,
        Click = click
    };

    private UiScrollPanel Scroll(UiElement content)
    {
        scroll = new UiScrollPanel { MeasureContent = true, Focusable = false };
        scroll.Children.Add(content);
        return scroll;
    }

    private sealed class BattleDebugValueRow(BattleDebugController controller, int index, BattleDebugRow row) : UiSettingRow
    {
        private string Value => row.CanAdjust ? "‹ " + row.Value + " ›" : row.Value;

        protected override float MeasureValueWidth() => MeasureText(Value, EffectiveFontSize).Width;
        protected override float MeasureValueHeight(float width) => MeasureText(Value, EffectiveFontSize, width).Height;

        protected override void DrawSelf(IUiCanvas canvas, UiTheme theme)
        {
            DrawLabel(canvas, theme);
            DrawMeasuredValue(canvas, Value, EffectiveFontSize, ValueBounds, theme.Foreground);
        }

        public override void Pointer(float x, float y)
        {
            if (!Bounds.Contains(x, y))
            {
                return;
            }
            if (!row.CanAdjust)
            {
                controller.Select(index, true);
            }
            else
            {
                controller.Select(index, false);
                if (ValueBounds.Contains(x, y))
                {
                    controller.Navigate(x < ValueBounds.X + ValueBounds.Width / 2 ? MenuInput.Left : MenuInput.Right);
                }
            }
        }
    }
}
