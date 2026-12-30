using System.Buffers.Binary;
using Memoria.FF9.Formats;
using Memoria.FF9.Resources;

namespace Memoria.FF9.Runtime;

public sealed record BattleMemberReward(int Experience, int Levels, int[] Mastered)
{
    public int[] MasteryTicks { get; init; } = [];
}

/// <summary>Bonuses registered during a fight, before the result script decides the payout.</summary>
public sealed partial class BattleRewards
{
    private const int ResultItemLimit = 6;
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
    public int ExperienceShare { get; private set; }
    public int StartingGil { get; private set; }
    public int CreditedGil { get; private set; }
    public int OverflowGroups { get; private set; }
    public bool ItemOverflow => OverflowGroups > 0;
    public int? AwardedCard { get; private set; }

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

    internal static BattleRewards PayEscapeGil(GameProgress progress, IReadOnlyList<BattleUnit> units, int amount)
    {
        BattleRewards rewards = new() { Gil = amount };
        rewards.CreditGil(progress, units);
        rewards.Paid = true;
        return rewards;
    }

    private void CreditGil(GameProgress progress, IReadOnlyList<BattleUnit> units)
    {
        if (units.Any(unit => unit.Member?.HasSupport(SupportAbility.Millionaire) == true))
        {
            Gil += Gil / 2;
        }
        StartingGil = progress.Gil;
        progress.ChangeGil(Gil);
        CreditedGil = progress.Gil - StartingGil;
    }

    internal void Pay(GameProgress progress, PartyCatalog catalog, IReadOnlyList<BattleUnit> units, byte[] globals)
    {
        if (Paid)
        {
            throw new InvalidOperationException("The battle rewards have already been applied.");
        }

        BattleUnit[] eligible = units.Where(unit => unit.Member is { } member && Eligible(member, unit.Expelled)).ToArray();
        int recipients = eligible.Count(unit => unit.Guest?.CanGainExperience ?? unit.Member!.Experience < 9999999);
        ExperienceShare = recipients > 0 ? Experience / recipients : 0;
        foreach (BattleUnit unit in eligible)
        {
            PartyMember member = unit.Member!;
            BattleMemberReward reward = unit.Guest is { } guest
                ? new BattleMemberReward(guest.CanGainExperience ? ExperienceShare : 0, 0, [])
                : Award(member, catalog, globals, ExperienceShare, AbilityPoints);
            _members.Add(member.Slot, reward);
        }

        CreditGil(progress, units);
        Dictionary<int, int> quantities = [];
        for (int i = 0; i < _items.Count; i++)
        {
            int id = _items[i];
            // Both the result list and inventory stop at the first new stack that does not fit.
            if (!quantities.TryGetValue(id, out int count) && quantities.Count == ResultItemLimit)
            {
                _items.RemoveRange(i, _items.Count - i);
                break;
            }
            quantities[id] = count + 1;
        }
        foreach ((int id, int quantity) in quantities)
        {
            int before = progress.ItemCount(id);
            progress.AddItem(id, quantity);
            if (progress.ItemCount(id) - before < quantity)
            {
                OverflowGroups++;
            }
        }

        if (Card is int card && progress.Cards.Count < 100)
        {
            progress.AddItem(512 + card, 1);
            AwardedCard = card;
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

        List<int> masteryTicks = [];
        int[] mastered = member.UsesAbilityPoints ? AwardAbilities(member, catalog, abilityPoints, masteryTicks) : [];
        return new BattleMemberReward(member.Experience - previousExperience, member.Level - previousLevel, mastered) { MasteryTicks = masteryTicks.ToArray() };
    }

    internal void UpdateGuest(int slot, BattleMemberReward reward)
    {
        if (_members.ContainsKey(slot))
        {
            _members[slot] = reward;
        }
    }

    private static int[] AwardAbilities(PartyMember member, PartyCatalog catalog, int abilityPoints, List<int> masteryTicks)
    {
        List<int> mastered = [];
        long points = member.HasSupport(SupportAbility.AbilityUp) ? 2L * abilityPoints : abilityPoints;
        PartyAbility[] skills = catalog.Learnable[member.MenuType];
        int[] taught = member.Equipment
            .Where(item => item != byte.MaxValue)
            .SelectMany(item => catalog.Items[item].Abilities)
            .Select(id => member.AbilityIndex(catalog, id))
            .Where(index => index >= 0)
            .ToArray();
        // The copy that supplies the last point determines the order of notices on that tick.
        for (int tick = 1; tick <= points; tick++)
        {
            bool advanced = false;
            foreach (int index in taught)
            {
                PartyAbility skill = skills[index];
                if (member.AbilityPoints[index] >= skill.MaxAp)
                {
                    continue;
                }
                advanced = true;
                member.AbilityPoints[index]++;
                if (member.AbilityPoints[index] == skill.MaxAp)
                {
                    mastered.Add(skill.Id);
                    masteryTicks.Add(tick);
                }
            }
            if (!advanced)
            {
                break;
            }
        }
        return mastered.ToArray();
    }
}
