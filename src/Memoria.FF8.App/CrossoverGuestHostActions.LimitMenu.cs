using Memoria.FF7.Runtime;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal sealed partial class CrossoverGuestHostActions
{
    internal (BattleLimitFamily Family, string Name, Ff7BattleCommandOption[] Options)[] ReadLimitMenuFamilies(IReadOnlyList<Ff7BattleCommandOption> options)
    {
        return kit.AssignedLimitFamilies.Select(entry =>
        {
            string name = entry.Family is BattleLimitFamily.Combine or BattleLimitFamily.AngelWing
                ? entry.Definition.InvocationChoices.ElementAtOrDefault(entry.Family == BattleLimitFamily.Combine ? 0 : 1)?.Name ?? entry.Family.ToString()
                : assets.ReadNativeCommand(entry.Definition.Command).Name;
            Ff7BattleCommandOption[] matches = options.Where(option => MatchesFamily(entry, option)).OrderBy(option => option.Argument).ToArray();
            return (entry.Family, name, matches);
        }).ToArray();

        static bool MatchesFamily(BattleNativeLimitFamilyDefinition entry, Ff7BattleCommandOption option)
        {
            if (option.Command == Ff7BattleCommand.Limit)
            {
                return entry.Family == BattleLimitFamily.Renzokuken;
            }
            if (option.Command != Ff7BattleCommand.Magic || option.Category is not ("Limit" or "Blue Magic" or "Shot") || option.Argument >> 8 != entry.Definition.Command)
            {
                return false;
            }
            return entry.Family switch
            {
                BattleLimitFamily.AngelWing => (option.Argument & 0xFF) == 4,
                BattleLimitFamily.Combine => (option.Argument & 0xFF) != 4,
                _ => true
            };
        }
    }
}
