using System.Buffers.Binary;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF7.Runtime;

public sealed partial class Ff7BattleSession
{
    private const byte ManipulateTargetFlags = 0x1F;
    private readonly record struct ControlledEnemyAttack(ushort Id, SceneBattleAttack? Scene, bool HasAnimation)
    {
        public ushort Argument => Scene is null ? (ushort)(Id | 0x8000) : checked((ushort)Scene.Slot);
    }

    public int? ControlledEnemySlot(int controllerSlot)
    {
        return state.Actors.FirstOrDefault(actor => actor.ManipulationController == controllerSlot && IsAlive(actor) && (actor.Actor.Statuses & Ff7NativeBattleStatuses.Manipulate) != 0)?.Actor.Slot;
    }

    private Ff7BattleCommandOption[] ControlledEnemyCommands(Ff7BattleActorState enemy)
    {
        string category = ManipulatedEnemyName(enemy.Actor.Slot);
        return ReadControlledEnemyAttacks(enemy.Actor.Slot).Select(option =>
        {
            string name = option.Scene is { } known ? SceneAttackName(known.Slot) : $"Enemy command {option.Id:X4}";
            if (option.Scene is not { } attack || !option.HasAnimation)
            {
                return new Ff7BattleCommandOption(Ff7BattleCommand.ControlledEnemy, option.Argument, 0, true, true) { Category = category, DisplayName = name, UnsupportedReason = "This enemy command has no original attack and animation binding." };
            }
            byte flags = attack.Data.TargetFlags;
            bool defaultsToEnemies = (flags & 2) != 0;
            bool everyone = (flags & 0x40) != 0;
            bool all = everyone || (flags & 0x0C) == 4;
            bool locked = (flags & 0x10) != 0;
            bool permitsKnockout = (attack.Data.SpecialFlags & 0x900) != 0x900;
            ushort targets = flags == 0 ? (ushort)(1 << enemy.Actor.Slot) : Mask(state.Actors.Where(target =>
                (everyone || !locked || (target.Actor.Slot >= 4) == defaultsToEnemies) &&
                (target.Actor.Conditions & 8) != 0 &&
                (IsAlive(target) || permitsKnockout && !everyone) &&
                Ff7NativeBattleActionResolver.CanTarget(BattleContactVitals(target), attack.Data) &&
                (!IsGuestVitalsSlot(target.Actor.Slot) || SupportsGuestIncomingRecord(attack.Data))));
            string? reason = !CanUseControlledAttack(option) ? "This enemy command's original effect is unavailable."
                : !CanAct(enemy) ? "The controlled enemy cannot act."
                : !CanSpendCastingCost(enemy, attack.Data) ? "The controlled enemy cannot cast this command."
                : null;
            return new Ff7BattleCommandOption(Ff7BattleCommand.ControlledEnemy, option.Argument, targets, !all, defaultsToEnemies, attack.Data.CastingCost)
            {
                AllTargets = everyone || all && locked,
                Category = category,
                DisplayName = name,
                UnsupportedReason = reason
            };
        }).ToArray();
    }

    private IEnumerable<ControlledEnemyAttack> ReadControlledEnemyAttacks(int slot)
    {
        SceneBattleEnemy enemy = Enemy(slot);
        for (int index = 0; index < 3; index++)
        {
            ushort id = BinaryPrimitives.ReadUInt16LittleEndian(enemy.Rewards.Raw.Span[(0x94 + 2 * index)..]);
            if (id == ushort.MaxValue)
            {
                continue;
            }
            yield return new(id, Data.Attacks.FirstOrDefault(attack => attack.Id == id), enemy.Attacks.Any(attack => attack.AttackId == id));
        }
    }

    private bool SubmitControlledEnemyCommand(int controllerSlot, Ff7BattleCommandOption option, ushort targets)
    {
        if (ControlledEnemySlot(controllerSlot) is not int enemySlot)
        {
            return false;
        }
        bool matches = option.SelectSingle ? (targets & (targets - 1)) == 0
            : option.AllTargets ? targets == option.ValidTargets
            : targets == (option.ValidTargets & ((targets & 15) == 0 ? 0x3F0 : 15));
        if (!matches)
        {
            return false;
        }
        ControlledEnemyAttack attack = ReadControlledEnemyAttacks(enemySlot).Single(candidate => candidate.Argument == option.Argument);
        Ff7BattleQueuedCommand command = new(Ff7BattleCommandQueue.ReadyPriority((byte)Ff7BattleCommand.ControlledEnemy), enemySlot, (byte)Ff7BattleCommand.ControlledEnemy, option.Argument, targets, attack.Id) { ManipulationController = controllerSlot };
        state = state with { Queue = Ff7BattleCommandQueue.Enqueue(state.Queue, command) };
        Ff7BattleActorState controller = Actor(controllerSlot);
        Replace(controller with { AwaitingTurn = false });
        return true;
    }

