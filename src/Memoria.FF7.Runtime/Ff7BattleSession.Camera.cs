using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF7.Runtime;

public readonly record struct Ff7BattleCameraView(Ff7BattleCameraPoint Position, Ff7BattleCameraPoint Focus)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public ushort? FocalLength { get; init; }

    public SceneCameraPlacement ToPlacement() => new(Position.ToVector(), Focus.ToVector()) { FocalLength = FocalLength };
}

public sealed record Ff7BattleCameraPresentation(Ff7BattleCameraScriptState Scripts, Ff7BattleCameraView Output, Ff7BattleCameraView RenderOutput, int Attacker = 0, int Target = 0, ushort TargetMask = 0, ushort Options = 0, short MenuPhase = -1, sbyte PrimaryQueueState = 0, Ff7BattleOutcome? TerminalOutcome = null)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public int ScreenFlashes { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public Ff7BattleSummonCameraState? StigmaCamera { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public Ff7BattleSummonCameraState? GreatGospelCamera { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public Ff7BattleSummonCameraState? WhirlsandCamera { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public Ff7BattleSummonCameraState? TentacleCamera { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public Ff7BattleSummonCameraState? CatastropheCamera { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public Ff7BattleFinalDissolveCamera? FinalDissolveCamera { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public Ff7BattleSuperNovaCamera? SuperNovaCamera { get; init; }
}

public sealed partial class Ff7BattleSession
{
    private readonly Ff7BattleCameraScriptResources? cameraScripts;
    private bool cameraAdvanced;
    private readonly record struct PresentationRow(int Target, bool Hit);
    private List<PresentationRow>? presentationRows;

    public SceneCameraPlacement CameraOutput => state.Camera?.Output.ToPlacement() ?? Data.Cameras[0];
    public SceneCameraPlacement RenderCameraOutput => state.Action?.Summon?.CameraView?.ToPlacement() ?? state.Camera?.RenderOutput.ToPlacement() ?? Data.Cameras[0];
    public SceneCameraPlacement GuestRenderCameraOutput
    {
        get
        {
            IFf7BattleGuestCamera? guest = state.Action is { Command.GuestAttack: true } action
                ? GetGuestAttack(action.Command.ActorSlot) as IFf7BattleGuestCamera
                : state.GuestSlots is null ? guestAttacks.FirstOrDefault(guest => guest is not null) as IFf7BattleGuestCamera : null;
            if (guest?.LeasedCamera is { } lease)
            {
                return lease;
            }
            SceneCameraPlacement camera = RenderCameraOutput;
            float translation = guest?.ViewTranslationY ?? 0;
            Vector3 offset = BattleCameraBasis.Create(camera).Up * translation;
            return new(camera.Position - offset, camera.Focus - offset);
        }
    }
    public byte CameraPresentationCounter => state.Camera?.Scripts.PresentationCounter ?? 0;

    public void SetCameraMenuPhase(short phase)
    {
        if (state.Camera is { } camera && camera.MenuPhase != phase)
        {
            state = state with { Camera = camera with { MenuPhase = phase } };
        }
    }

    public void SetCameraJointDeferral(int slot, bool deferred)
    {
        SetActorModelDeferral(slot, deferred);
    }

    private void InitializeCamera(byte counter, bool fresh)
    {
        if (cameraScripts is null || state.Camera is not null)
        {
            return;
        }
        if (animations is null)
        {
            throw new InvalidOperationException("FFVII native camera presentation requires original actor animation resources.");
        }
        SceneCameraPlacement initial = Data.Cameras[0];
        byte entry = state.InitialFormationId is not null ? (byte)0x54 : Formation.InitialCamera;
        Ff7BattleCameraScriptState scripts = Ff7NativeBattleCameraScripts.Create(fresh ? (short)-2 : (short)-1, entry, initial, counter);
        state = state with { Camera = new(scripts, CameraView(initial), CameraView(initial)), Intro = fresh ? new() { FormationSuccessor = state.InitialFormationId is not null } : null };
        if (!fresh)
        {
            PublishActorFrames(false);
        }
    }

