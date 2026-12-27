namespace Memoria.FF7.Runtime;

/// <summary>A visiting combatant in a story slot, using the host command transaction and battle animations.</summary>
public sealed record Ff7BattleVisitor(int StoryCharacter, string Name, ushort Hp, ushort MaximumHp, ushort Mp, ushort MaximumMp, Ff7BattlePlayerStats Stats, IReadOnlyList<Ff7BattleSpell> Spells)
{
    public IReadOnlyDictionary<byte, string> SpellNames { get; init; } = new Dictionary<byte, string>();
    public byte WeaponStatusThreshold { get; init; }
    public IReadOnlyList<string> Unavailable { get; init; } = [];

    internal Dictionary<byte, int> GroupUses() => Spells.Where(spell => (spell.Attack.TargetFlags & 8) != 0).ToDictionary(spell => spell.AttackId, _ => Ff7NativeBattleAll.UnlimitedUses);

    internal void Validate()
    {
        if (string.IsNullOrWhiteSpace(Name) || MaximumHp == 0 || Hp > MaximumHp || Mp > MaximumMp || Stats.Actor.Level == 0 ||
            Spells.Select(spell => spell.AttackId).Distinct().Count() != Spells.Count || Spells.Any(spell => !Ff7NativeBattleActionResolver.SupportsResidentAttack(spell.Attack)))
        {
            throw new InvalidDataException("A visiting FFVII participant requires a complete battle profile and unique supported commands.");
        }
    }
}

public sealed partial class Ff7BattleSession
{
    private readonly Dictionary<int, Ff7BattleVisitor> visitors = [];

    public bool IsVisitor(int slot) => visitors.ContainsKey(slot);

    private void BindVisitors(IReadOnlyList<Ff7BattleVisitor>? participants, int[] partyIds, IReadOnlyList<Ff7BattleGuestSlotState>? guests)
    {
        foreach (Ff7BattleVisitor participant in participants ?? [])
        {
            int slot = Array.IndexOf(partyIds, participant.StoryCharacter);
            participant.Validate();
            if (slot < 0 || guests?.Any(guest => guest.Binding.HostSlot == slot) == true || !visitors.TryAdd(slot, participant))
            {
                throw new InvalidOperationException("Each visiting combatant must occupy a distinct current FFVII party slot.");
            }
        }
    }
}

public sealed partial class Ff7Session
{
    public Func<int[], IReadOnlyList<Ff7BattleVisitor>>? ReadBattleVisitors { get; set; }
}
