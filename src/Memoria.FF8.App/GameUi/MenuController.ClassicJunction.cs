namespace Memoria.FF8.GameUi;

public sealed partial class MenuController
{
    internal const int ClassicJunctionStockPageSize = 4;
    internal const int ClassicJunctionGuardianForcePageSize = 4;
    internal const int ClassicJunctionAbilityPoolPageSize = 11;
    private const int ClassicJunctionCallbackRate = 60;
    private const double ClassicJunctionTickPrecision = 0.00005;
    private double classicJunctionTransitionCallbacks;
    private int classicJunctionTransitionDuration;
    private string? classicJunctionGuardianEditedCharacter;
    internal string? ClassicJunctionPreviousMagicPage { get; private set; }
    internal int ClassicJunctionMagicPageDirection { get; private set; }
    internal string? ClassicJunctionPreviousStage { get; private set; }
    internal float ClassicJunctionTransitionProgress => classicJunctionTransitionDuration == 0 ? 1f : (float)(Math.Floor(classicJunctionTransitionCallbacks + ClassicJunctionTickPrecision) / classicJunctionTransitionDuration);
    internal bool IsClassicJunctionGuardianInspection => UsesClassicJunctionLayout && ScreenId == "gf-abilities" && _history.TryPeek(out string? source) && source == "junction-gf";
    internal bool IsClassicJunctionScreen => UsesClassicJunctionLayout && (IsClassicJunctionStage(ScreenId) || IsClassicJunctionGuardianInspection);
    internal string ClassicJunctionMagicPage => IsClassicJunctionMagicPage(ScreenId) ? ScreenId : _history.TryPeek(out string? source) && IsClassicJunctionMagicPage(source) ? source : "junction-magic";

    private static bool IsClassicJunctionStage(string screen) => screen is "junction" or "junction-options" or "junction-off" or "junction-off-confirm" or "junction-auto" or "junction-gf" or "junction-gf-confirm" or "junction-stock" or "junction-command" or "junction-command-choice" or "junction-ability" or "junction-ability-choice" or "junction-hp-confirm" || IsClassicJunctionMagicPage(screen);

    private static bool IsClassicJunctionMagicPage(string screen) => screen is "junction-magic" or "junction-element" or "junction-status";

    internal bool ClassicJunctionActionAvailable(string kind, string subject = "") => IsDemo || Character is not null && (Data.SupportedActions.Contains(kind) || Data.SupportedActions.Contains($"{kind}:{subject}"));

    internal bool ClassicJunctionMagicAvailable => ClassicJunctionActionAvailable("junction-magic") && (IsDemo || Character is { } actor && actor.AvailableJunctionSlots.Count > 0 && Data.Magic.Any(magic => magic.CharacterId == actor.Id && magic.Quantity > 0));

    internal bool ClassicJunctionAbilitiesAvailable => IsDemo || Character is { } actor && (actor.AvailableCommands.Count > 0 && ClassicJunctionActionAvailable("junction-command") || actor.AvailableAbilities.Count > 0 && ClassicJunctionActionAvailable("junction-ability"));

    internal IReadOnlyList<MenuEntry> ClassicJunctionOffConfirmation()
    {
        string value = _selections.GetValueOrDefault("junction-off") == 1 ? "All" : "Magic";
        string question = value == "All"
            ? ClassicJunctionText(70, SystemText("ui.register.entry.help.remove.gf.and.magic.junctions", "Remove GF and magic junctions."))
            : ClassicJunctionText(72, SystemText("ui.register.entry.help.remove.stat.elemental.status.magic.junctions", "Remove stat / elemental / status magic junctions."));
        return
        [
            new MenuEntry("yes", ClassicJunctionGeneralText(94, SystemText("ui.executeguardianforcetransfer.entry.label.yes", "Yes")), question, Action: new MenuAction("junction-off", Value: value), Enabled: ClassicJunctionActionAvailable("junction-off")),
            new MenuEntry("no", ClassicJunctionGeneralText(96, SystemText("ui.executeguardianforcetransfer.entry.label.no", "No")), SystemText("ui.executeguardianforcetransfer.entry.help.keep.the.current.junction", "Keep the current junction."), Action: new MenuAction("menu-back"))
        ];
    }

