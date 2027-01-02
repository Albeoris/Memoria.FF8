using Memoria.FF7.Events;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF7.Runtime;

/// <summary>FFVII host processes; rendering and devices observe this state without advancing scripts.</summary>
public sealed partial class Ff7FieldHost : IFieldHost
{
    private readonly Ff7FieldResources field;
    private readonly int? fieldId;
    private readonly Func<int, int, int> animationLength;
    private readonly Dictionary<long, Ff7HostReceipt> receipts = [];

    public Ff7FieldHost(Ff7FieldResources field, Func<int, int, int> animationLength, Ff7FieldProcess? process = null, int? fieldId = null)
    {
        this.field = field ?? throw new ArgumentNullException(nameof(field));
        this.fieldId = fieldId;
        this.animationLength = animationLength ?? throw new ArgumentNullException(nameof(animationLength));
        Process = process ?? new Ff7FieldProcess();
        if (Process.Windows is null || Process.Windows.Any(window => window is null))
        {
            throw new InvalidDataException("FFVII window state contains an absent slot record.");
        }
        Ff7Window[] missingWindows = Enumerable.Range(0, 4).Where(id => Process.Windows.All(window => window.Id != id)).Select(Ff7Window.CreateDefault).ToArray();
        if (missingWindows.Length != 0)
        {
            Process = Process with { Windows = [.. Process.Windows, .. missingWindows] };
        }
        InitializeBackgroundScroll();
        if (Process.CameraFollowPlayer is null)
        {
            Ff7Actor? legacyTarget = Process.CameraEntity < 0 ? null : Process.Actors?.SingleOrDefault(actor => actor.EntityBound && actor.Entity == Process.CameraEntity);
            Process = Process with
            {
                CameraFollowPlayer = Process.CameraEntity < 0 && Process.CameraScroll is null && Process.CameraX == 0 && Process.CameraY == 0,
                CameraTracking = Process.CameraTracking ?? (legacyTarget is not null && Process.CameraScroll is null ? new(1, legacyTarget.Slot, 0, Process.CameraX, Process.CameraY) : null)
            };
        }
        if (Process.CameraFocusOffset is null)
        {
            Process = Process with { CameraFocusOffset = field.Triggers?.CameraFocus ?? 0 };
        }
        if (Process.BlockedTriangles.Length == 0)
        {
            Process = Process with { BlockedTriangles = new byte[(field.Walkmesh.Count + 7) / 8] };
        }
        InitializeBlinkState(process is not null);
        InitializePaletteState();
        InitializeFadeState();
        InitializeMovieCameraConsumption();
        if (Process.Menu is { Mode: 6, NamingPhase: null } legacyNaming)
        {
            Process = Process with { Menu = legacyNaming with { NamingPhase = legacyNaming.Completed ? Ff7NamingPhase.Completed : Ff7NamingPhase.Editing } };
        }
        Process.Validate();
        Ff7Actor[] restoredActors = Process.Actors!;
        if (restoredActors.Any(actor => actor.NativeCustomLighting?.Displayed is { SamplingPose: null }))
        {
            Process = Process with { Actors = restoredActors.Select(actor => actor.NativeCustomLighting is { } lighting ? actor with { NativeCustomLighting = Ff7NativeCustomLighting.RestoreSamplingPose(lighting, actor) } : actor).ToArray() };
        }
        foreach (Ff7HostReceipt receipt in Process.Receipts)
        {
            receipts.Add(receipt.Request.Id, receipt);
        }
    }

    public Ff7FieldProcess Process { get; private set; }
    public Func<FieldHostRequest, FieldHostReply>? BeginBattleRequest { get; set; }
    public bool HasUnfinishedBattle => Process is { GlobalCommand: Ff7GlobalCommand.Battle, GlobalRequestId: long id } && receipts.TryGetValue(id, out Ff7HostReceipt? receipt) && !receipt.Reply.Completed;

    internal void ValidateBattleResultOwner(long requestId)
    {
        if (Process.GlobalCommand != Ff7GlobalCommand.Battle || Process.GlobalRequestId != requestId || !receipts.TryGetValue(requestId, out Ff7HostReceipt? receipt) || receipt.Request.Command is not FieldBattleCommand || receipt.Reply.Completed)
        {
            throw new InvalidOperationException("A FFVII battle result requires its unfinished field request.");
        }
    }

    public void PublishBattleResult(long requestId, int result)
    {
        ValidateBattleResultOwner(requestId);
        receipts[requestId] = receipts[requestId] with { Reply = new(true, result) };
        Process = Process with { BattleResult = result };
    }

