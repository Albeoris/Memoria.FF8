using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF7.Runtime;

public readonly record struct Ff7CaitTransformStats(byte Attack, byte Magic, byte Defense, byte MagicDefense, byte Evade, byte MagicEvade, byte Dexterity, byte Luck, byte Participants)
{
    internal Ff7BattleDamageActor Apply(Ff7BattleDamageActor stats)
    {
        return stats with { Attack = Attack, Magic = Magic, Defense = Defense, MagicDefense = MagicDefense, Evade = Evade, MagicEvade = MagicEvade, Dexterity = Dexterity, Luck = Luck };
    }
}

public sealed partial class Ff7BattleSession
{
    private Ff7CaitSlotResources? caitResources;

    private Ff7CaitSlotResources CaitResources => caitResources ??= Ff7PcExecutableData.LoadCaitSlots(installation ?? throw new InvalidDataException("Slots requires resources from the selected FFVII installation."));

    public bool CaitSlotsSelecting => Outcome == Ff7BattleOutcome.Fighting && state.CaitSlots.Targets != 0;
    public Ff7CaitSlotsState CaitSlots => state.CaitSlots;

    public byte CaitSlotSymbol(int reel, int row)
    {
        return CaitResources.Symbol(reel, 1 + row - (state.CaitSlots.Position(reel) >> 3));
    }

    private bool CanUseCaitSlots(Ff7BattleActorState actor)
    {
        return installation is not null && actor.Identity == 6 && limits.Count > 0x2C && limits[0x2C].AdditionalEffect == 0x0F;
    }

    private static bool IsCaitSlots(Ff7BattleQueuedCommand command)
    {
        return command is { CommandId: (byte)Ff7BattleCommand.Limit, Argument: 0xAC, GuestAttack: false, ActorSlot: < 3 };
    }

    private void StartCaitSlots(int slot, ushort targets)
    {
        state = state with { CaitSlots = state.CaitSlots.Open((byte)slot, targets) };
    }

    public void CancelCaitSlots()
    {
        if (CaitSlotsSelecting && state.CaitSlots is { Stops: 0 } choice)
        {
            Replace(Actor(choice.Owner) with { AwaitingTurn = true });
            state = state with { CaitSlots = choice with { Targets = 0 } };
        }
    }

    private void ValidateCaitSlots(Ff7BattleSnapshot snapshot)
    {
        Ff7CaitSlotsState choice = snapshot.CaitSlots;
        if (choice.Stops > 3 || choice.Delay > 10 || choice.SecondSteps > 4 || choice.ThirdSteps > 4 || choice.Owner >= 3 ||
            choice.Result is not (null or 0 or >= 0x69 and <= 0x6F) || (choice.Targets & ~0x3F0) != 0 ||
            choice.Targets != 0 && (characters[choice.Owner] is not { Id: 6 } || installation is null || snapshot.BeatRush is { Reel.Stopped: false }) ||
            choice.Stops != 0 && choice.Delay != 0 || choice.SecondSteps != 0 && (!choice.Match || choice.Stops < 2) ||
            choice.ThirdSteps != 0 && (!choice.Match || choice.Stops < 3))
        {
            throw new InvalidDataException("Invalid Cait Sith reel selection.");
        }
        foreach (Ff7BattleActorState actor in snapshot.Actors)
        {
            if (actor.CaitTransform is { } transform)
            {
                if (actor.Actor.Slot >= 3 || actor.Identity != 6 || actor.RemovedFromParty || (transform.Participants & (1 << actor.Actor.Slot)) == 0)
                {
                    throw new InvalidDataException("A transformed actor must be Cait Sith.");
                }
                int missing = transform.Participants;
                foreach (Ff7BattleActorState member in snapshot.Actors)
                {
                    if (member.Actor.Slot < 3 && (member.RemovedFromParty || member.Actor.Slot == actor.Actor.Slot))
                    {
                        missing &= ~(1 << member.Actor.Slot);
                    }
                }
                if (missing != 0)
                {
                    throw new InvalidDataException("A saved Transform participant is missing or still active.");
                }
            }
        }
    }

    private void AdvanceCaitSlots(bool confirm)
    {
        Ff7CaitSlotsState choice = state.CaitSlots;
        Ff7BattleActorState actor = Actor(choice.Owner);
        if (!IsAlive(actor) || actor.RemovedFromParty)
        {
            state = state with { CaitSlots = choice with { Targets = 0 } };
            return;
        }
        Ff7CaitSlotsState next = choice.Advance(CaitResources, confirm, ElapsedSeconds);
        Ff7BattleCommandQueueState queue = next.Targets != 0 ? state.Queue : Ff7BattleCommandQueue.StageReady(state.Queue, choice.Owner, (byte)Ff7BattleCommand.Limit, 0xAC, choice.Targets);
        state = state with { CaitSlots = next, Queue = queue };
    }

