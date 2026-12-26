using Memoria.FF7.Formats;

namespace Memoria.FF7.Runtime;

public sealed partial class Ff7BattleSession
{
    private Ff7BattleActionState StartCaitSlots(Ff7BattleActionState action)
    {
        Ff7BattleQueuedCommand command = action.Command;
        return command.AttackId switch
        {
            0x69 => StartSharedEffect(action, Ff7BattleCommand.Magic, 0x18),
            0x6A => StartSharedEffect(action, Ff7BattleCommand.EnemySkill, 0x13),
            0x6B or 0x6D => StartTargetEffect(action, Ff7BattlePrimaryEffects.ScheduleSlotActor(EnsurePrimaryEffects(), command.ActorSlot, command.TargetMask, command.AttackId == 0x6D)),
            0x6C => StartTargetEffect(action, Ff7BattlePrimaryEffects.ScheduleLuckyGirl(EnsurePrimaryEffects(), command.ActorSlot, command.TargetMask)),
            0x6E => StartCaitTransform(action),
            0x6F when command.ToyEffect is byte effect => StartToyBox(action, effect),
            _ => action
        };
    }

    private Ff7BattleActionState StartCaitTransform(Ff7BattleActionState action)
    {
        Ff7BattleSizePresentation size = state.ActorSizePresentation ?? Ff7NativeBattleActorSize.Create();
        state = state with { ActorSizePresentation = size with { PresentedSmallMask = size.PresentedSmallMask.GetValueOrDefault(), SmallScales = size.SmallScales.Add(new(action.Command.ActorSlot, 256, 16)) } };
        return StartTargetEffect(action, Ff7BattlePrimaryEffects.ScheduleCountdown(EnsurePrimaryEffects(), 30), 41, fixedPan: 64);
    }

    private Ff7BattleActionState StartToyBox(Ff7BattleActionState action, byte effect)
    {
        return effect switch
        {
            0x46 => StartSharedEffect(action, Ff7BattleCommand.ControlledEnemy, 0x24),
            0x47 => StartSharedEffect(action, Ff7BattleCommand.ControlledEnemy, 0x4E),
            >= 0x48 and <= 0x4B => StartTargetEffect(action, Ff7BattlePrimaryEffects.ScheduleToyBox(EnsurePrimaryEffects(), action.Command.ActorSlot, action.Command.TargetMask, effect)),
            0x4C => StartSharedEffect(action, Ff7BattleCommand.Magic, 0x2E),
            _ => throw new InvalidDataException("Unknown FFVII Toy Box effect.")
        };
    }
}
