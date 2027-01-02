using System.Globalization;
using System.Text;
using Memoria.FF8.Runtime;
using Memoria.FF8.Ui;

namespace Memoria.FF8.GameUi;

public sealed record NamePromptOptions(int MaximumLength = GameNames.MaximumLength, string? DefaultName = null, UiImageSource? Portrait = null, Func<string, bool>? AcceptsDraft = null, bool JapanesePages = false);

internal sealed record DebugNameTarget(int Subject, string Name, string Category);

public sealed partial class MenuController
{
    private const int NameColumns = 14;
    private const int NameRows = 7;
    private const int NameCells = NameColumns * NameRows;
    private static readonly (string Title, string Characters)[] DefaultNamePages = CreateNamePages();
    private static readonly (string Title, string Characters)[] JapaneseNamePages =
    [
        ("Hiragana", new string(Enumerable.Range(0x3041, 0x3093 - 0x3041 + 1).Select(value => (char)value).ToArray())),
        ("Katakana", new string(Enumerable.Range(0x30A1, 0x30F4 - 0x30A1 + 1).Select(value => (char)value).ToArray()) + "・ー"),
        DefaultNamePages[0]
    ];
    private (string Title, string Characters)[] NamePages => _nameOptions?.JapanesePages == true ? JapaneseNamePages : DefaultNamePages;
    private Func<IReadOnlyList<DebugNameTarget>>? _readNames;
    private Action<int, string>? _writeName;
    private Action<string>? _acceptName;
    private DebugNameTarget? _nameTarget;
    private string _nameDraft = "";
    private NamePromptOptions? _nameOptions;
    private int NameMaximumLength => _nameOptions?.MaximumLength ?? GameNames.MaximumLength;
    private char? _nameHighSurrogate;
    private int _namePage;
    private bool _nameKeyboard;
    public bool IsNamingScreen => ScreenId is "debug-names" or "debug-name-input" or "name-input" or RosterName or AppearanceNameEditor;
    public bool IsEditingName => IsOpen && (ScreenId == AppearanceNameEditor ? _nameOptions is not null : ScreenId is "debug-name-input" or "name-input" or RosterName && _nameTarget is not null);
    public bool IsNamePrompt => IsEditingName && ScreenId == "name-input";
    internal bool NamingControllerConnected { get; set; }
    internal bool IsTypingName => IsEditingName && _nameKeyboard && SelectedIndex < NameCells;
    internal bool NamingAvailable => _writeName is not null && _readNames?.Invoke().Count > 0;
    internal string NameDraft => _nameDraft;

    internal void ConnectNaming(Func<IReadOnlyList<DebugNameTarget>> read, Action<int, string> write)
    {
        _readNames = read;
        _writeName = write;
    }

