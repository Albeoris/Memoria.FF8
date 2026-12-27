using Memoria.FF8.Runtime;
using Memoria.FF8.Ui;

namespace Memoria.FF8.GameUi;

/// <summary>Live battle input and presentation. Commands always pass through the battle session.</summary>
public sealed partial class BattleHudController
{
    private readonly BattleSession session;
    private readonly Action openDebug;
    private readonly Action advanceTurn;
    private readonly Action<string, string> attack;
    private readonly Action? complete;
    private readonly UiView view;
    private readonly Action<BattleInput>? execute;
    private readonly Func<BattleRewardSummary?>? previewRewards;
    private readonly Func<int, string> guardianForceName;
    private readonly Func<int, string> itemName;
    private readonly Func<int, string> cardName;
    private readonly IReadOnlyDictionary<int, string>? battleNames;
    private readonly Func<BattlePresentationUiState>? readPresentationUi;
    private readonly bool hasGuardianForceNames;
    private bool completionRequested;
    private int commandIndex;
    private int actionIndex;
    private BattleEvent? lastNotification;
    public bool SelectingAction { get; private set; }
    public bool DrawCast { get; private set; }
    private string? selectedActorId;
    private string? selectedTargetId;

    public BattleHudController(BattleSession session, Action<string, string> attack, Action openDebug, Action advanceTurn, Action? complete = null, Action<BattleInput>? execute = null, Func<BattleRewardSummary?>? previewRewards = null, Func<int, string>? guardianForceName = null, Func<int, string>? itemName = null, Func<int, string>? cardName = null, IReadOnlyDictionary<int, string>? battleNames = null, Func<BattlePresentationUiState>? readPresentationUi = null)
    {
        this.session = session;
        scanCommandSpell = session.ActionDefinitions.FirstOrDefault(action => action is { Ability: BattleAbility.Magic, Effect: BattleActionEffect.Scan, Available: true } && session.SupportsExpandedAction(action));
        this.execute = execute;
        this.attack = attack;
        this.complete = complete;
        this.openDebug = openDebug;
        this.advanceTurn = advanceTurn;
        this.previewRewards = previewRewards;
        this.guardianForceName = guardianForceName ?? (id => $"GF {id}");
        this.itemName = itemName ?? (id => $"Item {id}");
        this.cardName = cardName ?? (id => $"Card {id}");
        this.battleNames = battleNames;
        this.readPresentationUi = readPresentationUi;
        hasGuardianForceNames = guardianForceName is not null;
        view = new UiView(new BattleHudElement(this)) { Cancel = CancelTarget };
        view.Resize(960, 672);
        RefreshNativeLimitSelection();
    }

    public BattleSession Session => session;
    internal BattlePresentationUiState PresentationUi => readPresentationUi?.Invoke() ?? (session.Presentation ?? throw new InvalidOperationException("Battle HUD requires its presentation process.")).UiState;
    public event Action<MenuSound>? SoundRequested;
    public bool SelectingTarget { get; private set; }
    private string? message;
    private Func<string>? systemMessage;
    public string Message
    {
        get => systemMessage?.Invoke() ?? message ?? SystemText("battle.ui.ready", "Choose a command when a character is ready.");
        private set
        {
            systemMessage = null;
            message = value;
        }
    }

    private void SetSystemMessage(Func<string> text)
    {
        systemMessage = text;
    }
    public float TextScale { get; set; } = 1;
    internal bool ShowBattleHpGauges { get; private set; }
    internal bool HighlightBattleHpChanges { get; private set; }

    internal void ConfigureHpGauges(bool showGauges, bool highlightChanges)
    {
        bool showFeedback = showGauges && highlightChanges;
        if (HighlightBattleHpChanges && !showFeedback)
        {
            ResetHpChangeFeedback();
        }
        ShowBattleHpGauges = showGauges;
        HighlightBattleHpChanges = showFeedback;
    }

    internal Func<string, UiRect?>? TargetModelBounds { get; set; }
    public string GunbladeBindingHint { get; set; } = new KeyboardInput().BindingPrompt(ControlAction.RotateRight);
    internal string GuardianForceDisplayName(int id) => guardianForceName(id);
    public IReadOnlyList<BattleCombatant> Party => ReadParty();
    public IReadOnlyList<BattleAbility> Commands => drawingPresentation ? presentationCommands ??= ReadCommands() : ReadCommands();
    public bool MagicAvailable => SelectedActor is { } actor && (actor.PersistentStatus & 0x10) == 0;
    public BattleAbility SelectedCommand
    {
        get
        {
            if (scanCommandPage)
            {
                return BattleAbility.Magic;
            }
            if (multiItemPickCount > 0)
            {
                return BattleAbility.Item;
            }
            IReadOnlyList<BattleAbility> commands = Commands;
            return commands.Count == 0 ? BattleAbility.Attack : commands[Math.Clamp(commandIndex, 0, commands.Count - 1)];
        }
    }
    private bool drawingPresentation;
    private bool presentationActorRead;
    private BattleCombatant? presentationActor;
    private IReadOnlyList<BattleCommandPresentation>? presentationCommandChoices;
    private IReadOnlyList<BattleAbility>? presentationCommands;
    private IReadOnlyList<BattleActionDefinition>? presentationActionChoices;

