using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF7.Runtime;

public sealed record Ff7BattleSummonPresentation(int Age = 0, bool FatChocobo = false, bool FirstCameraVariant = false, int TargetZ = 0, int Yaw = 0, ushort PartyVisible = 0, Ff7BattleSummonCameraState? Camera = null, Ff7BattleCameraView? CameraView = null, Ff7BattleSummonModelDraw? Model = null, bool Completed = false)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public Ff7BattleModelSummonPresentation? NativeModel { get; init; }
}

public sealed partial class Ff7BattleSession
{
    private bool HasChocoMogResources => animations is { ActorResources.SummonCameras: not null };

    private IReadOnlyList<Ff7BattleSummon> NativeBattleSummons(int slot)
    {
        if (IsVisitor(slot))
        {
            return [];
        }
        NativeCommandLoadout loadout = ReadNativeCommandLoadout(slot);
        return loadout.Summons ??= Ff7NativeBattleSummons.Read(characters[slot]!, kernel);
    }

    private static int SummonUses(Ff7BattleActorState actor, Ff7BattleSummon summon) => actor.SummonUses?.GetValueOrDefault(summon.AttackId, summon.InitialUses) ?? summon.InitialUses;

    internal bool HasSummonResources(byte argument) => argument is >= 0x38 and < 0x48 && (argument == 0x38 ? HasChocoMogResources : animations?.ActorResources?.SummonModels?.Banks(argument).Count is > 0);

    private byte? ResolveSummon(ref Ff7BattleQueuedCommand activeCommand, bool fromSlots = false, PreparedCast cast = default)
    {
        Ff7BattleQueuedCommand command = activeCommand;
        int slot = command.ActorSlot;
        Ff7BattleActorState source = Actor(slot);
        Ff7BattleSummon? summon = cast.Summon;
        if (summon is null && (fromSlots || command.MimeSource is not null) && command.Argument is >= 0x38 and < 0x48)
        {
            summon = new((byte)command.Argument, ReadKernelAttack(command.Argument), 0, 0);
        }
        if (summon is null || command.TargetMask == 0 || !HasSummonResources(summon.AttackId))
        {
            return null;
        }
        bool spendResources = !fromSlots && command.MimeSource is null;
        if (spendResources)
        {
            command = PrepareQuadraMagic(command, source);
        }
        int uses = SummonUses(source, summon);
        Ff7BattleActionVitals vitals = BattleContactVitals(source);
        if (spendResources && uses <= 0 && command.QuadraMagic is null)
        {
            return null;
        }
        if (!fromSlots)
        {
            vitals = vitals with { Mp = cast.RemainingMp };
        }

        Ff7BattleRng transaction = new(kernel[2].Data.Span, random.Capture());
        byte selected = command.QuadraMagic is { Followup: true } && command.AttackId is ushort retained
            ? checked((byte)retained)
            : summon.Attack.AdditionalEffect == 2 ? Ff7NativeBattleSummons.SelectChocoMogAttack(summon, transaction) : summon.AttackId;
        Ff7BattleAttack record = ReadKernelAttack(selected);
        int hits = record.AdditionalEffect == 0 ? record.AdditionalEffectModifier : 1;
        bool odin = record.AdditionalEffect == 1;
        bool phoenix = record.AdditionalEffect == 14;
        record = record with { AdditionalEffect = byte.MaxValue };
        Ff7MateriaCommandEffect linked = fromSlots ? default : MimeCommandEffects(command);
        if (RequestsPlayerTheft(command, linked))
        {
            ValidatePlayerTheftTargets(odin ? Mask(state.Actors.Where(IsAlive)) : command.TargetMask);
        }
        foreach (Ff7BattleGuestSlotState guest in state.GetGuestSlotStates())
        {
            if ((command.TargetMask & (1 << guest.Binding.HostSlot)) != 0)
            {
                ValidateGuestIncoming(command, guest.Binding.HostSlot, record);
            }
        }

        Dictionary<byte, int>? remaining = source.SummonUses;
        if (spendResources && command.QuadraMagic is null)
        {
            remaining = remaining is null ? [] : new(remaining);
            remaining[summon.AttackId] = uses == byte.MaxValue ? uses : uses - 1;
        }
        Replace(source with { Defending = command.IsMateriaAction && source.Defending, SummonUses = remaining, QuadraMagicUses = SpendQuadraMagicUse(command, source), Actor = source.Actor with { MagicPoints = vitals.Mp } });
        activeCommand = command;
        random.Adopt(transaction);
        bool applied = false;
        for (int repeat = 0; repeat < hits; repeat++)
        {
            applied |= ApplySummonHits(selected, record, command.TargetMask);
        }
        if (odin && !applied)
        {
            // The alternate replaces all presentation contacts from the unsuccessful pass.
            presentationRows?.Clear();
            capturedDamageContacts?.Clear();
            BeginSoundAction();
            selected = 0x61;
            Ff7BattleAttack lance = ReadKernelAttack(selected);
            ushort targets = ResolveQueuedTargets(command with { Argument = selected });
            ApplySummonHits(selected, lance, targets);
        }
        if (phoenix)
        {
            foreach (Ff7BattleActorState member in state.Actors.Where(actor => actor.Actor.Slot < 3 && (actor.Actor.Statuses & Ff7NativeBattleActionResolver.Death) != 0).ToArray())
            {
                Ff7BattleActionVitals before = BattleContactVitals(member);
                Ff7BattleActionVitals after = before with { Hp = before.MaxHp, Statuses = before.Statuses & ~Ff7NativeBattleActionResolver.Death };
                Ff7BattleActionReceipt revival = new(vitals, after, new(false, false, 0), 0, Ff7NativeBattleActionResolver.Death);
                ApplyTargetVitals(command with { AttackId = selected }, member, member.Actor, default, revival, preview: false);
            }
        }
        QueueAddedCut(command, linked);
        return selected;

        bool ApplySummonHits(byte attackId, Ff7BattleAttack attack, ushort targetMask)
        {
            bool affected = false;
            Ff7BattleDamageAction damage = Ff7BattleDamageAction.FromAttack(attack) with { MpTurboLevel = summon.MpTurboLevel, LinkedMateriaEffects = linked, QuadraMagic = command.QuadraMagic is not null, ShowStatusMiss = odin && attackId == summon.AttackId };
            Ff7BattleQueuedCommand resolved = command with { AttackId = attackId };
            foreach (Ff7BattleActorState target in state.Actors.Where(actor => (targetMask & (1 << actor.Actor.Slot)) != 0 && IsAlive(actor)).ToArray())
            {
                ApplyHit(resolved, target.Actor.Slot, damage, attack, attack.Elements);
                affected |= odin ? (Actor(target.Actor.Slot).Actor.Statuses & Ff7NativeBattleActionResolver.Death) != 0 : state.LastHit?.Damage.Missed == false;
            }
            return affected;
        }
    }