    public void OpenNamePrompt(int subject, string name, Action<string> accept, NamePromptOptions? options = null)
    {
        if (options is null ? !GameNames.IsValidSubject(subject) && !GameNames.TryGuardianForceId(subject, out _) : subject < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(subject));
        }
        if (options is { MaximumLength: < 1 or > GameNames.MaximumLength })
        {
            throw new ArgumentOutOfRangeException(nameof(options));
        }
        Open("name-input");
        _acceptName = accept;
        BeginName(new DebugNameTarget(subject, name, GameNames.TryGuardianForceId(subject, out _) ? "Guardian Force" : "Character"), options);
    }

    private void BeginName(DebugNameTarget? target, NamePromptOptions? options = null)
    {
        _nameOptions = options;
        _nameTarget = target;
        _nameDraft = target?.Name ?? "";
        _nameHighSurrogate = null;
        _namePage = 0;
        _nameKeyboard = !NamingControllerConnected;
        _selections[ScreenId] = 0;
        _view = null;
    }

    private void RegisterNamingScreens()
    {
        Register(new MenuScreenDefinition
        {
            Id = "item-name-confirm",
            Title = "Item · Name",
            Help = "Use this item to change the name?",
            Entries = c => [new MenuEntry("yes", SystemText("ui.registernamingscreens.entry.label.yes", "Yes"), SystemText("ui.registernamingscreens.entry.help.use.one.item.and.open.name.entry", "Use one item and open name entry."), Action: new MenuAction("item-use", TargetId: "character-0")), new MenuEntry("no", SystemText("ui.registernamingscreens.entry.label.no", "No"), SystemText("ui.registernamingscreens.entry.help.return.without.using.the.item", "Return without using the item."), Action: new MenuAction("menu-back"))],
            Details = c => [c.Item?.Name ?? "", SystemText("ui.registernamingscreens.details.change.this.name", "Change this name?"), SystemText("ui.registernamingscreens.details.the.item.is.used.when.you.choose.yes", "The item is used when you choose Yes.")],
            BuildContent = (c, panel) =>
            {
                UiGrid page = Grid([1.2f, 5], [1], 4);
                Place(page, c.NativeMenuHeader(SystemText("ui.registernamingscreens.nativemenuheader.item", "Item")), 0);
                UiGrid confirmation = Grid([1, 2, 2, 1], [1, 2, 1]);
                Place(confirmation, c.Panel(null, c.Lines([c.Item?.Name ?? "", SystemText("ui.registernamingscreens.details.change.the.name", "Change the name?")], 24)), 1, 1);
                Place(confirmation, c.Panel(null, c.Commands(48, 26)), 2, 1);
                Place(page, confirmation, 1);
                panel.Children.Add(page);
            }
        });
        Register(new MenuScreenDefinition
        {
            Id = "debug-names",
            Title = "Names",
            Help = "Select a character or Guardian Force to rename.",
            Entries = c => c._readNames?.Invoke().Select(target => new MenuEntry(target.Subject.ToString(CultureInfo.InvariantCulture), c.FormatSystemText("debug.names.target", "{0} · {1}", c.DebugNameCategory(target.Category), target.Name), SystemText("ui.registernamingscreens.entry.help.edit.this.name.in.the.current.game", "Edit this name in the current game."), Action: new MenuAction("name-edit", target.Subject.ToString(CultureInfo.InvariantCulture)))).ToArray() ?? [],
            Details = _ => [SystemText("ui.registernamingscreens.details.characters.and.guardian.forces", "Characters and Guardian Forces"), SystemText("ui.registernamingscreens.details.select.a.name.to.edit.it", "Select a name to edit it."), SystemText("ui.registernamingscreens.details.confirm.applies.to.the.current.game", "Confirm applies to the current game."), SystemText("ui.registernamingscreens.details.cancel.discards.the.draft", "Cancel discards the draft."), SystemText("ui.registernamingscreens.details.save.the.game.to.keep.your.changes", "Save the game to keep your changes.")]
        });
        foreach (string id in new[] { "debug-name-input", "name-input", RosterName, AppearanceNameEditor })
        {
            Register(new MenuScreenDefinition
            {
                Id = id,
                Title = SystemText("ui.registernamingscreens.title.name.input", "Name Input"),
                TitleText = c => id == AppearanceNameEditor ? c.AppearanceText("name", "Preset name") : c.SystemText("ui.registernamingscreens.title.name.input", "Name Input"),
                Help = SystemText("ui.registernamingscreens.help.name.the.character", "Name the character."),
                HelpText = c => id == AppearanceNameEditor ? c.AppearanceText("name-help", "Choose a new name for this preset.") : c.SystemText("ui.registernamingscreens.help.name.the.character", "Name the character."),
                Columns = NameColumns,
                Entries = c => c.NameInputEntries(),
                BuildContent = (c, panel) => panel.Children.Add(c.BuildNameInput())
            });
        }
    }

    private static (string Title, string Characters)[] CreateNamePages()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        Encoding western = Encoding.GetEncoding(1252);
        string english = "ABCDEFGHIJKLMN" + "OPQRSTUVWXYZ".PadRight(NameColumns, '\0') + new string('\0', NameColumns) + "abcdefghijklmn" + "opqrstuvwxyz".PadRight(NameColumns, '\0') + ".,:?!_-()".PadRight(NameColumns, '\0') + "0123456789".PadRight(NameColumns, '\0');
        string symbols = new string(Enumerable.Range(32, 95).Select(value => (char)value).Where(character => !english.Contains(character)).ToArray());
        symbols += string.Concat(Enumerable.Range(128, 128).Where(value => value is not (129 or 141 or 143 or 144 or 157)).Select(value => western.GetString([(byte)value])));
        string cyrillic = "АБВГДЕЁЖЗИЙКЛМНОПРСТУФХЦЧШЩЪЫЬЭЮЯабвгдеёжзийклмнопрстуфхцчшщъыьэюя";
        cyrillic += new string(Enumerable.Range(0x400, 256).Select(value => (char)value).Where(character => !cyrillic.Contains(character)).ToArray());
        List<(string, string)> pages = [];
        foreach ((string title, string characters) in new[] { ("English", english), ("Symbols", symbols), ("Cyrillic", cyrillic) })
        {
            int count = (characters.Length + NameCells - 1) / NameCells;
            for (int page = 0; page < count; page++)
            {
                pages.Add((count == 1 ? title : $"{title} {page + 1}/{count}", characters.Substring(page * NameCells, Math.Min(NameCells, characters.Length - page * NameCells))));
            }
        }
        return pages.ToArray();
    }

    private IReadOnlyList<MenuEntry> NameInputEntries()
    {
        string characters = NamePages[_namePage].Characters;
        List<MenuEntry> entries = [];
        for (int index = 0; index < NameCells; index++)
        {
            if (_nameKeyboard)
            {
                entries.Add(new MenuEntry("letter-" + index, "", SystemText("ui.nameinputentries.entry.help.enter.a.name.using.your.keyboard", "Enter a name using your keyboard."), Action: new MenuAction("name-keyboard"), Enabled: index == 0));
                continue;
            }
            string letter = index < characters.Length && characters[index] != '\0' ? characters[index].ToString() : "";
            entries.Add(new MenuEntry("letter-" + index, letter == " " ? "␣" : letter, SystemText("ui.nameinputentries.entry.help.append.this.character", "Append this character."), Action: new MenuAction("name-letter", Value: letter), Enabled: letter.Length > 0 && (_nameOptions?.AcceptsDraft?.Invoke(letter) ?? true)));
        }
        string secondPage = _nameOptions?.JapanesePages == true ? "Hiragana" : "Symbols";
        string thirdPage = _nameOptions?.JapanesePages == true ? "Katakana" : "Cyrillic";
        entries.AddRange(new[] { ("Keyboard", "name-keyboard", ""), ("English", "name-page", "English"), (secondPage, "name-page", secondPage), (thirdPage, "name-page", thirdPage), ("Space", "name-letter", " "), ("Confirm", "name-save", ""), ("Delete", "name-delete", ""), ("Default", "name-default", ""), ("Clear", "name-clear", ""), ("Cancel", "menu-back", "") }.Select((entry, index) => new MenuEntry("name-command-" + index, NameCommandLabel(entry.Item1), NameCommandLabel(entry.Item1), Action: new MenuAction(entry.Item2, Value: entry.Item3), Enabled: (index != 9 || !IsNamePrompt) && (entry.Item2 != "name-page" || NamePages.Any(page => page.Title.StartsWith(entry.Item3, StringComparison.Ordinal) && CanSelectNamePage(page.Characters))))));
        return entries;
    }

    private string NameCommandLabel(string label) => label switch
    {
        "Keyboard" => SystemText("controls.device.keyboard", "Keyboard"),
        "Clear" => SystemText("common.clear", "Clear"),
        "Delete" => SystemText("common.delete", "Delete"),
        "Cancel" => SystemText("common.cancel", "Cancel"),
        _ => SystemText("debug.names.key." + label.ToLowerInvariant(), label)
    };

    private string NamePageLabel()
    {
        string title = NamePages[_namePage].Title;
        int separator = title.IndexOf(' ');
        return separator == -1 ? NameCommandLabel(title) : NameCommandLabel(title[..separator]) + title[separator..];
    }

    private bool CanSelectNamePage(string characters)
    {
        return characters.Any(character => character != '\0' && (_nameOptions?.AcceptsDraft?.Invoke(character.ToString()) ?? true));
    }

    private void CycleNamePage(int direction)
    {
        for (int count = 0; count < NamePages.Length; count++)
        {
            _namePage = (_namePage + direction + NamePages.Length) % NamePages.Length;
            if (CanSelectNamePage(NamePages[_namePage].Characters))
            {
                return;
            }
        }
    }

    private UiElement BuildNameInput()
    {
        UiGrid page = Grid([0.65f, 2.4f, 4.6f, 0.65f], [1, 3.25f], 5);
        bool presetName = ScreenId == AppearanceNameEditor;
        UiPanel title = Panel(null, Label(presetName ? AppearanceText("name", "Preset name") : SystemText("ui.buildnameinput.label.name.input", "Name Input"), 27));
        title.HorizontalAlignment = UiAlignment.End;
        title.Width = 220;
        Place(page, title, 0, 1);
        int? portraitId = _nameTarget?.Subject switch
        {
            0 => 0,
            1 => 4,
            >= 33 and <= 42 => _nameTarget.Subject - 32,
            _ => null
        };
        bool guardian = GameNames.TryGuardianForceId(_nameTarget?.Subject ?? -1, out int guardianId);
        UiImage portrait = _nameTarget?.Subject switch
        {
            _ when _nameOptions?.Portrait is UiImageSource suppliedPortrait => new UiImage { Source = suppliedPortrait },
            2 => Artwork(UiImageKind.AngeloPortrait, 0),
            GameNames.BokoSubject => Artwork(UiImageKind.ChocoboPortrait, 0),
            GameNames.GrieverSubject => Artwork(UiImageKind.GrieverPortrait, 0),
            _ when guardian => Artwork(UiImageKind.GuardianForcePortrait, Data.GuardianForces.FirstOrDefault(force => force.NativeId == guardianId)?.PortraitId ?? (guardianId < 16 ? guardianId : null)),
            _ => Artwork(UiImageKind.CharacterPortrait, portraitId)
        };
        if (!presetName)
        {
            Place(page, portrait, 1, 0);
        }
        UiGrid identity = Grid([1, 1.4f], [1], 3);
        string instruction = presetName ? AppearanceText("name-help", "Choose a new name for this preset.") : guardian ? SystemText("ui.buildnameinput.label.name.the.guardian.force", "Name the Guardian Force") : SystemText("ui.buildnameinput.label.name.the.character", "Name the character");
        Place(identity, Panel(SystemText("ui.buildnameinput.panel.help", "HELP"), Label(instruction, 24)), 0);
        UiGrid name = Grid([1, 0.45f], [1], 0);
        Place(name, Label(_nameDraft + "_", 28), 0);
        int length = presetName ? _nameDraft.Length : StringInfo.ParseCombiningCharacters(_nameDraft).Length;
        Place(name, Label($"{length}/{NameMaximumLength}", 15), 1);
        Place(identity, Panel(SystemText("ui.buildnameinput.panel.name", "NAME"), name), 1);
        Place(page, identity, 1, presetName ? 0 : 1, 1, presetName ? 2 : 1);
        (UiPanel commands, UiPanel input) = BuildNameControls();
        Place(page, commands, 2, 0);
        Place(page, input, 2, 1);
        Place(page, Panel(null, Label(Message.Length > 0 ? Message : _nameOptions is null ? SystemText("ui.buildnameinput.label.20.characters", "20 characters") : FormatSystemText("debug.names.supported-characters", "{0} supported characters", NameMaximumLength), 16)), 3, 0, 1, 2);
        return page;
    }

    internal UiView BuildNamePad(float width, float height, UiRect area)
    {
        if (_view is not null)
        {
            return _view;
        }
        UiAnchorPanel root = new() { Padding = new UiThickness(area.X, area.Y, width - area.Right, height - area.Bottom) };
        UiGrid pad = Grid([1], [1, 2.45f], 6);
        (UiPanel commands, UiPanel input) = BuildNameControls(compact: true);
        commands.Padding = new UiThickness(32, 12, 10, 12);
        Place(pad, commands, 0, 0);
        Place(pad, input, 0, 1);
        root.Children.Add(pad);
        _view = new UiView(root) { DesignWidth = width, DesignHeight = height, ViewportMode = UiViewportMode.Fit };
        _view.Resize(width, height);
        string? selected = SelectedEntry?.Id;
        _view.Focus(FocusableDescendants(root).First(element => element.Id == selected));
        return _view;
    }

    private (UiPanel Commands, UiPanel Input) BuildNameControls(bool compact = false)
    {
        int commandCount = compact && IsNamePrompt ? 9 : 10;
        UiGrid commands = new() { Columns = 1, Rows = commandCount, Gap = 1 };
        UiGrid keys = new() { Columns = NameColumns, Rows = NameRows, Gap = 0 };
        IReadOnlyList<MenuEntry> entries = Entries;
        for (int index = 0; index < NameCells + commandCount; index++)
        {
            if (_nameKeyboard && index < NameCells)
            {
                continue;
            }
            int selected = index;
            UiButton button = new() { Id = entries[index].Id, DrawBackground = false, HighlightSelection = false, PointerSize = index < NameCells ? 12 : 18, Enabled = entries[index].Enabled, Click = () => Activate(selected) };
            button.Children.Add(new UiLabel { Text = entries[index].Label, TextFlow = UiTextFlow.SingleLine, Muted = !entries[index].Enabled, FontSize = (index < NameCells ? 24 : 22) * TextScale, HorizontalAlignment = index < NameCells ? UiAlignment.Center : UiAlignment.Start, VerticalAlignment = UiAlignment.Center });
            if (index < NameCells)
            {
                Place(keys, button, index / NameColumns, index % NameColumns);
            }
            else
            {
                Place(commands, button, index - NameCells);
            }
        }
        UiElement input = keys;
        if (_nameKeyboard)
        {
            UiButton keyboard = new() { Id = "letter-0", DrawBackground = false, HighlightSelection = false, PointerSize = 0, Click = () => Execute(new MenuAction("name-keyboard")) };
            keyboard.Children.Add(Lines([SystemText("ui.buildnameinput.details.use.your.keyboard.to.enter.a.name", "Use your keyboard to enter a name."), SystemText("ui.buildnameinput.details.or.select.an.on.screen.keyboard", "Or select an on-screen keyboard"), SystemText("ui.buildnameinput.details.from.the.menu.on.the.left", "from the menu on the left.")], 22));
            input = keyboard;
        }
        return (Panel(null, commands), Panel(_nameKeyboard ? NameCommandLabel("Keyboard") : NamePageLabel(), input));
    }

    public bool EnterNameCharacter(char character)
    {
        if (!IsTypingName)
        {
            return false;
        }
        if (character == '\b')
        {
            DeleteNameCharacter();
        }
        else if (char.IsHighSurrogate(character))
        {
            _nameHighSurrogate = character;
        }
        else if (!char.IsControl(character))
        {
            string text = char.IsLowSurrogate(character) && _nameHighSurrogate is char high ? new string([high, character]) : character.ToString();
            _nameHighSurrogate = null;
            AppendNameText(text);
        }
        _view = null;
        return true;
    }

    public bool EnterNameText(string text)
    {
        if (!IsEditingName)
        {
            return false;
        }
        _nameHighSurrogate = null;
        AppendNameText(text);
        _view = null;
        return true;
    }

    public void SetNameDraft(string text)
    {
        if (!IsNameDraftValid(text))
        {
            throw new ArgumentException(ScreenId == AppearanceNameEditor ? AppearanceNameValidation() : SystemText("name.validation.character-limit", "Use at most 20 characters without control characters."), nameof(text));
        }
        _nameDraft = text;
        _nameHighSurrogate = null;
        _view = null;
    }

    private bool IsNameDraftValid(string text)
    {
        if (ScreenId == AppearanceNameEditor)
        {
            ReadOnlySpan<char> remaining = text;
            while (!remaining.IsEmpty)
            {
                if (Rune.DecodeFromUtf16(remaining, out Rune rune, out int consumed) != System.Buffers.OperationStatus.Done || Rune.IsControl(rune))
                {
                    return false;
                }
                remaining = remaining[consumed..];
            }
            return text.Length <= NameMaximumLength;
        }
        return GameNames.IsValidDraft(text) && StringInfo.ParseCombiningCharacters(text).Length <= NameMaximumLength && (_nameOptions?.AcceptsDraft?.Invoke(text) ?? true);
    }

    private string AppearanceNameValidation() => FormatSystemText("appearance.name-limit", "Enter a unique preset name of 1–{0} characters.", UiPreferences.MaximumAppearanceNameLength);

    private void AppendNameText(string text)
    {
        if (!IsNameDraftValid(_nameDraft + text))
        {
            SetSystemMessage(() => ScreenId == AppearanceNameEditor ? AppearanceNameValidation() : _nameOptions is null ? SystemText("ui.appendnametext.message.names.can.contain.at.most.20.characters", "Names can contain at most 20 characters.") : $"Use at most {NameMaximumLength} supported characters.");
            return;
        }
        _nameDraft += text;
        Message = "";
    }

    private void DeleteNameCharacter()
    {
        if (_nameDraft.Length > 0)
        {
            _nameDraft = _nameDraft[..StringInfo.ParseCombiningCharacters(_nameDraft)[^1]];
        }
        _nameHighSurrogate = null;
        Message = "";
        _view = null;
    }

    private bool NavigateNaming(MenuInput input)
    {
        if (!IsEditingName)
        {
            return false;
        }
        int index = SelectedIndex;
        int commandCount = IsNamePrompt ? 9 : 10;
        switch (input)
        {
            case MenuInput.Confirm when IsTypingName:
                Execute(new MenuAction("name-save"));
                return true;
            case MenuInput.Tab:
                SelectNameCell(index >= NameCells ? 0 : NameCells, 1);
                break;
            case MenuInput.PageLeft:
            case MenuInput.PageUp:
                _nameKeyboard = false;
                CycleNamePage(-1);
                break;
            case MenuInput.PageRight:
            case MenuInput.PageDown:
                _nameKeyboard = false;
                CycleNamePage(1);
                break;
            case MenuInput.Up:
                if (IsTypingName)
                {
                    return true;
                }
                SelectNameCell(index >= NameCells ? NameCells + (index - NameCells + commandCount - 1) % commandCount : (index + NameCells - NameColumns) % NameCells, -NameColumns);
                break;
            case MenuInput.Down:
                if (IsTypingName)
                {
                    return true;
                }
                SelectNameCell(index >= NameCells ? NameCells + (index - NameCells + 1) % commandCount : (index + NameColumns) % NameCells, NameColumns);
                break;
            case MenuInput.Left:
                if (index >= NameCells)
                {
                    return true;
                }
                int left = _nameKeyboard || index % NameColumns == 0 ? NameCells + Math.Min(index / NameColumns, commandCount - 1) : index - 1;
                SelectNameCell(left, -1);
                break;
            case MenuInput.Right:
                if (_nameKeyboard)
                {
                    SelectNameCell(0, 1);
                }
                else if (index >= NameCells)
                {
                    SelectNameCell(Math.Min(index - NameCells, NameRows - 1) * NameColumns, 1);
                }
                else
                {
                    SelectNameCell((index + 1) % NameColumns == 0 ? NameCells + Math.Min(index / NameColumns, commandCount - 1) : index + 1, 1);
                }
                break;
            case MenuInput.Cancel:
                if (IsNamePrompt)
                {
                    DeleteNameCharacter();
                }
                else
                {
                    Back();
                }
                break;
            default:
                return false;
        }
        if (SelectedIndex < NameCells && !Entries[SelectedIndex].Enabled)
        {
            SelectNameCell(SelectedIndex, 1);
        }
        _view = null;
        return true;
    }

    private void SelectNameCell(int index, int direction)
    {
        IReadOnlyList<MenuEntry> entries = Entries;
        for (int attempt = 0; index < NameCells && !entries[index].Enabled && attempt < NameCells; attempt++)
        {
            index = (index + direction + NameCells) % NameCells;
        }
        Select(index, entries.Count);
    }

    private bool ExecuteNamingAction(MenuAction action)
    {
        if (action.Kind == "name-edit")
        {
            DebugNameTarget? target = _readNames?.Invoke().SingleOrDefault(target => target.Subject.ToString(CultureInfo.InvariantCulture) == action.SubjectId);
            if (target is not null && _writeName is not null)
            {
                Push("debug-name-input");
                BeginName(target);
            }
            return true;
        }
        if (!action.Kind.StartsWith("name-", StringComparison.Ordinal))
        {
            return false;
        }
        if (!IsEditingName)
        {
            return true;
        }
        switch (action.Kind)
        {
            case "name-keyboard":
                _nameKeyboard = true;
                _nameHighSurrogate = null;
                _selections[ScreenId] = 0;
                break;
            case "name-page":
                int firstPage = Array.FindIndex(NamePages, page => page.Title.StartsWith(action.Value, StringComparison.Ordinal) && CanSelectNamePage(page.Characters));
                if (firstPage < 0)
                {
                    throw new ArgumentException("Unknown naming alphabet.", nameof(action));
                }
                _namePage = NamePages[_namePage].Title.StartsWith(action.Value, StringComparison.Ordinal) && _namePage + 1 < NamePages.Length && NamePages[_namePage + 1].Title.StartsWith(action.Value, StringComparison.Ordinal) && CanSelectNamePage(NamePages[_namePage + 1].Characters) ? _namePage + 1 : firstPage;
                _nameKeyboard = false;
                _nameHighSurrogate = null;
                _selections[ScreenId] = 0;
                break;
            case "name-letter":
                AppendNameText(action.Value);
                break;
            case "name-delete":
                DeleteNameCharacter();
                break;
            case "name-clear":
                _nameDraft = "";
                Message = "";
                break;
            case "name-default":
                _nameDraft = _nameOptions?.DefaultName ?? (GameNames.TryGuardianForceId(_nameTarget!.Subject, out int id) && id >= 16 ? _nameTarget.Name : GameNames.DefaultName(_nameTarget.Subject));
                Message = "";
                break;
            case "name-save":
                if (ScreenId == AppearanceNameEditor)
                {
                    string presetName = _nameDraft.Trim();
                    if (presetName.Length == 0 || !IsNameDraftValid(presetName) || FontPreferences.AvailableAppearancePresets.Any(preset => string.Equals(preset.Name, presetName, StringComparison.OrdinalIgnoreCase)))
                    {
                        SetSystemMessage(AppearanceNameValidation);
                        return true;
                    }
                    if (WriteAppearanceSetting("Appearance save as", presetName))
                    {
                        Back();
                        SoundRequested?.Invoke(MenuSound.Confirm);
                    }
                    return true;
                }
                try
                {
                    string name = GameNames.Normalize(_nameDraft);
                    if (!IsNameDraftValid(name))
                    {
                        throw new ArgumentException("The name is outside the selected prompt's resource contract.");
                    }
                    if (ScreenId == RosterName)
                    {
                        rosterDraft = rosterDraft! with { Name = name };
                        Back();
                    }
                    else if (IsNamePrompt)
                    {
                        _acceptName!(name);
                        Close();
                        _acceptName = null;
                    }
                    else
                    {
                        _writeName!(_nameTarget!.Subject, name);
                        Back();
                        _liveData = null;
                        Message = "";
                    }
                    SoundRequested?.Invoke(MenuSound.Confirm);
                }
                catch (ArgumentException)
                {
                    SetSystemMessage(() => SystemText("ui.executenamingaction.message.use.1.20.characters", "Use 1–20 characters."));
                }
                catch (NotSupportedException exception)
                {
                    Message = exception.Message;
                }
                break;
        }
        _view = null;
        return true;
    }
}
