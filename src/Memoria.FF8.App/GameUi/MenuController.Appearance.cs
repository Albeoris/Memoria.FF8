using System.Globalization;
using Memoria.FF8.Ui;

namespace Memoria.FF8.GameUi;

public sealed partial class MenuController
{
    private const string AppearanceEditor = "appearance-editor";
    private const string AppearanceColorEditor = "appearance-color";
    private const string AppearanceNameEditor = "appearance-name";
    private string appearanceColorKey = "Appearance window color";
    internal bool UsesClassicJunctionLayout => Presentation == MenuPresentation.Classic && FontPreferences.CustomJunctionLayout == JunctionMenuLayout.Classic;
    private bool IsAppearanceEditor => ScreenId is AppearanceEditor or AppearanceColorEditor;

    private string AppearanceText(string key, string fallback) => SystemText("appearance." + key, fallback);

    private void RegisterAppearanceEditor()
    {
        foreach (string screen in new[] { AppearanceEditor, AppearanceColorEditor })
        {
            Register(new MenuScreenDefinition
            {
                Id = screen,
                Title = "Custom interface",
                Help = "Edits apply immediately. Save a copy to add a named preset.",
                TitleText = c => c.AppearanceText("title", "Custom interface"),
                Entries = c => c.AppearanceEntries()
            });
        }
    }

    private IReadOnlyList<MenuEntry> AppearanceEntries()
    {
        if (ScreenId == AppearanceColorEditor)
        {
            return [new("red", AppearanceText("red", "Red"), ""), new("green", AppearanceText("green", "Green"), ""), new("blue", AppearanceText("blue", "Blue"), "")];
        }
        List<MenuEntry> entries = [
            new("Appearance preset", AppearanceText("preset", "Preset"), ""),
            AppearanceColorEntry("Appearance window color"),
            AppearanceColorEntry("Appearance focus color"),
            new("Appearance texture", AppearanceText("texture", "Window texture"), ""),
            new("Appearance border", AppearanceText("border", "Border thickness"), ""),
            new("Appearance spacing", AppearanceText("spacing", "Row spacing"), ""),
            new("Appearance navigation", AppearanceText("navigation", "Navigation side"), ""),
            new(UiPreferences.JunctionLayoutSetting, AppearanceText("junction-layout", "Junction layout"), ""),
            new(UiPreferences.SaveLoadLayoutSetting, AppearanceText("save-load-layout", "Save/Load layout"), "")
        ];
        if (FontPreferences.SaveLoadLayout != SaveLoadMenuLayout.Memoria)
        {
            entries.Add(AppearanceColorEntry(UiPreferences.AutosaveSlotColorSetting));
            entries.Add(AppearanceColorEntry(UiPreferences.QuickSaveSlotColorSetting));
        }
        entries.Add(new("appearance-save", AppearanceText("save-as", "Save as new preset…"), "", Action: new("appearance-name")));
        return entries;
    }

    private bool ExecuteAppearanceAction(MenuAction action)
    {
        switch (action.Kind)
        {
            case "appearance-open":
                SelectInterfaceStyle(false);
                return true;
            case "appearance-color" when ScreenId == AppearanceEditor && Entries.Any(entry => entry.Action == action):
                appearanceColorKey = action.SubjectId;
                Push(AppearanceColorEditor);
                return true;
            case "appearance-name" when ScreenId == AppearanceEditor:
                Push(AppearanceNameEditor);
                BeginName(null, new NamePromptOptions(MaximumLength: UiPreferences.MaximumAppearanceNameLength, DefaultName: ""));
                return true;
            default:
                return false;
        }
    }

    private MenuEntry AppearanceColorEntry(string key) => new(key, AppearanceColorLabel(key), "", Action: new("appearance-color", key));

    private string AppearanceColorLabel(string key) => key switch
    {
        UiPreferences.AutosaveSlotColorSetting => AppearanceText("autosave-slot-color", "Autosave slot color"),
        UiPreferences.QuickSaveSlotColorSetting => AppearanceText("quick-save-slot-color", "Quick save slot color"),
        "Appearance window color" => AppearanceText("window-color", "Window color"),
        "Appearance focus color" => AppearanceText("focus-color", "Focus color"),
        _ => throw new ArgumentOutOfRangeException(nameof(key))
    };

