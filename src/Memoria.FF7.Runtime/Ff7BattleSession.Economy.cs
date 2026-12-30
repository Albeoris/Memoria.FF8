using System.Buffers.Binary;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF7.Runtime;

public sealed record Ff7BattleStolenAssets(ushort Gil = 0, ushort Item = ushort.MaxValue);

public sealed partial class Ff7BattleSession
{
    public byte ExitFadeAlpha
    {
        get
        {
            int passes = state.Economy?.TerminalPasses ?? 0;
            return passes == 16 ? byte.MaxValue : (byte)(Math.Max(0, passes - 1) * 16);
        }
    }

    private bool EconomyTerminalReady => state.Economy is { TerminalPasses: 16 } economy && economy.Queues.Take(2).All(queue => queue.Read == queue.Write) && economy.RegisteredReturns.All(item => item is null) && economy.AcquisitionRead == economy.AcquisitionWrite;

    private void AdvanceTerminalEconomyPresentation()
    {
        Ff7BattleEscapeInput refresh = Ff7NativeBattleEscape.UpdatePresentation(state.Escape, false, false, false, false, true, random);
        state = state with { Escape = refresh.State };
        PublishEconomyHeldItems();
        if (state.Messages is { } messages)
        {
            state = state with { Messages = Ff7NativeBattleMessage.AdvancePresentation(messages, liveFrame: true, paused: false) };
        }
    }

    private void AdvanceEconomyTerminalPass()
    {
        Ff7BattleEconomyState economy = state.Economy!;
        if (economy.TerminalPasses < 16)
        {
            state = state with { Economy = Ff7BattleEconomy.FlushReturns(economy) with { TerminalPasses = (byte)(economy.TerminalPasses + 1) } };
        }
    }

    private uint BattleGil => BinaryPrimitives.ReadUInt32LittleEndian(state.AiGlobalMemory!.AsSpan(0x38));

    private void PublishBattleGil(uint gil)
    {
        byte[] globals = state.AiGlobalMemory!.ToArray();
        BinaryPrimitives.WriteUInt32LittleEndian(globals.AsSpan(0x38), gil);
        state = state with { AiGlobalMemory = globals };
    }

    private void RestoreEconomyState()
    {
        Ff7BattleEconomyState economy = state.Economy ?? Ff7BattleEconomy.Create(Ff7NativeBattleInventory.Create(state.Inventory, kernel));
        state = state with { Economy = economy, Inventory = Ff7NativeBattleInventory.Project(economy.Inventory) };
    }

    private static void ValidateEconomySnapshot(Ff7BattleSnapshot snapshot)
    {
        if (snapshot.Actors.Any(actor => actor.Actor.Slot < 4 && (actor.PlayerTheftConsumed || actor.Morphed) || actor.Morphed && actor.Actor.HitPoints != 0))
        {
            throw new InvalidDataException("A saved theft or Morph result requires its physical enemy actor.");
        }
        if (snapshot.Economy is not { } economy)
        {
            if (snapshot.Actors.Any(actor => actor.StolenAssets is not null || actor.PlayerTheftConsumed || actor.Morphed))
            {
                throw new InvalidDataException("Saved stolen assets require their battle economy owner.");
            }
            return;
        }
        Ff7BattleEconomy.Validate(economy);
        if (snapshot.Actors.Any(actor => actor.StolenAssets is { Item: not ushort.MaxValue and > 511 }))
        {
            throw new InvalidDataException("Saved stolen item identity exceeds its native inventory namespace.");
        }
        Ff7InventorySlot[] working = Ff7NativeBattleInventory.Project(economy.Inventory);
        Ff7InventorySlot[] declared = Ff7NativeInventory.Normalize(snapshot.Inventory);
        if (!working.SequenceEqual(declared))
        {
            throw new InvalidDataException("Saved battle economy conflicts with its inventory or physical actors.");
        }
        foreach (Ff7BattleEconomyQueue queue in economy.Queues)
        {
            int cursor = queue.Read;
            while (cursor != queue.Write)
            {
                Ff7BattleEconomyCommand command = queue.Slots[cursor]!;
                if (!snapshot.Actors.Any(actor => actor.Actor.Slot == command.Source))
                {
                    throw new InvalidDataException("Saved battle economy references an unallocated physical actor.");
                }
                cursor = (cursor + 1) & 127;
            }
        }
    }

    public bool GuestMugHasItem(int actorSlot, int targetSlot)
    {
        return targetSlot >= 4 && GetGuestAttack(actorSlot) is { PlayerAttackTheftLevel: not null } guest && !Actor(targetSlot).PlayerTheftConsumed &&
            GuestPlayerTheftUnavailableReason(guest, targetSlot) is null && Ff7NativePlayerTheft.HasInventoryItem(Enemy(targetSlot).Rewards.Items);
    }