    private void BeginCameraPresentation()
    {
        cameraAdvanced = false;
        actorModelCursor = 0;
        deferredActorSubmissions.Clear();
        actorDeferAfterSubmission.Clear();
        fixedActorMotionAdvanced.Clear();
        Ff7BattleStageFadeState fade = state.StageFade ?? new();
        Ff7BattleCameraPresentation? camera = state.Camera;
        if (camera is not null && camera.RenderOutput != camera.Output)
        {
            camera = camera with { RenderOutput = camera.Output };
        }
        if (!ReferenceEquals(camera, state.Camera) || state.RenderStageFade != fade)
        {
            state = state with { Camera = camera, RenderStageFade = fade };
        }
    }

    private void AdvanceCameraPresentation()
    {
        if (cameraAdvanced)
        {
            return;
        }
        AdvanceDetachedActorMotion();
        AdvanceActorReactionModels(actorModelCursor, 10);
        actorModelCursor = 10;
        AdvanceActorMotionPresentation();
        PublishActorFrames(false);
        cameraAdvanced = true;
        if (state.Camera is not { } camera)
        {
            return;
        }
        bool finalVictory = Outcome == Ff7BattleOutcome.Victory && !PartyChangeAccepted && Formation.NextBattleId == -1;
        if ((finalVictory || Outcome is Ff7BattleOutcome.Escaped or Ff7BattleOutcome.Defeat) && camera.TerminalOutcome != Outcome)
        {
            short terminal = Outcome == Ff7BattleOutcome.Victory ? (short)-3 : (short)-1;
            camera = camera with { Scripts = Ff7NativeBattleCameraScripts.Start(camera.Scripts, terminal), TerminalOutcome = Outcome };
            state = state with { Camera = camera };
        }
        camera = state.Camera!;
        Ff7BattleCameraActors actors = new(camera.Attacker, camera.Target,
            (slot, selector) => animations!.JointSelector(ActorModel(slot), selector),
            (slot, bone) => CameraJoint(slot, bone),
            slot => CameraActor(slot),
            CameraGroupCenter, cameraScripts!.Math, CameraTargetOffset);
        Ff7BattleCameraScriptUpdate update = Ff7NativeBattleCameraScripts.Advance(camera.Scripts, true, false, cameraScripts.Script, Data.Cameras, camera.Output.ToPlacement(), cameraScripts.Math.Cosine, actors);
        if (update.ActionClockWrite is byte actionClock)
        {
            state = state with { ActionClockPaused = actionClock != 0 };
        }
        for (int flash = 0; flash < update.ScreenFlashes; flash++)
        {
            AppendSounds(Ff7NativeBattleSound.Emit(state.Sounds ?? Ff7BattleSoundState.Empty, 0x10C, 0x40));
        }
        sbyte phase = finalVictory ? (sbyte)100 : (sbyte)0;
        Ff7BattleCameraOutput selected = Ff7NativeBattleCameraOutput.Select(update.State, new(unchecked((ushort)Formation.LocationId), camera.Options, phase, camera.MenuPhase, camera.PrimaryQueueState), Data.Cameras, camera.Output.ToPlacement());
        state = state with { Camera = camera with { Scripts = selected.State, Output = CameraView(selected.Camera), Options = selected.Options, Target = update.TargetWrite ?? camera.Target, ScreenFlashes = update.ScreenFlashes } };
    }

    private void FinishCameraPresentation()
    {
        PublishActorFrames(true);
        if (state.Camera is not { } camera)
        {
            return;
        }
        state = state with { Camera = camera with { Scripts = Ff7NativeBattleCameraScripts.AdvanceOuterCallback(camera.Scripts), PrimaryQueueState = NativeActorModelsReady && !HasPrimaryPresentationCallbacks ? (sbyte)1 : (sbyte)0 } };
    }