    internal void BeginPresentationDraw()
    {
        drawingPresentation = true;
    }

    internal void EndPresentationDraw()
    {
        drawingPresentation = false;
        presentationActorRead = false;
        presentationActor = null;
        presentationCommandChoices = null;
        presentationCommands = null;
        drawHintSelection = null;
        drawSmartPreview = null;
        presentationActionChoices = null;
        presentationMagicStockChoices = null;
        presentationGuardianFormCommands = null;
        presentationGuardianFormTargets = null;
    }

    // Share live command state only within one draw. Input and subsequent frames still read the session.
    public IReadOnlyList<BattleActionDefinition> ActionChoices => drawingPresentation ? presentationActionChoices ??= ReadActionChoices() : ReadActionChoices();

    private IReadOnlyList<BattleActionDefinition> ReadActionChoices()
    {
        if (SelectingNativeLimitFamilies)
        {
            return NativeLimitFamilyActions;
        }
        if (BlueMagicBranchChoices() is { } blueMagicBranch)
        {
            return blueMagicBranch;
        }
        if (multiItemCommand is not null && multiItemPickCount == 0)
        {
            return MultiItemModeChoices();
        }
        if (HasGuardianFormCommands)
        {
            return GuardianFormCommands.Select(command => command.Action).ToArray();
        }
        BattleAbility command = SelectedCommand;
        if (command == BattleAbility.Attack || SelectedActor is not { } actor)
        {
            return [];
        }
        if (command == BattleAbility.Draw)
        {
            return DrawActionChoices();
        }
        if (command == BattleAbility.Magic)
        {
            return MagicActionChoices();
        }
        if (command == BattleAbility.Technique)
        {
            return session.TechniqueChoices(actor).ToArray();
        }
        if (command is BattleAbility.NativeCommand or BattleAbility.LimitBreak)
        {
            return session.GetNativePlayerActionChoices(actor.Id, command == BattleAbility.LimitBreak, SelectedNativeCommand, requestedLimitLevel);
        }
        if (command == BattleAbility.GuardianForce)
        {
            return session.ActionDefinitions.Where(action => action.Ability == BattleAbility.GuardianForce && actor.EquipmentIds.Contains(action.Id))
                .Select(action => session.HasUsedGuardianForceSummon(action.Id) ? action with { Available = false } : session.CanSelectExpandedGuardianForce(actor.Id, action.Id) ? action : null)
                .OfType<BattleActionDefinition>().ToArray();
        }
        if (command != BattleAbility.Item)
        {
            return [];
        }
        bool extended = session.HasExtendedItemInventory;
        HashSet<int> owned = session.Items.GroupBy(stock => stock.Id)
            .Where(item => firstMultiItemPick?.ItemId != item.Key || item.Sum(stock => stock.Count) > 1)
            .Select(item => item.Key).ToHashSet();
        IEnumerable<BattleActionDefinition> choices = session.ActionDefinitions.Where(action => action.Ability == BattleAbility.Item && action.Id != byte.MaxValue && (!extended || NativeBattleItemStockRules.IsSelectableItem(action.Id, extended)) && !session.IsGuardianCommandBlocked(action.NativeAction) && session.SupportsExpandedAction(action) && owned.Contains(action.Id));
        return (extended ? choices.OrderBy(action => session.NativeItemDisplayRank(action.Id)) : choices).ToArray();
    }
    public BattleActionDefinition? SelectedAction
    {
        get
        {
            if (scanCommandPage)
            {
                return scanCommandSpell;
            }
            if (HasGuardianFormCommands)
            {
                return SelectedGuardianFormCommand.Action;
            }
            IReadOnlyList<BattleActionDefinition> actions = ActionChoices;
            return actions.ElementAtOrDefault(Math.Clamp(actionIndex, 0, Math.Max(0, actions.Count - 1)));
        }
    }
    public IReadOnlyList<string> ChoiceLabels => ReadChoiceLabels();
    public int ChoiceIndex => ShowingScanCommandPage ? 0 : SelectingNativeSlots ? nativeSlotsChoice : SelectingGuardianFormAction ? 0 : SelectingAction ? Math.Clamp(actionIndex, 0, Math.Max(0, ActionChoices.Count - 1)) : Math.Clamp(commandIndex, 0, Math.Max(0, Commands.Count - 1));
    public int ChoiceStart => Math.Clamp(ChoiceIndex - 1, 0, Math.Max(0, ChoiceLabels.Count - 4));
    public IReadOnlyList<BattleCombatant> Targets
    {
        get
        {
            if (SelectingScanTargets)
            {
                return ScanCommandTargets();
            }
            BattleAbility command = SelectedCommand;
            if (command == BattleAbility.Draw)
            {
                return DrawTargets();
            }
            BattleActionDefinition? action = command == BattleAbility.Attack ? null : SelectedAction;
            IReadOnlyList<BattleCombatant> candidates = SelectableTargets;
            if (SelectingBothSides(action))
            {
                return HasGuardianFormCommands ? candidates : BothSideTargets(action!);
            }
            bool players = candidates.FirstOrDefault(target => target.Id == selectedTargetId)?.IsPlayer ?? (action?.Allies == true);
            if (!candidates.Any(target => target.IsPlayer == players) && candidates.Count > 0)
            {
                players = candidates[0].IsPlayer;
            }
            return candidates.Where(target => target.IsPlayer == players).ToArray();
        }
    }
    public IReadOnlyList<BattleCombatant> SelectableTargets
    {
        get
        {
            if (SelectingScanTargets)
            {
                return ScanCommandTargets();
            }
            if (HasGuardianFormCommands)
            {
                return GuardianFormTargets;
            }
            BattleActionDefinition? action = SelectedCommand == BattleAbility.Attack ? null : SelectedAction;
            BattleCombatant? caster = SelectedActor;
            return session.Combatants.Where(target => action is null ? target.IsActive && !target.Untargetable && target.IsAlive : caster is not null && (BattleSession.IsValidSelectedActionTarget(caster, action, target) || session.TreatsAsInvincibilityItem(action) && action.Allies && target is { IsPlayer: true, IsActive: true })).ToArray();
        }
    }