    internal void SelectClassicJunctionEntry(int index, bool confirm)
    {
        int count = Entries.Count;
        if (!IsClassicJunctionScreen || (uint)index >= (uint)count)
        {
            return;
        }
        if (confirm)
        {
            Activate(index);
        }
        else
        {
            Select(index, count);
        }
    }

    internal void SelectClassicJunctionAbilitySlot(string screen, int index, bool confirm)
    {
        if (!IsClassicJunctionScreen || ScreenId is not ("junction-command" or "junction-ability") || screen is not ("junction-command" or "junction-ability"))
        {
            return;
        }
        IReadOnlyList<MenuEntry> slots = _screens[screen].Entries(this);
        if ((uint)index >= (uint)slots.Count || !slots[index].Enabled)
        {
            return;
        }
        if (ScreenId != screen)
        {
            SwitchAbilitySlots(screen, index);
        }
        SelectClassicJunctionEntry(index, confirm);
    }

    internal void InspectClassicJunctionGuardianForce()
    {
        if (UsesClassicJunctionLayout && ScreenId == "junction-gf" && SelectedEntry is { } entry)
        {
            Execute(new MenuAction("select-gf", entry.Id));
            Push("gf-abilities");
            SoundRequested?.Invoke(MenuSound.Confirm);
        }
    }

    internal bool CanClearClassicJunctionSlot
    {
        get
        {
            if (!IsClassicJunctionScreen || Character is not { } character || SelectedEntry is not { Enabled: true } entry)
            {
                return false;
            }
            return entry.Action?.Kind switch
            {
                "select-slot" => character.Junctions.ContainsKey(entry.Id) && ClassicJunctionActionAvailable("junction-magic", "0"),
                "select-command-slot" => HasClassicAssignment(character.CommandIds, SelectedIndex - 1) && ClassicJunctionActionAvailable("junction-command", "0"),
                "select-ability-slot" => HasClassicAssignment(character.AbilityIds, SelectedIndex) && ClassicJunctionActionAvailable("junction-ability", "0"),
                _ => false
            };
        }
    }

    private static bool HasClassicAssignment(IReadOnlyList<string> ids, int index) => ids.ElementAtOrDefault(index) is { Length: > 0 } id && id != "0";

    internal void ClearClassicJunctionSlot()
    {
        if (!CanClearClassicJunctionSlot || SelectedEntry?.Action is not { } selection)
        {
            return;
        }
        Execute(selection);
        string kind = selection.Kind switch
        {
            "select-slot" => "junction-magic",
            "select-command-slot" => "junction-command",
            _ => "junction-ability"
        };
        actionSound = null;
        Execute(new MenuAction(kind, "0", Value: "--"));
        SoundRequested?.Invoke(actionSound ?? MenuSound.Junction);
    }

    internal void SelectClassicJunctionMagicPage(string screen)
    {
        if (!IsClassicJunctionScreen || !IsClassicJunctionMagicPage(ScreenId) || !IsClassicJunctionMagicPage(screen) || screen == ScreenId)
        {
            return;
        }
        int from = ClassicJunctionMagicColumn();
        int column = screen switch
        {
            "junction-status" => 0,
            "junction-element" => 1,
            _ => 2
        };
        ChangeClassicJunctionMagicColumn(column, from);
    }

    private int ClassicJunctionMagicColumn() => ScreenId switch
    {
        "junction-status" => 0,
        "junction-element" => 1,
        _ => SelectedIndex < 5 ? 2 : 3
    };

