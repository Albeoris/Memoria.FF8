using System.Numerics;
using System.Text.Json.Serialization;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Events;

public enum PlayerActionKind
{
    Confirm,
    Choose,
    EnterName,
    Interact,
    Move,
    Wait,
    SkipMovie,
    Cancel,
    FieldButtons,
    SelectPartyMember,
    BuyShopItem,
    SelectPartySlot,
    JunctionGuardianForce,
    SetJunctionCommand,
    SetJunctionAbility,
    SelectGuardianForceLearning,
    SetJunctionMagic,
    WorldButtons,
    SelectWeaponShopCharacter,
    RemodelWeapon,
    SellShopItem,
    RefineItems,
    UseFieldItem,
    ReadMagazinePage,
    CardChallenge,
    TriadSelectCard,
    TriadPlaceCard,
    TriadAutoMove,
    TriadTradeCard,
    RemoveJunctions,
    UseFieldMagic,
    TransferMagic,
    AutoJunction,
    ReassignJunctionMagic = 34,
    SwitchPartyMembers,
    RemoveAllMagicJunctions,
    ReassignGuardianForce,
    ToggleGuardianForcePassiveAbility,
    ApplyJunctionEdit = 39,
    ExchangeJunctions = 40,
    OpenCallShop,
    OpenJunkShop,
    CloseAbilityShop,
    ReorderPartySlots
}

public enum PlayerTriggerKind
{
    Unloaded,
    Waiting,
    Dialogue,
    Movie,
    FieldTransition,
    Playable,
    Faulted,
    WorldMap,
    PartyMenu,
    Battle,
    TripleTriad,
    Tutorial,
    NativeGameOver
}

public sealed record PlayerAction(PlayerActionKind Kind, int Value = 0, string? Text = null, float Horizontal = 0, float Vertical = 0, int Frames = 1, int? Quantity = null, float CameraHorizontal = 0, bool WaitWhilePlayable = false, ushort WorldButtons = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] float CameraVertical = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] float CameraZoom = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool CameraCenter = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] float CameraMouseX = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] float CameraMouseY = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] float CameraWheel = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] WorldCameraSettings? CameraSettings = null)
{
    [JsonIgnore]
    public bool HasOrbitInput => CameraVertical != 0 || CameraZoom != 0 || CameraCenter || CameraMouseX != 0 || CameraMouseY != 0 || CameraWheel != 0;

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool DialogueTextPresented { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? NativeItemSlot { get; init; }
}
public sealed record PlayerTrigger(PlayerTriggerKind Kind, int FieldId, long Frame, int? MessageId, string? Text);
public sealed record PlayerActionResult(bool Accepted, PlayerTrigger Trigger, int FramesAdvanced, string? Detail = null, bool NativeInputObserved = false)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool PresentMenuRejection { get; init; }
}
public sealed record PlayerActionObservation(long Index, int FieldId, long Frame, PlayerAction Action, PlayerActionResult Result);
public sealed record WalkmeshPosition(Vector3 Position, int Triangle);
public sealed record BranchDecision(int FieldId, int ObjectId, int ScriptId, int Operation, long Frame, string Predicate, int Value, bool ConditionPassed, int JumpTarget, long ActionIndex);
public sealed record BranchCoverage(int FieldId, int ObjectId, int ScriptId, int Operation, string Predicate, int TrueCount, int FalseCount);
public sealed record DialogueOutcome(int FieldId, int ObjectId, int ScriptId, int Operation, long Frame, int MessageId, int? Choice, string? Name, long ActionIndex);

public sealed partial class EventEngine
{
    private readonly List<PlayerActionObservation> actionLog = [];
    private readonly Dictionary<(int Field, int Object, int Script, int Operation), BranchCoverage> branchCoverage = [];
    private readonly List<BranchDecision> decisions = [];
    private readonly List<DialogueOutcome> dialogueOutcomes = [];
    private long? activeActionIndex;
    public IReadOnlyList<PlayerActionObservation> ActionLog => actionLog;
    public IReadOnlyCollection<BranchCoverage> Coverage => branchCoverage.Values;
    public IReadOnlyList<BranchDecision> Decisions => decisions;
    public IReadOnlyList<DialogueOutcome> DialogueOutcomes => dialogueOutcomes;
    public Func<float, float, WalkmeshPosition?>? ResolveWalkmesh { get; set; }
    public event Action<BranchDecision>? BranchEvaluated;
    public event Action? MovieSkipRequested;
    public event Action<DialogueOutcome>? DialogueCompleted;