    internal bool IsTargetUnavailable(BattleCombatant target) => SelectingScanTargets ? !session.IsPartyScanKnown(target) && !CanCastScan(target) : SelectedCommand == BattleAbility.Item && SelectedAction is { } action && session.TreatsAsInvincibilityItem(action) && !session.CanReceiveInvincibility(target, action.NativeAction!);

    private bool SelectingBothSides(BattleActionDefinition? action)
    {
        return TargetFlags(action) is byte flags && (flags & 0x32) == 0x20;
    }

    private byte? TargetFlags(BattleActionDefinition? action)
    {
        return HasGuardianFormCommands ? SelectedGuardianFormCommand.TargetFlags : action is null ? null : SelectedActor?.TargetFlags(action, groupMagic && CanGroupMagic) ?? action.NativeAction?.TargetFlags;
    }

    private BattleCombatant[] BothSideTargets(BattleActionDefinition action)
    {
        return session.Combatants.Where(target => !target.Untargetable && (target.IsPlayer || target.IsAlive) && BattleSession.HasValidTargetLifeState(action, target)).ToArray();
    }

    public bool CanChangeTargetSide => SelectingTarget && !SelectingScanTargets && !SelectingBothSides(SelectedAction) && !CardSlotsOwnsInput && !CommandMenuHidden && SelectedTarget is { } current && SelectableTargets.Any(target => target.IsPlayer != current.IsPlayer);

    public void ChangeTargetSide()
    {
        if (!CanChangeTargetSide || SelectedTarget is not { } current)
        {
            return;
        }
        BattleCombatant? opposite = SelectableTargets.FirstOrDefault(target => target.IsPlayer != current.IsPlayer);
        if (opposite is not null)
        {
            SelectTarget(opposite.Id, false);
        }
    }

    private void NavigateTargets(MenuInput input, int direction)
    {
        string? current = SelectedTarget?.Id;
        IReadOnlyList<BattleCombatant> targets = Targets;
        if (targets.Count == 0)
        {
            return;
        }
        BattleDrawLayout grid = BattleDrawLayout.Calculate(targets.Count, singleColumn: SelectingScanTargets);
        int index = targets.ToList().FindIndex(target => target.Id == current);
        bool horizontal = input is MenuInput.Left or MenuInput.Right;
        if (horizontal && CanChangeTargetSide && (SelectingTargetGroup || grid.MoveHorizontal(index, direction) < 0))
        {
            ChangeTargetSide();
            return;
        }
        if (SelectingTargetGroup)
        {
            return;
        }
        if (targets.Count <= 4)
        {
            selectedTargetId = Cycle(targets, current, direction);
        }
        else
        {
            int next = horizontal || input is MenuInput.PageLeft or MenuInput.PageRight
                ? grid.MoveHorizontal(index, direction, wrap: true)
                : grid.MoveVertical(index, direction);
            if (next >= 0)
            {
                selectedTargetId = targets[next].Id;
            }
        }
        if (current != selectedTargetId)
        {
            SoundRequested?.Invoke(MenuSound.Move);
        }
    }