    private static string AppearanceColor(UiPreferences preferences, string key) => key switch
    {
        UiPreferences.AutosaveSlotColorSetting => preferences.AutosaveSlotColor,
        UiPreferences.QuickSaveSlotColorSetting => preferences.QuickSaveSlotColor,
        "Appearance window color" => preferences.ActiveAppearanceStyle.WindowColor,
        "Appearance focus color" => preferences.ActiveAppearanceStyle.FocusColor,
        _ => throw new ArgumentOutOfRangeException(nameof(key))
    };

    private void SelectInterfaceStyle(bool vector)
    {
        if ((Presentation == MenuPresentation.Vector) != vector && !WriteAppearanceSetting("UI presentation", vector ? "Vector" : "Custom"))
        {
            return;
        }
        if (!vector && ScreenId != AppearanceEditor)
        {
            Push(AppearanceEditor);
        }
    }

    private bool WriteAppearanceSetting(string key, string value)
    {
        try
        {
            if (IsFixtureContext || IsDemo && _readPreferences is null)
            {
                demoFontPreferences = demoFontPreferences.WithSetting(key, value);
                if (key == "UI presentation")
                {
                    Data.Settings[key] = value;
                }
            }
            else if ((_writePreferences ?? _liveAction) is { } write)
            {
                write(new MenuAction("config", key, Value: value));
            }
            else
            {
                Message = SystemText("ui.executehostsettingsaction.message.local.settings.are.not.connected.to.this.menu", "Local settings are not connected to this menu host.");
                return false;
            }
            if (key == "UI presentation")
            {
                Presentation = value == "Vector" ? MenuPresentation.Vector : MenuPresentation.Classic;
            }
            _liveData = null;
            Message = "";
            return true;
        }
        catch (Exception exception) when (exception is ArgumentException or IOException or UnauthorizedAccessException)
        {
            Message = exception.Message;
            return false;
        }
        finally
        {
            _view = null;
        }
    }

