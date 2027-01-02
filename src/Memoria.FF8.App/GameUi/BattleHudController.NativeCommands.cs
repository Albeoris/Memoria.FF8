using Memoria.FF8.Runtime;
using Memoria.FF8.Ui;

namespace Memoria.FF8.GameUi;

public sealed partial class BattleHudController
{
    private string? nativeLimitSelectionActorId;
    private string? commandCursorSoundActorId;
    private bool nativeLimitCommandSelected;
    private float limitCommandReveal;
    private ushort nativeCommandHeldButtons;
    private int nativeSlotsChoice;
    private BattleCombatant? commandActor;
    private BattleLimitFamily? commandFamily;
    private IReadOnlyList<BattleCommandPresentation> boundCommands = [];
    private (string Command, string Cast, string Label)? drawCastLabel;

    public bool SelectingNativeSlots => !SelectingNativeLimitFamilies && SelectingAction && !SelectingTarget && SelectedCommand == BattleAbility.LimitBreak && SelectedActor?.NativeLimit?.Command == 16;
    public string? NativeSlotsLabel => SelectingNativeSlots && SelectedAction is { } action ? SlotsResultLabel(ChoiceLabel(action), action.Available) : null;

    private string SlotsResultLabel(string name, bool available)
    {
        return available ? name : FormatSystemText("battle.ui.slots.result.unavailable", "{0} (Unavailable)", name);
    }

    private bool NavigateNativeSlots(MenuInput input)
    {
        if (!SelectingNativeSlots)
        {
            return false;
        }
        if (input is MenuInput.Up or MenuInput.Down)
        {
            nativeSlotsChoice = 1 - nativeSlotsChoice;
            SoundRequested?.Invoke(MenuSound.Move);
            return true;
        }
        if (input is MenuInput.PageLeft or MenuInput.PageRight)
        {
            RerollNativeSlots();
            return true;
        }
        return false;
    }

    private bool ConfirmNativeSlots()
    {
        if (!SelectingNativeSlots || nativeSlotsChoice != 0)
        {
            return false;
        }
        RerollNativeSlots();
        return true;
    }

    public bool CommandMenuHidden => session.Outcome == BattleOutcome.Active && PresentationUi.CommandMenuHidden;

    public bool NativeLimitAvailable => !HasGuardianFormCommands && SelectedActor is { } actor && session.GetNativeLimitLevel(actor.Id) > 0 && session.SupportsPlayerLimitSelection(actor.Id) && session.GetNativeLimitFamilies(actor.Id).Any(family => family.Available);
    private bool NativeLimitInspectable => !HasGuardianFormCommands && (NativeLimitAvailable || SelectedActor?.NativeLimitFamilies is { Count: > 0 });
    private bool NativeLimitDirectTarget => SelectedCommand == BattleAbility.LimitBreak && SelectedActor?.NativeLimit?.Command is 5 or 11;

    public void SetNativeCommandButtons(ushort buttons)
    {
        if (CardSlotsOwnsInput)
        {
            return;
        }
        nativeCommandHeldButtons = buttons;
        suppressLimitUntilRightReleased &= BattleLimitMenu.RightHeld(buttons);
        RefreshNativeLimitSelection();
        if (!CommandMenuHidden && !scanCommandPage && !SelectingAction && !SelectingTarget)
        {
            SelectNativeLimit(BattleLimitMenu.RightHeld(buttons) && BattleLimitMenu.DirectionAllowsReveal(buttons));
        }
    }

    private void SelectNativeLimit(bool selected)
    {
        bool next = BattleLimitMenu.SelectsLimit(selected, commandIndex, NativeLimitInspectable, suppressLimitUntilRightReleased);
        if (next != nativeLimitCommandSelected)
        {
            nativeLimitCommandSelected = next;
            SoundRequested?.Invoke(MenuSound.Move);
        }
    }

    internal string CommandLabel(BattleAbility command)
    {
        if (command == BattleAbility.LimitBreak)
        {
            return LimitCommandLabel();
        }
        IReadOnlyList<BattleCommandPresentation> commands = PlayerCommandChoices;
        BattleCommandPresentation? selected = commands.ElementAtOrDefault(Math.Clamp(commandIndex, 0, Math.Max(0, commands.Count - 1)));
        return CommandLabel(selected?.Ability == command ? selected : commands.FirstOrDefault(choice => choice.Ability == command) ?? BattleCommandPresentation.Default(command));
    }

