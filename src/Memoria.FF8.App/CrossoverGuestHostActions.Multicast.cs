using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal sealed partial class CrossoverGuestHostActions
{
    public bool SupportsMagicSequence(ushort ability)
    {
        return !IsDrawCast(ability) && ReadOriginAbilities().Any(choice => choice.Key == ability && choice.NativeAction is { Command: 2 });
    }

    public IReadOnlyList<int> MagicCastCounts(ushort ability)
    {
        return SupportsMagicSequence(ability)
            ? NativeBattleMagicRepetition.PlayerCounts(host.GetGuestOriginBattleStatuses(ActorSlot), MagicStock(ability), kit.StatusPassives)
            : [1];
    }

    public int MagicCastCost(ushort ability, int casts)
    {
        return NativeBattleMagicRepetition.Cost(casts, kit.StatusPassives);
    }

    public bool CanRepeatMagic(ushort ability, int ordinal)
    {
        return kit.Spells.Any(action => action.ActionId == ability) && !IsDrawCast(ability) && NativeBattleMagicRepetition.AdmitsRepeat(host.GetGuestOriginBattleStatuses(ActorSlot), ordinal);
    }
}