    private UiElement BuildAppearanceEditor()
    {
        UiPreferences preferences = FontPreferences;
        UiAppearanceStyle style = preferences.ActiveAppearanceStyle;
        var content = SettingsStack("appearance-controls");
        if (Message.Length > 0)
        {
            content.Children.Add(Label(Message, 18, UiTextFlow.Wrap));
        }
        string color = AppearanceColor(preferences, appearanceColorKey);
        IReadOnlyList<MenuEntry> entries = Entries;
        for (int index = 0; index < entries.Count; index++)
        {
            MenuEntry entry = entries[index];
            UiElement control;
            if (ScreenId == AppearanceColorEditor)
            {
                int offset = 1 + index * 2;
                int current = int.Parse(color.AsSpan(offset, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                control = AppearanceSlider(entry, index, 0, 255, current, next =>
                {
                    string changed = color[..offset] + next.ToString("X2", CultureInfo.InvariantCulture) + color[(offset + 2)..];
                    WriteAppearanceSetting(appearanceColorKey, changed);
                });
            }
            else
            {
                control = entry.Id switch
                {
                    "Appearance preset" => AppearancePresetRow(entry, index, preferences),
                    "Appearance texture" => AppearanceChoice(entry, index, [("Smooth", AppearanceText("smooth", "Smooth")), ("Fine grain", AppearanceText("fine-grain", "Fine grain")), ("Brushed", AppearanceText("brushed", "Brushed"))], style.Texture),
                    "Appearance border" => AppearanceSlider(entry, index, 1, 3, style.BorderThickness, next => WriteAppearanceSetting(entry.Id, next.ToString(CultureInfo.InvariantCulture))),
                    "Appearance spacing" => AppearanceChoice(entry, index, [("Compact", AppearanceText("compact", "Compact")), ("Comfortable", AppearanceText("comfortable", "Comfortable"))], style.ComfortableRows ? "Comfortable" : "Compact"),
                    "Appearance navigation" => AppearanceChoice(entry, index, [("Left", AppearanceText("left", "Left")), ("Right", AppearanceText("right", "Right"))], style.NavigationLeft ? "Left" : "Right"),
                    UiPreferences.JunctionLayoutSetting => AppearanceChoice(entry, index, [("Dashboard", AppearanceText("junction-dashboard", "Dashboard")), ("Classic", AppearanceText("junction-classic", "Classic"))], preferences.CustomJunctionLayout.ToString()),
                    UiPreferences.SaveLoadLayoutSetting => AppearanceChoice(entry, index, [(nameof(SaveLoadMenuLayout.Memoria), "Memoria"), (nameof(SaveLoadMenuLayout.ClassicSlots), AppearanceText("save-load-classic-slots", "Classic (slots)")), (nameof(SaveLoadMenuLayout.ClassicFull), AppearanceText("save-load-classic-full", "Classic (full)"))], preferences.CustomSaveLoadLayout.ToString()),
                    "Appearance window color" or "Appearance focus color" or UiPreferences.AutosaveSlotColorSetting or UiPreferences.QuickSaveSlotColorSetting => AppearanceSwatch(entry, index, AppearanceColor(preferences, entry.Id)),
                    _ => BuildSettingsActionRow(entry, index, "›")
                };
            }
            content.Children.Add(control);
        }
        string title = ScreenId == AppearanceColorEditor ? AppearanceColorLabel(appearanceColorKey) + "  " + color : CurrentScreen.Title;
        string summary = preferences.AppearanceDraft is null ? AppearanceText("edit-help", "Edits apply immediately. Save a copy to add a named preset.") : AppearanceText("draft-help", "Working copy. Choosing a preset replaces these edits. Save a copy to keep them.");
        UiElement preview = BuildAppearancePartyPreview(style);
        var inspector = BuildSettingsInspector(AppearanceText("party-preview", "Party menu preview"), summary, null, preview);
        return BuildSettingsWorkspace(new UiElement { Visible = false }, BuildSettingsPaneScroll("content", content), inspector, BuildSpecializedSettingsFooter(), title, inspectorFraction: 0.49f);
    }

    private UiElement BuildAppearancePartyPreview(UiAppearanceStyle style)
    {
        MenuCharacter[] members = CharacterChoices.Where(member => member.InParty).Take(3).ToArray();
        bool sampleParty = members.Length == 0;
        if (sampleParty)
        {
            members = [Sample(0, "Squall", 12, 624, 720), Sample(3, "Quistis", 11, 513, 620), Sample(1, "Zell", 11, 476, 710)];
        }
        UiGrid sample = Grid([1], style.NavigationLeft ? [1, 2.15f] : [2.15f, 1], 6);
        sample.Id = "appearance-party-preview";
        float rowHeight = (style.ComfortableRows ? 105 : 92) * TextScale;
        sample.Height = rowHeight * 3 + 32;
        UiGrid stats = Grid(Enumerable.Repeat(1f, 3).ToArray(), [1], 5);
        for (int index = 0; index < members.Length; index++)
        {
            MenuCharacter member = members[index];
            string level = FormatSystemText("ui.buildmain.label.lv", "Lv {0}", Number(member.Level));
            string hp = FormatSystemText("ui.buildmain.label.hp.template", "HP {0}", Hp(member));
            UiImageSource? portrait = member.Portrait ?? (member.NativeId is int native ? new UiImageSource(UiImageKind.CharacterPortrait, native) : null);
            Place(stats, new AppearancePartyMember(member.Name, level, hp, member.CurrentHp, member.MaximumHp, portrait, index, TextScale), index);
        }
        UiPanel party = Panel(sampleParty ? AppearanceText("sample-party", "Sample party") : AppearanceText("party", "Party"), stats);
        party.Id = "appearance-preview-party";
        UiList commands = new()
        {
            Items = [SystemText("ui.buildmagicjunction.nativemenuheader.junction", "Junction"), SystemText("debug.command.magic", "Magic"), SystemText("debug.command.item", "Item"), SettingsText("title", "Settings")],
            SelectedIndex = 2,
            RowHeight = 37 * TextScale,
            FontSize = 18 * TextScale,
            TextInset = 18 * TextScale,
            TextFlow = UiTextFlow.Wrap,
            ShowScrollbar = false,
            PointerSize = 9 * TextScale,
            Focusable = false
        };
        UiPanel rail = Panel(null, commands);
        rail.Id = "appearance-preview-commands";
        Place(sample, rail, 0, style.NavigationLeft ? 0 : 1);
        Place(sample, party, 0, style.NavigationLeft ? 1 : 0);
        return sample;

        MenuCharacter Sample(int id, string name, int level, int hp, int maximum)
        {
            MenuCharacter? source = Data.Characters.FirstOrDefault(character => character.NativeId == id);
            return new MenuCharacter { Name = SystemText($"new-game-plus.character.{id}", name), Level = level, CurrentHp = hp, MaximumHp = maximum, Portrait = source?.Portrait, NativeId = source?.NativeId };
        }
    }

    private UiElement AppearanceSwatch(MenuEntry entry, int index, string hex)
    {
        return new AppearanceColorRow(hex, () => Activate(index)) { Id = entry.Id, Text = entry.Label, ContentMeasured = true, FontSize = 21 * TextScale, TextInset = 25 * TextScale, PointerSize = 14 * TextScale, FocusChanged = focused => SelectConfigRow(focused, index) };
    }

    private sealed class AppearanceColorRow(string hex, Action activate) : UiSettingRow
    {
        private readonly UiColor swatch = UiAppearanceStyle.TryParseColor(hex, out UiColor color) ? color : default;
        private readonly string value = hex + " ›";
        protected override float MeasureValueWidth() => MeasureText(value, EffectiveFontSize).Width + EffectiveFontSize * 2;
        protected override float MeasureValueHeight(float width) => Math.Max(EffectiveFontSize * 1.25f, MeasureText(value, EffectiveFontSize).Height);

        protected override void DrawSelf(IUiCanvas canvas, UiTheme theme)
        {
            DrawLabel(canvas, theme);
            float size = Math.Min(EffectiveFontSize, Math.Min(ValueBounds.Height, ValueBounds.Width / 4));
            UiRect square = new(ValueBounds.X, ValueBounds.Y + (ValueBounds.Height - size) / 2, size * 1.3f, size);
            canvas.Fill(square, theme.Foreground);
            canvas.Fill(square.Inset(1), theme.BorderDark);
            canvas.Fill(square.Inset(2), swatch);
            float start = Math.Min(ValueBounds.Right, square.Right + size * .4f);
            DrawMeasuredValue(canvas, value, EffectiveFontSize, new(start, ValueBounds.Y, ValueBounds.Right - start, ValueBounds.Height), theme.Foreground);
        }

        public override bool Key(UiKey key)
        {
            if (key != UiKey.Confirm)
            {
                return false;
            }
            activate();
            return true;
        }

        public override void Pointer(float x, float y)
        {
            if (Bounds.Contains(x, y))
            {
                activate();
            }
        }
    }

    private sealed class AppearancePartyMember(string name, string level, string hp, int? current, int? maximum, UiImageSource? portrait, int slot, float textScale) : UiElement
    {
        private static readonly UiColor[] PortraitColors = [new(54, 80, 90), new(104, 76, 62), new(64, 77, 102)];
        private readonly string initial = name.Length == 0 ? "?" : StringInfo.GetNextTextElement(name);

        protected override void DrawSelf(IUiCanvas canvas, UiTheme theme)
        {
            UiRect row = Bounds.Inset(4);
            float size = Math.Min(64 * textScale, Math.Min(row.Width * .23f, row.Height * .84f));
            UiRect portraitArea = new(row.X, row.Y + (row.Height - size) / 2, size, size);
            canvas.Fill(portraitArea, theme.BorderLight);
            UiRect image = portraitArea.Inset(2);
            canvas.Fill(image, PortraitColors[slot]);
            canvas.Line(image.X, image.Bottom - 1, image.Right, image.Y + image.Height * .28f, new UiColor(245, 239, 211, 52), 2);
            canvas.AlignedText(initial, Math.Max(1, size * .5f), image, new UiColor(245, 239, 211), UiAlignment.Center);
            if (portrait is { } source)
            {
                canvas.Image(source, image);
            }
            float x = portraitArea.Right + 7 * textScale;
            float width = Math.Max(0, row.Right - x);
            float line = Math.Min(22 * textScale, row.Height / 3.65f);
            float y = row.Y + (row.Height - line * 3.4f) / 2;
            canvas.Text(name, line, new UiRect(x, y, width, line * 1.24f), theme.Foreground, UiAlignment.Center, UiTextFlow.SingleLine);
            canvas.Text(level, line * .73f, new UiRect(x, y + line * 1.25f, width, line), theme.Muted, UiAlignment.Center, UiTextFlow.SingleLine);
            canvas.Text(hp, line * .77f, new UiRect(x, y + line * 2.15f, width, line), theme.Foreground, UiAlignment.Center, UiTextFlow.SingleLine);
            if (maximum is > 0 && current.HasValue)
            {
                theme.Progress(canvas, new UiRect(x, y + line * 3.25f, width, Math.Max(3, line * .22f)), Math.Clamp(current.Value / (float)maximum.Value, 0, 1), true);
            }
        }
    }

    private UiElement AppearancePresetRow(MenuEntry entry, int index, UiPreferences preferences)
    {
        var choices = preferences.AvailableAppearancePresets.Select(preset => (Value: preset.Id, Label: preset.Id == UiPreferences.GraphiteId ? AppearanceText("graphite-default", "Graphite (default)") : preset.Name)).ToList();
        string current = preferences.SelectedAppearancePresetId;
        string? source = choices.Find(choice => choice.Value == current).Label;
        if (preferences.AppearanceDraft is not null)
        {
            current = "";
            string working = AppearanceText("working-copy", "Working copy");
            choices.Add((current, source is null ? working : $"{source} · {working}"));
        }
        else if (source is null)
        {
            choices.Add((current, AppearanceText("unavailable", "Unavailable preset · using Graphite")));
        }
        return AppearanceChoice(entry, index, choices.ToArray(), current);
    }

    private UiElement AppearanceChoice(MenuEntry entry, int index, (string Value, string Label)[] choices, string current)
    {
        return new UiChoiceRow
        {
            Id = entry.Id,
            Text = entry.Label,
            Items = choices.Select(choice => choice.Label).ToArray(),
            SelectedIndex = Math.Max(0, Array.FindIndex(choices, choice => choice.Value == current)),
            ContentMeasured = true,
            TextInset = 25 * TextScale,
            FontSize = 21 * TextScale,
            FocusChanged = focused => SelectConfigRow(focused, index),
            SelectionChanged = selected => WriteAppearanceSetting(entry.Id, choices[selected].Value)
        };
    }

    private UiElement AppearanceSlider(MenuEntry entry, int index, int minimum, int maximum, int value, Action<int> write)
    {
        return new UiNumericSlider
        {
            Id = entry.Id,
            Text = entry.Label,
            Max = maximum,
            Min = minimum,
            Step = 1,
            Value = value,
            ContentMeasured = true,
            TextInset = 25 * TextScale,
            FontSize = 21 * TextScale,
            ValueWidth = 45 * TextScale,
            FocusChanged = focused => SelectConfigRow(focused, index),
            ValueChanged = next => write((int)MathF.Round(next))
        };
    }

    private sealed class InterfaceStyleRow(string vector, string custom, bool vectorActive, Action<bool> choose) : UiSettingRow
    {
        protected override float MeasureValueWidth() => 2 * (Math.Max(MeasureText(vector, EffectiveFontSize).Width, MeasureText(custom, EffectiveFontSize).Width) + 18);
        protected override float MeasureValueHeight(float width) => Math.Max(MeasureText(vector, EffectiveFontSize, width / 2).Height, MeasureText(custom, EffectiveFontSize, width / 2).Height) + 6;

        protected override void DrawSelf(IUiCanvas canvas, UiTheme theme)
        {
            DrawLabel(canvas, theme);
            for (int index = 0; index < 2; index++)
            {
                bool isVector = index == 0;
                UiRect bounds = ValueBounds;
                float half = bounds.Width / 2;
                var button = new UiRect(bounds.X + (isVector ? 0 : half) + 1, bounds.Y, Math.Max(0, half - 2), bounds.Height);
                if (isVector == vectorActive)
                {
                    theme.Selection(canvas, button, underline: true);
                }
                canvas.Text(isVector ? vector : custom, EffectiveFontSize, button.Inset(3), theme.Foreground, UiAlignment.Center, UiTextFlow.Wrap);
            }
        }

        public override bool Key(UiKey key)
        {
            if (key is not (UiKey.Left or UiKey.Right or UiKey.Confirm))
            {
                return false;
            }
            choose(key == UiKey.Left);
            return true;
        }

        public override void Pointer(float x, float y)
        {
            if (ValueBounds.Contains(x, y))
            {
                choose(x < ValueBounds.X + ValueBounds.Width / 2);
            }
        }
    }
}