    private string CommandLabel(BattleCommandPresentation command)
    {
        if (command.Ability == BattleAbility.LimitBreak && SelectedActor?.NativeLimitFamilies is { Count: > 1 } && (SelectingNativeLimitFamilies || !SelectingAction && !SelectingTarget))
        {
            return SystemText("battle.ui.limitfamilies.command", "Limit Break");
        }
        if (command.Ability == BattleAbility.LimitBreak && SelectedActor is { NativeLimitFamilies: not null, NativeLimit.Command: 19 } rinoaFamily)
        {
            return FormatBattleText(session.GetNativeLimitCommandName(rinoaFamily.Id));
        }
        if (command.Ability == BattleAbility.Technique)
        {
            return FormatBattleText(command.Name);
        }
        string original = command.Ability == BattleAbility.LimitBreak && SelectedActor is { } actor ? session.GetNativeLimitCommandName(actor.Id) : command.Name;
        string formatted = FormatCommandLabel(command.Command, original);
        if (command.Ability == BattleAbility.Draw && !DrawStockAvailable && MagicAvailable && DrawCastAvailable)
        {
            string cast = SystemText("battle.ui.choicelabels.cast", "Cast");
            if (drawCastLabel is not { } last || last.Command != formatted || last.Cast != cast)
            {
                drawCastLabel = (formatted, cast, formatted + ": " + cast);
            }
            return drawCastLabel.Value.Label;
        }
        return formatted;
    }

    private BattleCommandPresentation LimitCommand(BattleCombatant actor)
    {
        return new(BattleAbility.LimitBreak, actor.NativeLimit!.Command, actor.NativeLimit.InvocationChoices.FirstOrDefault()?.Name ?? string.Empty);
    }

    private IReadOnlyList<BattleCommandPresentation> PlayerCommandChoices => drawingPresentation ? presentationCommandChoices ??= GetPlayerCommandPresentations() : GetPlayerCommandPresentations();

    internal bool IsCommandChoiceSealed(int index)
    {
        return !SelectingAction && !SelectingTarget && !HasGuardianFormCommands && SelectedActor is { } actor &&
            PlayerCommandChoices.ElementAtOrDefault(index) is { Command: >= 0 and <= byte.MaxValue } choice &&
            session.IsPlayerCommandSealed(actor.Id, (byte)choice.Command);
    }

    private int? SelectedNativeCommand
    {
        get
        {
            IReadOnlyList<BattleCommandPresentation> commands = PlayerCommandChoices;
            return commands.ElementAtOrDefault(Math.Clamp(commandIndex, 0, Math.Max(0, commands.Count - 1)))?.Command;
        }
    }

    private string LimitCommandLabel()
    {
        if (SelectedActor is { } actor)
        {
            return CommandLabel(LimitCommand(actor));
        }
        return string.Empty;
    }

    private BattleCombatant? FindLimitActor(Func<BattleSession, string, bool> active)
    {
        for (int index = 0; index < session.Combatants.Count; index++)
        {
            BattleCombatant actor = session.Combatants[index];
            if (active(session, actor.Id))
            {
                return actor;
            }
        }
        return null;
    }

    private BattleCombatant? NativeShotActor => FindLimitActor(static (battle, actor) => battle.GetNativeShot(actor) is not null);
    public BattleNativeShotState? NativeShotState => NativeShotActor is { } actor ? session.GetNativeShot(actor.Id) : null;
    internal IReadOnlyList<BattleCombatant> ShotTargets => NativeShotActor is { } actor ? session.GetNativeShotTargets(actor.Id) : [];

