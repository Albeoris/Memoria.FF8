namespace Memoria.FF7.Runtime;

public sealed partial class Ff7BattleSession
{
    private static bool IsPlayerTheftCommand(byte command) => command is (byte)Ff7BattleCommand.Steal or (byte)Ff7BattleCommand.Mug;

    private static bool RequestsPlayerTheft(Ff7BattleQueuedCommand command, Ff7MateriaCommandEffect effects)
        => command.ActorSlot is >= 0 and < 3 && !command.GuestAttack && (command.CommandId == (byte)Ff7BattleCommand.Mug || (effects & Ff7MateriaCommandEffect.Steal) != 0);

    private void ValidatePlayerTheftTargets(ushort targets)
    {
        foreach (Ff7BattleActorState target in state.Actors)
        {
            if ((targets & 1 << target.Actor.Slot) != 0 && PlayerTheftUnavailableReason(target.Actor.Slot) is string reason)
            {
                throw new NotSupportedException(reason);
            }
        }
    }

    private static bool UsesWeaponDamage(byte command) => command is (byte)Ff7BattleCommand.Attack or (byte)Ff7BattleCommand.Mug or (byte)Ff7BattleCommand.Morph or (byte)Ff7BattleCommand.Deathblow or (byte)Ff7BattleCommand.SlashAll or (byte)Ff7BattleCommand.DoubleCut or (byte)Ff7BattleCommand.Flash or (byte)Ff7BattleCommand.FourCut;

    private string? PlayerTheftUnavailableReason(int targetSlot)
    {
        if (systemMessages is null)
        {
            return "Steal and Mug require the original FFVII battle system messages.";
        }
        return targetSlot >= 4 && !Actor(targetSlot).PlayerTheftConsumed && Enemy(targetSlot).Rewards.Items.Any(slot => (slot.Rate & 0xC0) == 0x80 && slot.ItemId is < -1 or >= 320)
            ? "This enemy's steal table includes an item outside the supported FFVII battle inventory."
            : null;
    }

    private void ApplyStealCommand(Ff7BattleQueuedCommand command)
    {
        ValidatePlayerTheftTargets(command.TargetMask);
        if (!SpendCommandAllUse(command))
        {
            return;
        }
        if (!command.IsMateriaAction)
        {
            Replace(Actor(command.ActorSlot) with { Defending = false });
        }
        foreach (Ff7BattleActorState target in state.Actors.Where(target => (command.TargetMask & 1 << target.Actor.Slot) != 0).ToArray())
        {
            int slot = target.Actor.Slot;
            ApplyResidentTheft(command.ActorSlot, slot);
            state = state with { LastHit = new(command.ActorSlot, slot, (ushort)Ff7BattleCommand.Steal, new(false, false, 0), Tick) { SuppressNumericPopup = true } };
        }
    }

    private void ApplyResidentTheft(int sourceSlot, int targetSlot)
    {
        if (guestEquipmentSlots.Contains(sourceSlot) || IsGuestVitalsSlot(sourceSlot) || GetGuestAttack(sourceSlot) is not null)
        {
            throw new InvalidOperationException("FFVII theft requires a resident source owner.");
        }
        if (PlayerTheftUnavailableReason(targetSlot) is string reason)
        {
            throw new NotSupportedException(reason);
        }
        if (targetSlot < 4)
        {
            ApplyPlayerTheftResult(sourceSlot, targetSlot, new(Ff7PlayerTheftOutcome.NothingToSteal));
            return;
        }
        Ff7BattleActorState target = Actor(targetSlot);
        bool sneakGlove = ResidentEquipment(sourceSlot).ImprovesSteal;
        Ff7PlayerTheftResult theft = Ff7NativePlayerTheft.Resolve(Enemy(targetSlot).Rewards.Items, target.PlayerTheftConsumed, Stats(Actor(sourceSlot)).Level, Stats(target).Level, sneakGlove, random.NextByte);
        ApplyPlayerTheftResult(sourceSlot, targetSlot, theft);
    }
}
