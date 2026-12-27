namespace Memoria.FF7.Runtime;

public sealed record Ff7QuadraMagicCast(int Remaining, ushort InitialTargets, bool Followup = false);

public sealed partial class Ff7BattleSession
{
    private Ff7LinkedCommandEffect QuadraMagicProfile(int slot, byte command, ushort argument)
    {
        return ResidentPlayerStats(slot) is { } stats ? Ff7NativeLinkedCommandEffects.ActionEntry(stats.LinkedCommandEffects, command, argument) : default;
    }

    private static int QuadraMagicUses(Ff7BattleActorState actor, Ff7LinkedCommandEffect profile)
    {
        return profile.QuadraMagicUses == 0 ? 0 : actor.QuadraMagicUses?.GetValueOrDefault(profile.Argument, profile.QuadraMagicUses) ?? profile.QuadraMagicUses;
    }

    private static bool CanUseQuadraMagic(Ff7BattleQueuedCommand command)
    {
        return !command.GuestAttack && command.CommandId is (byte)Ff7BattleCommand.Magic or (byte)Ff7BattleCommand.Summon &&
            (command.Priority >= 5 || command.EquipmentReaction is not null || command.MimeSource is not null);
    }

    private Ff7BattleQueuedCommand PrepareQuadraMagic(Ff7BattleQueuedCommand command, Ff7BattleActorState actor)
    {
        if (command.QuadraMagic is not null || command.TargetMask == 0 || !CanUseQuadraMagic(command))
        {
            return command;
        }
        if (command.MimeSource is { } original)
        {
            return original.QuadraMagicCasts > 0 ? command with { QuadraMagic = new(original.QuadraMagicCasts, command.TargetMask) } : command;
        }
        Ff7LinkedCommandEffect profile = QuadraMagicProfile(command.ActorSlot, command.CommandId, command.Argument);
        return QuadraMagicUses(actor, profile) > 0 ? command with { QuadraMagic = new(profile.QuadraMagicCasts, command.TargetMask) } : command;
    }

    private Dictionary<byte, int>? SpendQuadraMagicUse(Ff7BattleQueuedCommand command, Ff7BattleActorState actor)
    {
        if (command.QuadraMagic is not { Followup: false } || command.MimeSource is not null)
        {
            return actor.QuadraMagicUses;
        }
        Ff7LinkedCommandEffect profile = QuadraMagicProfile(command.ActorSlot, command.CommandId, command.Argument);
        Dictionary<byte, int> remaining = actor.QuadraMagicUses is null ? [] : new(actor.QuadraMagicUses);
        remaining[profile.Argument] = QuadraMagicUses(actor, profile) - 1;
        return remaining;
    }

    private bool ContinueQuadraMagic(Ff7BattleActionState active)
    {
        Ff7BattleQueuedCommand command = active.Command;
        if (command.QuadraMagic is not { Remaining: > 1 } series || state.EscapeSpellPending || Outcome != Ff7BattleOutcome.Fighting || !CanAct(Actor(command.ActorSlot)))
        {
            return false;
        }
        bool summon = command.CommandId == (byte)Ff7BattleCommand.Summon;
        ushort targets = 0;
        foreach (Ff7BattleActorState actor in state.Actors)
        {
            ushort bit = (ushort)(1 << actor.Actor.Slot);
            bool selected = summon ? actor.Actor.Slot >= 4 && (actor.Actor.Conditions & 8) != 0 : (series.InitialTargets & bit) != 0;
            if (selected && IsAlive(actor))
            {
                targets |= bit;
            }
        }
        if (targets == 0)
        {
            return false;
        }
        Ff7BattleQueuedCommand next = command with { TargetMask = targets, QuadraMagic = series with { Remaining = series.Remaining - 1, Followup = true } };
        PublishNativeActionContext(next);
        state = state with
        {
            Action = new(next, Tick, Animation(next)),
            SoundAttacker = next.ActorSlot,
            DisplayedHit = active.PendingDisplayHit is { } undisplayed ? undisplayed with { Tick = Tick } : state.DisplayedHit
        };
        return true;
    }

    private void ValidateQuadraMagic(Ff7BattleSnapshot snapshot)
    {
        foreach (Ff7BattleActorState actor in snapshot.Actors)
        {
            if (actor.QuadraMagicUses is not { } charges)
            {
                continue;
            }
            if (actor.Actor.Slot is < 0 or >= 3 || guestEquipmentSlots.Contains(actor.Actor.Slot) || charges.Any(pair =>
            {
                byte command = pair.Key < 0x38 ? (byte)Ff7BattleCommand.Magic : (byte)Ff7BattleCommand.Summon;
                Ff7LinkedCommandEffect profile = Ff7NativeLinkedCommandEffects.ActionEntry(party[actor.Actor.Slot]!.Value.LinkedCommandEffects, command, pair.Key);
                return pair.Value < 0 || profile.QuadraMagicUses == 0 || pair.Value >= profile.QuadraMagicUses;
            }))
            {
                throw new InvalidDataException("FFVII Quadra Magic stock does not match the resident's linked materia.");
            }
        }
        if (snapshot.Action?.Command is not { QuadraMagic: { } series } action)
        {
            return;
        }
        if (action.ActorSlot is < 0 or >= 3 || guestEquipmentSlots.Contains(action.ActorSlot) || !CanUseQuadraMagic(action) || series.InitialTargets is 0 or > 0x3FF || series.Remaining < 1)
        {
            throw new InvalidDataException("FFVII Quadra Magic has an invalid battle action owner.");
        }
        int casts = action.MimeSource?.QuadraMagicCasts ?? Ff7NativeLinkedCommandEffects.ActionEntry(party[action.ActorSlot]!.Value.LinkedCommandEffects, action.CommandId, action.Argument).QuadraMagicCasts;
        if (series.Remaining > casts || series.Followup != (series.Remaining < casts) || action.MimeSource is null && snapshot.Actors.Single(actor => actor.Actor.Slot == action.ActorSlot).QuadraMagicUses?.ContainsKey((byte)action.Argument) != true)
        {
            throw new InvalidDataException("FFVII Quadra Magic has an invalid remaining cast count.");
        }
    }
}
