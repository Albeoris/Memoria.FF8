using Memoria.FF7.Formats;

namespace Memoria.FF7.Runtime;

public sealed partial class Ff7BattleSession
{
    private BattleRotationWords CurrentLimitWeaponRotation(int slot)
    {
        (int clip, int frame) = VisualPose(slot);
        ushort limit = ReadLiveLimit(slot) ?? throw new InvalidOperationException("FFVII weapon rotation requires the current Limit clip.");
        return animations!.ReadLimitWeaponFrame(ActorModel(slot), clip, frame, limit).Rotations[0];
    }

    private bool IsFinalHeavenPosePaused()
    {
        if (state.Action?.Command is not { CommandId: (byte)Ff7BattleCommand.Limit, Argument: 0x9B } || state.PrimaryEffects is not { } primary)
        {
            return false;
        }
        for (int i = 0; i < primary.Slots.Count; i++)
        {
            if (primary.Slots[i] is Ff7BattlePrimaryTifaController { Technique: 6, Age: >= 69 and <= 82 })
            {
                return true;
            }
        }
        return false;
    }

    private Ff7BattleActionState StartTifaStrike(Ff7BattleActionState action, byte technique)
    {
        Ff7BattleQueuedCommand command = action.Command;
        if (technique != command.Argument - 0x95)
        {
            throw new InvalidDataException("A Tifa strike does not match the selected reel.");
        }
        if (technique == 6)
        {
            SetCameraActiveAction();
        }
        return StartTargetEffect(action, Ff7BattlePrimaryEffects.ScheduleTifa(EnsurePrimaryEffects(), command.ActorSlot, command.TargetMask, technique));
    }
}