    private Ff7BattleActionState StartSummonPresentation(Ff7BattleActionState action)
    {
        if (action.Summon is not null || action.ResolvedSummonAttack is not byte attack)
        {
            return action;
        }
        bool chocoMog = attack is 0x38 or 0x60;
        if (!chocoMog && animations?.ActorResources?.SummonModels?.Banks(attack).Count is not > 0)
        {
            return action;
        }
        ushort visible = Mask(state.Actors.Where(actor => actor.Actor.Slot < 3 && LiveActorModelOutput(actor.Actor.Slot).Visible));
        foreach (Ff7BattleActorState member in state.Actors.Where(actor => (visible & (1 << actor.Actor.Slot)) != 0))
        {
            BeginActorFade(member.Actor.Slot, false, 14);
        }
        AppendSounds(Ff7NativeBattleSound.Emit(state.Sounds ?? Ff7BattleSoundState.Empty, 41, 64));
        return action with { Summon = new(FatChocobo: attack == 0x60, PartyVisible: visible) { NativeModel = chocoMog ? null : new() } };
    }

    private void PrepareChocoMog(Ff7BattleActionState action, Ff7BattleSummonPresentation summon)
    {
        int center = TargetRootCenter(action.Command.TargetMask).Z;
        bool entering = summon.Age == 15;
        summon = summon with
        {
            FirstCameraVariant = entering && (random.NextCrt() & 0x100) != 0,
            TargetZ = center,
            Yaw = center < VisualPlacement(action.Command.ActorSlot).Position.Z ? 0x800 : 0,
            Camera = new()
        };
        var effects = entering ? Ff7BattlePrimaryEffects.ScheduleChocobo(EnsurePrimaryEffects(), center, summon.Yaw, summon.FatChocobo) : state.PrimaryEffects;
        state = state with { Action = action with { Summon = summon }, PrimaryEffects = effects };
    }

    private Ff7BattleActionState AdvanceSummonPresentation(Ff7BattleActionState action)
    {
        Ff7BattleSummonPresentation summon = action.Summon!;
        if (summon.NativeModel is not null)
        {
            return AdvanceModelSummon(action);
        }
        int age = summon.Age;
        if (age < 15)
        {
            return action with { Summon = summon with { Age = age + 1 } };
        }

        int cinematicAge = age - 15;
        int impactAge = summon.FatChocobo ? 91 : 135;
        if (cinematicAge == impactAge)
        {
            action = PublishTargetReactions(action, SummonTargets(action.Command.TargetMask));
        }
        bool soundsFinished = EmitSummonFrame(action.ResolvedSummonAttack!.Value, cinematicAge, 0);

        Ff7BattleSummonModelDraw? model = SummonModel(summon, cinematicAge);
        Ff7BattleSummonCameraState camera = AdvanceSummonCamera(summon, action.ResolvedSummonAttack!.Value, model, out Ff7BattleCameraView? cameraView);
        if (camera.Retired && !summon.Camera!.Retired)
        {
            RestoreSummonParty(summon.PartyVisible);
        }

        bool completed = camera.Retired && soundsFinished && NativeActorModelsReady;
        return action with { Summon = summon with { Age = age + 1, Camera = camera, CameraView = camera.Retired ? null : cameraView, Model = model, Completed = completed } };
    }

