using Memoria.FF8.Mods;
using Memoria.FF8.Ui;

namespace Memoria.FF8.GameUi;

public sealed partial class MenuController
{
    private sealed class ModSettingsEditor : UiElement
    {
        private readonly MenuController menus;
        private readonly UiGrid options;
        private readonly UiLabel title;
        private readonly UiLabel help;
        private readonly string helpText;
        private readonly IReadOnlyList<ModSettingsRow> rows;
        private readonly List<UiElement> navigationControls = [];
        private readonly HashSet<UiElement> componentActionsControls = [];

        internal IEnumerable<UiElement> NavigationControls => navigationControls;
        internal UiScrollPanel Scroll { get; }
        internal UiScrollPanel HelpScroll { get; }

        public ModSettingsEditor(MenuController menus)
        {
            this.menus = menus;
            rows = menus.ModSettingsRows();
            title = menus.Label(menus.CurrentScreen.Title, 25, UiTextFlow.Wrap);
            options = new UiGrid { Columns = 1, Gap = 4, Padding = new UiThickness(8) };
            Scroll = new UiScrollPanel
            {
                Id = "mod-settings-options",
                Focusable = false,
                ScrollbarWidth = 12,
                MeasureContent = true,
                OffsetChanged = offset => menus.modSettingsScrollOffset = offset
            };
            Scroll.Children.Add(options);
            Children.Add(title);
            Children.Add(Scroll);
            for (int index = 0; index < rows.Count; index++)
            {
                ModSettingsRow row = rows[index];
                UiElement control;
                bool summary = row.Entry.Id == "mod-compatibility-status";
                if (row.SettingIndex is int settingIndex)
                {
                    control = SettingControl(row, settingIndex);
                }
                else if (summary)
                {
                    control = menus.Label(row.Entry.Label, 17, UiTextFlow.Wrap);
                    control.Id = row.Entry.Id;
                }
                else
                {
                    string chevron = row.Entry.Action?.Kind == "mod-settings-category" ? menus.modSettingsExpanded.Contains(row.Entry.Action.SubjectId) ? "▾ " : "▸ " : "";
                    control = ActionButton(row.Entry, index, chevron + row.Entry.Label);
                }
                if (control.Focusable)
                {
                    TrackControl(control, index);
                }
                UiElement item = row.SettingIndex is not null || summary || row.HasComponentActions || row.Entry.Action?.Kind == "official-batch"
                    ? SettingRow(row, control, index) : control;
                Place(options, item, index);
                options.RowDefinitions.Add(UiGridLength.Auto);
            }
            helpText = menus.Message.Length > 0 ? menus.Message : menus.CurrentScreen.Help;
            if (menus.Message.Length == 0 && menus.modSettings.All(setting => setting.Behavior != "component" && menus.ModSettingLockReason(setting) is not null))
            {
                helpText = menus.LocalizedModSettingLockReason(menus.modSettings.Select(menus.ModSettingLockReason).FirstOrDefault()) ?? helpText;
            }
            help = menus.Label(helpText, 15, UiTextFlow.Wrap);
            help.Id = "mod-settings-help";
            help.Muted = true;
            HelpScroll = new UiScrollPanel { Id = "mod-settings-help-scroll", MeasureContent = true };
            HelpScroll.Children.Add(help);
            Children.Add(HelpScroll);
            SetSelectedRow(menus.SelectedIndex);
        }

        internal bool IsComponentActionsControl(UiElement element)
        {
            return componentActionsControls.Contains(element);
        }

        internal void SetSelectedRow(int index)
        {
            string text = helpText;
            if (menus.Message.Length == 0 && rows.ElementAtOrDefault(index)?.HasComponentActions == true)
            {
                text += "   " + menus.FormatSystemText("mods.settings.component-actions", "{0} · Actions", menus.CurrentBindingText(ControlAction.Card));
            }
            if (help.Text != text)
            {
                help.Text = text;
                menus._view?.InvalidateLayout();
            }
        }

        private UiButton ActionButton(MenuEntry entry, int index, string text)
        {
            return new UiButton
            {
                Id = entry.Id,
                Text = text,
                Enabled = entry.Enabled,
                TextInset = 16,
                FontSize = 17 * menus.TextScale,
                TextFlow = UiTextFlow.Wrap,
                Click = () => menus.Activate(index)
            };
        }

        private void TrackControl(UiElement element, int index)
        {
            element.FocusChanged = focused => menus.FocusModSettingsRow(focused, index);
            navigationControls.Add(element);
        }

        private UiElement SettingControl(ModSettingsRow row, int index)
        {
            MenuEntry entry = row.Entry;
            BehaviorModSetting setting = menus.modSettings[index];
            float scale = menus.TextScale;
            if (setting.Control == "toggle")
            {
                return new UiToggleSettingRow
                {
                    Id = entry.Id,
                    Text = row.Expanded switch
                    {
                        true => "▾ " + entry.Label,
                        false => "▸ " + entry.Label,
                        null => entry.Label
                    },
                    OnText = menus.SystemText("ui.moddetails.details.on", "On"),
                    OffText = menus.SystemText("ui.moddetails.details.off", "Off"),
                    FontSize = 18 * scale,
                    Value = setting.Value != 0,
                    Enabled = entry.Enabled || row.Expanded.HasValue || row.HasComponentActions,
                    ReadOnly = !entry.Enabled,
                    ToggleFromLabel = true,
                    ValueChanged = value => menus.ApplyModSetting(index, value ? 1 : 0, row.Expanded.HasValue)
                };
            }
            return new UiNumericSlider
            {
                Id = entry.Id,
                Text = entry.Label,
                Max = setting.Max,
                Min = setting.Min,
                Step = setting.Step,
                Value = setting.Value,
                ValueFormat = "0'" + setting.Unit.Replace("'", "''", StringComparison.Ordinal) + "'",
                Enabled = entry.Enabled,
                ReadOnly = !entry.Enabled,
                FontSize = 18 * scale,
                PointerSize = 12 * scale,
                ValueWidth = 72 * scale,
                ContentMeasured = true,
                ValueChanged = value => menus.ApplyModSetting(index, (int)value)
            };
        }