    public Func<ushort, int>? CompleteBattle { get; set; }
    public Action<FieldAudioCommand>? AudioRequested { get; set; }
    public Func<FieldCommand, FieldHostReply>? ExternalCommand { get; set; }
    public Action<Ff7Menu>? NamingStarted { get; set; }
    public Action<Ff7Menu, string?>? NamingCompleted { get; set; }
    public Ff7NativeMovement? Movement { get; set; }
    public IReadOnlyList<byte>? NativeFieldEntryFadeAlpha { get; set; }
    public Ff7NativeCamera? CameraProjection { get; set; }
    public IReadOnlyList<byte>? CameraShakeRandomTable { get; set; }
    public Func<int, IReadOnlyList<int>>? ModelPartVertexCounts { get; set; }
    public Func<int, IReadOnlyList<int>>? ModelPartPolygonCounts { get; set; }
    public Func<FieldByteOperand, byte>? ReadFieldByte { get; set; }
    public Func<int[]>? ReadScriptParty { get; set; }
    internal Func<byte, byte>? ReadScriptPartyByte { get; set; }
    public Func<ushort>? ReadInputHeld { get; set; }
    public Func<Ff7Dialogue, Ff7Window, Ff7Dialogue>? AdvanceDialogue { get; set; }

    internal event Action<FieldHostRequest, FieldHostReply>? NativeOperationExecuted;

    public FieldHostReply Execute(FieldHostRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (receipts.TryGetValue(request.Id, out Ff7HostReceipt? previous))
        {
            if (previous.Request != request)
            {
                throw new InvalidDataException("A FFVII host request changed its identity or operands.");
            }
            if (previous.Reply.Completed)
            {
                if (request.Command is FieldBattleCommand && Process.GlobalCommand == Ff7GlobalCommand.Battle && Process.GlobalRequestId == request.Id)
                {
                    Process = Process with { GlobalCommand = Ff7GlobalCommand.None, GlobalRequestId = null };
                }
                return previous.Reply;
            }
        }
        FieldHostReply reply = Dispatch(request);
        receipts[request.Id] = new Ff7HostReceipt(request, reply);
        NativeOperationExecuted?.Invoke(request, reply);
        return reply;
    }