    private void ResolveCaitSlots(Ff7BattleQueuedCommand command, Ff7BattleActorState source, out Ff7BattleQueuedCommand resolved)
    {
        if (state.CaitSlots.Owner != command.ActorSlot || state.CaitSlots.Result is not byte attack)
        {
            throw new InvalidDataException("Cait Sith's Limit requires a completed Slots selection.");
        }
        byte gauge = command.MimeSource is null ? Ff7NativeBattleLimits.Consume(source.LimitGauge) : source.LimitGauge;
        Replace(source with { Defending = false, LimitGauge = gauge });
        if (attack == 0)
        {
            byte summon = RollCaitSummon(Stats(source).Level, random);
            resolved = command with { CommandId = (byte)Ff7BattleCommand.Summon, Argument = summon, TargetMask = 0, MimeSource = null };
            resolved = resolved with { TargetMask = ResolveQueuedTargets(resolved) };
            byte? selected = ResolveSummon(ref resolved, fromSlots: true);
            resolved = resolved with { AttackId = selected };
            return;
        }

        Ff7BattleAttack record = ReadKernelAttack(attack);
        resolved = command with { AttackId = attack, TargetMask = 0 };
        if (record.AdditionalEffect == 0x10)
        {
            TransformCaitSith(Actor(command.ActorSlot));
            resolved = resolved with { TargetMask = (ushort)(1 << command.ActorSlot) };
            return;
        }
        if (record.AdditionalEffect == 8)
        {
            int toy = random.NextByte() * 7 >> 8;
            record = record with { AttackEffect = checked((byte)(record.AttackEffect + toy)), Power = (byte)((toy + 4) * 8), AdditionalEffect = byte.MaxValue };
        }
        resolved = resolved with { TargetMask = ResolveQueuedTargets(resolved) };
        Ff7BattleDamageAction action = Ff7BattleDamageAction.FromAttack(record);
        for (int target = 0; target < Ff7NativeAtb.SlotCount; target++)
        {
            if ((resolved.TargetMask & 1 << target) != 0)
            {
                ApplyHit(resolved, target, action, record, record.Elements);
            }
        }
    }

    internal static byte RollCaitSummon(int level, Ff7BattleRng random)
    {
        int total = 4 + level / 21;
        for (int roll = 0; roll < 4; roll++)
        {
            total += random.NextByte() * 10 >> 8;
            random.AdvanceStream();
        }
        return (byte)(0x38 + Math.Clamp(total / 2 - 4, 0, 15));
    }

    private void TransformCaitSith(Ff7BattleActorState source)
    {
        int participants = 0;
        int remove = 0;
        uint hp = 0;
        uint maxHp = 0;
        int mp = 0;
        int maxMp = 0;
        Span<int> totals = stackalloc int[8];
        totals.Clear();
        foreach (Ff7BattleActorState actor in state.Actors)
        {
            Ff7BattleAiActor member = actor.Actor;
            if (member.Slot >= 3 || actor.RemovedFromParty)
            {
                continue;
            }
            Ff7BattleDamageActor stats = Stats(actor);
            totals[0] += stats.Attack;
            totals[1] += stats.Magic;
            totals[2] += stats.Defense;
            totals[3] += stats.MagicDefense;
            totals[4] += stats.Evade;
            totals[5] += stats.MagicEvade;
            totals[6] += stats.Dexterity;
            totals[7] += stats.Luck;
            hp += member.HitPoints;
            maxHp += member.MaxHitPoints;
            mp += member.MagicPoints;
            maxMp += member.MaxMagicPoints;
            participants++;
            if (member.Slot != source.Actor.Slot)
            {
                remove |= 1 << member.Slot;
            }
        }
        Ff7CaitSlotResources resources = CaitResources;
        Span<byte> values = stackalloc byte[8];
        for (int index = 0; index < totals.Length; index++)
        {
            values[index] = resources.TransformStat(index, totals[index], participants);
        }
        byte mask = (byte)(remove | (1 << source.Actor.Slot) | (source.CaitTransform?.Participants ?? 0));
        Ff7CaitTransformStats transformed = new(values[0], values[1], values[2], values[3], values[4], values[5], values[6], values[7], mask);
        Ff7BattleAiActor native = source.Actor with
        {
            HitPoints = Math.Min(9999u, hp),
            MaxHitPoints = Math.Min(9999u, maxHp),
            MagicPoints = (ushort)Math.Min(999, mp),
            MaxMagicPoints = (ushort)Math.Min(999, maxMp),
            Strength = transformed.Attack,
            Magic = transformed.Magic,
            Defense = transformed.Defense,
            MagicDefense = transformed.MagicDefense,
            Speed = transformed.Dexterity,
            PhysicalEvasion = transformed.Evade
        };
        Replace(source with { Actor = native, CaitTransform = transformed });
        for (int slot = 0; slot < 3; slot++)
        {
            if ((remove & 1 << slot) != 0)
            {
                RemovePartyMember(slot);
            }
        }
    }

    public static Ff7BattleAiActor SettledActor(Ff7BattleSnapshot snapshot, Ff7BattleActorState actor)
    {
        if (!TrySplitTransform(snapshot, actor, out Ff7BattleAiActor native) && actor.RemovedFromParty && native.HitPoints == 0)
        {
            return native with { Statuses = Ff7NativeBattleActionResolver.Death };
        }
        return native;
    }

    private static bool TrySplitTransform(Ff7BattleSnapshot snapshot, Ff7BattleActorState actor, out Ff7BattleAiActor native)
    {
        native = actor.Actor;
        foreach (Ff7BattleActorState candidate in snapshot.Actors)
        {
            if (candidate.CaitTransform is not { } transform || (transform.Participants & (1 << native.Slot)) == 0)
            {
                continue;
            }
            int count = BitOperations.PopCount(transform.Participants);
            uint hp = Math.Min(native.MaxHitPoints, candidate.Actor.HitPoints / (uint)count);
            ushort mp = (ushort)Math.Min(native.MaxMagicPoints, candidate.Actor.MagicPoints / count);
            uint statuses = hp == 0 ? native.Statuses | Ff7NativeBattleActionResolver.Death : native.Statuses & ~Ff7NativeBattleActionResolver.Death;
            native = native with { HitPoints = hp, MagicPoints = mp, Statuses = statuses };
            return true;
        }
        return false;
    }
}
