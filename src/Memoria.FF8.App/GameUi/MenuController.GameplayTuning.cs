using System.Globalization;
using Memoria.FF8.Runtime;
using Memoria.FF8.Ui;

namespace Memoria.FF8.GameUi;

public sealed partial class MenuController
{
    private Func<GameplayTuning>? readGameplayTuning;
    private Action<GameplayTuning>? writeGameplayTuning;
    private Func<string, string?>? gameplayTuningLock;
    private Func<string>? gameplayTuningStatus;
    private GameplayTuning gameplayTuningDraft = new();
    private int gameplayTuningPage;
    private string gameplayNumberField = nameof(GameplayTuning.DrawBonus);
    private string gameplayNumberDraft = "";
    private bool gameplayNumberReplace;

    internal bool GameplayTuningAvailable => readGameplayTuning is not null && writeGameplayTuning is not null && !IsFixtureContext;

    internal void ConnectGameplayTuning(Func<GameplayTuning> read, Action<GameplayTuning> write, Func<string, string?>? unavailableReason = null, Func<string>? status = null)
    {
        readGameplayTuning = read;
        writeGameplayTuning = write;
        gameplayTuningLock = unavailableReason;
        gameplayTuningStatus = status;
    }

    private static readonly string[][] GameplayTuningFields =
    [
        [nameof(GameplayTuning.DrawBonus), nameof(GameplayTuning.ApMultiplier), nameof(GameplayTuning.ExperienceMultiplier), nameof(GameplayTuning.GuardianExperienceMultiplier)],
        [nameof(GameplayTuning.UnlimitedMagic), nameof(GameplayTuning.MaximumDamage)],
        ["First", "Second", "Third", "Fourth", nameof(GameplayTuning.UnrestrictedScanRotation)]
    ];

    private string RuleText(string key, string fallback) => SystemText("debug.gameplay." + key, fallback);

    private string GameplayTuningLabel(string field) => field switch
    {
        "DrawBonus" => RuleText("draw-bonus", "Draw bonus"),
        "ApMultiplier" => RuleText("ap-multiplier", "AP multiplier"),
        "ExperienceMultiplier" => RuleText("character-exp", "Character EXP multiplier"),
        "GuardianExperienceMultiplier" => RuleText("gf-exp", "GF EXP multiplier"),
        "UnlimitedMagic" => RuleText("infinite-magic", "Infinite magic"),
        "MaximumDamage" => RuleText("maximum-damage", "Maximum damage"),
        "UnrestrictedScanRotation" => RuleText("scan-rotation", "Free Scan rotation"),
        "First" or "Second" or "Third" or "Fourth" => FormatSystemText("debug.gameplay.rare-slot", "Rare Item · Slot {0}", Array.IndexOf(GameplayTuningFields[2], field) + 1),
        _ => throw new ArgumentOutOfRangeException(nameof(field))
    };

    private string GameplayTuningGroup(int page) => page switch
    {
        0 => RuleText("group.rewards", "Rewards & Draw"),
        1 => RuleText("group.battle", "Magic & damage"),
        _ => RuleText("group.rare", "Rare Item & Scan")
    };

    private static bool IsRareItemField(string field) => field is "First" or "Second" or "Third" or "Fourth";
    private static bool IsGameplayToggle(string field) => field is "UnlimitedMagic" or "UnrestrictedScanRotation";
    private string? GameplayTuningLock(string field) => gameplayTuningLock?.Invoke(IsRareItemField(field) ? nameof(GameplayTuning.RareItem) : field);
    private decimal RareItemTotal => gameplayTuningDraft.RareItem.First + gameplayTuningDraft.RareItem.Second + gameplayTuningDraft.RareItem.Third + gameplayTuningDraft.RareItem.Fourth;
    private decimal GameplayTuningValue(string field) => field switch
    {
        "DrawBonus" => gameplayTuningDraft.DrawBonus,
        "ApMultiplier" => gameplayTuningDraft.ApMultiplier,
        "ExperienceMultiplier" => gameplayTuningDraft.ExperienceMultiplier,
        "GuardianExperienceMultiplier" => gameplayTuningDraft.GuardianExperienceMultiplier,
        "MaximumDamage" => gameplayTuningDraft.MaximumDamage,
        "First" => gameplayTuningDraft.RareItem.First,
        "Second" => gameplayTuningDraft.RareItem.Second,
        "Third" => gameplayTuningDraft.RareItem.Third,
        "Fourth" => gameplayTuningDraft.RareItem.Fourth,
        _ => 0
    };

