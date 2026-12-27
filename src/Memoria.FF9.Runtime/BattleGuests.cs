using Memoria.FF9.Formats;
using Memoria.FF9.Resources;

namespace Memoria.FF9.Runtime;

/// <summary>Source games retain their inventories, learning and progression outside the encounter.</summary>
public interface IBattleGuestProvider
{
    string? Name(int storySlot);
    PartyMember? FieldMember(int storySlot);
    void SetFieldVitals(int storySlot, int hp, int mp, int status);
    BattleGuest? Enter(PartyMember story);
    IReadOnlyDictionary<int, BattleMemberReward> Settle(IReadOnlyList<BattleGuestResult> results, bool victory);
}

public sealed record BattleGuestResult(int StorySlot, int Hp, int Mp, BattleCondition Status, int Experience, int AbilityPoints);

public sealed record BattleGuestCommand(string Name, BattleAttack Attack, int Cost, BattleCondition Statuses = 0, string? UnavailableReason = null)
{
    public BattleAttack? Presentation { get; init; }
    public Func<int>? Stock { get; init; }
    public Func<bool>? Spend { get; init; }
    public Func<int>? GroupUses { get; init; }
    public Action? SpendGroupUse { get; init; }
}

public sealed record BattleGuest(string Name, PartyMember Stats, IReadOnlyList<BattleGuestCommand> Spells)
{
    public BattleElementDefense Elements { get; init; } = new(0, 0, 0, 0);
    public byte WeaponElements { get; init; }
    public BattleCondition WeaponStatuses { get; init; }
    public int WeaponStatusChance { get; init; }
    public int Accuracy { get; init; } = 100;
    public IReadOnlyDictionary<BattleCondition, int>? Resistances { get; init; }
    public bool LongRange { get; init; }
    public bool CanGainExperience { get; init; } = true;
    public Func<int>? ReadMaximumHp { get; init; }
    public BattleCondition Immune { get; init; }
    public BattleCondition Permanent { get; init; }

    internal PartyMember Enter(PartyMember story)
    {
        if (ReferenceEquals(story, Stats) || Stats.MaxHp <= 0 || (uint)Stats.Hp > Stats.MaxHp || Stats.MaxMp < 0 || (uint)Stats.Mp > Stats.MaxMp ||
            Stats.Level < 1 || Stats.Dexterity is < 0 or >= 60 || Stats.Spirit <= 0 || Stats.Attack <= 0 || string.IsNullOrWhiteSpace(Name))
        {
            throw new InvalidDataException("Invalid guest battle profile.");
        }
        Stats.UseRole(story);
        Stats.Equipment = [.. story.Equipment];
        return Stats;
    }
}

public sealed partial class Ff9Battle
{
    private const int GuestMagic = 22;
    private readonly Dictionary<int, BattleGuest> _guests = [];
    private readonly Dictionary<int, BattleGuestCommand> _guestCommands = [];
    private readonly Dictionary<int, int> _firstSpell = [];
    private readonly IBattleGuestProvider? _guestProvider;
    private readonly BattleAttack[] _abilities;
    public bool HasGuests => _guests.Count != 0;
    public BattleGuestCommand? SelectedGuestCommand => SelectedAction == BattleActionKind.Spell ? _guestCommands.GetValueOrDefault(SelectedAbility) : null;
    internal BattleGuestCommand? GuestCommand(Command command) => command.Kind == BattleActionKind.Spell && !command.ReturnMagic ? _guestCommands.GetValueOrDefault(command.Ability) : null;

    private BattleAttack[] BindGuestAbilities(IBattleGuestProvider? provider)
    {
        if (provider == null)
        {
            return _catalog.Abilities;
        }
        List<BattleAttack> abilities = [.. _catalog.Abilities];
        foreach (int slot in _progress.Party.Slots)
        {
            if ((uint)slot >= _progress.Party.Members.Length || provider.Enter(_progress.Party.Members[slot]) is not { } guest)
            {
                continue;
            }
            _guests.Add(slot, guest);
            _firstSpell.Add(slot, abilities.Count);
            foreach (BattleGuestCommand spell in guest.Spells)
            {
                if (spell.Cost < 0 || spell.Stock != null && spell.Spend == null)
                {
                    throw new InvalidDataException("A guest spell requires a valid cost transaction.");
                }
                _guestCommands.Add(abilities.Count, spell);
                abilities.Add(spell.Attack);
            }
        }
        return abilities.ToArray();
    }

    private bool CanCastGuest(BattleUnit actor, BattleGuestCommand spell)
    {
        return spell.UnavailableReason == null && actor.Mp >= spell.Cost && spell.Stock?.Invoke() is not <= 0 &&
            ((spell.Attack.Category & 2) == 0 || !actor.Has(BattleCondition.Silence) && !Resources.Scene.Flags.HasFlag(BattleSceneFlags.NoMagic));
    }

    private bool CommitGuestCommand(BattleUnit actor, BattleGuestCommand spell, int targets)
    {
        bool grouped = System.Numerics.BitOperations.PopCount((uint)targets) > 1;
        if (!CanCastGuest(actor, spell) || grouped && spell.GroupUses?.Invoke() is <= 0 || spell.Spend?.Invoke() == false)
        {
            return false;
        }
        if (grouped)
        {
            spell.SpendGroupUse?.Invoke();
        }
        if (spell.Spend != null)
        {
            // A shared stock can supply HP junctions for other participants.
            foreach (BattleUnit unit in Units)
            {
                if (unit.Guest is not { ReadMaximumHp: { } read } guest || unit.MaxHp != guest.Stats.MaxHp)
                {
                    continue;
                }
                int maximum = read();
                if (maximum != unit.MaxHp)
                {
                    guest.Stats.MaxHp = maximum;
                    unit.MaxHp = maximum;
                    unit.Hp = Math.Min(unit.Hp, maximum);
                    unit.UpdateHealth();
                }
            }
        }
        return true;
    }

    private uint AbilityStatuses(BattleAttack attack)
    {
        return _currentCommand is { } command && GuestCommand(command) is { } guest
            ? (uint)guest.Statuses
            : _catalog.AddedStatuses[attack.AddedStatus];
    }

    private void FinishBattle()
    {
        if (HasGuests)
        {
            List<BattleGuestResult> results = [];
            foreach (BattleUnit unit in Units.Where(unit => unit.Guest != null))
            {
                int slot = unit.Member!.Slot;
                BattleMemberReward? reward = Rewards.Members.GetValueOrDefault(slot);
                results.Add(new BattleGuestResult(slot, unit.Hp, unit.Mp, unit.GuestExitStatus ?? (BattleCondition)unit.Status, reward?.Experience ?? 0, reward == null ? 0 : Rewards.AbilityPoints));
            }
            foreach ((int slot, BattleMemberReward reward) in _guestProvider!.Settle(results, Rewards.Paid))
            {
                Rewards.UpdateGuest(slot, reward);
                _guests[slot].Stats.Level += reward.Levels;
                _guests[slot].Stats.Experience += reward.Experience;
            }
        }
        Finished = true;
    }
}