    private FieldHostReply Dispatch(FieldHostRequest request)
    {
        switch (request.Command)
        {
            case FieldDiscChangeCommand disc:
                return ChangeDisc(request.Id, disc);
            case FieldCameraShake shake:
                Process = Process with
                {
                    CameraShakeX = Ff7NativeCameraShake.Configure(Process.CameraShakeX ?? new(), (shake.Axes & 1) != 0, shake.XAmplitude, shake.XDuration),
                    CameraShakeY = Ff7NativeCameraShake.Configure(Process.CameraShakeY ?? new(), (shake.Axes & 2) != 0, shake.YAmplitude, shake.YDuration)
                };
                return new(true);
            case FieldPartySplit split:
                return SplitParty(request.Id, split);
            case FieldPartyJoin join:
                return JoinParty(request.Id, join);
            case FieldModelEffectCommand effect:
                return ModelEffect(request.Entity, effect);
            case FieldLineCommand line:
                Line(request.Entity, line);
                return new(true);
            case FieldTriangleCommand triangle:
                if (triangle.Triangle >= field.Walkmesh.Count)
                {
                    throw new InvalidDataException("FFVII triangle lock references an absent native walkmesh triangle.");
                }
                byte[] blocked = (byte[])Process.BlockedTriangles.Clone();
                int mask = 1 << (triangle.Triangle & 7);
                int index = triangle.Triangle >> 3;
                blocked[index] = (byte)(triangle.Blocked ? blocked[index] | mask : blocked[index] & ~mask);
                Process = Process with { BlockedTriangles = blocked };
                return new(true);
            case FieldActorBind bind:
                if ((uint)bind.ModelIndex >= field.Models.Models.Count)
                {
                    throw new InvalidDataException("The FFVII CHAR descriptor does not exist.");
                }
                int scale = field.Scripts.Scale;
                Ff7Actor actor = new() { Slot = Process.Actors.Length, Entity = request.Entity, Model = bind.ModelIndex, PlayerControlled = Process.Actors.Length == 0, Visible = true, MoveSpeed = 1024 * scale / 512, CollisionRadius = 30 * scale / 512, TalkRadius = 80 * scale / 512 };
                Process = Process with { Actors = [.. Process.Actors.Select(current => current.Entity == request.Entity && current.EntityBound ? current with { EntityBound = false } : current), actor] };
                return new(true);
            case FieldActorPlacement placement:
                SetActor(request.Entity, current => Place(current, placement));
                return new(true);
            case FieldActorProperty property:
                return SetProperty(request.Entity, property);
            case FieldPartyCharacter character:
                SetActor(request.Entity, current => current with { PartyCharacter = character.CharacterId, Visible = character.PartySlot == 0 && current.Visible, CollisionEnabled = character.PartySlot == 0 && current.CollisionEnabled, TalkEnabled = character.PartySlot == 0 && current.TalkEnabled });
                if (character.PartySlot == 0)
                {
                    SelectPlayerActor(request.Entity);
                }
                return new(true);
            case FieldActorQuery query:
                Ff7Actor queried = GetActor(query.Entity);
                if (query.Query == FieldActorQueryKind.Position)
                {
                    return new(true, Position: new(unchecked((short)(queried.X4096 >> 12)), unchecked((short)(queried.Y4096 >> 12)), unchecked((short)(queried.Z4096 >> 12)), unchecked((short)queried.Triangle)));
                }
                int value = query.Query switch
                {
                    FieldActorQueryKind.Triangle => queried.Triangle,
                    FieldActorQueryKind.Direction => queried.Direction,
                    FieldActorQueryKind.Coordinates => ((queried.X4096 >> 12) & 65535) | (queried.Y4096 >> 12) << 16,
                    _ => throw new NotSupportedException("Unsupported FFVII actor query.")
                };
                return new(true, value);
            case FieldMovementAnimationCommand animationSelection:
                Process = animationSelection.Selector switch
                {
                    0 => Process with { NativeIdleAnimation = animationSelection.Animation },
                    1 => Process with { NativeWalkAnimation = animationSelection.Animation },
                    2 => Process with { NativeRunAnimation = animationSelection.Animation },
                    _ => Process
                };
                return new(true);
            case FieldAnimation animation:
                return Animate(request, animation);
            case FieldActorOffset offset:
                Offset(request.Entity, offset);
                return new(true);
            case FieldActorJump jump:
                return Jump(request.Id, request.Entity, jump);
            case FieldActorLadder ladder:
                return Ladder(request.Id, request.Entity, ladder);
            case FieldActorFace face:
                return FaceActor(request.Entity, face);
            case FieldActorFaceParty faceParty:
                return FacePartyActor(request.Entity, faceParty);
            case FieldActorTurn turn:
                return Turn(request.Entity, turn);
            case FieldActorMove movement:
                return MoveActor(request, movement);
            case FieldWindowCommand window:
                return Window(request, window);
            case FieldDialogueCommand dialogue:
                Ff7Dialogue? active = Process.Dialogues.SingleOrDefault(item => item.RequestId == request.Id);
                if (active is null)
                {
                    if (Process.Windows.All(window => window.Id != dialogue.Window))
                    {
                        throw new InvalidDataException("A FFVII message requires its configured window.");
                    }
                    if ((uint)dialogue.Text >= field.Scripts.Texts.Count)
                    {
                        throw new InvalidDataException("The FFVII message index is outside the field text table.");
                    }
                    _ = field.Scripts.Texts[dialogue.Text];
                    active = new Ff7Dialogue(request.Id, dialogue.Window, dialogue.Text, dialogue.FirstChoice, dialogue.LastChoice, dialogue.Selected, Presentation: new(0, 0, 0)) { TranslationRevision = Ff7DialogueCursor.Revision(field.Scripts.Translation(dialogue.Text)) };
                    Process = Process with { Dialogues = [.. Process.Dialogues, active] };
                }
                if (!active.Completed)
                {
                    Ff7Dialogue? owner = Process.Dialogues.FirstOrDefault(item => item.RequestId != active.RequestId && item.Window == active.Window && !item.Completed && (item.Presentation?.NativeState ?? 2) != 0);
                    if (owner is not null)
                    {
                        if (receipts.TryGetValue(owner.RequestId, out Ff7HostReceipt? previousOwner) && previousOwner.Request.Entity == request.Entity)
                        {
                            return PollSharedMessage(active, owner);
                        }
                        return new(false);
                    }
                    Ff7Window activeWindow = Process.Windows.Single(item => item.Id == active.Window);
                    active = PollDialogue(active, activeWindow);
                    UpdateDialogue(active);
                }
                return new(active.Completed, active.Selected);
            case FieldMenuCommand menu:
                return Menu(request.Id, menu);
            case FieldMovieCommand movie:
                return Movie(request.Id, movie);
            case FieldMinigameCommand:
                return RequestMinigame(request);
            case FieldTransitionCommand transition:
                if (Process.GlobalCommand is not (Ff7GlobalCommand.None or Ff7GlobalCommand.Transition))
                {
                    return new(false);
                }
                Process = Process with { Transition = transition, GlobalCommand = Ff7GlobalCommand.Transition, GlobalRequestId = request.Id };
                return new(true);
            case FieldBattleCommand battle:
                if (Process.GlobalCommand != Ff7GlobalCommand.None)
                {
                    return new(false);
                }
                FieldHostReply battleReply = BeginBattleRequest?.Invoke(request)
                    ?? new(true, CompleteBattle?.Invoke(battle.Formation) ?? throw new NotSupportedException("FFVII battle requires an attached encounter owner."));
                Process = Process with { BattleResult = battleReply.Completed ? battleReply.Value : Process.BattleResult, GlobalCommand = Ff7GlobalCommand.Battle, GlobalRequestId = request.Id };
                return battleReply;
            case FieldPaletteCommand palette:
                Palette(palette);
                return new(true);
            case FieldBackgroundCommand background:
                Background(background);
                return new(true);
            case FieldControlCommand control:
                return Control(control);
            case FieldCameraCommand camera:
                return Camera(camera);
            case FieldAudioCommand audio:
                ApplyAudio(audio);
                return new(true);
            case FieldMusicCommand music:
                ApplyMusic(music);
                return new(true);
            case FieldMusicPlayingQuery:
                return new(true, ReadNativeMusicPlaying() ? 1 : 0);
            case FieldMusicChangeCommand change:
                ApplyMusicChange(change);
                return new(true);
            case FieldFadeCommand fade:
                if (fade.Wait)
                {
                    return new(Process.FadeState?.Completed ?? (Process.Fade is null || Process.Fade.Type is 0 or 4));
                }
                Ff7FadeProcess nextFade = Ff7NativeFade.Start(fade, Process.FadeState, fieldId, Process.NewFadeOrigin);
                Process = Process with { Fade = fade, FadeState = nextFade };
                return new(true);
            default:
                if (ExternalCommand is null)
                {
                    throw new NotSupportedException($"FFVII host does not implement {request.Command.GetType().Name}.");
                }
                return ExternalCommand(request.Command);
        }
    }