    private string GameplayTuningDisplay(string field)
    {
        if (IsGameplayToggle(field))
        {
            bool enabled = field == "UnlimitedMagic" ? gameplayTuningDraft.UnlimitedMagic : gameplayTuningDraft.UnrestrictedScanRotation;
            return enabled ? SystemText("setting.value.on", "On") : SystemText("setting.value.off", "Off");
        }
        return GameplayTuningValue(field).ToString("0.######", CultureInfo.InvariantCulture) + (IsRareItemField(field) ? "%" : field.EndsWith("Multiplier", StringComparison.Ordinal) ? "\u00D7" : "");
    }

    private void RegisterGameplayTuningScreens()
    {
        Register(new MenuScreenDefinition
        {
            Id = "debug-gameplay-rules",
            Title = "Gameplay rules",
            TitleText = c => c.RuleText("title", "Gameplay rules"),
            Help = "Edit a draft, then Apply. Save the game to retain these rules.",
            HelpText = c => c.RuleText("help", "Edit a draft, then Apply. Save the game to retain these rules."),
            Entries = c => c.GameplayTuningEntries()
        });
        Register(new MenuScreenDefinition
        {
            Id = "debug-gameplay-number",
            Title = "Enter value",
            TitleText = c => c.RuleText("number.title", "Enter value"),
            Help = "Type a number or use the keypad. Accept stages it; Cancel keeps the previous value.",
            HelpText = c => c.RuleText("number.help", "Type a number or use the keypad. Accept stages it; Cancel keeps the previous value."),
            Columns = 4,
            Entries = c => c.GameplayNumberEntries()
        });
    }

    private IReadOnlyList<MenuEntry> GameplayTuningEntries()
    {
        List<MenuEntry> rows = [];
        foreach (string field in GameplayTuningFields[gameplayTuningPage])
        {
            string? locked = GameplayTuningLock(field);
            string help = locked ?? (field switch
            {
                "UnlimitedMagic" => RuleText("help.infinite-magic", "Cast without consuming magic stock or cooldown costs. Overrides the spell-use rules."),
                "UnrestrictedScanRotation" => RuleText("help.scan-rotation", "Allow rotation of every scanned target. Applies immediately, including during Scan."),
                "MaximumDamage" => RuleText("help.maximum-damage", "Cap all positive HP damage, including attacks that break the normal limit: 0–100000. Healing and instant KO are unchanged."),
                _ when IsRareItemField(field) => RuleText("help.rare-slot", "Percentage from 0 to 100. All four slots must total exactly 100%."),
                _ => RuleText("help.reward", "Whole number from 0 to 100. Zero disables this bonus or reward.")
            });
            string label = GameplayTuningLabel(field) + "   " + GameplayTuningDisplay(field);
            rows.Add(new MenuEntry(field, label, help, Action: new MenuAction("gameplay-rule-edit", field), Enabled: GameplayTuningAvailable && locked is null) { DisabledReason = locked });
        }
        rows.Add(new("previous", RuleText("previous", "Previous page"), RuleText("help.previous", "Keep the draft and show the previous group."), Action: new("gameplay-rule-page", Value: "-1")));
        rows.Add(new("next", RuleText("next", "Next page"), RuleText("help.next", "Keep the draft and show the next group."), Action: new("gameplay-rule-page", Value: "1")));
        rows.Add(new("apply", RuleText("apply", "Apply"), RareItemTotal == 100m ? RuleText("help.apply", "Apply this draft to the current game. Save normally to retain it.") : RuleText("help.rare-total", "Rare Item slots must total exactly 100% before applying."), Action: new("gameplay-rule-apply"), Enabled: GameplayTuningAvailable && RareItemTotal == 100m));
        rows.Add(new("cancel", RuleText("cancel", "Cancel"), RuleText("help.cancel", "Discard the draft."), Action: new("menu-back")));
        return rows;
    }

