using System.Buffers.Binary;
using Memoria.FF9.Formats;
using Memoria.FF9.Resources;

namespace Memoria.FF9.Runtime;

public sealed record BattleMemberReward(int Experience, int Levels, int[] Mastered);

/// <summary>Bonuses registered during a fight, before the result script decides the payout.</summary>
public sealed partial class BattleRewards
{
    private readonly HashSet<(BattleMonster Monster, int Slot)> _taken = [];
    private readonly List<int> _items = [];
    private readonly Dictionary<int, BattleMemberReward> _members = [];

    public BattleRewards()
    {
        Items = _items.AsReadOnly();
    }

    public int Gil { get; private set; }
    public int Experience { get; private set; }
    public int AbilityPoints { get; internal set; }
    public int? Card { get; private set; }
    public IReadOnlyList<int> Items { get; }
    public IReadOnlyDictionary<int, BattleMemberReward> Members => _members;
    public bool Paid { get; private set; }

    internal void Register(BattleMonster monster, GameplayRandom random)
    {
        Gil += monster.Gil;
        Experience += monster.Experience;
        // Slots 1–3 are shared by all copies of the monster type. The original
        // rolls before testing whether a slot is empty or has already dropped.
        if (_items.Count < 16)
        {
            for (int slot = 3; slot >= 1; slot--)
            {
                int chance = slot switch
                {
                    3 => 1,
                    2 => 32,
                    _ => 96
                };
                if (random.Byte() < chance && monster.DropItems[slot] != byte.MaxValue && _taken.Add((monster, slot)))
                {
                    _items.Add(monster.DropItems[slot]);
                    break;
                }
            }

            if (monster.DropItems[0] != byte.MaxValue && _items.Count < 16)
            {
                _items.Add(monster.DropItems[0]);
            }
        }

        if (Card == null && monster.Card < 100 && random.Byte() < 32)
        {
            Card = monster.Card;
        }
    }

    internal void Pay(GameProgress progress, PartyCatalog catalog, IReadOnlyList<BattleUnit> units, byte[] globals)
    {
        if (Paid)
        {
            throw new InvalidOperationException("The battle rewards have already been applied.");
        }

        BattleUnit[] eligible = units.Where(unit => unit.Member is { } member && Eligible(member, unit.Expelled)).ToArray();
        int recipients = eligible.Count(unit => unit.Guest?.CanGainExperience ?? unit.Member!.Experience < 9999999);
        int share = recipients > 0 ? Experience / recipients : 0;
        if (units.Any(unit => unit.Member?.HasSupport(SupportAbility.Millionaire) == true))
        {
            Gil += Gil / 2;
        }
        foreach (BattleUnit unit in eligible)
        {
            PartyMember member = unit.Member!;
            BattleMemberReward reward = unit.Guest is { } guest
                ? new BattleMemberReward(guest.CanGainExperience ? share : 0, 0, [])
                : Award(member, catalog, globals, share, AbilityPoints);
            _members.Add(member.Slot, reward);
        }

        progress.ChangeGil(Gil);
        foreach (int id in _items)
        {
            progress.AddItem(id, 1);
        }

        if (Card is int card)
        {
            progress.AddItem(512 + card, 1);
        }

        Paid = true;
    }

    internal static bool Eligible(PartyMember member, bool expelled)
    {
        return !expelled && member.Hp > 0 && ((BattleCondition)member.Status & (BattleCondition.Petrify | BattleCondition.Virus | BattleCondition.Zombie)) == 0;
    }

    internal static BattleMemberReward Award(PartyMember member, PartyCatalog catalog, byte[] globals, int experience, int abilityPoints)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(experience);
        ArgumentOutOfRangeException.ThrowIfNegative(abilityPoints);
        int previousExperience = member.Experience;
        int previousLevel = member.Level;
        long amount = member.HasSupport(SupportAbility.LevelUp) ? (long)experience + experience / 2 : experience;
        member.Experience = (int)Math.Min(9999999, member.Experience + amount);
        while (member.Level < catalog.Levels.Length && member.Experience >= catalog.Experience[member.Level])
        {
            member.LevelUp(catalog, BinaryPrimitives.ReadUInt16LittleEndian(globals));
        }

        int[] mastered = member.UsesAbilityPoints ? AwardAbilities(member, catalog, abilityPoints) : [];
        return new BattleMemberReward(member.Experience - previousExperience, member.Level - previousLevel, mastered);
    }

    internal void UpdateGuest(int slot, BattleMemberReward reward)
    {
        if (_members.ContainsKey(slot))
        {
            _members[slot] = reward;
        }
    }

    private static int[] AwardAbilities(PartyMember member, PartyCatalog catalog, int abilityPoints)
    {
        List<int> mastered = [];
        long points = member.HasSupport(SupportAbility.AbilityUp) ? 2L * abilityPoints : abilityPoints;
        PartyAbility[] skills = catalog.Learnable[member.MenuType];
        foreach (int item in member.Equipment)
        {
            if (item == byte.MaxValue)
            {
                continue;
            }

            foreach (int ability in catalog.Items[item].Abilities)
            {
                int index = member.AbilityIndex(catalog, ability);
                if (index >= 0 && skills[index].MaxAp > member.AbilityPoints[index])
                {
                    member.AbilityPoints[index] = (int)Math.Min(skills[index].MaxAp, member.AbilityPoints[index] + points);
                    if (member.AbilityPoints[index] == skills[index].MaxAp)
                    {
                        mastered.Add(ability);
                    }
                }
            }
        }
        return mastered.ToArray();
    }
}