    public void Cancel(FieldHostRequest request)
    {
        switch (request.Command)
        {
            case FieldActorMove:
                Process = Process with { Motions = Process.Motions.Where(motion => motion.RequestId != request.Id).ToArray() };
                break;
            case FieldActorJump:
                SetActor(request.Entity, actor => actor.Jump?.RequestId == request.Id ? actor with { Jump = null } : actor);
                break;
            case FieldActorLadder:
                SetActor(request.Entity, actor => actor.Ladder?.RequestId == request.Id ? actor with { Ladder = null } : actor);
                break;
            default:
                throw new NotSupportedException("Only native movement preemption is supported by this FFVII host.");
        }
        receipts.Remove(request.Id);
    }

    public void AdvanceActors()
    {
        AdvanceViewOffset();
        AdvanceCamera();
        AdvanceCameraShake();
        AdvanceBackgroundScroll();
        AdvanceOffsets();
        AdvanceTurns();
        AdvanceJumps();
        AdvanceLadders();
        AdvanceAnimation();
        AdvanceModelEffects();
        foreach (Ff7Motion motion in Process.Motions)
        {
            if (motion.Completed)
            {
                continue;
            }
            Ff7NativeMovement movement = Movement ?? throw new NotSupportedException("FFVII scripted movement requires its native fixed-point stepping contract.");
            Ff7Actor actor = GetActor(motion.Entity);
            actor = actor with { MovementFacingDisabled = actor.MovementFacingDisabled ?? (motion.Turn ? (byte)0 : (byte)1) };
            Ff7NativeMoveResult moved = motion.EntityTarget is Ff7EntityMotionTarget target
                ? movement.StepToActor(actor, target.X4096, target.Y4096, target.Radius, Process.Actors, Process.BlockedTriangles, Process.PlayerLocked)
                : movement.Step(actor, checked((short)motion.TargetX), checked((short)motion.TargetY), Process.Actors, Process.BlockedTriangles, Process.PlayerLocked);
            SetActor(actor.Entity, _ => moved.Actor);
            if (moved.Arrived)
            {
                Process = motion.EntityTarget is null
                    ? Process with { Motions = Process.Motions.Where(item => item.RequestId != motion.RequestId).ToArray() }
                    : Process with { Motions = Process.Motions.Select(item => item.RequestId == motion.RequestId ? item with { Completed = true } : item).ToArray() };
            }
        }
        AdvanceJoinedMovement();
        if (Process.FadeState is Ff7FadeProcess fadeState)
        {
            Ff7FadeProcess next = Ff7NativeFade.Advance(fadeState, Process.Movie is { Playing: true }, Process.NewFadeOrigin, NativeFieldEntryFadeAlpha);
            Ff7FadeColorOrigin? origin = fadeState.Type == 0 ? new(0, 0, 0) : next.Type is 11 or 12 && next.Completed ? new(next.Red, next.Green, next.Blue) : Process.NewFadeOrigin;
            Process = Process with { FadeState = next, NewFadeOrigin = origin };
        }
        AdvanceBlink();
        Process = Process with { Tick = Process.Tick + 1, MusicTicks = ReadNativeMusicPlaybackTrack() == 0 ? Process.MusicTicks : Process.MusicTicks + 1 };
    }