    private void ChangeClassicJunctionMagicColumn(int column, int previousColumn)
    {
        string screen = column switch
        {
            0 => "junction-status",
            1 => "junction-element",
            _ => "junction-magic"
        };
        int row = previousColumn == 3 ? SelectedIndex - 4 : SelectedIndex;
        if (screen == ScreenId)
        {
            Select(column == 3 ? Math.Max(1, row) + 4 : row, Entries.Count);
            return;
        }
        ResetClassicJunctionTransition();
        ClassicJunctionPreviousMagicPage = ScreenId;
        ClassicJunctionMagicPageDirection = Math.Sign(column - previousColumn);
        classicJunctionTransitionDuration = 16;
        ScreenId = screen;
        _selections[ScreenId] = Math.Clamp(row, 0, Math.Max(0, Entries.Count - 1));
        Message = "";
        _view = null;
        SoundRequested?.Invoke(MenuSound.Move);
        ScreenOpened?.Invoke(ScreenId);
    }

    internal void AdvanceClassicJunctionTransition(TimeSpan elapsed)
    {
        if (classicJunctionTransitionDuration == 0 || !IsOpen)
        {
            return;
        }
        double previous = Math.Floor(classicJunctionTransitionCallbacks + ClassicJunctionTickPrecision);
        classicJunctionTransitionCallbacks += elapsed.TotalSeconds * ClassicJunctionCallbackRate;
        double next = Math.Floor(classicJunctionTransitionCallbacks + ClassicJunctionTickPrecision);
        if (next >= classicJunctionTransitionDuration)
        {
            ResetClassicJunctionTransition();
            _view = null;
        }
        else if (next > previous)
        {
            _view = null;
        }
    }

    private void BeginClassicJunctionCategoryTransition(string source)
    {
        ResetClassicJunctionTransition();
        if (IsClassicJunctionScreen && (source == "junction" && IsClassicJunctionCategory(ScreenId) || ScreenId == "junction" && IsClassicJunctionCategory(source)))
        {
            ClassicJunctionPreviousStage = source;
            classicJunctionTransitionDuration = 8;
        }
    }

    private static bool IsClassicJunctionCategory(string screen) => screen is "junction-options" or "junction-off" or "junction-auto" or "junction-command" or "junction-ability";

    private void ResetClassicJunctionTransition()
    {
        ClassicJunctionPreviousMagicPage = null;
        ClassicJunctionMagicPageDirection = 0;
        ClassicJunctionPreviousStage = null;
        classicJunctionTransitionCallbacks = 0;
        classicJunctionTransitionDuration = 0;
    }

    private void SynchronizeClassicJunctionPresentation(bool wasClassic)
    {
        if (!IsOpen || wasClassic == UsesClassicJunctionLayout || !(IsJunctionDashboard || IsClassicJunctionStage(ScreenId) || ScreenId == "gf-abilities" && _history.TryPeek(out string? source) && source == "junction-gf"))
        {
            return;
        }
        while (_history.TryPeek(out string? previous) && IsClassicJunctionStage(previous))
        {
            _history.Pop();
        }
        string destination = ScreenId is "junction-stock" or "gf-abilities" or "junction-gf-confirm" or "junction-off-confirm" ? "junction" : ScreenId;
        if (UsesClassicJunctionLayout)
        {
            destination = "junction";
        }
        ScreenId = ResolveJunctionDashboard(destination);
        pendingGuardianForceTransfer = null;
        classicJunctionGuardianEditedCharacter = null;
        classicJunctionVisit = null;
        ResetClassicJunctionTransition();
        InitializeScreenCursor(ScreenId);
        Message = "";
        _view = null;
        ScreenOpened?.Invoke(ScreenId);
    }

    private bool NavigateClassicJunction(MenuInput input)
    {
        if (!IsClassicJunctionScreen)
        {
            return false;
        }
        switch (input)
        {
            case MenuInput.Confirm:
                if (IsClassicJunctionGuardianInspection)
                {
                    Back();
                }
                else
                {
                    Activate(SelectedIndex);
                }
                return true;
            case MenuInput.Cancel:
                Back();
                return true;
            case MenuInput.PageLeft:
            case MenuInput.PageRight:
                if (!IsClassicJunctionGuardianInspection && ScreenId is not ("junction-gf-confirm" or "junction-off-confirm" or "junction-hp-confirm") && !RequestClassicJunctionHitPointsNotice(input))
                {
                    ChangePageSubject(input == MenuInput.PageLeft ? -1 : 1);
                    RefreshClassicJunctionCharacterCursor();
                }
                return true;
            case MenuInput.Alternate:
                if (IsClassicJunctionGuardianInspection)
                {
                    Back();
                }
                else if (ScreenId == "junction-gf")
                {
                    InspectClassicJunctionGuardianForce();
                }
                else
                {
                    ClearClassicJunctionSlot();
                }
                return true;
            case MenuInput.Left:
            case MenuInput.Right:
            case MenuInput.Up:
            case MenuInput.Down:
            case MenuInput.PageUp:
            case MenuInput.PageDown:
                NavigateClassicJunctionSelection(input);
                return true;
            default:
                return false;
        }
    }