    private void ApplyPrimaryCameraFocusY(short delta)
    {
        if (delta != 0 && state.Camera is { } camera)
        {
            Ff7BattleCameraPoint focus = camera.Output.Focus;
            state = state with { Camera = camera with { Output = camera.Output with { Focus = focus with { Y = unchecked((short)(focus.Y + delta)) } } } };
        }
    }

    private Ff7BattleCameraPoint CameraJoint(int slot, int bone)
    {
        Ff7BattleActorModelState? model = FindActorModelState(slot);
        if (model?.Joints is not { } joints)
        {
            throw new NotSupportedException($"FFVII camera joint {slot}:{bone} has no initialized native actor cache.");
        }
        return CachedJoint(joints, bone).ToCameraPoint();
    }

    private Ff7BattleCameraActorInput CameraActor(int slot)
    {
        Ff7BattleActorState actor = Actor(slot);
        short action = state.ActorModels.Length != 0 ? ActorModelState(slot).Action : checked((short)actor.Actor.IdleAction);
        return new(animations!.CameraModelParameters(ActorModel(slot)), GetActorScale(slot), unchecked((short)VisualPlacement(slot).Yaw), unchecked((short)HomePlacement(slot).Yaw), action);
    }

    private Ff7BattleCameraPoint CameraTargetOffset(int slot, int index, bool focus)
    {
        Ff7BattleCameraOffset offset = animations!.CameraTargetOffset(ActorModel(slot), index, focus);
        Vector3 position = VisualPlacement(slot).Position;
        return new(unchecked((short)((int)position.X + offset.X)), unchecked((short)(offset.Y + (index == 0 ? 0 : (int)position.Y))), unchecked((short)((int)position.Z + offset.Z)));
    }

    private Ff7BattleCameraPoint CameraGroupCenter() => TargetRootCenter(state.Camera!.TargetMask);

    private Ff7BattleCameraPoint TargetRootCenter(ushort targets, bool requireTarget = false)
    {
        int minX = short.MaxValue;
        int maxX = short.MinValue;
        int minZ = short.MaxValue;
        int maxZ = short.MinValue;
        foreach (Ff7BattleActorState actor in state.Actors)
        {
            int slot = actor.Actor.Slot;
            if ((targets & (1 << slot)) == 0)
            {
                continue;
            }
            Ff7BattleCameraPoint root = CameraPoint(VisualPlacement(slot).Position);
            minX = Math.Min(minX, root.X);
            maxX = Math.Max(maxX, root.X);
            minZ = Math.Min(minZ, root.Z);
            maxZ = Math.Max(maxZ, root.Z);
        }
        if (minX > maxX)
        {
            if (requireTarget)
            {
                throw new InvalidDataException("FFVII effect requires a physical target in the selected mask.");
            }
            return default;
        }
        return new((short)((minX + maxX) / 2), 0, (short)((minZ + maxZ) / 2));
    }

    private Vector3 TargetMaskCenter(ushort targets) => TargetRootCenter(targets, requireTarget: true).ToVector();

    private void SetCameraActiveAction()
    {
        if (state.Camera is { } camera)
        {
            state = state with { Camera = camera with { Scripts = camera.Scripts with { ActiveAction = 1 } } };
        }
    }

    private void SetCameraEntry(byte initialCamera)
    {
        if (state.Camera is { } camera)
        {
            state = state with { Camera = camera with { Scripts = Ff7NativeBattleCameraScripts.Start(camera.Scripts with { InitialCamera = initialCamera }, -2) } };
        }
    }