    public bool SelectingTargetGroup
    {
        get
        {
            if (!SelectingTarget || SelectingScanTargets)
            {
                return false;
            }
            BattleActionDefinition? action = SelectedAction;
            return TargetFlags(action) is byte flags ? (flags & 0x30) != 0x10 : action?.AllTargets == true;
        }
    }
    public string TargetGroupDescription => Targets.All(actor => !actor.IsPlayer) ? SystemText("battle.ui.targetgroupdescription.all.enemies", "All enemies") : Targets.All(actor => actor.IsPlayer) ? SystemText("battle.ui.targetgroupdescription.all.allies", "All allies") : SystemText("battle.ui.targetgroupdescription.all.targets", "All targets");
    public IReadOnlyList<BattleCombatant> VisibleTargets => Targets;
    public BattleCombatant? SelectedActor
    {
        get
        {
            if (drawingPresentation && presentationActorRead)
            {
                return presentationActor;
            }
            BattleCombatant? selected = session.FindReadyPlayerCommandActor(selectedActorId);
            selectedActorId = selected?.Id;
            if (drawingPresentation)
            {
                presentationActor = selected;
                presentationActorRead = true;
            }
            SynchronizeCursorActor(selected);
            return selected;
        }
    }

    public BattleCombatant? SelectedTarget
    {
        get
        {
            IReadOnlyList<BattleCombatant> targets = SelectingBothSides(SelectedAction) ? SelectableTargets : Targets;
            BattleCombatant? selected = targets.FirstOrDefault(actor => actor.Id == selectedTargetId) ?? targets.FirstOrDefault();
            selectedTargetId = selected?.Id;
            return selected;
        }
    }

    public UiView BuildView()
    {
        AttachSlotsPresentation(true);
        if (CardSlotsOwnsInput)
        {
            return view;
        }
        if (guardianForceLearningMenu is { IsOpen: true })
        {
            return guardianForceLearningMenu.BuildView();
        }
        RefreshNativeLimitSelection();
        RefreshGuardianFormSelection();
        RefreshDrawSelection();
        RefreshMultiItemSelection();
        if (session.Outcome != BattleOutcome.Active)
        {
            ResetScanCommand();
        }
        if (NativeTimedLimitActive)
        {
            PresentTimedLimitMessage();
        }
        CollectBattleMessages();
        BattleEvent? notification = session.LatestScanOrTriggerNotification;
        if (notification is not null && notification != lastNotification)
        {
            Message = notification.Message;
            lastNotification = notification;
        }
        if ((SelectingTarget || SelectingAction) && SelectedActor is null)
        {
            SelectingTarget = false;
            SelectingAction = false;
            selectedDrawSourceId = null;
            session.CloseNativeActionMenu();
            ClearMagicSelection();
            ClearMultiItemSelection();
        }
        return view;
    }

    internal BattleHudElement OpeningHud => (BattleHudElement)view.Root;

    public void Navigate(MenuInput input)
    {
        if (CardSlotsOwnsInput)
        {
            NavigateCardSlots(input);
            return;
        }
        if (guardianForceLearningMenu is not null)
        {
            NavigateGuardianForceLearning(input);
            return;
        }
        RefreshNativeLimitSelection();
        RefreshGuardianFormSelection();
        if (RefreshDrawSelection())
        {
            return;
        }
        commandIndex = Math.Clamp(commandIndex, 0, Math.Max(0, Commands.Count - 1));
        actionIndex = Math.Clamp(actionIndex, 0, Math.Max(0, ActionChoices.Count - 1));
        if (input == MenuInput.Cancel && NativeShotActor is { } shotActor)
        {
            session.EndNativeShot(shotActor.Id);
            return;
        }
        if (NativeTimedLimitActive || CommandMenuHidden)
        {
            return;
        }
        if (session.Outcome != BattleOutcome.Active)
        {
            if (input == MenuInput.Confirm)
            {
                if (session.Outcome is BattleOutcome.Victory or BattleOutcome.Escaped)
                {
                    ConfirmResult();
                }
                else
                {
                    Complete();
                }
            }
            return;
        }
        if (NavigateScanCommand(input))
        {
            return;
        }
        if (NavigateNativeSlots(input))
        {
            return;
        }
        if (NavigateGuardianFormActions(input))
        {
            return;
        }
        if (NavigateLimitLevel(input) || NavigateMagicList(input))
        {
            return;
        }
        if (input == MenuInput.Cancel)
        {
            CancelTarget();
        }
        else if (input == MenuInput.Alternate && CanGroupMagic && !CanConfirmMagicTargets)
        {
            groupMagic = !groupMagic;
            SoundRequested?.Invoke(MenuSound.Move);
        }
        else if (input == MenuInput.Alternate && CanConfirmMagicTargets)
        {
            ConfirmAction(finishMagicTargets: true);
        }
        else if (input == MenuInput.Confirm)
        {
            if (session.Outcome == BattleOutcome.Active)
            {
                Attack();
            }
            else
            {
                Complete();
            }
        }
        else if (input is MenuInput.Up or MenuInput.Down or MenuInput.Left or MenuInput.Right or MenuInput.PageLeft or MenuInput.PageRight)
        {
            if (NavigateDrawList(input))
            {
                return;
            }
            int direction = input is MenuInput.Up or MenuInput.Left or MenuInput.PageLeft ? -1 : 1;
            if (SelectingTarget)
            {
                NavigateTargets(input, direction);
            }
            else if (input is MenuInput.Up or MenuInput.Down)
            {
                int count = SelectingAction ? ActionChoices.Count : Commands.Count;
                if (count > 0)
                {
                    if (SelectingAction)
                    {
                        actionIndex = (actionIndex + direction + count) % count;
                    }
                    else
                    {
                        commandIndex = (commandIndex + direction + count) % count;
                        SelectNativeLimit(false);
                    }
                    SoundRequested?.Invoke(MenuSound.Move);
                }
            }
            else if (!SelectingAction && input is MenuInput.Left or MenuInput.Right)
            {
                SelectNativeLimit(input == MenuInput.Right && (nativeCommandHeldButtons & 0x5000) == 0);
            }
            else if (input != MenuInput.Right || SelectedCommand != BattleAbility.LimitBreak)
            {
                string? before = SelectedActor?.Id;
                string? next = Cycle(session.ReadyPlayerCommandOrder, before, direction);
                if (next is not null && before != next)
                {
                    SelectParty(next);
                }
            }
        }
    }

