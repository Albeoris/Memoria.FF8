namespace Memoria.FF8.Runtime;

public readonly record struct NativePeriodicAngeloActor(int Index, int Slot, bool Targetable, byte Learned, ushort SavedStatuses, uint BattleStatuses);

public readonly record struct NativePeriodicAngeloSelection(byte ActionId, int Target);

public static class NativeBattleSupportPolicy
{
    public static int SelectSearchItem(NativeCrtRandomState crt, ChocoboWorldMode? mode, bool rareItem, Func<int> nextBattleRandomByte, out NativeCrtRandomState nextCrt)
    {
        return SelectSearchItem(crt, mode, rareItem, nextBattleRandomByte, out nextCrt, useCrtForBattleRoll: false);
    }

    internal static int SelectSearchItem(NativeCrtRandomState crt, ChocoboWorldMode? mode, bool rareItem, Func<int> nextBattleRandomByte, out NativeCrtRandomState nextCrt, bool useCrtForBattleRoll)
    {
        nextCrt = crt.Draw(out ushort category);
        if (mode == ChocoboWorldMode.AngeloSearch)
        {
            nextCrt = nextCrt.Draw(out ushort item);
            return ChocoboAngeloSearch.Select(category, item, 258 + (rareItem ? 1 : 0));
        }
        int roll;
        if (useCrtForBattleRoll)
        {
            nextCrt = nextCrt.DrawLowByte(out byte value);
            roll = value;
        }
        else
        {
            roll = nextBattleRandomByte();
        }
        // 493760 draws the direct CRT category before the battle byte in every branch.
        return unchecked((byte)category) switch
        {
            < 0x80 => (roll & 7) + 1,
            < 0xA0 => roll % 98 + 101,
            < 0xB0 => roll % 23 + 9,
            < 0xC0 => roll % 34 + 66,
            < 0xC8 => (roll & 0x1F) + 33,
            _ => roll % 7 + 33
        };
    }

    public static bool RollOdin(byte flags, bool hasGuardianLevel, bool summonOccupied, Func<bool> eligibleTargets, Func<int> nextRandomByte)
    {
        return HasOdinUnlock(flags, hasGuardianLevel) && !summonOccupied && eligibleTargets() && nextRandomByte() <= 32;
    }

    internal const byte OdinUnlock = 2;

    internal static bool HasOdinUnlock(byte flags, bool hasGuardianLevel) => hasGuardianLevel && (flags & OdinUnlock) != 0;

    public static byte? RollGilgamesh(byte flags, bool hasGuardianLevel, bool summonOccupied, bool alreadyUsed, bool entry, Func<int> nextRandomByte)
    {
        return HasGilgameshUnlock(flags, hasGuardianLevel) && !summonOccupied && !alreadyUsed && nextRandomByte() <= (entry ? 8 : 12)
            ? checked((byte)(nextRandomByte() / 64 + 7)) : null;
    }

    internal const byte GilgameshUnlock = 8;

    internal static bool HasGilgameshUnlock(byte flags, bool hasGuardianLevel)
    {
        return hasGuardianLevel && (flags & GilgameshUnlock) != 0;
    }

    public static bool RollPhoenix(bool enabled, bool excludedEncounter, bool summonOccupied, bool eligibleParty, bool eligibleEnemy, Func<int> nextRandomByte)
    {
        return enabled && !excludedEncounter && !summonOccupied && eligibleParty && eligibleEnemy && nextRandomByte() <= 64;
    }

    public static NativePeriodicAngeloSelection? RollAngelo(IReadOnlyList<NativePeriodicAngeloActor> actors, Func<int> nextRandomByte)
    {
        NativePeriodicAngeloActor[] holders = actors.Where(actor => actor.Learned != 0).OrderBy(actor => actor.Slot).ToArray();
        if (holders.Any(owner => (owner.Learned & 2) != 0 && actors.Any(actor => actor.Slot != owner.Slot && actor.Targetable && (actor.SavedStatuses & 0x101) == 0x100)) && nextRandomByte() <= 8)
        {
            return new(12, PickTarget(8));
        }
        foreach (NativePeriodicAngeloActor holder in holders)
        {
            if ((holder.Learned & 4) != 0 && holder.Targetable && (holder.SavedStatuses & 1) != 0)
            {
                if (nextRandomByte() <= 8)
                {
                    return new(13, holder.Index);
                }
                break;
            }
        }
        if (holders.Any(owner => (owner.Learned & 4) != 0 && actors.Any(actor => actor.Slot != owner.Slot && actor.Targetable && (actor.SavedStatuses & 1) != 0)) && nextRandomByte() <= 2)
        {
            return new(13, PickTarget(0));
        }
        foreach (NativePeriodicAngeloActor holder in holders)
        {
            if ((holder.Learned & 8) != 0 && holder.Targetable && (holder.SavedStatuses & 5) == 0 && (holder.BattleStatuses & 0x4009) == 0)
            {
                return nextRandomByte() <= 8 ? new(14, holder.Index) : null;
            }
        }
        return null;

        int PickTarget(int criterion)
        {
            // The native selector rejection-samples all allocated side slots, including ineligible rows.
            while (true)
            {
                NativePeriodicAngeloActor candidate = actors[nextRandomByte() % actors.Count];
                bool eligible = criterion == 0 ? (candidate.SavedStatuses & 1) != 0 : (candidate.SavedStatuses & 0x101) == 0x100;
                if (candidate.Targetable && eligible)
                {
                    return candidate.Index;
                }
            }
        }
    }
}
