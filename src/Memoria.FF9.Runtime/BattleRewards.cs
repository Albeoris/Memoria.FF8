using System.Buffers.Binary;
using Memoria.FF9.Formats;
using Memoria.FF9.Resources;

namespace Memoria.FF9.Runtime;

/// <summary>Bonuses registered during a fight, before the result script decides the payout.</summary>
public sealed class BattleRewards
{
    private readonly HashSet<(BattleMonster Monster, int Slot)> _taken = [];
    private readonly List<int> _items = [];

    public BattleRewards()
    {
        Items = _items.AsReadOnly();
    }

    public int Gil { get; private set; }
    public int Experience { get; private set; }
    public int AbilityPoints { get; internal set; }
    public int? Card { get; private set; }
    public IReadOnlyList<int> Items { get; }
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

        PartyMember[] eligible = units.Select(unit => unit.Member).OfType<PartyMember>().Where(member => member.Hp > 0 && (member.Status & 0x45) == 0).ToArray();
        int recipients = eligible.Count(member => member.Experience < 9999999);
        int share = recipients > 0 ? Experience / recipients : 0;
        foreach (PartyMember member in eligible)
        {
            int before = member.Level;
            member.Experience = Math.Min(9999999, member.Experience + share);
            while (member.Level < catalog.Levels.Length && member.Experience >= catalog.Experience[member.Level])
            {
                member.Level++;
            }

            if ((member.Category & 16) == 0 && member.MenuType < 8)
            {
                AwardAbilities(member, catalog);
            }

            if (before != member.Level)
            {
                member.Update(catalog, initialize: false, rebuild: true, BinaryPrimitives.ReadUInt16LittleEndian(globals));
            }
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

    private void AwardAbilities(PartyMember member, PartyCatalog catalog)
    {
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
                    member.AbilityPoints[index] = Math.Min(skills[index].MaxAp, member.AbilityPoints[index] + AbilityPoints);
                }
            }
        }
    }
}