    private void ApplyManipulate(Ff7BattleQueuedCommand command)
    {
        if (!SpendCommandAllUse(command))
        {
            return;
        }
        Ff7BattleActorState controller = Actor(command.ActorSlot);
        if (!command.IsMateriaAction)
        {
            Replace(controller with { Defending = false });
        }
        foreach (Ff7BattleActorState target in state.Actors.Where(target => (command.TargetMask & 1 << target.Actor.Slot) != 0).ToArray())
        {
            int slot = target.Actor.Slot;
            bool admitted = slot >= 4 && CanAct(target) && (target.Actor.Statuses & Ff7NativeBattleStatuses.Manipulate) == 0 && ControlledEnemySlot(command.ActorSlot) is null && (BattleStatusImmunities(target) & Ff7NativeBattleStatuses.Manipulate) == 0 && ReadControlledEnemyAttacks(slot).Any(CanUseControlledAttack);
            if (admitted)
            {
                int chance = Math.Max(0, Stats(controller).Level + 50 - Stats(target).Level);
                if ((command.TargetMask & (command.TargetMask - 1)) != 0)
                {
                    chance = chance * 4 / 5;
                }
                if (ResidentEquipment(command.ActorSlot).ImprovesManipulate)
                {
                    chance = Math.Max(100, chance);
                }
                admitted = (random.NextByte() * 100 >> 8) < chance;
            }
            if (admitted)
            {
                Replace(target with { Gauge = 0, AwaitingTurn = false, ManipulationController = command.ActorSlot, Actor = target.Actor with { Statuses = target.Actor.Statuses | Ff7NativeBattleStatuses.Manipulate } });
            }
            if (systemMessages is not null)
            {
                string message = admitted ? systemMessages.FormatManipulateMessage(ManipulatedEnemyName(slot)) : systemMessages.ReadPlainMessage(Ff7BattleSystemMessages.ManipulateFailed);
                state = state with { Messages = Ff7NativeBattleMessage.Enqueue(state.Messages ?? Ff7BattleMessageState.Empty, message) };
            }
            state = state with { LastHit = new(command.ActorSlot, slot, (ushort)Ff7BattleCommand.Manipulate, new(!admitted, false, 0), Tick) { SuppressNumericPopup = systemMessages is not null } };
        }
    }

    private string ManipulatedEnemyName(int slot)
    {
        Ff7BattleActorState actor = Actor(slot);
        string name = Name(slot);
        return Data.Enemies.Count(enemy => enemy.Placement.EnemyId == actor.Identity) > 1 ? $"{name} {(char)('A' + actor.Actor.Variant)}" : name;
    }

    private static bool CanUseControlledAttack(ControlledEnemyAttack attack)
    {
        return attack.HasAnimation && attack.Scene is { } scene && (attack.Id >= 0x100 || attack.Id is < 0x38 or >= 0x48 and < 0x60) && Ff7NativeBattleActionResolver.SupportsResidentAttack(scene.Data);
    }

    private static void ValidateManipulationSnapshot(Ff7BattleSnapshot snapshot)
    {
        Ff7BattleActorState[] controlled = snapshot.Actors.Where(actor => actor.ManipulationController is not null).ToArray();
        if (controlled.Select(actor => actor.ManipulationController).Distinct().Count() != controlled.Length ||
            controlled.Any(actor => actor.Actor.Slot < 4 || (actor.Actor.Statuses & Ff7NativeBattleStatuses.Manipulate) == 0 || !snapshot.Actors.Any(controller => controller.Actor.Slot < 3 && controller.Actor.Slot == actor.ManipulationController) || snapshot.GetGuestSlotStates().Any(guest => guest.Binding.HostSlot == actor.ManipulationController)))
        {
            throw new InvalidDataException("A controlled enemy has an invalid resident battle owner.");
        }
    }

    private void ReleaseInvalidManipulations()
    {
        foreach (Ff7BattleActorState target in state.Actors)
        {
            if (target.ManipulationController is not int controller)
            {
                continue;
            }
            if (!IsAlive(target) || !IsAlive(Actor(controller)) || (target.Actor.Statuses & Ff7NativeBattleStatuses.Manipulate) == 0)
            {
                Replace(target with { ManipulationController = null, Actor = target.Actor with { Statuses = target.Actor.Statuses & ~Ff7NativeBattleStatuses.Manipulate } });
            }
        }
    }
}
