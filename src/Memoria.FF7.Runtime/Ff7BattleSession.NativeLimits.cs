using Memoria.FF7.Formats;

namespace Memoria.FF7.Runtime;

public sealed partial class Ff7BattleSession
{
    private bool CanUseLimit(Ff7BattleActorState actor, ushort attack)
    {
        if (attack == 0xAC)
        {
            return CanUseCaitSlots(actor);
        }
        int index = attack - 0x80;
        if ((uint)index >= limits.Count)
        {
            return false;
        }
        Ff7BattleAttack record = limits[index];
        if (record.AdditionalEffect == 0x03)
        {
            return actor.Identity == 7 && actor.VincentForm is null && attack is >= 0xAD and <= 0xB0 && record.AdditionalEffectModifier < 4;
        }
        if (animations is not null && !animations.HasLimitAnimation(attack, actor.Identity))
        {
            return false;
        }
        return record.AdditionalEffect switch
        {
            0x13 => CanUseTifaReels(actor, attack),
            0x14 => true,
            0x18 or 0x1A => Ff7NativeBattleActionResolver.SupportsResidentAttack(ReadKernelAttack(record.AdditionalEffectModifier)),
            _ => Ff7NativeBattleActionResolver.SupportsResidentAttack(record)
        };
    }

    private static ushort? LimitOverlay(Ff7BattleQueuedCommand command)
    {
        return command is { CommandId: (byte)Ff7BattleCommand.Limit, Argument: >= 0x80 and < 0xAC } ? command.Argument : null;
    }

    private static bool IsTifaStrike(Ff7BattleQueuedCommand command)
    {
        return command is { CommandId: (byte)Ff7BattleCommand.Limit, Argument: >= 0x95 and <= 0x9B, ActorSlot: < 3, GuestAttack: false };
    }

    private bool CanUseTifaReels(Ff7BattleActorState actor, ushort attack)
    {
        Ff7CharacterState character = characters[actor.Actor.Slot]!;
        if (character.Id != 2 || Ff7NativeBattleLimits.ReadLearnedIds(character, kernel).FirstOrDefault() != attack)
        {
            return false;
        }
        IReadOnlyList<byte> techniques = Ff7NativeBattleLimits.ReadTifaTechniques(character, kernel);
        return techniques.Count > 0 && (beatRushSymbols.Count == 160 || beatRushSymbols.Count == 16 && techniques is [0x95]) && (animations is null || techniques.All(id => animations.HasLimitAnimation(id, actor.Identity)));
    }

    private void ValidateTifaSelection(Ff7BattleSnapshot snapshot)
    {
        if (!snapshot.BeatRushPositions.IsDefault && snapshot.BeatRushPositions.Length > 7)
        {
            throw new InvalidDataException("Too many stored Limit reel positions.");
        }
        if (snapshot.BeatRush is not { } choice)
        {
            return;
        }
        Ff7BeatRushReel reel = choice.Reel;
        if (choice.Slot is < 0 or >= 3 || characters[choice.Slot] is not { Id: 2 } character || reel.InputDelay > 10 || choice.Targets == 0)
        {
            throw new InvalidDataException("The selected Limit reels have no valid owner or targets.");
        }
        if (reel.Rows.IsDefault)
        {
            return;
        }
        if (reel.Rows.IsEmpty || !reel.Rows.Select(row => row.Technique).SequenceEqual(Ff7NativeBattleLimits.ReadTifaTechniques(character, kernel)) || reel.Rows[0].Position != reel.Position || reel.Rows[^1].Stopped != reel.Stopped || reel.Rows.SkipWhile(row => row.Stopped).Any(row => row.Stopped))
        {
            throw new InvalidDataException("The stored Limit reels do not match the learned technique sequence.");
        }
    }

    private void ResolveTifaStrikes(Ff7BattleQueuedCommand command, Ff7BattleActorState source)
    {
        if (state.BeatRush is not { Reel.Stopped: true } choice || choice.Slot != command.ActorSlot)
        {
            throw new InvalidDataException("Tifa's Limit requires a completed reel selection.");
        }
        IReadOnlyList<Ff7TifaReelResult> results = choice.Reel.ReadResults(beatRushSymbols);
        Replace(source with { Defending = false, LimitGauge = Ff7NativeBattleLimits.Consume(source.LimitGauge) });
        state = state with { BeatRush = null };
        bool first = true;
        foreach (Ff7TifaReelResult result in results)
        {
            if (Ff7NativeBattleLimits.ReadBeatRush(kernel, result) is not { } record)
            {
                continue;
            }
            Ff7BattleQueuedCommand strike = command with { Argument = result.Technique };
            if (!first)
            {
                strike = strike with { TargetMask = ResolveQueuedTargets(strike with { TargetMask = choice.Targets }) };
            }
            first = false;
            if (strike.TargetMask == 0)
            {
                break;
            }
            int target = System.Numerics.BitOperations.TrailingZeroCount((uint)strike.TargetMask);
            ApplyHit(strike, target, Ff7BattleDamageAction.FromAttack(record), record, record.Elements);
        }
        if (first && command.TargetMask != 0)
        {
            int target = System.Numerics.BitOperations.TrailingZeroCount((uint)command.TargetMask);
            state = state with { LastHit = new(source.Actor.Slot, target, command.Argument, new(true, false, 0), Tick) };
        }
    }

    private ushort secondaryTargets;

    private ushort ResolveSecondaryAttack(Ff7BattleQueuedCommand command, byte effect, byte secondary)
    {
        Ff7BattleAttack record = ReadKernelAttack(secondary);
        Ff7BattleDamageAction action = Ff7BattleDamageAction.FromAttack(record);
        int side = (command.TargetMask & 15) == 0 ? 0x3F0 : 15;
        int candidates = effect == 0x1A ? side & ~command.TargetMask : command.TargetMask;
        ushort targets = 0;
        foreach (Ff7BattleActorState actor in state.Actors)
        {
            int bit = 1 << actor.Actor.Slot;
            if ((candidates & bit) != 0 && (actor.Actor.Conditions & 8) != 0 && IsAlive(actor))
            {
                targets |= (ushort)bit;
            }
        }
        Ff7BattleQueuedCommand followup = command with { TargetMask = targets, AttackId = secondary };
        for (int mask = targets; mask != 0; mask &= mask - 1)
        {
            ApplyHit(followup, System.Numerics.BitOperations.TrailingZeroCount(mask), action, record, record.Elements);
        }
        return targets;
    }
}