    private bool EmitSummonFrame(byte attack, int age, int delay)
    {
        if (attack == 0x3D && age >= 259)
        {
            age -= delay;
            if (age < 259)
            {
                return false;
            }
        }
        Ff7BattleSummonSounds sounds = animations!.ActorResources!.SummonSounds ?? throw new InvalidDataException("FFVII summon has no sound bank.");
        ReadOnlySpan<Ff7BattleSummonSound> frame = sounds.At(attack, age);
        if (!frame.IsEmpty)
        {
            AppendSounds(Ff7NativeBattleSound.Emit(state.Sounds ?? Ff7BattleSoundState.Empty, frame));
        }
        return age >= sounds.LastFrame(attack);
    }

    private Ff7BattleSummonModelDraw? SummonModel(Ff7BattleSummonPresentation summon, int age)
    {
        int local = age - (summon.FatChocobo ? 30 : 4);
        if (local < 0 || age >= (summon.FatChocobo ? 91 : 133))
        {
            return null;
        }
        var animation = animations!.GetSummonAnimation(Ff7BattleSummonModel.ChocoMogBank(summon.FatChocobo));
        var (clip, clipFrame) = ChocoboClip(animation, local);
        if (summon.FatChocobo)
        {
            int y = -10000 + Math.Min(local, 15) * 666;
            return new(true, clip, clipFrame, new(0, y, summon.TargetZ), summon.Yaw) { Transparency = Math.Max(0, age - 76) * 4096 / 15 };
        }
        int frame = Math.Max(0, age - 5);
        int x = frame < 79 ? 0 : -750;
        int z = frame < 60 ? frame * 250 - 15000 : frame < 79 ? -250 : -5000;
        int yaw = summon.Yaw + 0x800 + (frame >= 79 ? 1024 : 0);
        if (age >= 5 && summon.Yaw != 0)
        {
            x = -x;
            z = -z;
        }
        bool eyes = age >= 85 && state.PrimaryEffects?.Slots.Any(callback => callback is Ff7BattlePrimaryChocobo) == true;
        return new(false, clip, clipFrame, new(x, 0, summon.TargetZ + z), yaw) { HideEyeGroups = eyes };
    }

    private static (int Clip, int Frame) ChocoboClip(Ff7BattleSummonAnimation animation, int frame)
    {
        // The summon age is retained even in saves predating the effect callbacks.
        var sequence = animation.Sequence;
        int index = 0;
        while (true)
        {
            int clip = sequence.Clips[index];
            int duration = checked((int)animation.Model.BodyClips[clip].FrameCount);
            if (duration <= 0)
            {
                throw new InvalidDataException("A Chocobo clip requires a positive frame count.");
            }
            if (frame < duration)
            {
                return (clip, frame);
            }
            frame -= duration;
            if (++index == sequence.Clips.Count)
            {
                if (sequence.LoopFrom is not int repeat)
                {
                    return (clip, duration - 1);
                }
                index = repeat;
            }
        }
    }

    private void ValidateSummonSnapshot(Ff7BattleSnapshot snapshot)
    {
        foreach (Ff7BattleActorState actor in snapshot.Actors)
        {
            if (actor.SummonUses is not { } uses)
            {
                continue;
            }
            if (actor.Actor.Slot >= 3 || uses.Any(pair => pair.Key is < 0x38 or >= 0x48 || pair.Value < 0 || !NativeBattleSummons(actor.Actor.Slot).Any(summon => summon.AttackId == pair.Key && pair.Value <= summon.InitialUses)))
            {
                throw new InvalidDataException("FFVII summon stock does not match its original equipped materia.");
            }
        }
        if (snapshot.Action is not { } action)
        {
            return;
        }
        if (action.ResolvedSummonAttack is byte selected && (action.Command.CommandId != (byte)Ff7BattleCommand.Summon || action.Command.Argument is < 0x38 or >= 0x48 || selected != action.Command.Argument && (action.Command.Argument, selected) is not ((0x38, 0x60) or (0x3D, 0x61)) || action.Command.AttackId != selected))
        {
            throw new InvalidDataException("FFVII battle snapshot has an invalid resolved summon owner.");
        }
        if (action.Summon is { } effect && ((effect.PartyVisible & ~7) != 0 || (effect.NativeModel is not null
            ? !IsValidModelSummon(action.ResolvedSummonAttack, effect)
            : action.ResolvedSummonAttack is not (0x38 or 0x60) || effect.FatChocobo != (action.ResolvedSummonAttack == 0x60) || effect.Age is < 0 or > 200 || effect.Yaw is not (0 or 0x800) || !IsValidSummonCamera(action.ResolvedSummonAttack.Value, effect) || effect.Model is { Clip: < 0 or > 1 } || effect.Model is { Frame: < 0 })))
        {
            throw new InvalidDataException("FFVII battle snapshot has an invalid summon presentation cursor.");
        }
    }
}