    private Ff7BattleActionState BeginActionPresentation(Ff7BattleActionState action, Ff7BattleQueuedCommand command, ushort livingTargets)
    {
        // The camera addresses ordered rows, including repeated hits and misses.
        // Effects also use the row count and a separate mask of successful hits.
        List<PresentationRow> contacts = presentationRows ?? throw new InvalidOperationException("FFVII action presentation requires the resolved contacts.");
        presentationRows = null;
        int[] rows = contacts.Count == 0 ? [] : new int[contacts.Count];
        ushort mask = 0;
        ushort hits = 0;
        for (int index = 0; index < rows.Length; index++)
        {
            PresentationRow row = contacts[index];
            rows[index] = row.Target;
            ushort bit = (ushort)(1 << row.Target);
            mask |= bit;
            if (row.Hit)
            {
                hits |= bit;
            }
        }
        action = action with { Command = command with { TargetMask = mask }, EffectRowCount = rows.Length, EffectHitMask = hits, LivingTargetsAtStart = livingTargets };
        state = state with { ModelPrimaryTarget = Ff7NativeBattleCamera.InitialTarget(rows) ?? state.ModelPrimaryTarget };
        if (state.Camera is not { } camera)
        {
            return action;
        }
        Ff7BattleActionCameras pair = CameraSelection(command, rows.Length > 1);
        short selected = unchecked((short)(rows.Length > 1 ? pair.MultipleTargets : pair.SingleTarget));
        Ff7BattleCameraScriptState scripts = Ff7NativeBattleCameraScripts.Start(camera.Scripts, selected) with { TargetRows = rows };
        state = state with { Camera = camera with { Scripts = scripts, Attacker = command.ActorSlot, Target = Ff7NativeBattleCamera.InitialTarget(rows) ?? camera.Target, TargetMask = mask } };
        return action;
    }

    private Ff7BattleActionCameras CameraSelection(Ff7BattleQueuedCommand command, bool multiple)
    {
        if (command.GuestAttack)
        {
            return new(ushort.MaxValue, ushort.MaxValue);
        }
        if (command.CommandId == (byte)Ff7BattleCommand.Item)
        {
            return Ff7NativeBattleCamera.SelectItem(kernel[4].Data.Span.Slice(command.Argument * 28, 28));
        }
        if (UsesWeaponDamage(command.CommandId))
        {
            int weapon = characters[command.ActorSlot]!.NativeRecord[28];
            return Ff7NativeBattleCamera.SelectWeapon(kernel[5].Data.Span.Slice(weapon * 44, 44));
        }
        Ff7BattleAttack? attack = ReadCommandAttack(command, AttackRecordSelection.Queued);
        if (attack is null)
        {
            return new(ushort.MaxValue, ushort.MaxValue);
        }
        ushort over = command.ActorSlot >= 4 ? Enemy(command.ActorSlot).Attacks.First(attack => attack.AttackId == (command.AttackId ?? command.Argument)).CameraOverride : ushort.MaxValue;
        return Ff7NativeBattleCamera.SelectAction(attack, over, command.CommandId == (byte)Ff7BattleCommand.Limit, multiple);
    }

    private static Ff7BattleCameraView CameraView(SceneCameraPlacement placement) => new(CameraPoint(placement.Position), CameraPoint(placement.Focus));

    private static Ff7BattleCameraPoint CameraPoint(Vector3 point) => new(unchecked((short)(int)point.X), unchecked((short)(int)point.Y), unchecked((short)(int)point.Z));

    private static Ff7BattleCameraPresentation CopyCamera(Ff7BattleCameraPresentation camera) => camera with { Scripts = Ff7NativeBattleCameraScripts.Copy(camera.Scripts) };

    private void ValidateCamera(Ff7BattleSnapshot snapshot)
    {
        if (snapshot.Intro is { } intro && (intro.FormationSuccessor != snapshot.InitialFormationId.HasValue || intro.Callbacks > (intro.FormationSuccessor ? 30 : 63)))
        {
            throw new InvalidDataException("FFVII battle startup cursor exceeds its resident-resource protocol.");
        }
        if (snapshot.Camera is not { } camera)
        {
            return;
        }
        if (cameraScripts is null || animations is null || camera.Scripts is null || camera.PrimaryQueueState is < 0 or > 1 || camera.Attacker is < 0 or > 9 || camera.Target is < 0 or > 15 || camera.Target is > 9 and < 15 || camera.ScreenFlashes is < 0 or > 12288)
        {
            throw new InvalidDataException("FFVII battle camera snapshot lost its native resource, selector or joint-cache owner.");
        }
        Ff7NativeBattleCameraScripts.Validate(camera.Scripts, cameraScripts.Script);
    }
}