    public void Attack()
    {
        ConfirmAction(finishMagicTargets: false);
    }

    private void ConfirmAction(bool finishMagicTargets)
    {
        if (CardSlotsOwnsInput)
        {
            NavigateCardSlots(MenuInput.Confirm);
            return;
        }
        RefreshNativeLimitSelection();
        RefreshGuardianFormSelection();
        if (RefreshDrawSelection())
        {
            return;
        }
        if (NativeTimedLimitActive || CommandMenuHidden)
        {
            return;
        }
        if (session.Outcome != BattleOutcome.Active || SelectedActor is not BattleCombatant actor)
        {
            SetSystemMessage(() => SystemText("battle.ui.attack.waiting.for.a.character.s.atb.gauge", "Waiting for a character's ATB gauge."));
            return;
        }
        if (scanCommandPage)
        {
            ConfirmScanCommand();
            return;
        }
        if (PrepareNativeLimitFamilySelection(actor) || ConfirmBlueMagicLimitBranch(actor))
        {
            return;
        }
        if (SelectedCommand == BattleAbility.GuardianForce && session.IsGuardianFormBlockingSummons(actor.Id))
        {
            ShowCommandError(SystemText("battle.ui.guardian-force.active-form", "Guardian Forces cannot be summoned while another character is in Guardian Form."));
            return;
        }
        if (ConfirmGuardianFormCommand(actor))
        {
            return;
        }
        if (IsCommandChoiceSealed(commandIndex) || SelectedCommand is BattleAbility.Magic or BattleAbility.Draw && !MagicAvailable)
        {
            ShowCommandError(SystemText("battle.ui.attack.the.selected.action.is.unavailable", "The selected action is unavailable."));
            return;
        }
        RefreshMultiItemSelection();
        if (ConfirmMultiItemMode(actor) || ConfirmNativeSlots())
        {
            return;
        }
        if (SelectingNativeSlots && SelectedAction is { Available: false })
        {
            ShowCommandError(SystemText("battle.ui.attack.the.selected.action.is.unavailable", "The selected action is unavailable."));
            return;
        }
        if (ConfirmDrawSelection())
        {
            return;
        }
        // An ordinary native command row already identifies its invocation.
        if (SelectedCommand is not (BattleAbility.Attack or BattleAbility.NativeCommand) && !SelectingAction && !SelectingTarget)
        {
            try
            {
                if (TryBeginCardSlots(actor))
                {
                    return;
                }
            }
            catch (Exception error) when (error is InvalidOperationException or NotSupportedException or InvalidDataException)
            {
                ShowCommandError(error.Message);
                return;
            }
            ClearMagicSelection();
            magicCastCount = 1;
            magicCastCountSelected = false;
            selectedDrawSourceId = null;
            requestedLimitLevel = 0;
            PrepareNativeLimitChoices();
            SelectingAction = true;
            if (SelectedCommand is BattleAbility.Magic or BattleAbility.Item or BattleAbility.GuardianForce or BattleAbility.LimitBreak)
            {
                session.OpenNativeActionMenu();
            }
            RestoreActionCursor();
            SetSystemMessage(() => ActionChoices.Count == 0 ? SystemText("battle.ui.attack.no.available.stock.or.junctioned.gf.for", "No available stock or junctioned GF for this command.") : SelectedCommand == BattleAbility.Magic ? FormatSystemText("battle.ui.magic.choose.sections.pages.and.recovery", "Choose magic. Left/Right at edges or Page Left/Right: sections. Page Up/Down: casts. {0}: recovery.", ButtonPromptText.Mark(NativeButtonBindingHint(0x80))) : SelectedCommand == BattleAbility.GuardianForce ? SystemText("battle.ui.attack.choose.a.guardian.force", "Choose a Guardian Force.") : FormatSystemText("battle.ui.attack.choose", "Choose {0}.", CommandLabel(SelectedCommand)));
            if (SelectedCommand == BattleAbility.LimitBreak && actor.NativeLimit?.Command == 16)
            {
                SetSystemMessage(() => SystemText("battle.ui.attack.do.over.to.change.magic.or.cast", "Do over to change magic, or Cast to accept."));
            }
            if (NativeLimitDirectTarget)
            {
                SelectingTarget = true;
                RestoreTargetCursor();
                SetSystemMessage(() => SystemText("battle.ui.attack.select.a.target", "Select a target."));
            }
            SoundRequested?.Invoke(MenuSound.Confirm);
            return;
        }
        if (!SelectingTarget && !SelectingNativeSlots)
        {
            if (SelectedCommand == BattleAbility.Magic && actor.MagicPoints is { } pool && SelectedAction is { } spell && !pool.Quote(spell.Id).Allowed)
            {
                ShowCommandError(spell.Available ? pool.Quote(spell.Id).Reason! : $"{spell.Name} has no compatible FFVIII battle operation.");
                return;
            }
            if (firstSpell is { } first && SelectedCommand == BattleAbility.Magic && SelectedAction is { } next && actor.MagicPoints?.CanPair(first.Spell, new(next.Id, false)) != true)
            {
                ShowCommandError(SystemText("battle.ui.magic.cannotpair", "These spells cannot be cast together with the available MP."));
                return;
            }
            if (SelectedAction is { Ability: BattleAbility.Technique } technique && session.TechniqueUnavailable(actor, technique.Id) is { } reason)
            {
                ShowCommandError(reason);
                return;
            }
            if (SelectedAction is { Available: false } || SelectedCommand == BattleAbility.Magic && SelectedAction is { } magicAction && !session.QuoteMagic(actor.Id, magicAction.Id).Allowed)
            {
                ShowCommandError(SystemText("battle.ui.attack.the.selected.action.is.unavailable", "The selected action is unavailable."));
                return;
            }
            if (SelectedCommand != BattleAbility.Attack && SelectedAction is null)
            {
                return;
            }
            groupMagic = false;
            SelectingTarget = true;
            BeginMagicTargetSelection(actor);
            RestoreTargetCursor();
            SetSystemMessage(() => SystemText("battle.ui.attack.select.a.target", "Select a target."));
            SoundRequested?.Invoke(MenuSound.Confirm);
            return;
        }
        BattleCombatant? actionTarget = finishMagicTargets ? session.Combatants.FirstOrDefault(candidate => candidate.Id == selectedMagicTargets[0]) : SelectingNativeSlots ? actor : SelectedTarget;
        if (SelectedCommand == BattleAbility.Item && SelectedAction is { } item && session.TreatsAsInvincibilityItem(item) && (actionTarget is null || !session.CanUseInvincibilityItem(actor, item, actionTarget)))
        {
            SoundRequested?.Invoke(MenuSound.Error);
            return;
        }
        if (actionTarget is not BattleCombatant target)
        {
            return;
        }
        if (CollectFirstMultiItemPick(target))
        {
            return;
        }
        if (!finishMagicTargets && !CollectMagicTarget(target))
        {
            return;
        }
        BattleSmartAttackPreview? smartPreview = SelectedCommand == BattleAbility.Attack ? ConfirmedAttackPreview() : null;
        string name = smartPreview is not null ? SmartAttackDisplayName(smartPreview) : SelectedCommand == BattleAbility.Attack ? CommandLabel(BattleAbility.Attack) : ChoiceLabel(SelectedAction!);
        string confirmation = $"{CombatantDisplayName(actor)}: {name} → {CombatantDisplayName(target)}";
        CursorSelection cursor = CaptureCursorSelection(actor);
        try
        {
            if (SelectedCommand == BattleAbility.Attack)
            {
                if (execute is not null)
                {
                    execute(new BattleInput(BattleInputKind.Attack, ActorId: actor.Id, TargetId: target.Id) { ForcePhysical = ForcePhysical, SmartAttackPreview = smartPreview });
                }
                else
                {
                    attack(actor.Id, target.Id);
                }
            }
            else
            {
                (execute ?? throw new NotSupportedException("Battle action dispatcher is unavailable."))(WithMultiItemSelection(WithDrawTarget(WithMagicTargets(new BattleInput(BattleInputKind.Action, ActorId: actor.Id, TargetId: target.Id, Ability: SelectedCommand, ActionId: SelectedAction!.Id) { LimitLevel = LimitLevelChoice(SelectedAction)?.Level }))));
            }
        }
        catch (Exception error) when (error is InvalidOperationException or NotSupportedException)
        {
            if (!finishMagicTargets && selectedMagicTargets.Count == magicCastCount)
            {
                selectedMagicTargets.RemoveAt(selectedMagicTargets.Count - 1);
            }
            ShowCommandError(error.Message);
            Console.Error.WriteLine(error);
            return;
        }
        RememberCursorSelection(cursor);
        SoundRequested?.Invoke(MenuSound.Confirm);
        SelectingTarget = false;
        SelectingAction = false;
        session.CloseNativeActionMenu();
        ClearMagicSelection();
        selectedDrawSourceId = null;
        ClearMultiItemSelection();
        Message = confirmation;
        selectedActorId = null;
        RestoreCommandCursor(SelectedActor);
        nativeLimitCommandSelected = false;
        nativeLimitSelectionActorId = null;
    }