    public PlayerTrigger NextTrigger => new(
        NativeGameOver is not null ? PlayerTriggerKind.NativeGameOver : LastFault is not null ? PlayerTriggerKind.Faulted : program is null ? PlayerTriggerKind.Unloaded : transitionRequested ? Scene.WorldTransitionRequest is null ? PlayerTriggerKind.FieldTransition : PlayerTriggerKind.WorldMap : Scene.NativeTutorial is not null || Scene.NativeMenuTutorial is not null ? PlayerTriggerKind.Tutorial : PendingTripleTriad is not null ? PlayerTriggerKind.TripleTriad : HasPendingBattle ? PlayerTriggerKind.Battle : services.IsMoviePlaying ? PlayerTriggerKind.Movie : PartyMenu is not null ? PlayerTriggerKind.PartyMenu : IsDialogueBlocking ? PlayerTriggerKind.Dialogue : defaultsStarted && AreSelectedFieldScriptsStarted() && CanAcceptFieldMovement ? PlayerTriggerKind.Playable : PlayerTriggerKind.Waiting,
        FieldId, Frame, PartyMenu is not null ? null : CurrentDialogue?.MessageId, LastFault?.Message ?? (PartyMenu is not null ? null : CurrentDialogue?.Text));

    /// <summary>Applies an ordinary player action; no variable or script-PC mutation API is exposed.</summary>
    private PlayerActionResult ApplyCore(PlayerAction action)
    {
        ArgumentNullException.ThrowIfNull(action);
        if (activeActionIndex is not null)
        {
            throw new InvalidOperationException("Player actions cannot be applied recursively from an event callback.");
        }
        if (action.Frames < 1 || action.Frames > 30000)
        {
            throw new ArgumentOutOfRangeException(nameof(action), "Action duration must be between one and 30000 simulation frames.");
        }
        if (LastFault is EventFault fault)
        {
            throw new EventScriptException(fault.Message);
        }
        bool accepted = true;
        int advanced = 0;
        bool nativeInputObserved = false;
        string? detail = null;
        int sourceField = FieldId;
        long sourceFrame = Frame;
        activeActionIndex = actionLog.Count + 1;
        try
        {
            if (NativeGameOver is not null)
            {
                accepted = false;
                detail = "Native terminal loss suspends ordinary field input.";
            }
            else if (Scene.NativeTutorial is not null || Scene.NativeMenuTutorial is not null)
            {
                accepted = false;
                detail = "The tutorial suspends ordinary field input until it is closed.";
            }
            else if (PendingTripleTriad is not null)
            {
                accepted = false;
                detail = "Triple Triad suspends ordinary field input until the card game returns.";
            }
            else if (HasPendingBattle)
            {
                accepted = false;
                detail = "The interactive battle suspends ordinary field input until its outcome returns.";
            }
            else if (action.Kind == PlayerActionKind.RefineItems)
            {
                bool menuCallback = PartyMenu is { Kind: NativeFieldMenuKind.Normal, Phase: NativePartyMenuPhase.Active };
                accepted = ApplyRefinementAction(action);
                if (!accepted)
                {
                    detail = "The current field interaction suspends refinement.";
                }
                if (accepted && menuCallback)
                {
                    advanced = 1;
                }
            }
            else if (action.Kind == PlayerActionKind.ReadMagazinePage)
            {
                bool menuCallback = PartyMenu is { Kind: NativeFieldMenuKind.Normal, Phase: NativePartyMenuPhase.Active };
                accepted = ReadMagazinePage(action);
                if (accepted && menuCallback)
                {
                    advanced = 1;
                }
            }
            else if (action.Kind == PlayerActionKind.UseFieldItem)
            {
                bool menuCallback = PartyMenu is { Kind: NativeFieldMenuKind.Normal, Phase: NativePartyMenuPhase.Active };
                accepted = ApplyFieldItemAction(action);
                if (accepted && menuCallback)
                {
                    advanced = 1;
                }
            }
            else if (NativeMagicMenuInput.IsMenuAction(action.Kind))
            {
                bool menuCallback = PartyMenu is { Kind: NativeFieldMenuKind.Normal, Phase: NativePartyMenuPhase.Active };
                accepted = ApplyMagicMenuAction(action);
                if (accepted && menuCallback)
                {
                    advanced = 1;
                }
            }
            else if (action.Kind == PlayerActionKind.SwitchPartyMembers)
            {
                bool menuCallback = PartyMenu is { Kind: NativeFieldMenuKind.Normal, Phase: NativePartyMenuPhase.Active };
                accepted = ApplyPartySwitchMenuAction(action);
                if (accepted && menuCallback)
                {
                    advanced = 1;
                }
            }
            else if (action.Kind == PlayerActionKind.ReorderPartySlots)
            {
                bool menuCallback = partyMenu is { Kind: NativeFieldMenuKind.Normal, Phase: NativePartyMenuPhase.Active };
                accepted = ApplyPartyReorder(action);
                if (accepted && menuCallback)
                {
                    advanced = 1;
                }
            }
            else if (NativeJunctionMenuInput.IsMenuAction(action.Kind))
            {
                bool menuCallback = PartyMenu is { Kind: NativeFieldMenuKind.Normal, Phase: NativePartyMenuPhase.Active };
                accepted = ApplyJunctionMenuAction(action);
                if (accepted && menuCallback)
                {
                    advanced = 1;
                }
            }
            else if (PartyMenu is not null)
            {
                accepted = action.Kind switch
                {
                    PlayerActionKind.SelectPartySlot => SelectPartyMenuSlot(action.Value),
                    PlayerActionKind.SelectPartyMember => SelectPartyMenuMember(action.Value),
                    PlayerActionKind.BuyShopItem => action.Quantity is int quantity && BuyNativeShopItem(action.Value, quantity),
                    PlayerActionKind.SellShopItem => action.Quantity is int saleQuantity && SellNativeShopItem(action.Value, saleQuantity),
                    PlayerActionKind.SelectWeaponShopCharacter => SelectNativeWeaponShopCharacter(action.Value),
                    PlayerActionKind.RemodelWeapon => RemodelNativeWeapon(action.Value),
                    PlayerActionKind.Confirm => ConfirmPartyMenu(),
                    PlayerActionKind.Cancel => PartyMenu.Kind switch { NativeFieldMenuKind.Shop => CloseNativeShop(), NativeFieldMenuKind.WeaponShop => CloseNativeWeaponShop(), NativeFieldMenuKind.PartySelection or NativeFieldMenuKind.GuestSelection => CancelPartyMenuSelection(), _ => CloseNormalMenu() },
                    PlayerActionKind.Wait => true,
                    _ => false
                };
                if (accepted)
                {
                    if (action.Kind == PlayerActionKind.Wait)
                    {
                        for (int callback = 0; callback < action.Frames; callback++)
                        {
                            Step();
                            advanced++;
                            if (partyMenu is null)
                            {
                                break;
                            }
                        }
                    }
                    else
                    {
                        advanced = 1;
                    }
                }
                else
                {
                    detail = "Party menu requires an explicit eligible member selection and confirmation; ordinary field inputs are suspended.";
                }
            }
            else
            {
                switch (action.Kind)
                {
                    case PlayerActionKind.CardChallenge when action.DialogueTextPresented:
                    case PlayerActionKind.Confirm when action.DialogueTextPresented:
                    case PlayerActionKind.Cancel when action.DialogueTextPresented:
                        accepted = ConfirmAutomaticDialogues(textPresented: true, mappedPulse: action.Kind switch
                        {
                            PlayerActionKind.Confirm => 0x40,
                            PlayerActionKind.Cancel => 0x10,
                            _ => 0
                        });
                        break;
                    case PlayerActionKind.CardChallenge:
                        accepted = SelectInteractionTarget() is int cardTarget && (action.Value < 0 || action.Value == cardTarget) && TalkTo(cardTarget, true);
                        if (accepted)
                        {
                            QueueButtonEdge(0x80);
                            Step();
                            advanced = 1;
                        }
                        break;
                    case PlayerActionKind.SelectPartySlot:
                    case PlayerActionKind.SelectPartyMember:
                    case PlayerActionKind.BuyShopItem:
                    case PlayerActionKind.SellShopItem:
                        accepted = false;
                        break;
                    case PlayerActionKind.FieldButtons:
                        accepted = program is not null && !transitionRequested;
                        if (accepted)
                        {
                            SetFieldButtons(action.Value);
                        }
                        break;
                    case PlayerActionKind.Confirm:
                        accepted = CanConfirmDialogue && CurrentDialogue?.FirstChoice is null && CurrentDialogue?.IsNamePrompt == false;
                        if (accepted)
                        {
                            QueueConfirmEdge();
                            ConfirmDialogue();
                        }
                        else if (CurrentDialogue is null && program is not null && !services.IsMoviePlaying && !transitionRequested)
                        {
                            accepted = true;
                            QueueConfirmEdge();
                            if (SelectInteractionTarget() is int target)
                            {
                                InteractWith(target);
                            }
                            Step();
                            advanced = 1;
                        }
                        break;
                    case PlayerActionKind.Cancel:
                        accepted = CurrentDialogue is { CanConfirm: true } cancelDialogue && (cancelDialogue.CancelChoice is not null || !cancelDialogue.IsNamePrompt && cancelDialogue.FirstChoice is null);
                        if (accepted)
                        {
                            QueueButtonEdge(0x10);
                            ConfirmDialogue(CurrentDialogue!.CancelChoice);
                        }
                        else if (CurrentDialogue is null && program is not null && !services.IsMoviePlaying && !transitionRequested)
                        {
                            accepted = true;
                            QueueButtonEdge(0x10);
                            Step();
                            advanced = 1;
                        }
                        break;
                    case PlayerActionKind.Choose:
                        accepted = CurrentDialogue?.FirstChoice is not null;
                        if (accepted)
                        {
                            QueueConfirmEdge();
                            ConfirmDialogue(action.Value);
                        }
                        break;
                    case PlayerActionKind.EnterName:
                        accepted = CurrentDialogue?.IsNamePrompt == true;
                        if (accepted)
                        {
                            string enteredName = GameNames.Normalize(string.IsNullOrWhiteSpace(action.Text) ? NativeCharacterName(nameEntity) : action.Text);
                            QueueConfirmEdge();
                            ConfirmDialogue(name: enteredName);
                        }
                        break;
                    case PlayerActionKind.Interact:
                        accepted = InteractWith(action.Value);
                        if (accepted)
                        {
                            QueueConfirmEdge();
                        }
                        break;
                    case PlayerActionKind.Move:
                        if (!float.IsFinite(action.Horizontal) || !float.IsFinite(action.Vertical) || Math.Abs(action.Horizontal) > 1 || Math.Abs(action.Vertical) > 1)
                        {
                            throw new ArgumentOutOfRangeException(nameof(action), "Movement axes must be finite and between -1 and 1.");
                        }
                        ActorState? player = PlayerActor;
                        accepted = CanAcceptPlayerMovement;
                        if (accepted && ResolveWalkmesh is null)
                        {
                            throw new InvalidOperationException("Player movement requires the field walkmesh resolver.");
                        }
                        if (accepted)
                        {
                            Vector2 axes = new(action.Horizontal, action.Vertical);
                            if (axes.LengthSquared() > 1)
                            {
                                axes = Vector2.Normalize(axes);
                            }
                            bool movieMovement = services.IsMoviePlaying;
                            NativeMovieSource? movementSource = services.MovieSource;
                            for (int index = 0; index < action.Frames; index++)
                            {
                                long before = Frame;
                                StepPlayerMovement(player!, axes, () =>
                                {
                                    if (services.IsMoviePlaying)
                                    {
                                        AdvanceMovieWait(1);
                                    }
                                    else
                                    {
                                        Step();
                                    }
                                });
                                advanced += checked((int)(Frame - before));
                                if (services.IsMoviePlaying != movieMovement || movieMovement && services.MovieSource != movementSource || Frame == before || NativeGameOver is not null || !IsUserControlEnabled || IsMovementBlockedByDialogue || transitionRequested || HasPendingBattle || Scene.NativeTutorial is not null || Scene.NativeMenuTutorial is not null)
                                {
                                    break;
                                }
                            }
                        }
                        break;
                    case PlayerActionKind.Wait:
                        if (services.IsMoviePlaying)
                        {
                            advanced = AdvanceMovieWait(action.Frames);
                            break;
                        }
                        PlayerTriggerKind waitingFor = action.WaitWhilePlayable && NextTrigger.Kind == PlayerTriggerKind.Playable ? PlayerTriggerKind.Playable : PlayerTriggerKind.Waiting;
                        void ObserveWaitInput(ScriptCommand command)
                        {
                            if (waitingFor == PlayerTriggerKind.Playable && (command.Name is "KEYSCAN" or "KEYSCAN2" or "KEYON" or "KEYON2" or "KEYOFF"))
                            {
                                nativeInputObserved = true;
                            }
                        }
                        CommandExecuted += ObserveWaitInput;
                        try
                        {
                            for (int index = 0; index < action.Frames; index++)
                            {
                                if ((waitingFor == PlayerTriggerKind.Playable && NextTrigger.Kind != PlayerTriggerKind.Playable) || NextTrigger.Kind is PlayerTriggerKind.NativeGameOver or PlayerTriggerKind.Faulted or PlayerTriggerKind.Unloaded or PlayerTriggerKind.Dialogue or PlayerTriggerKind.Movie or PlayerTriggerKind.FieldTransition or PlayerTriggerKind.WorldMap or PlayerTriggerKind.Battle)
                                {
                                    break;
                                }
                                Step();
                                advanced++;
                                if (NextTrigger.Kind != waitingFor || waitingFor == PlayerTriggerKind.Playable && nativeInputObserved)
                                {
                                    break;
                                }
                            }
                        }
                        finally
                        {
                            CommandExecuted -= ObserveWaitInput;
                        }
                        detail = NextTrigger.Kind == PlayerTriggerKind.Waiting ? "Frame budget reached while scripts still wait." : null;
                        break;
                    case PlayerActionKind.SkipMovie:
                        accepted = services.IsMoviePlaying && MovieSkipRequested is not null;
                        if (accepted)
                        {
                            long beforeSkip = Frame;
                            MovieSkipRequested!.Invoke();
                            advanced = checked((int)(Frame - beforeSkip));
                        }
                        break;
                    default:
                        throw new ArgumentOutOfRangeException(nameof(action));
                }
            }
            PlayerActionResult result = new(accepted, NextTrigger, advanced, detail, nativeInputObserved);
            actionLog.Add(new PlayerActionObservation(activeActionIndex.Value, sourceField, sourceFrame, action, result));
            return result;
        }
        finally
        {
            activeActionIndex = null;
        }
    }