    private void NavigateClassicJunctionSelection(MenuInput input)
    {
        if (IsClassicJunctionGuardianInspection)
        {
            return;
        }
        bool horizontal = input is MenuInput.Left or MenuInput.Right;
        bool page = input is MenuInput.PageUp or MenuInput.PageDown;
        int delta = input is MenuInput.Left or MenuInput.Up or MenuInput.PageUp ? -1 : 1;
        IReadOnlyList<MenuEntry> entries = Entries;
        if (ScreenId == "junction-stock")
        {
            MoveClassicJunctionPagedList(entries.Count, ClassicJunctionStockPageSize, delta, horizontal || page);
            return;
        }
        if (ScreenId == "junction-gf")
        {
            MoveClassicJunctionPagedList(entries.Count, ClassicJunctionGuardianForcePageSize, delta, horizontal || page);
            return;
        }
        if (ScreenId is "junction-command-choice" or "junction-ability-choice")
        {
            MoveClassicJunctionPagedList(entries.Count, ClassicJunctionAbilityPoolPageSize, delta, horizontal || page);
            return;
        }
        if (IsClassicJunctionMagicPage(ScreenId))
        {
            if (horizontal)
            {
                MoveClassicJunctionMagicPage(delta);
            }
            else if (!page)
            {
                MoveClassicJunctionMagicSlot(entries, delta);
            }
            return;
        }
        bool strip = ScreenId is "junction" or "junction-options" or "junction-auto" or "junction-off";
        if (strip != horizontal)
        {
            return;
        }
        if (!page && ScreenId is "junction-command" or "junction-ability")
        {
            MoveClassicJunctionAbilitySlot(entries, delta);
            return;
        }
        if (entries.Count > 0)
        {
            Select(SelectedIndex + delta, entries.Count);
        }
    }

    private void MoveClassicJunctionPagedList(int count, int pageSize, int delta, bool changePage)
    {
        if (count == 0)
        {
            return;
        }
        int index = Math.Clamp(SelectedIndex, 0, count - 1);
        int first = index / pageSize * pageSize;
        if (changePage)
        {
            int next = first + delta * pageSize;
            if (next >= 0 && next < count)
            {
                Select(Math.Min(next + index - first, count - 1), count);
            }
            return;
        }
        int rows = Math.Min(pageSize, count - first);
        Select(first + (index - first + delta + rows) % rows, count);
    }

    private void MoveClassicJunctionMagicPage(int delta)
    {
        int previous = ClassicJunctionMagicColumn();
        int next = previous + delta;
        if (next is >= 0 and <= 3)
        {
            ChangeClassicJunctionMagicColumn(next, previous);
        }
    }

    private void MoveClassicJunctionMagicSlot(IReadOnlyList<MenuEntry> entries, int delta)
    {
        int first = ScreenId == "junction-magic" && SelectedIndex >= 5 ? 5 : 0;
        int end = ScreenId == "junction-magic" && first == 0 ? 5 : entries.Count;
        int count = end - first;
        if (count > 0)
        {
            int index = first + (SelectedIndex - first + delta + count) % count;
            Select(index, entries.Count);
        }
    }