    public void Choose(int index)
    {
        if (CardSlotsOwnsInput)
        {
            return;
        }
        RefreshNativeLimitSelection();
        RefreshGuardianFormSelection();
        if (RefreshDrawSelection())
        {
            return;
        }
        if (CommandMenuHidden)
        {
            return;
        }
        if (scanCommandPage)
        {
            if (ShowingScanCommandPage && index == 0)
            {
                ConfirmScanCommand();
            }
            return;
        }
        if (SelectingGuardianFormAction)
        {
            Attack();
            return;
        }
        if (SelectingNativeSlots)
        {
            nativeSlotsChoice = Math.Clamp(index, 0, 1);
        }
        else if (SelectingAction)
        {
            actionIndex = index;
            if (SelectedCommand == BattleAbility.Draw)
            {
                selectedDrawActionId = SelectedAction?.Id;
            }
        }
        else
        {
            commandIndex = index;
        }
        Attack();
    }

    private string ChoiceLabel(BattleActionDefinition action)
    {
        if (action.Ability == BattleAbility.Technique && SelectedActor is { } actor)
        {
            var technique = actor.Technique(action.Id);
            string cost = technique.Stock is { } item ? $" ×{session.TechniqueStock(item)}" : technique.Cost > 0 ? $"  {technique.Cost} MP" : "";
            return FormatBattleText(technique.Name) + cost;
        }
        if (SelectedCommand == BattleAbility.Magic && SelectedActor?.MagicPoints is { } pool)
        {
            return pool.Spells.GetValueOrDefault(action.Id)?.Name ?? action.Name;
        }
        if (hasGuardianForceNames && action is { Ability: BattleAbility.GuardianForce, Id: >= 16, GuardianSummon: not null })
        {
            return FormatBattleText(guardianForceName(action.Id));
        }
        string label = multiItemCommand is not null && multiItemPickCount == 0 ? action.Name : localizedActionName?.Invoke(action) ?? action.DisplayName ?? action.Name;
        string formatted = FormatBattleText(label);
        return SelectedCommand == BattleAbility.Draw && action.DisplayName == "????" ? "????" : formatted;
    }