    public void PublishMovieFrame(int frame, bool completed)
    {
        Ff7Movie movie = Process.Movie ?? throw new InvalidOperationException("No FFVII movie is prepared.");
        if (!movie.Playing || Process.GlobalCommand != Ff7GlobalCommand.Movie || movie.RequestId is null || Process.GlobalRequestId is long owner && owner != movie.RequestId)
        {
            throw new InvalidOperationException("Only the active FFVII movie owner can publish frames.");
        }
        if (frame < movie.Frame)
        {
            throw new InvalidDataException("FFVII movie frames must advance monotonically.");
        }
        int? cameraCount = !movie.CameraDisabled && !Process.MovieCameraDisabled ? NativeMovieCameraRecordCount?.Invoke() : null;
        if (cameraCount < 0)
        {
            throw new InvalidDataException("Native movie camera record count cannot be negative.");
        }
        Process = Process with { Movie = movie with { Frame = frame } };
        if (cameraCount is int count)
        {
            PublishMovieCameraFrame(frame, count);
        }
        Ff7Movie published = Process.Movie!;
        Process = Process with { Movie = published with { Completed = completed, Playing = !completed }, GlobalCommand = completed ? Ff7GlobalCommand.None : Ff7GlobalCommand.Movie, GlobalRequestId = completed ? null : movie.RequestId };
    }

    public bool CanConfirmDialogue(long requestId)
    {
        Ff7Dialogue? dialogue = Process.Dialogues.SingleOrDefault(item => item.RequestId == requestId);
        if (dialogue is not { Completed: false } || dialogue.Presentation?.NativeState == 0 || Process.Dialogues.Any(item => item.RequestId != requestId && item.Window == dialogue.Window && !item.Completed && (item.Presentation?.NativeState ?? 2) != 0))
        {
            return false;
        }
        return dialogue.Presentation?.NativeState is 4 or 13 or 14 || (Process.Windows.Single(window => window.Id == dialogue.Window).Flags & 1) == 0;
    }

    public void CompleteDialogue(long requestId, int selected)
    {
        if (!CanConfirmDialogue(requestId))
        {
            return;
        }
        Ff7Dialogue dialogue = Process.Dialogues.Single(item => item.RequestId == requestId);
        if (!dialogue.AwaitingInput)
        {
            return;
        }
        if (dialogue.FirstChoice is int first && (selected < first || selected > dialogue.LastChoice))
        {
            throw new ArgumentOutOfRangeException(nameof(selected));
        }
        UpdateDialogue(Ff7DialogueCursor.Confirm(dialogue with { Selected = selected }, field.Scripts.ReadText(dialogue.Text)));
    }

    public Ff7FieldProcess Capture()
    {
        return Process with { Receipts = receipts.Values.OrderBy(receipt => receipt.Request.Id).ToArray(), BackgroundStates = (ushort[])Process.BackgroundStates.Clone(), PaletteBuffer = (ushort[])Process.PaletteBuffer.Clone(), PaletteRows = Process.PaletteRows.Select(row => (ushort[])row.Clone()).ToArray() };
    }

    public void RetireCompletedRequests(IReadOnlySet<long> pending)
    {
        foreach (var (id, receipt) in receipts)
        {
            if (receipt.Reply.Completed && !pending.Contains(id) && id != Process.GlobalRequestId)
            {
                receipts.Remove(id);
            }
        }
        foreach (Ff7AnimationRequest request in Process.AnimationRequests)
        {
            if (!pending.Contains(request.RequestId))
            {
                Process = Process with { AnimationRequests = Array.FindAll(Process.AnimationRequests, item => pending.Contains(item.RequestId)) };
                break;
            }
        }
        foreach (Ff7Dialogue dialogue in Process.Dialogues)
        {
            if (dialogue.Completed && !pending.Contains(dialogue.RequestId))
            {
                Process = Process with { Dialogues = Array.FindAll(Process.Dialogues, item => !item.Completed || pending.Contains(item.RequestId)) };
                break;
            }
        }
    }

    public Ff7Actor GetActor(int entity)
    {
        return Process.Actors.SingleOrDefault(actor => actor.Entity == entity && actor.EntityBound) ?? throw new InvalidDataException($"FFVII entity {entity} has no allocated model slot.");
    }

    public void ApplyPlayerMovement(Ff7NativeMoveResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        Ff7Actor? original = Process.Actors.SingleOrDefault(actor => actor.Slot == result.Actor.Slot);
        if (original is null || original.Model != result.Actor.Model || original.Entity != result.Actor.Entity || original.EntityBound != result.Actor.EntityBound)
        {
            throw new InvalidDataException("FFVII movement cannot reassign the actor's model ownership.");
        }
        Ff7Actor selected = result.Actor;
        if (original.Animation != selected.Animation)
        {
            selected = selected with { AnimationFrame16 = 0 };
        }
        SetActorSlot(original.Slot, _ => selected);
    }

    public bool RequestGateway(FieldTransitionCommand transition)
    {
        ArgumentNullException.ThrowIfNull(transition);
        if (Process.GlobalCommand != Ff7GlobalCommand.None || Process.MapJumpDisabled)
        {
            return false;
        }
        Process = Process with { Transition = transition, GlobalCommand = Ff7GlobalCommand.Transition };
        return true;
    }

