using System.Buffers.Binary;
using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF7.Runtime;

public sealed partial class Ff7BattleSession
{
    private byte WeaponTargetFlags(Ff7BattleCommand command, Ff7BattlePlayerStats stats)
    {
        if (command == Ff7BattleCommand.Attack && stats.Attack.Healing)
        {
            // Default to the party and allow either side, retaining the weapon's reach.
            return (byte)(stats.AttackTargetFlags & ~0x12);
        }
        if (command is not (Ff7BattleCommand.SlashAll or Ff7BattleCommand.DoubleCut or Ff7BattleCommand.Flash or Ff7BattleCommand.FourCut))
        {
            return stats.AttackTargetFlags;
        }
        byte flags = NativeResourceTargetFlags(command);
        return flags == byte.MaxValue ? stats.AttackTargetFlags : flags;
    }

    public static Ff7BattleDamageAction ReadWeaponCommandDamage(Ff7BattleCommand command, Ff7BattleDamageAction weapon)
    {
        return command switch
        {
            Ff7BattleCommand.Morph => weapon with { Power = 2 },
            Ff7BattleCommand.Deathblow => weapon with { Accuracy = (byte)(weapon.Accuracy / 3), ForceCritical = true },
            Ff7BattleCommand.SlashAll or Ff7BattleCommand.FourCut => weapon with { LongRange = true },
            Ff7BattleCommand.Flash => weapon with { LongRange = true, Formula = 0xB0, Accuracy = (byte)(weapon.Accuracy / 2) },
            _ => weapon
        };
    }

    public static int ContactCount(Ff7BattleCommand command, Ff7BattleAttack? record)
    {
        return command switch
        {
            Ff7BattleCommand.DoubleCut => 2,
            Ff7BattleCommand.FourCut => 4,
            _ => record is { AdditionalEffect: 0 } ? record.AdditionalEffectModifier : 1
        };
    }

    private int ResolveEnemyTargetLevelPower(ushort targets)
    {
        int total = 0;
        int count = 0;
        foreach (Ff7BattleActorState actor in state.Actors)
        {
            int slot = actor.Actor.Slot;
            if (slot >= 4 && (targets & (1 << slot)) != 0)
            {
                total += actor.Actor.Level ?? Enemy(slot).Level;
                count++;
            }
        }
        return count == 0 ? 0 : total / count;
    }

    private short MorphItem(int target) => target < 4 ? (short)-1 : BinaryPrimitives.ReadInt16LittleEndian(Enemy(target).Rewards.Raw.Span[0xA0..]);

    private string? MorphUnavailableReason(int target)
    {
        short item = MorphItem(target);
        return item switch
        {
            -1 => null,
            < 0 or >= 320 => "This enemy's Morph item is outside the supported FFVII battle inventory.",
            _ when systemMessages is null => "Morph requires the original FFVII battle system messages.",
            _ => null
        };
    }

    private void ApplyMorphReward(int source, int target)
    {
        if (MorphItem(target) is not (>= 0 and < 320) || Actor(target) is { Morphed: true })
        {
            return;
        }

        ushort item = checked((ushort)MorphItem(target));
        Ff7BattleActorState defeated = Actor(target);
        string text = systemMessages!.FormatItemMessage(Ff7BattleSystemMessages.MorphSucceeded, item);
        Ff7BattleEconomyState economy = Ff7BattleEconomy.Enqueue(state.Economy!, 0, new(3, checked((byte)source), item));
        Replace(defeated with { Morphed = true });
        state = state with { Economy = economy, Messages = Ff7NativeBattleMessage.Enqueue(state.Messages ?? Ff7BattleMessageState.Empty, text) };
    }

    private byte NativeResourceTargetFlags(Ff7BattleCommand command) => kernel[0].Data.Span[(int)command * 8 + 1];

    private ushort MaximumCoinUnits() => (ushort)Math.Min(60000u, BattleGil / 10);