    private UiElement BuildGameplayTuning()
    {
        IReadOnlyList<MenuEntry> entries = Entries;
        var rows = SettingsStack("debug-gameplay-rows");
        for (int index = 0; index < entries.Count; index++)
        {
            MenuEntry entry = entries[index];
            if (entry.Action is not { Kind: "gameplay-rule-edit" } editor)
            {
                rows.Children.Add(BuildSettingsActionRow(entry, index));
                continue;
            }

            string field = editor.SubjectId;
            string label = GameplayTuningLabel(field);
            if (IsGameplayToggle(field))
            {
                int selected = index;
                rows.Children.Add(new UiToggleSettingRow
                {
                    Id = entry.Id,
                    Text = label,
                    Value = field == "UnlimitedMagic" ? gameplayTuningDraft.UnlimitedMagic : gameplayTuningDraft.UnrestrictedScanRotation,
                    OnText = SystemText("setting.value.on", "On"),
                    OffText = SystemText("setting.value.off", "Off"),
                    FontSize = 21 * TextScale,
                    PointerSize = 14 * TextScale,
                    TextInset = 25 * TextScale,
                    ReadOnly = !entry.Enabled,
                    LabelLocked = !entry.Enabled,
                    FocusChanged = focused => SelectConfigRow(focused, selected),
                    ValueChanged = _ => Activate(selected)
                });
            }
            else
            {
                rows.Children.Add(BuildSettingsActionRow(entry with { Label = label }, index, GameplayTuningDisplay(field) + " ›"));
            }
        }

        UiStack navigation = SettingsStack("debug-gameplay-groups");
        for (int index = 0; index < GameplayTuningFields.Length; index++)
        {
            int group = index;
            navigation.Children.Add(new SettingsSectionRow(index == gameplayTuningPage)
            {
                Id = "settings-nav-debug-gameplay-" + index,
                Text = GameplayTuningGroup(index),
                FontSize = 17 * TextScale,
                TextInset = 20 * TextScale,
                Click = () =>
                {
                    gameplayTuningPage = group;
                    Select(0, Entries.Count);
                    FocusSettingsPane(SettingsPane.Content);
                }
            });
        }
        navigation.Children.Add(SettingsCommand("settings-navigation-back", SettingsText("close-pane", "Close pane"), () => FocusSettingsPane(SettingsPane.Content)));
        MenuEntry? selectedEntry = SelectedEntry;
        UiStack readouts = SettingsStack("debug-gameplay-readouts");
        readouts.Children.Add(Label(FormatSystemText("debug.gameplay.rare-total", "Rare Item total: {0}%", RareItemTotal.ToString("0.######", CultureInfo.CurrentCulture)), 17, UiTextFlow.Wrap));
        if (RareItemTotal != 100m)
        {
            readouts.Children.Add(Label(RuleText("help.rare-total", "Rare Item slots must total exactly 100% before applying."), 17, UiTextFlow.Wrap));
        }
        readouts.Children.Add(Label(gameplayTuningStatus?.Invoke() switch
        {
            "Changes take effect after the current battle." => RuleText("status.pending", "Changes take effect after the current battle."),
            "Changes apply to this playthrough." => RuleText("status.current", "Changes apply to this playthrough."),
            string supplied => supplied,
            _ => RuleText("status.fallback", "Battle changes may wait until the next battle.")
        }, 17, UiTextFlow.Wrap));
        string selectedTitle = selectedEntry?.Action?.Kind == "gameplay-rule-edit" ? GameplayTuningLabel(selectedEntry.Id) : selectedEntry?.Label ?? CurrentScreen.Title;
        string selectedHelp = Message.Length > 0 ? Message : selectedEntry?.Help ?? CurrentScreen.Help;
        UiElement details = BuildSettingsInspector(selectedTitle, selectedHelp, CurrentScreen.Help, readouts);
        string breadcrumb = FormatSystemText("settings.workspace.breadcrumb", "{0}  ›  {1}", CurrentScreen.Title, GameplayTuningGroup(gameplayTuningPage));
        return BuildSettingsWorkspace(BuildSettingsPaneScroll("navigation", navigation), BuildSettingsPaneScroll("content", rows), details, breadcrumb: breadcrumb);
    }