        private UiElement SettingRow(ModSettingsRow row, UiElement control, int index)
        {
            float scale = menus.TextScale;
            UiGrid grid = new()
            {
                Columns = 1,
                Gap = 0,
                Padding = new UiThickness(row.Depth * 16 * scale, 0, 8, 5)
            };
            void Add(UiElement element)
            {
                Place(grid, element, grid.RowDefinitions.Count);
                grid.RowDefinitions.Add(UiGridLength.Auto);
            }

            if (row.HasComponentActions)
            {
                UiButton actions = new()
                {
                    Id = ComponentActionsControlId(row.Entry.Id),
                    Text = "⋯",
                    Click = () =>
                    {
                        menus.FocusModSettingsRow(true, index);
                        menus.OpenComponentActions(row);
                    },
                    DrawBackground = false,
                    FontSize = 22 * scale,
                    TextInset = 6 * scale,
                    Width = 42 * scale
                };
                componentActionsControls.Add(actions);
                TrackControl(actions, index);
                UiGrid header = new() { Columns = 2, Gap = 8 };
                header.ColumnDefinitions.Add(UiGridLength.Star());
                header.ColumnDefinitions.Add(UiGridLength.Auto);
                header.RowDefinitions.Add(UiGridLength.Auto);
                Place(header, control, 0);
                Place(header, actions, 0, 1);
                Add(header);
            }
            else
            {
                Add(control);
            }
            if (row.Warning is { } warning)
            {
                UiLabel label = menus.Label(warning, 14, UiTextFlow.Wrap);
                label.Id = row.Entry.Id + "-lock-reason";
                label.Margin = new UiThickness(22, 0, 0, 0);
                label.Color = new UiColor(232, 184, 99);
                Add(label);
            }
            if (!string.IsNullOrWhiteSpace(row.Entry.Help))
            {
                UiLabel description = menus.Label(row.Entry.Help, 14, UiTextFlow.Wrap);
                description.Id = row.Entry.Id.StartsWith("mod-setting-", StringComparison.Ordinal) ? "mod-setting-description-" + row.Entry.Id["mod-setting-".Length..] : row.Entry.Id + "-description";
                description.Margin = new UiThickness(22, 0, 0, 0);
                description.Muted = true;
                Add(description);
            }
            if (row.Official is { } official)
            {
                UiLabel state = menus.Label(menus.OfficialComponentStatus(official, row.SettingIndex is not null), 14, UiTextFlow.Wrap);
                state.Id = row.Entry.Id + "-status";
                state.Margin = new UiThickness(22, 0, 0, 0);
                state.Muted = true;
                Add(state);
            }
            return grid;
        }

        public override void Arrange(UiRect bounds)
        {
            Bounds = bounds;
            float scale = menus.TextScale;
            float x = bounds.X + 14;
            float width = Math.Max(0, bounds.Width - 28);
            float top = bounds.Y + 10;
            float gap = 8;
            float titleHeight = Math.Max(36 * scale, title.Measure(new UiSize(width, bounds.Height / 4)).Height);
            title.Arrange(new UiRect(x, top, width, titleHeight));
            top += titleHeight + gap;

            float helpHeight = help.Measure(new UiSize(width, bounds.Height / 4)).Height;
            float helpTop = Math.Max(top, bounds.Bottom - 10 - helpHeight);
            HelpScroll.Arrange(new UiRect(x, helpTop, width, helpHeight));
            float viewportHeight = Math.Max(0, helpTop - gap - top);
            float offset = menus.modSettingsScrollOffset;
            Scroll.Arrange(new UiRect(x, top, width, viewportHeight));
            Scroll.Offset = offset;
        }

        protected override void DrawSelf(IUiCanvas canvas, UiTheme theme)
        {
            theme.Panel(canvas, Bounds);
            theme.Panel(canvas, Scroll.Bounds);
        }

        internal void Page(UiView view, int direction)
        {
            if (Scroll.MaximumOffset <= 0)
            {
                return;
            }
            UiElement? focused = view.FocusedElement;
            float targetY = focused is not null && Scroll.Bounds.Intersect(focused.Bounds).Height > 0 ? focused.Bounds.Y : Scroll.Bounds.Y;
            Scroll.Key(direction < 0 ? UiKey.PageUp : UiKey.PageDown);
            UiElement? target = navigationControls.Where(control => control.Enabled && !Scroll.Bounds.Intersect(control.Bounds).IsEmpty).MinBy(control => Math.Abs(control.Bounds.Y - targetY));
            if (target is not null)
            {
                view.Focus(target);
            }
        }
    }
}
