namespace Memoria.FF8.Runtime;

public static class NativeBattleMiniMogRules
{
    public static bool IsAvailable(NativePocketStationState pocket, ChocoboWorldMode? mode, ChocoboRewardLedger rewards)
    {
        pocket.Validate();
        bool availableInPocketStation = (pocket.Flags & 0x0F) == 0x0D;
        bool availableThroughProvider = (pocket.Flags & 0x0E) == 0 && mode is ChocoboWorldMode.AngeloSearch or ChocoboWorldMode.Memoria && rewards.AcquiredUniqueRewardIds.Contains(ChocoboRewardCatalog.MogsAmulet);
        return availableInPocketStation || availableThroughProvider;
    }

    // 48B2E0 averages occupied party slots, including KO members.
    public static uint GilCost(IEnumerable<int> levels)
    {
        int[] party = levels.ToArray();
        if (party.Length == 0)
        {
            throw new InvalidDataException("MiniMog requires at least one occupied player slot.");
        }
        return checked((uint)(100 * (party.Sum() / party.Length)));
    }

    public static ushort RecoverGuardian(ushort hp, ushort maximum, byte mogLevel)
    {
        return RecoverGuardianByPercentage(hp, maximum, Math.Max((byte)1, mogLevel));
    }

    public static ushort RecoverGuardianByPercentage(ushort hp, ushort maximum, byte percentage)
    {
        return (ushort)Math.Min(maximum, unchecked((ushort)(hp + percentage * maximum / 100)));
    }
}