    private IReadOnlyList<MenuEntry> GameplayNumberEntries()
    {
        string[] keys = ["7", "8", "9", "Clear", "4", "5", "6", "Delete", "1", "2", "3", ".", "0", "Accept", "Cancel"];
        return keys.Select(key => new MenuEntry(key, key switch
        {
            "Clear" => SystemText("common.clear", "Clear"),
            "Delete" => SystemText("common.delete", "Delete"),
            "Accept" => RuleText("number.accept", "Accept"),
            "Cancel" => RuleText("cancel", "Cancel"),
            _ => key
        }, key == "Accept" ? RuleText("number.stage", "Stage this value in the draft.") : RuleText("number.input", "Enter value using the keyboard or keypad."),
            Action: key == "Cancel" ? new("menu-back") : new("gameplay-rule-number", Value: key), Enabled: key != "." || IsRareItemField(gameplayNumberField))).ToArray();
    }

    private UiElement BuildGameplayNumber()
    {
        UiStack body = SettingsStack("debug-gameplay-number-body");
        body.Children.Add(Label(FormatSystemText("debug.gameplay.number.value", "{0}   {1}", GameplayTuningLabel(gameplayNumberField), gameplayNumberDraft), 24, UiTextFlow.Wrap));
        if (Message.Length > 0)
        {
            body.Children.Add(Label(Message, 18, UiTextFlow.Wrap));
        }
        var keypad = new UiGrid { Gap = 6 };
        for (int index = 0; index < 4; index++)
        {
            keypad.ColumnDefinitions.Add(UiGridLength.Star());
            keypad.RowDefinitions.Add(UiGridLength.Auto);
        }
        IReadOnlyList<MenuEntry> entries = Entries;
        for (int index = 0; index < entries.Count; index++)
        {
            int selected = index;
            MenuEntry entry = entries[index];
            UiButton button = SettingsCommand(entry.Id, entry.Label, () => Activate(selected));
            button.Enabled = entry.Enabled;
            button.FocusChanged = focused => SelectConfigRow(focused, selected);
            Place(keypad, button, index / 4, index % 4);
        }
        body.Children.Add(keypad);
        string limits = IsRareItemField(gameplayNumberField)
            ? RuleText("number.rare-limit", "0–100%, up to six decimal places. Total must equal 100%.")
            : FormatSystemText("debug.gameplay.number.whole", "Whole number: 0–{0}", gameplayNumberField == "MaximumDamage" ? 100000 : 100);
        UiElement details = BuildSettingsInspector(GameplayTuningLabel(gameplayNumberField), CurrentScreen.Help, limits);
        return BuildSettingsWorkspace(new UiElement { Visible = false }, BuildSettingsPaneScroll("content", body), details);
    }

    public bool EnterGameplayNumberCharacter(char character)
    {
        if (!IsOpen || ScreenId != "debug-gameplay-number")
        {
            return false;
        }
        if (character == '\b')
        {
            EditGameplayNumber("Delete");
        }
        else if (character is >= '0' and <= '9' || character is '.' or ',')
        {
            EditGameplayNumber(character == ',' ? "." : character.ToString());
        }
        return true;
    }

    private void EditGameplayNumber(string key)
    {
        if (key == "Clear")
        {
            gameplayNumberDraft = "";
        }
        else if (key == "Delete")
        {
            gameplayNumberDraft = gameplayNumberDraft.Length > 0 ? gameplayNumberDraft[..^1] : "";
        }
        else
        {
            string next = gameplayNumberReplace ? "" : gameplayNumberDraft;
            if (next.Length < 12 && (key != "." || !next.Contains('.')))
            {
                gameplayNumberDraft = next + key;
            }
        }
        gameplayNumberReplace = false;
        Message = "";
        _view = null;
    }