    private IEnumerable<Ff7BattleInventorySlot> ThrowableWeapons()
    {
        return state.Economy!.Inventory.Where(slot => slot is { ItemId: >= 128 and < 256, Quantity: > 0 } && (slot.Flags & 9) == 0);
    }

    private Ff7BattleAttack ReadNativeResourceAttack(Ff7BattleQueuedCommand command)
    {
        bool throwing = command.CommandId == (byte)Ff7BattleCommand.Throw;
        return new(255, 255, 0, 0, ushort.MaxValue, ushort.MaxValue, ushort.MaxValue, NativeResourceTargetFlags((Ff7BattleCommand)command.CommandId), 255, throwing ? (byte)0x09 : (byte)0x0A, 16, 0, byte.MaxValue, byte.MaxValue, 0, 0, 0, ushort.MaxValue);
    }

    private bool TrySpendNativeResource(ref Ff7BattleQueuedCommand command, ref Ff7BattleDamageAction action, Ff7BattleRng commandRandom)
    {
        switch ((Ff7BattleCommand)command.CommandId)
        {
            case Ff7BattleCommand.Coin:
                int targets = BitOperations.PopCount(command.TargetMask);
                uint requested = command.Argument == ushort.MaxValue ? AutomaticCoinPayment() : (uint)command.Argument * 10;
                uint payment = Math.Min(command.MimeSource is null ? BattleGil : 600000u, Math.Min(600000u, requested));
                if (targets == 0 || payment == 0)
                {
                    return false;
                }
                int coins = (int)(payment / 10);
                action = action with { FixedDamage = (coins + targets - 1) / targets };
                command = command with { Argument = (ushort)coins };
                if (command.MimeSource is null)
                {
                    PublishBattleGil(BattleGil - payment);
                }
                break;
            case Ff7BattleCommand.Throw:
                ushort item = command.Argument == ushort.MaxValue ? SelectAutomaticThrownItem(commandRandom) : command.Argument;
                if (command.TargetMask == 0 || item is < 128 or >= 256 || command.MimeSource is null && !ThrowableWeapons().Any(weapon => weapon.ItemId == item))
                {
                    return false;
                }
                command = command with { Argument = item };
                ReadOnlySpan<byte> thrown = kernel[5].Data.Span.Slice((item - 128) * 44, 44);
                action = action with { ThrowAttackStat = (party[command.ActorSlot]!.Value.Strength + thrown[4]) * 2, NativePhysicalCategory = true };
                if (command.MimeSource is null)
                {
                    Ff7BattleInventorySlot[] stock = Ff7NativeBattleInventory.Spend(state.Economy!.Inventory, item);
                    state = state with { Economy = state.Economy with { Inventory = stock }, Inventory = Ff7NativeBattleInventory.Project(stock) };
                }
                break;
        }
        return true;
    }

    private uint AutomaticCoinPayment()
    {
        ushort available = state.AiMasks!.Value.Targetable;
        int count = 0;
        uint maximum = 0;
        foreach (Ff7BattleActorState actor in state.Actors)
        {
            if (actor.Actor.Slot >= 4 && (available & (1 << actor.Actor.Slot)) != 0)
            {
                maximum = Math.Max(maximum, actor.Actor.MaxHitPoints);
                count++;
            }
        }
        return Math.Min(10000u, maximum) * (uint)count * 10;
    }

    private ushort SelectAutomaticThrownItem(Ff7BattleRng commandRandom)
    {
        Ff7BattleInventorySlot[] stock = state.Economy!.Inventory.Where(slot => slot is { ItemId: not ushort.MaxValue, Quantity: > 0 } && (slot.Flags & 9) == 0).ToArray();
        if (stock.Length == 0)
        {
            return ushort.MaxValue;
        }
        ushort item = stock[unchecked((byte)((commandRandom.NextByte() * stock.Length) >> 8))].ItemId;
        return item is >= 128 and < 256 ? item : ushort.MaxValue;
    }
}