    private string? GuestPlayerTheftUnavailableReason(IFf7BattleGuestAttack guest, int targetSlot)
    {
        if (!guest.PlayerAttackTheftLevel.HasValue || targetSlot < 4)
        {
            return null;
        }
        if (systemMessages is null)
        {
            return "Mug requires the original FFVII battle system messages.";
        }
        return !Actor(targetSlot).PlayerTheftConsumed && Enemy(targetSlot).Rewards.Items.Any(slot => (slot.Rate & 0xC0) == 0x80 && slot.ItemId is < -1 or >= 320)
            ? "This enemy's steal table includes an item outside the supported FFVII battle inventory."
            : null;
    }

    public int VisitorSuccessfulThefts => state.VisitorSuccessfulThefts;

    internal void ApplyPlayerTheftResult(int sourceSlot, int targetSlot, Ff7PlayerTheftResult result)
    {
        if (sourceSlot is < 0 or >= 3 || targetSlot < 4 && result.Outcome != Ff7PlayerTheftOutcome.NothingToSteal)
        {
            throw new InvalidOperationException("FFVII player theft requires an acting party slot and an enemy target.");
        }
        _ = Actor(sourceSlot);
        Ff7BattleActorState target = Actor(targetSlot);
        Ff7BattleSystemMessages messages = systemMessages ?? throw new NotSupportedException("FFVII player theft requires its native battle system messages.");
        string text = result.Outcome switch
        {
            Ff7PlayerTheftOutcome.NothingToSteal => messages.ReadPlainMessage(Ff7BattleSystemMessages.PlayerNothingToSteal),
            Ff7PlayerTheftOutcome.Failed => messages.ReadPlainMessage(Ff7BattleSystemMessages.PlayerStealFailed),
            Ff7PlayerTheftOutcome.Stolen when result.Item is < 320 => messages.FormatItemMessage(Ff7BattleSystemMessages.PlayerStealSucceeded, result.Item.Value),
            _ => throw new NotSupportedException("The selected FFVII theft reward has no supported inventory owner.")
        };
        if (result.Outcome == Ff7PlayerTheftOutcome.Stolen)
        {
            if (target.PlayerTheftConsumed)
            {
                throw new InvalidDataException("The enemy's previously stolen item cannot be published twice.");
            }
            Ff7BattleEconomyState economy = Ff7BattleEconomy.Enqueue(state.Economy!, 0, new(3, checked((byte)sourceSlot), result.Item!.Value));
            int successfulThefts = IsVisitor(sourceSlot) ? checked(state.VisitorSuccessfulThefts + 1) : state.VisitorSuccessfulThefts;
            Replace(target with { PlayerTheftConsumed = true });
            state = state with { Economy = economy, VisitorSuccessfulThefts = successfulThefts };
        }
        state = state with { Messages = Ff7NativeBattleMessage.Enqueue(state.Messages ?? Ff7BattleMessageState.Empty, text) };
    }

    private void ValidateTheftContact(Ff7BattleAttack? record, int targetSlot)
    {
        if (targetSlot < 3 && record is { AdditionalEffect: 0x06 or 0x07 } && systemMessages is null)
        {
            throw new NotSupportedException("FFVII theft requires its original battle system message resources.");
        }
    }

    private void ApplyTheftContact(int sourceSlot, int targetSlot, byte? effect)
    {
        if (effect is null || targetSlot >= 3)
        {
            return;
        }
        Ff7BattleActorState source = Actor(sourceSlot);
        Ff7BattleStolenAssets assets = source.StolenAssets ?? new();
        if (effect == 0x06)
        {
            ushort amount = unchecked((ushort)((source.Actor.Level ?? Stats(source).Level) * 20));
            amount = (ushort)Math.Min(amount, BattleGil);
            if (amount != 0 && assets.Gil + amount < ushort.MaxValue)
            {
                Replace(source with { StolenAssets = assets with { Gil = (ushort)(assets.Gil + amount) } });
                PublishBattleGil(BattleGil - amount);
                PublishEconomyNumberMessage(Ff7BattleSystemMessages.GilStolen, amount);
            }
        }
        else if (effect == 0x07 && assets.Item == ushort.MaxValue)
        {
            state = state with { Economy = Ff7BattleEconomy.Enqueue(state.Economy!, 0, new(0x0B, checked((byte)sourceSlot), 0)) };
        }
        else if (effect != 0x07)
        {
            throw new NotSupportedException($"FFVII theft effect {effect:X2} has no economy handler.");
        }
    }