    private void SetActorSlot(int slot, Func<Ff7Actor, Ff7Actor> update)
    {
        Ff7Actor actor = Process.Actors.Single(actor => actor.Slot == slot);
        Ff7Actor replacement = ApplyAppearanceEpoch(actor, update(actor));
        Process = Process with { Actors = Process.Actors.Select(current => current.Slot == slot ? replacement : current).ToArray() };
    }

    private void SetActor(int entity, Func<Ff7Actor, Ff7Actor> update)
    {
        Ff7Actor actor = GetActor(entity);
        Ff7Actor replacement = ApplyAppearanceEpoch(actor, update(actor));
        Process = Process with { Actors = Process.Actors.Select(current => current.Entity == entity && current.EntityBound ? replacement : current).ToArray() };
    }

    private static Ff7Actor ApplyAppearanceEpoch(Ff7Actor actor, Ff7Actor replacement)
    {
        return actor.Visible != replacement.Visible || actor.PartyCharacter != replacement.PartyCharacter || actor.Model != replacement.Model
            ? replacement with { AppearanceEpoch = actor.AppearanceEpoch + 1 }
            : replacement;
    }

    private Ff7Actor Place(Ff7Actor actor, FieldActorPlacement placement)
    {
        int triangle = placement.Triangle ?? actor.Triangle;
        float z = placement.Z ?? ResolveHeight(placement.X, placement.Y, triangle);
        return actor with { X4096 = placement.X * 4096, Y4096 = placement.Y * 4096, Z4096 = checked((int)(z * 4096)), Triangle = triangle, PlacementEpoch = actor.PlacementEpoch + 1 };
    }

    private float ResolveHeight(float x, float y, int triangle)
    {
        if ((uint)triangle >= field.Walkmesh.Count)
        {
            throw new InvalidDataException("FFVII actor placement requires a valid native walkmesh triangle.");
        }
        PcWalkmeshTriangle face = field.Walkmesh[triangle];
        float denominator = (face.B.Y - face.C.Y) * (face.A.X - face.C.X) + (face.C.X - face.B.X) * (face.A.Y - face.C.Y);
        if (denominator == 0)
        {
            throw new InvalidDataException("FFVII actor placement has a degenerate walkmesh triangle.");
        }
        float a = ((face.B.Y - face.C.Y) * (x - face.C.X) + (face.C.X - face.B.X) * (y - face.C.Y)) / denominator;
        float b = ((face.C.Y - face.A.Y) * (x - face.C.X) + (face.A.X - face.C.X) * (y - face.C.Y)) / denominator;
        return a * face.A.Z + b * face.B.Z + (1 - a - b) * face.C.Z;
    }

    private FieldHostReply SetProperty(int entity, FieldActorProperty property)
    {
        if (property.Property == FieldActorPropertyKind.OffsetWait)
        {
            Ff7Actor offsetActor = GetActor(entity);
            bool completed = offsetActor.Offset?.Completed ?? true;
            if (completed)
            {
                SetActor(entity, current => current with { Offset = null });
            }
            return new(completed);
        }
        if (property.Property == FieldActorPropertyKind.PlayerCharacter)
        {
            SelectPlayerActor(property.Value);
            return new(true);
        }
        if (property.Property == FieldActorPropertyKind.AnimationWait)
        {
            return WaitForAnimation(entity);
        }
        if (property.Property == FieldActorPropertyKind.TurnWait)
        {
            return WaitForTurn(entity);
        }
        if (property.Property == FieldActorPropertyKind.StopAnimation)
        {
            return StopAnimation(entity);
        }
        SetActor(entity, actor => property.Property switch
        {
            FieldActorPropertyKind.Visible => actor with { Visible = property.Value == 1 },
            FieldActorPropertyKind.AutomaticBlinkDisabled => actor with { AutomaticBlinkDisabled = property.Value == 1 },
            FieldActorPropertyKind.MovementFacingDisabled => actor with { MovementFacingDisabled = checked((byte)property.Value) },
            FieldActorPropertyKind.Direction => actor with { Direction = property.Value & 255, TurnMode = 0, TurnStep = 0 },
            FieldActorPropertyKind.MoveSpeed => actor with { MoveSpeed = property.Value },
            FieldActorPropertyKind.AnimationSpeed => actor with { BaseAnimationSpeed = property.Value, AnimationSpeed = property.Value },
            FieldActorPropertyKind.TalkEnabled => actor with { TalkEnabled = property.Value != 0 },
            FieldActorPropertyKind.CollisionEnabled => actor with { CollisionEnabled = property.Value != 0 },
            FieldActorPropertyKind.TalkRadius => actor with { TalkRadius = property.Value },
            FieldActorPropertyKind.CollisionRadius => actor with { CollisionRadius = property.Value },
            FieldActorPropertyKind.PlayerCharacter => actor with { PlayerControlled = true },
            FieldActorPropertyKind.PartyCharacter => actor with { PartyCharacter = property.Value },
            _ => throw new NotSupportedException("Unsupported FFVII actor property.")
        });
        return new(true);
    }