    private bool ExecuteGameplayTuningAction(MenuAction action)
    {
        if (!action.Kind.StartsWith("gameplay-rule-", StringComparison.Ordinal))
        {
            return false;
        }
        if (!GameplayTuningAvailable)
        {
            return true;
        }
        if (action.Kind == "gameplay-rule-open")
        {
            gameplayTuningDraft = readGameplayTuning!();
            gameplayTuningPage = 0;
            Push("debug-gameplay-rules");
        }
        else if (ScreenId == "debug-gameplay-rules")
        {
            if (action.Kind == "gameplay-rule-page")
            {
                gameplayTuningPage = (gameplayTuningPage + (action.Value == "-1" ? 2 : 1)) % 3;
                Select(0, Entries.Count);
            }
            else if (action.Kind == "gameplay-rule-edit" && GameplayTuningFields[gameplayTuningPage].Contains(action.SubjectId) && GameplayTuningLock(action.SubjectId) is null)
            {
                if (IsGameplayToggle(action.SubjectId))
                {
                    gameplayTuningDraft = action.SubjectId == "UnlimitedMagic" ? gameplayTuningDraft with { UnlimitedMagic = !gameplayTuningDraft.UnlimitedMagic } : gameplayTuningDraft with { UnrestrictedScanRotation = !gameplayTuningDraft.UnrestrictedScanRotation };
                }
                else
                {
                    gameplayNumberField = action.SubjectId;
                    gameplayNumberDraft = GameplayTuningValue(action.SubjectId).ToString("0.######", CultureInfo.InvariantCulture);
                    gameplayNumberReplace = true;
                    Push("debug-gameplay-number");
                }
            }
            else if (action.Kind == "gameplay-rule-apply")
            {
                try
                {
                    gameplayTuningDraft.Validate();
                    writeGameplayTuning!(gameplayTuningDraft);
                    Back();
                    _liveData = null;
                    SetSystemMessage(() => RuleText("status.applied", "Gameplay rules applied. Save the game to retain them."));
                }
                catch (Exception exception) when (exception is InvalidDataException or InvalidOperationException or ArgumentException)
                {
                    Message = exception.Message;
                }
            }
        }
        else if (ScreenId == "debug-gameplay-number" && action.Kind == "gameplay-rule-number")
        {
            if (action.Value == "Accept")
            {
                AcceptGameplayNumber();
            }
            else if (action.Value is "Clear" or "Delete" or "." || action.Value is { Length: 1 } digit && digit[0] is >= '0' and <= '9')
            {
                EditGameplayNumber(action.Value!);
            }
        }
        return true;
    }

    private void AcceptGameplayNumber()
    {
        bool rare = IsRareItemField(gameplayNumberField);
        if (GameplayTuningLock(gameplayNumberField) is string reason)
        {
            Message = reason;
            return;
        }
        int maximum = gameplayNumberField == "MaximumDamage" ? 100000 : 100;
        int decimalPlaces = gameplayNumberDraft.Contains('.') ? gameplayNumberDraft.Length - gameplayNumberDraft.IndexOf('.') - 1 : 0;
        if (!decimal.TryParse(gameplayNumberDraft, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out decimal value) || value < 0 || value > maximum || decimalPlaces > (rare ? 6 : 0))
        {
            SetSystemMessage(() => rare ? RuleText("number.invalid-rare", "Enter 0–100 with up to six decimal places.") : FormatSystemText("debug.gameplay.number.invalid-whole", "Enter a whole number from 0 to {0}.", maximum));
            return;
        }
        gameplayTuningDraft = gameplayNumberField switch
        {
            "DrawBonus" => gameplayTuningDraft with { DrawBonus = (int)value },
            "ApMultiplier" => gameplayTuningDraft with { ApMultiplier = (int)value },
            "ExperienceMultiplier" => gameplayTuningDraft with { ExperienceMultiplier = (int)value },
            "GuardianExperienceMultiplier" => gameplayTuningDraft with { GuardianExperienceMultiplier = (int)value },
            "MaximumDamage" => gameplayTuningDraft with { MaximumDamage = (int)value },
            "First" => gameplayTuningDraft with { RareItem = gameplayTuningDraft.RareItem with { First = value } },
            "Second" => gameplayTuningDraft with { RareItem = gameplayTuningDraft.RareItem with { Second = value } },
            "Third" => gameplayTuningDraft with { RareItem = gameplayTuningDraft.RareItem with { Third = value } },
            "Fourth" => gameplayTuningDraft with { RareItem = gameplayTuningDraft.RareItem with { Fourth = value } },
            _ => gameplayTuningDraft
        };
        Back();
    }
}