    private void AdvanceEconomyLogic()
    {
        Ff7BattleEconomyState economy = state.Economy!;
        if (!HasQueuedCommand(economy, 0) && economy.AcquisitionRead == economy.AcquisitionWrite)
        {
            return;
        }
        while (HasQueuedCommand(economy, 0))
        {
            economy = Ff7BattleEconomy.Dequeue(economy, 0, out Ff7BattleEconomyCommand? command);
            if (command is null)
            {
                break;
            }
            if (command.Command == 0x0B)
            {
                Ff7BattleInventorySlot[] inventory = Ff7NativeBattleInventory.SelectStealable(economy.Inventory, state.Escape.CachedRoll, out ushort item);
                economy = economy with { Inventory = inventory };
                if (item != ushort.MaxValue)
                {
                    economy = Ff7BattleEconomy.Enqueue(economy, 1, new(2, command.Source, item));
                }
            }
            else if (command.Command == 3)
            {
                economy = Ff7BattleEconomy.RegisterReturn(economy, command.Argument);
            }
            else
            {
                throw new NotSupportedException($"FFVII economy queue0 command {command.Command:X2} is unsupported.");
            }
        }
        while (economy.AcquisitionRead != economy.AcquisitionWrite)
        {
            economy = Ff7BattleEconomy.TakeAcquisition(economy, out ushort? item);
            if (item is null)
            {
                break;
            }
            economy = economy with { Inventory = Ff7NativeBattleInventory.Acquire(economy.Inventory, item.Value, kernel) };
        }
        state = state with { Economy = economy, Inventory = Ff7NativeBattleInventory.Project(economy.Inventory) };
    }

    private static bool HasQueuedCommand(Ff7BattleEconomyState economy, int index)
    {
        Ff7BattleEconomyQueue queue = economy.Queues[index];
        return queue.Read != queue.Write;
    }

    private void PublishEconomyHeldItems()
    {
        Ff7BattleEconomyState economy = state.Economy!;
        if (!HasQueuedCommand(economy, 1))
        {
            return;
        }
        while (HasQueuedCommand(economy, 1))
        {
            economy = Ff7BattleEconomy.Dequeue(economy, 1, out Ff7BattleEconomyCommand? command);
            if (command is null)
            {
                break;
            }
            if (command.Command != 2)
            {
                throw new NotSupportedException($"FFVII economy queue1 command {command.Command:X2} is unsupported.");
            }
            Ff7BattleActorState actor = Actor(command.Source);
            Replace(actor with { StolenAssets = (actor.StolenAssets ?? new()) with { Item = command.Argument } });
            economy = Ff7BattleEconomy.Enqueue(economy, 2, new(0x14, command.Source, command.Argument));
        }
        state = state with { Economy = economy };
    }

    private void CompleteEconomyStatusPhase()
    {
        Ff7BattleEconomyState economy = state.Economy!;
        while (HasQueuedCommand(economy, 2))
        {
            economy = Ff7BattleEconomy.Dequeue(economy, 2, out Ff7BattleEconomyCommand? command);
            if (command is null)
            {
                break;
            }
            if (command.Command != 0x14)
            {
                throw new NotSupportedException($"FFVII economy queue2 command {command.Command:X2} is unsupported.");
            }
            PublishEconomyItemMessage(Ff7BattleSystemMessages.ItemStolen, command.Argument);
        }
        foreach (Ff7BattleActorState actor in state.Actors)
        {
            int bit = 1 << actor.Actor.Slot;
            uint added = actor.Actor.Statuses & ~actor.Actor.PreviousStatuses.GetValueOrDefault(actor.Actor.Statuses);
            if ((added & Ff7NativeBattleActionResolver.Death) == 0 || actor.StolenAssets is not { } assets || (state.WithdrawnMask.GetValueOrDefault() & bit) != 0)
            {
                continue;
            }
            Replace(actor with { StolenAssets = null });
            if (assets.Gil != 0)
            {
                PublishBattleGil(unchecked(BattleGil + assets.Gil));
                PublishEconomyNumberMessage(Ff7BattleSystemMessages.GilReceived, assets.Gil);
            }
            if (assets.Item != ushort.MaxValue)
            {
                economy = Ff7BattleEconomy.Enqueue(economy, 0, new(3, checked((byte)actor.Actor.Slot), assets.Item));
                PublishEconomyItemMessage(Ff7BattleSystemMessages.ItemReceived, assets.Item);
            }
        }
        foreach (Ff7BattleActorState actor in state.Actors)
        {
            if (actor.Actor.PreviousStatuses != actor.Actor.Statuses)
            {
                Replace(actor with { Actor = Ff7BattleAiCallbacks.CompleteStatusChanges(actor.Actor) });
            }
        }
        state = state with { Economy = Ff7BattleEconomy.FlushReturns(economy) };
    }

    private void PublishEconomyItemMessage(int index, ushort item)
    {
        string text = (systemMessages ?? throw new NotSupportedException("FFVII economy notification requires its original message resources.")).FormatItemMessage(index, item);
        state = state with { Messages = Ff7NativeBattleMessage.Enqueue(state.Messages ?? Ff7BattleMessageState.Empty, text) };
    }

    private void PublishEconomyNumberMessage(int index, ushort number)
    {
        string text = (systemMessages ?? throw new NotSupportedException("FFVII economy notification requires its original message resources.")).FormatNumberMessage(index, number);
        state = state with { Messages = Ff7NativeBattleMessage.Enqueue(state.Messages ?? Ff7BattleMessageState.Empty, text) };
    }
}