    private void MoveClassicJunctionAbilitySlot(IReadOnlyList<MenuEntry> entries, int delta)
    {
        for (int index = SelectedIndex + delta; index >= 0 && index < entries.Count; index += delta)
        {
            if (entries[index].Enabled)
            {
                Select(index, entries.Count);
                return;
            }
        }
        string other = ScreenId == "junction-command" && delta > 0 ? "junction-ability" : ScreenId == "junction-ability" && delta < 0 ? "junction-command" : "";
        if (other.Length > 0)
        {
            IReadOnlyList<MenuEntry> slots = _screens[other].Entries(this);
            int index = delta > 0 ? FirstClassicJunctionChoice(slots) : slots.Count - 1;
            if (slots.ElementAtOrDefault(index)?.Enabled == true)
            {
                SwitchAbilitySlots(other, index);
                SoundRequested?.Invoke(MenuSound.Move);
            }
        }
    }

    private static int FirstClassicJunctionChoice(IReadOnlyList<MenuEntry> entries) => Math.Max(0, entries.ToList().FindIndex(entry => entry.Enabled));

    private void InitializeClassicJunctionCursor(string screen, bool preservePicker = false)
    {
        if (screen == "junction")
        {
            classicJunctionVisit = null;
            classicJunctionGuardianEditedCharacter = null;
            _selections.Remove("junction-stock");
            _selections.Remove("junction-command-choice");
            _selections.Remove("junction-ability-choice");
            _selections.Remove("junction-element");
            _selections.Remove("junction-status");
        }
        if (preservePicker && screen is "junction-stock" or "junction-command-choice" or "junction-ability-choice")
        {
            _selections[screen] = Math.Clamp(SelectedIndex, 0, Math.Max(0, Entries.Count - 1));
        }
        else
        {
            _selections[screen] = screen switch
            {
                "junction-command" => FirstClassicJunctionChoice(Entries),
                "junction-off-confirm" or "junction-hp-confirm" => 1,
                _ => 0
            };
        }
    }

    private void RefreshClassicJunctionCharacterCursor()
    {
        classicJunctionGuardianEditedCharacter = null;
        _selections.Remove("junction-stock");
        _selections.Remove("junction-command-choice");
        _selections.Remove("junction-ability-choice");
        IReadOnlyList<MenuEntry> entries = Entries;
        bool needsUnlockedSlot = ScreenId is "junction-command" or "junction-ability";
        if (SelectedIndex >= entries.Count || needsUnlockedSlot && entries.ElementAtOrDefault(SelectedIndex)?.Enabled != true)
        {
            _selections[ScreenId] = FirstClassicJunctionChoice(entries);
        }
    }

    private bool IsClassicJunctionGuardianEdit(MenuAction action) => IsClassicJunctionScreen && ScreenId == "junction-gf" && (action.Kind is "junction-gf" or "junction-gf-reassign");

    private bool LeaveClassicJunctionOptionsAfterGuardianForceEdit()
    {
        if (!IsClassicJunctionScreen || ScreenId != "junction-options" || !_history.TryPeek(out string? parent) || parent != "junction" || classicJunctionGuardianEditedCharacter is null || Character?.Id != classicJunctionGuardianEditedCharacter)
        {
            return false;
        }
        classicJunctionGuardianEditedCharacter = null;
        if (ClassicJunctionMagicAvailable)
        {
            Push("junction-magic");
            return true;
        }
        if (!ClassicJunctionAbilitiesAvailable)
        {
            return false;
        }
        ScreenId = "junction-command";
        InitializeClassicJunctionCursor(ScreenId);
        Message = "";
        _view = null;
        ScreenOpened?.Invoke(ScreenId);
        return true;
    }

    private void CompleteClassicJunctionAction(MenuAction action)
    {
        bool returnToSlot = (ScreenId, action.Kind) is ("junction-stock", "junction-magic" or "junction-magic-reassign") or ("junction-command-choice", "junction-command") or ("junction-ability-choice", "junction-ability");
        if (!returnToSlot && (ScreenId, action.Kind) != ("junction-auto", "junction-auto") && (ScreenId, action.Kind) != ("junction-off-confirm", "junction-off"))
        {
            return;
        }
        if (_history.TryPop(out string? origin))
        {
            string source = ScreenId;
            ScreenId = origin;
            BeginClassicJunctionCategoryTransition(source);
            _view = null;
            ScreenOpened?.Invoke(ScreenId);
        }
    }
}