    public void FireNativeShot()
    {
        if (NativeShotActor is not { } actor || session.GetNativeShot(actor.Id) is not { Phase: BattleNativeShotPhase.Ready, RemainingTimer: > 0, RemainingAmmo: > 0 })
        {
            return;
        }
        if (execute is not null)
        {
            execute(new BattleInput(BattleInputKind.ShotTrigger, ActorId: actor.Id));
        }
        else
        {
            session.TriggerNativeShot(actor.Id);
        }
    }
    private BattleCombatant? NativeDuelActor => FindLimitActor(static (battle, actor) => battle.GetNativeDuel(actor) is { WidgetClosed: false });
    public BattleNativeDuelState? NativeDuelState => NativeDuelActor is { } actor ? session.GetNativeDuel(actor.Id) : null;
    public IReadOnlyList<BattleNativeDuelChoice> NativeDuelChoices => NativeDuelActor is { } actor ? session.GetNativeDuelChoices(actor.Id).Where(choice => choice.Learned).ToArray() : [];
    private BattleCombatant? NativeRenzokukenActor => FindLimitActor(static (battle, actor) => battle.GetNativeRenzokuken(actor) is not null);
    private bool NativeTimedLimitActive => NativeShotActor is not null || NativeDuelActor is not null || NativeRenzokukenActor is not null;
    public Func<ushort, string> NativeButtonBindingHint { get; set; } = new KeyboardInput().NativeButtonBindingHint;
    public Func<ushort, string>? DuelButtonBindingHint { get; set; }
    internal string DuelPrompt(ushort button) => ButtonPromptText.Mark((DuelButtonBindingHint ?? NativeButtonBindingHint)(button));
    private IReadOnlyList<string>? NativeDuelChoiceLabels => NativeDuelState is not null ? NativeDuelChoices.Select(choice => FormatBattleText(choice.Name) + "  " + string.Join(" ", choice.Buttons.Select(DuelPrompt))).ToArray() : null;

    private void PresentTimedLimitMessage()
    {
        if (NativeShotActor is { } actor && session.GetNativeShot(actor.Id) is { } shot)
        {
            SetSystemMessage(() => shot.Phase == BattleNativeShotPhase.Ready ? FormatSystemText("battle.ui.presentnativeshot.shot.fire.finish.ammo", "Shot \u00B7 {0}: Fire \u00B7 {1}: Finish \u00B7 {2} ammo", GunbladeBindingHint, ButtonPromptText.Mark(NativeButtonBindingHint(0x10)), shot.RemainingAmmo) : SystemText("battle.ui.presentnativeshot.shot", "Shot"));
        }
        else if (NativeDuelActor is { } duelist)
        {
            SetSystemMessage(() => session.GetNativeDuel(duelist.Id)!.Phase == BattleNativeDuelPhase.Ready ? SystemText("battle.ui.presentnativeshot.duel.enter.a.button.sequence", "Duel · Enter a button sequence") : SystemText("battle.ui.presentnativeshot.duel", "Duel"));
        }
        else if (NativeRenzokukenActor is not null)
        {
            SetSystemMessage(() => SystemText("battle.ui.presentnativeshot.renzokuken", "Renzokuken"));
        }
    }

    private void PrepareNativeLimitChoices()
    {
        if (SelectedCommand == BattleAbility.LimitBreak && SelectedActor is { NativeLimit.Command: 16 } actor && session.GetNativeSlotsRoll(actor.Id) is null)
        {
            session.RollNativeSlots(actor.Id);
        }
        nativeSlotsChoice = 0;
    }

    public void RerollNativeSlots()
    {
        if (CardSlotsOwnsInput)
        {
            return;
        }
        if (!SelectingAction || SelectingTarget || SelectedCommand != BattleAbility.LimitBreak || SelectedActor is not { NativeLimit.Command: 16 } actor)
        {
            throw new InvalidOperationException("Do over requires the active Slots choice menu.");
        }
        session.RollNativeSlots(actor.Id);
        SetSystemMessage(() => SystemText("battle.ui.rerollnativeslots.do.over.to.change.magic.or.cast", "Do over to change magic, or Cast to accept."));
        SoundRequested?.Invoke(MenuSound.Confirm);
    }

    private IReadOnlyList<BattleCommandPresentation> GetPlayerCommandPresentations()
    {
        if (NativeTimedLimitActive)
        {
            return [];
        }
        if (SelectedActor is not { } actor)
        {
            return [];
        }
        if (HasGuardianFormCommands)
        {
            return GuardianFormCommands.Select(command => new BattleCommandPresentation(command.Action.Ability, command.Id, command.Action.Name)).ToArray();
        }
        if (!ReferenceEquals(actor, commandActor) || commandFamily != actor.SelectedNativeLimitFamily)
        {
            boundCommands = BattleCommandPresentation.Read(actor);
            commandActor = actor;
            commandFamily = actor.SelectedNativeLimitFamily;
        }
        string? repeatedAttackName = session.NativeRepeatedAttackName(actor.Id);
        bool showLimit = nativeLimitCommandSelected && NativeLimitInspectable;
        commandRows.Clear();
        for (int i = 0; i < boundCommands.Count; i++)
        {
            BattleCommandPresentation choice = boundCommands[i];
            if (!IsVisibleCommand(actor, choice))
            {
                continue;
            }
            if (showLimit)
            {
                choice = LimitCommand(actor);
                showLimit = false;
            }
            else if (choice.Command == 1 && repeatedAttackName is not null)
            {
                choice = choice with { Name = repeatedAttackName };
            }
            commandRows.Add(choice);
        }
        if (!actor.Techniques.IsEmpty)
        {
            string[] categories = actor.Techniques.Where(action => !action.RequiresGauge || actor.Gauge?.Active == true).Select(action => action.Category).Distinct().Take(2).ToArray();
            if (categories.Length > 0)
            {
                commandRows.Add(new(BattleAbility.Technique, 1, categories.Length == 1 ? categories[0] : SystemText("battle.ui.technique", "Skills")));
            }
        }
        return commandRows.Publish();
    }