    public void SelectParty(string actorId)
    {
        if (CardSlotsOwnsInput)
        {
            return;
        }
        if (KnownScanTarget is null && !NativeTimedLimitActive && !CommandMenuHidden && Party.Any(actor => actor.Id == actorId && CanChooseCommand(actor)))
        {
            SelectingGuardianFormAction = false;
            guardianFormMenuActorId = null;
            ClearMultiItemSelection();
            ClearMagicSelection();
            magicCastCount = 1;
            magicCastCountSelected = false;
            SelectingAction = false;
            selectedDrawSourceId = null;
            selectedTargetId = null;
            session.CloseNativeActionMenu();
            SelectingTarget = false;
            ResetScanCommand();
            if (SelectedActor?.Id != actorId)
            {
                SoundRequested?.Invoke(MenuSound.Move);
            }
            session.SelectPlayerCommandActor(actorId);
            selectedActorId = actorId;
            ResetNativeLimitMenu(actorId);
            commandCursorSoundActorId = null;
            RestoreCommandCursor(SelectedActor);
        }
    }

    public void CycleCommandActor()
    {
        if (CardSlotsOwnsInput)
        {
            return;
        }
        RefreshNativeLimitSelection();
        if (SelectingGuardianFormAction || NativeTimedLimitActive || CommandMenuHidden || session.Outcome != BattleOutcome.Active)
        {
            return;
        }
        string? next = Cycle(session.ReadyPlayerCommandOrder, SelectedActor?.Id, 1);
        if (next is not null)
        {
            SelectParty(next);
            SetSystemMessage(() => SystemText("battle.ui.cyclecommandactor.choose.a.command", "Choose a command."));
        }
    }

    public void SelectTarget(string targetId, bool confirm)
    {
        if (CardSlotsOwnsInput || KnownScanTarget is not null)
        {
            return;
        }
        if (RefreshDrawSelection())
        {
            return;
        }
        if (CommandMenuHidden)
        {
            return;
        }
        if (SelectableTargets.Any(actor => actor.Id == targetId))
        {
            if (SelectingTargetGroup)
            {
                if (SelectableTargets.First(actor => actor.Id == targetId).IsPlayer != SelectedTarget?.IsPlayer)
                {
                    selectedTargetId = targetId;
                    SoundRequested?.Invoke(MenuSound.Move);
                }
                if (confirm && SelectingTarget)
                {
                    Attack();
                }
                return;
            }
            if (SelectedTarget?.Id != targetId)
            {
                SoundRequested?.Invoke(MenuSound.Move);
            }
            selectedTargetId = targetId;
            if (confirm && SelectingTarget)
            {
                Attack();
            }
        }
    }