    private FieldHostReply Window(FieldHostRequest request, FieldWindowCommand window)
    {
        if (window.Window is < 0 or > 3)
        {
            throw new InvalidDataException("FFVII window references an absent native window slot.");
        }
        Ff7Window current = Process.Windows.Single(item => item.Id == window.Window);
        Ff7Dialogue? active = Process.Dialogues.SingleOrDefault(dialogue => dialogue.Window == window.Window && !dialogue.Completed && (dialogue.Presentation?.NativeState ?? 2) != 0);
        if (active is not null && window.Operation is (FieldWindowOperation.CloseAndWait or FieldWindowOperation.SizeWhenFree))
        {
            Ff7HostReceipt owner = WindowOwner(active);
            bool ownsWindow = owner.Request.Entity == request.Entity;
            if (ownsWindow || window.Operation == FieldWindowOperation.CloseAndWait)
            {
                _ = RequestWindowClose(active, current, out active);
                // The native MESSAGE timer phase updates its per-window countdown even for a foreign issuer.
                if (ownsWindow || active.Presentation?.NativeState == 3)
                {
                    Ff7Dialogue polled = PollDialogue(active, current);
                    // The window opcode discards MESSAGE's completion. A suspended MESSAGE/ASK may reclaim the released slot later.
                    if (polled.Completed)
                    {
                        ResetDialoguePresentation(active);
                    }
                    else
                    {
                        UpdateDialogue(polled);
                    }
                }
            }
            return new(false);
        }
        switch (window.Operation)
        {
            case FieldWindowOperation.Number:
                Ff7Window numbered = current with { NativeNumber = window.Parameter, NativeNumberDigits = checked((byte)window.Flags) };
                Process = Process with { Windows = [.. Process.Windows.Where(item => item.Id != window.Window), numbered] };
                break;
            case FieldWindowOperation.Parameter:
                if (window.Parameter is < 0 or > 7 || (byte)window.ParameterBank > 15)
                {
                    throw new InvalidDataException("FFVII numeric window binding references an invalid native slot or selector.");
                }
                Ff7Window bound = current with { Parameters = (current.Parameters ?? new()).Set(window.Parameter, new(window.ParameterBank, window.ParameterAddress)) };
                Process = Process with { Windows = [.. Process.Windows.Where(item => item.Id != window.Window), bound] };
                break;
            case FieldWindowOperation.Size:
            case FieldWindowOperation.SizeWhenFree:
                Ff7Window configured = current with { X = window.X, Y = window.Y, Width = window.Width, Height = window.Height };
                Process = Process with { Windows = [.. Process.Windows.Where(item => item.Id != window.Window), configured] };
                break;
            case FieldWindowOperation.Special:
                Ff7Window special = current with { SpecialType = checked((byte)window.Style), SpecialX = checked((byte)window.X), SpecialY = checked((byte)window.Y) };
                Process = Process with { Windows = [.. Process.Windows.Where(item => item.Id != window.Window), special] };
                break;
            case FieldWindowOperation.Close:
                return new(active is null || RequestWindowClose(active, current, out _));
            case FieldWindowOperation.CloseAndWait:
                break;
            case FieldWindowOperation.Reset:
                if (active is not null)
                {
                    _ = WindowOwner(active);
                    ResetDialoguePresentation(active);
                }
                Ff7Window reset = Ff7Window.CreateDefault(window.Window) with { NativeNumber = current.NativeNumber };
                Process = Process with { Windows = [.. Process.Windows.Where(item => item.Id != window.Window), reset] };
                break;
            case FieldWindowOperation.Style:
            case FieldWindowOperation.Move:
            case FieldWindowOperation.Rows:
                Ff7Window changed = window.Operation switch
                {
                    FieldWindowOperation.Style => current with { Style = window.Style, Flags = window.Flags },
                    FieldWindowOperation.Move => current with { X = window.X, Y = window.Y },
                    _ => current with { Rows = window.Height }
                };
                Process = Process with { Windows = [.. Process.Windows.Where(item => item.Id != window.Window), changed] };
                break;
            default:
                throw new NotSupportedException("Unsupported FFVII window operation.");
        }
        return new(true);
    }

    private FieldHostReply Movie(long requestId, FieldMovieCommand command)
    {
        if (command.Operation == FieldMovieOperation.SetBackground)
        {
            Process = Process with { MovieBackgroundEnabled = command.MovieId != 0 };
            return new(true);
        }
        if (command.Operation == FieldMovieOperation.Prepare)
        {
            if (Process.GlobalCommand != Ff7GlobalCommand.None)
            {
                return new(false);
            }
            Process = Process with { Movie = new Ff7Movie(command.MovieId, false, 0, false, null, CameraConsumption: new(-1, 0, 0)) };
            return new(true);
        }
        Ff7Movie movie = Process.Movie ?? throw new InvalidDataException("FFVII movie operation requires its prepared resource.");
        switch (command.Operation)
        {
            case FieldMovieOperation.Play:
                Process = Process with { CursorDisabled = true };
                if (Process.GlobalCommand is not (Ff7GlobalCommand.None or Ff7GlobalCommand.Movie))
                {
                    return new(false);
                }
                if (movie.RequestId is null)
                {
                    Process = Process with { Movie = movie with { Playing = true, RequestId = requestId }, GlobalCommand = Ff7GlobalCommand.Movie, GlobalRequestId = requestId };
                    return new(false);
                }
                return new(movie.Completed);
            case FieldMovieOperation.ReadFrame:
                return new(true, movie.Frame);
            default:
                throw new NotSupportedException("Unsupported FFVII movie operation.");
        }
    }