    private bool IsVisibleCommand(BattleCombatant actor, BattleCommandPresentation choice)
    {
        if (choice.Ability != BattleAbility.NativeCommand)
        {
            return choice.Ability is BattleAbility.Attack or BattleAbility.Magic or BattleAbility.Item or BattleAbility.Draw or BattleAbility.GuardianForce;
        }
        return choice.Command is > 0 and <= byte.MaxValue && (session.IsPlayerCommandSealed(actor.Id, (byte)choice.Command) || session.HasNativeMultiItemCommand(actor.Id, (byte)choice.Command)) ||
            session.GetNativePlayerActionChoices(actor.Id, limits: false, command: choice.Command).Count > 0;
    }

    private void RefreshNativeLimitSelection()
    {
        if (CardSlotsOwnsInput)
        {
            return;
        }
        if (session.Outcome != BattleOutcome.Active || NativeTimedLimitActive || CommandMenuHidden)
        {
            return;
        }
        BattleCombatant? actor = SelectedActor;
        if (actor?.Id == nativeLimitSelectionActorId)
        {
            return;
        }
        bool ownedSelection = actor is not null && session.HasNativeLimitSelection(actor.Id);
        if (nativeLimitSelectionActorId is not null)
        {
            SelectingAction = false;
            SelectingTarget = false;
            selectedDrawSourceId = null;
            selectedTargetId = null;
            ClearMagicSelection();
            magicCastCount = 1;
            magicCastCountSelected = false;
            session.CloseNativeActionMenu();
            ResetScanCommand();
        }
        ResetNativeLimitMenu(actor?.Id);
        RestoreCommandCursor(actor);
        if (actor is not null && session.SupportsPlayerLimitSelection(actor.Id) && !ownedSelection)
        {
            session.SelectPlayerCommandActor(actor.Id);
        }
    }

    private void ResetNativeLimitMenu(string? actorId)
    {
        SelectingNativeLimitFamilies = false;
        nativeLimitFamilyChosen = false;
        selectingBlueMagicBranch = false;
        selectingBlueMagicSpells = false;
        requestedLimitLevel = 0;
        nativeLimitSelectionActorId = actorId;
        nativeLimitCommandSelected = false;
        limitCommandReveal = 0;
    }

    private void AdvanceCommandRowTransition(TimeSpan elapsed)
    {
        limitCommandReveal = BattleLimitMenu.AdvanceReveal(limitCommandReveal, nativeLimitCommandSelected, elapsed);
    }

    private void PlayCommandCursorSound()
    {
        if (session.Outcome != BattleOutcome.Active || CardSlotsOwnsInput || NativeTimedLimitActive || CommandMenuHidden || PresentationUi.Paused || SelectingAction || SelectingTarget)
        {
            return;
        }
        string? actorId = SelectedActor?.Id;
        if (actorId != commandCursorSoundActorId)
        {
            commandCursorSoundActorId = actorId;
            if (actorId is not null)
            {
                // 4BB9E0 announces the command cursor when the window opens.
                SoundRequested?.Invoke(NativeLimitAvailable ? MenuSound.BattleLimitCursor : MenuSound.BattleCommandCursor);
            }
        }
    }

    internal float LimitCommandReveal => limitCommandReveal;
    internal string OrdinaryFirstCommandLabel => SelectedActor is { Abilities.Count: > 0 } actor ? CommandLabel(BattleCommandPresentation.Read(actor)[0]) : string.Empty;
}