    public void AdvanceTurn()
    {
        if (CardSlotsOwnsInput || KnownScanTarget is not null)
        {
            return;
        }
        if (session.Mode == BattleAtbMode.TurnBased && session.Outcome == BattleOutcome.Active)
        {
            advanceTurn();
            SoundRequested?.Invoke(MenuSound.Confirm);
        }
    }

    public void OpenDebug()
    {
        if (CardSlotsOwnsInput)
        {
            return;
        }
        SoundRequested?.Invoke(MenuSound.Confirm);
        openDebug();
    }

    public void Complete()
    {
        if (session.Outcome != BattleOutcome.Active && (!session.CanReturnToField || !completionRequested))
        {
            StopExperienceCountSound();
            completionRequested = session.CanReturnToField;
            try
            {
                complete?.Invoke();
            }
            catch
            {
                completionRequested = false;
                throw;
            }
            SoundRequested?.Invoke(MenuSound.Confirm);
        }
    }

    private void CancelTarget()
    {
        if (CardSlotsOwnsInput)
        {
            return;
        }
        if (CommandMenuHidden)
        {
            return;
        }
        if (scanCommandPage)
        {
            CancelScanCommand();
            return;
        }
        if (CancelBlueMagicLimitBranch() || CancelNativeLimitFamilySelection())
        {
            return;
        }
        if (CancelMultiItemSelection() || CancelGuardianFormSelection())
        {
            return;
        }
        if (SelectingDrawCastRecipient)
        {
            SelectingTarget = false;
            selectedDrawSourceId = null;
            selectedTargetId = null;
            SetSystemMessage(() => SystemText("battle.ui.canceltarget.choose.magic.to.draw", "Choose magic to draw."));
            SoundRequested?.Invoke(MenuSound.Cancel);
            return;
        }
        if (SelectedCommand == BattleAbility.Draw && SelectingAction)
        {
            selectedDrawSourceId = null;
            selectedTargetId = null;
            selectedDrawActionId = null;
            SelectingAction = false;
            SelectingTarget = false;
            session.CloseNativeActionMenu();
            SetSystemMessage(() => SystemText("battle.ui.canceltarget.choose.a.command", "Choose a command."));
            SoundRequested?.Invoke(MenuSound.Cancel);
            return;
        }
        if (SelectingAction && firstSpell.HasValue)
        {
            if (!SelectingTarget)
            {
                firstSpell = null;
            }
            SelectingTarget = false;
            SetSystemMessage(() => FormatSystemText("battle.ui.canceltarget.choose", "Choose {0}.", CommandLabel(SelectedCommand)));
            SoundRequested?.Invoke(MenuSound.Cancel);
            return;
        }
        if (SelectingTarget && selectedMagicTargets.Count != 0)
        {
            selectedMagicTargets.RemoveAt(selectedMagicTargets.Count - 1);
            SetSystemMessage(() => FormatSystemText("battle.ui.canceltarget.magic.select.target", "Magic \u00D7{0}: select target {1}/{2}.", magicCastCount, selectedMagicTargets.Count + 1, magicCastCount));
            SoundRequested?.Invoke(MenuSound.Cancel);
            return;
        }
        if (SelectingTarget)
        {
            if (NativeLimitDirectTarget)
            {
                SelectingTarget = false;
                SelectingAction = false;
                session.CloseNativeActionMenu();
                SelectNativeLimit((nativeCommandHeldButtons & 0x2000) != 0 && (nativeCommandHeldButtons & 0x5000) == 0);
                SetSystemMessage(() => SystemText("battle.ui.canceltarget.choose.a.command", "Choose a command."));
                SoundRequested?.Invoke(MenuSound.Cancel);
                return;
            }
            if (SelectingAction)
            {
                SelectingTarget = false;
                ClearMagicSelection();
                SetSystemMessage(() => FormatSystemText("battle.ui.canceltarget.choose", "Choose {0}.", CommandLabel(SelectedCommand)));
                SoundRequested?.Invoke(MenuSound.Cancel);
                return;
            }
            SoundRequested?.Invoke(MenuSound.Cancel);
        }
        SelectingTarget = false;
        SelectingAction = false;
        session.CloseNativeActionMenu();
        ClearMagicSelection();
        SetSystemMessage(() => SystemText("battle.ui.canceltarget.choose.a.command.when.a.character.is", "Choose a command when a character is ready."));
    }

    private static string? Cycle(IReadOnlyList<BattleCombatant> actors, string? selectedId, int direction)
    {
        if (actors.Count == 0)
        {
            return null;
        }
        int index = actors.Select(actor => actor.Id).ToList().IndexOf(selectedId ?? "");
        return actors[(Math.Max(0, index) + direction + actors.Count) % actors.Count].Id;
    }

    private bool CanChooseCommand(BattleCombatant actor)
    {
        return session.CanChoosePlayerCommand(actor.Id);
    }
}