    private void Background(FieldBackgroundCommand command)
    {
        if (command.Operation == FieldBackgroundOperation.Scroll)
        {
            if (command.Parameter is not (2 or 3) || command.State is < short.MinValue or > short.MaxValue || command.State2 is < short.MinValue or > short.MaxValue)
            {
                throw new InvalidDataException("FFVII background scrolling requires layer2/3 and two signed native words.");
            }
            Process = command.Parameter == 2
                ? Process with { BackgroundLayer2Scroll = Process.BackgroundLayer2Scroll! with { VelocityX16 = (short)command.State, VelocityY16 = (short)command.State2 } }
                : Process with { BackgroundLayer3Scroll = Process.BackgroundLayer3Scroll! with { VelocityX16 = (short)command.State, VelocityY16 = (short)command.State2 } };
            return;
        }
        if (command.Operation == FieldBackgroundOperation.Depth)
        {
            if (command.Parameter is not (2 or 3) || (uint)command.State > ushort.MaxValue)
            {
                throw new InvalidDataException("FFVII background depth requires layer2/3 and its native word.");
            }
            Process = command.Parameter == 2
                ? Process with { BackgroundLayer2Depth = (ushort)command.State }
                : Process with { BackgroundLayer3Depth = (ushort)command.State };
            return;
        }
        if ((uint)command.Parameter >= 256 || (uint)command.State >= 16)
        {
            throw new InvalidDataException("FFVII background parameter or state is invalid.");
        }
        ushort[] states = (ushort[])Process.BackgroundStates.Clone();
        ushort value = states[command.Parameter];
        states[command.Parameter] = command.Operation switch
        {
            FieldBackgroundOperation.On => (ushort)(value | 1 << command.State),
            FieldBackgroundOperation.Off => (ushort)(value & ~(1 << command.State)),
            FieldBackgroundOperation.Clear => 0,
            FieldBackgroundOperation.Roll => (ushort)((value << 1) | (value >> 15)),
            FieldBackgroundOperation.RollBack => (ushort)((value >> 1) | (value << 15)),
            _ => throw new NotSupportedException("Unsupported FFVII background operation.")
        };
        Process = Process with { BackgroundStates = states };
    }

    private FieldHostReply Control(FieldControlCommand command)
    {
        if (command.Property == FieldControlKind.PreviousMap)
        {
            ushort previous = Process.PreviousMap ?? throw new NotSupportedException("FFVII previous-map query requires its recorded native source map; a legacy continuation needs the original transition fact.");
            return new(true, previous);
        }
        Process = command.Property switch
        {
            FieldControlKind.PlayerLocked => SetPlayerControl(command.Value != 0),
            FieldControlKind.BattlesDisabled => Process with { BattlesDisabled = command.Value != 0 },
            FieldControlKind.MapJumpDisabled => Process with { MapJumpDisabled = command.Value != 0 },
            FieldControlKind.MenuDisabled => Process with { MenuDisabled = command.Value != 0 },
            FieldControlKind.BattleMode => Process with { BattleMode = command.Value, BattleRequestFlags = unchecked((ushort)command.Value), BattleRequestMode = unchecked((byte)command.Value2) },
            FieldControlKind.BattleMode2 => Process with { BattleMode2 = command.Value, BattleRequestFlags = unchecked((ushort)command.Value), BattleRequestMode = unchecked((byte)command.Value2) },
            FieldControlKind.BattleMusicSuppressed => Process with { BattleMusicSuppressed = command.Value != 0 },
            FieldControlKind.BattleTable => Process with { BattleTable = command.Value },
            FieldControlKind.BattleResult => Process,
            FieldControlKind.MovieCameraDisabled => Process with { MovieCameraDisabled = command.Value == 1 },
            FieldControlKind.CursorDisabled => Process with { CursorDisabled = command.Value != 0 },
            FieldControlKind.CurrentMapName => Process with { MapName = command.Value, MapNameAssigned = true },
            FieldControlKind.MapDisplay => Process with { MapDisplay = command.Value },
            _ => throw new NotSupportedException($"Unsupported FFVII host control {command.Property}.")
        };
        return new(true, command.Property == FieldControlKind.BattleResult ? Process.BattleResult : 0);
    }
}