    private void RecordBranch(Fiber fiber, int operation, string predicate, int value, int jumpTarget)
    {
        var key = (FieldId, fiber.ObjectId, fiber.Script.Id, operation);
        BranchCoverage current = branchCoverage.GetValueOrDefault(key) ?? new BranchCoverage(FieldId, fiber.ObjectId, fiber.Script.Id, operation, predicate, 0, 0);
        branchCoverage[key] = value != 0 ? current with { TrueCount = current.TrueCount + 1 } : current with { FalseCount = current.FalseCount + 1 };
        BranchDecision decision = new(FieldId, fiber.ObjectId, fiber.Script.Id, operation, Frame, predicate, value, value != 0, jumpTarget, activeActionIndex ?? actionLog.Count);
        decisions.Add(decision);
        BranchEvaluated?.Invoke(decision);
    }

    private void RecordDialogueOutcome(DialogueState dialogue, int? choice, string? name)
    {
        RecordDrawPointChoice(dialogue, choice);
        DialogueOutcome outcome = new(FieldId, dialogue.ObjectId, dialogue.ScriptId, dialogue.Operation, Frame, dialogue.MessageId, choice, name, activeActionIndex ?? actionLog.Count);
        dialogueOutcomes.Add(outcome);
        DialogueCompleted?.Invoke(outcome);
    }
}
