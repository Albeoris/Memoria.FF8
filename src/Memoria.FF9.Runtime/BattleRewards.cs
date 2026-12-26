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

        PartyMember[] eligible = units.Where(unit => !unit.Expelled).Select(unit => unit.Member).OfType<PartyMember>().Where(member => member.Hp > 0 && (member.Status & 0x45) == 0).ToArray();
        int recipients = eligible.Count(member => member.Experience < 9999999);
        int share = recipients > 0 ? Experience / recipients : 0;
        if (units.Any(unit => unit.Member?.HasSupport(SupportAbility.Millionaire) == true))
        {
            Gil += Gil / 2;
        }
        foreach (PartyMember member in eligible)
        {
            int previousExperience = member.Experience;
            int previousLevel = member.Level;
            int amount = member.HasSupport(SupportAbility.LevelUp) ? share + share / 2 : share;
            member.Experience = Math.Min(9999999, member.Experience + amount);
            while (member.Level < catalog.Levels.Length && member.Experience >= catalog.Experience[member.Level])
            {
                member.LevelUp(catalog, BinaryPrimitives.ReadUInt16LittleEndian(globals));
            }

            int[] mastered = (member.Category & 16) == 0 && member.MenuType < 8 ? AwardAbilities(member, catalog) : [];
            _members.Add(member.Slot, new BattleMemberReward(member.Experience - previousExperience, member.Level - previousLevel, mastered));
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

    private int[] AwardAbilities(PartyMember member, PartyCatalog catalog)
    {
        List<int> mastered = [];
        int points = member.HasSupport(SupportAbility.AbilityUp) ? 2 * AbilityPoints : AbilityPoints;
        PartyAbility[] skills = catalog.Learnable[member.MenuType];
        foreach (int item in member.Equipment)
        {
            if (item == byte.MaxValue)
            {
                continue;
            }

            foreach (int ability in catalog.Items[item].Abilities)
            {
                if (ability == 0)
                {
                    continue;
                }

                int index = Array.FindIndex(skills, skill => skill.Id == ability);
                if (index >= 0 && skills[index].MaxAp > member.AbilityPoints[index])
                {
                    member.AbilityPoints[index] = Math.Min(skills[index].MaxAp, member.AbilityPoints[index] + points);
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
