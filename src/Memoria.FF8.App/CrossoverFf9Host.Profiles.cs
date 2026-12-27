using Memoria.FF7.Runtime;
using Memoria.FF8.Assets;
using Memoria.FF8.Runtime;
using Memoria.FF9.Formats;
using Memoria.FF9.Runtime;

namespace Memoria.FF8;

internal sealed partial class CrossoverFf9Host
{
    private PartyMember SevenStats(CrossoverFf7Guest member)
    {
        Ff7CharacterSheetStats sheet = member.Stats;
        return new PartyMember
        {
            Hp = sheet.HitPoints,
            MaxHp = sheet.MaximumHitPoints,
            Mp = sheet.MagicPoints,
            MaxMp = sheet.MaximumMagicPoints,
            Level = member.Character.Level,
            Experience = checked((int)member.Character.Experience),
            Dexterity = Limit(0, sheet.Dexterity),
            Strength = Limit(1, sheet.Strength),
            Magic = Limit(2, sheet.MagicAttack),
            Spirit = Limit(3, sheet.Spirit),
            Attack = Math.Max(1, sheet.Attack - sheet.Strength),
            Defense = sheet.Defense,
            Evasion = sheet.DefensePercent,
            MagicDefense = sheet.MagicDefense,
            MagicEvasion = sheet.MagicDefensePercent
        };
    }

    private BattleGuest FromSeven(CrossoverFf7Guest member)
    {
        Ff7CharacterSheetStats sheet = member.Stats;
        Ff7EquipmentEffects equipment = sheet.Equipment;
        PartyMember stats = SevenStats(member);
        stats.Status = (int)CrossoverFf9Affinity.NineStatuses(equipment.InitialStatuses);
        BattleGuestCommand[] commands = member.Spells.Select(spell => SevenSpell(member, spell)).ToArray();
        return new BattleGuest(member.Name, stats, commands)
        {
            Elements = new BattleElementDefense(CrossoverFf9Affinity.NineElements(equipment.NullElements), CrossoverFf9Affinity.NineElements(equipment.AbsorbElements), CrossoverFf9Affinity.NineElements(equipment.HalfElements), CrossoverFf9Affinity.NineElements(equipment.WeakElements)),
            WeaponElements = CrossoverFf9Affinity.NineElements(sheet.WeaponAttackElements),
            WeaponStatuses = (BattleCondition)CrossoverFf9Affinity.NineStatuses(equipment.AttackStatuses),
            WeaponStatusChance = StatusChance(5),
            Accuracy = sheet.AttackPercent,
            LongRange = sheet.LongRangeAttack,
            CanGainExperience = member.Character.Level < 99,
            Immune = (BattleCondition)CrossoverFf9Affinity.NineStatuses(equipment.ImmuneStatuses),
            Permanent = (BattleCondition)CrossoverFf9Affinity.NineStatuses(equipment.PermanentStatuses)
        };
    }

    private PartyMember EightStats(CrossoverFf8BattleKit kit, NativeCharacterVital saved)
    {
        BattlePlayerStats sheet = kit.Stats;
        return new PartyMember
        {
            Hp = Math.Min(kit.HitPoints, kit.MaximumHitPoints),
            MaxHp = kit.MaximumHitPoints,
            Level = kit.Level,
            Experience = checked((int)saved.Experience),
            Status = (int)(CrossoverFf9Affinity.FromEight(saved.Status, 0) & ~BattleCondition.Death),
            Dexterity = Limit(0, sheet.Speed),
            Strength = Limit(1, sheet.Strength),
            Magic = Limit(2, sheet.Magic),
            Spirit = Limit(3, sheet.Spirit),
            Attack = Math.Max(1, (int)kit.Attack.Power),
            Defense = sheet.Vitality,
            Evasion = sheet.Evasion,
            MagicDefense = sheet.Spirit
        };
    }

    private BattleGuest FromEight(string name, CrossoverFf8BattleKit kit)
    {
        BattlePlayerStats sheet = kit.Stats;
        PartyMember stats = EightStats(kit, working!.Records[kit.RecordRow]);
        stats.Status = (int)CrossoverFf9Affinity.FromEight(kit.Statuses.Saved, kit.Statuses.Battle);
        List<BattleGuestCommand> commands = [];
        if (kit.Commands.Contains((byte)2))
        {
            foreach (NativeMagicStock stock in working!.GetMagicInventory(kit.RecordRow))
            {
                if (stock.Count > 0 && kit.Spells.FirstOrDefault(spell => spell.ActionId == stock.SpellId) is { } spell)
                {
                    commands.Add(EightSpell(kit, spell));
                }
            }
        }
        Dictionary<BattleCondition, int> resistances = [];
        BattleCondition immune = 0;
        for (int bit = 0; bit < kit.Statuses.Resistances.Length; bit++)
        {
            ulong mask = 1UL << bit;
            BattleCondition condition = CrossoverFf9Affinity.FromEight((byte)mask, (uint)(mask >> 8));
            int resistance = kit.Statuses.Resistances[bit] - 100;
            if (resistance >= 100)
            {
                immune |= condition;
            }
            else if (resistance > 0 && condition != 0)
            {
                resistances.Add(condition, resistance);
            }
        }
        return new BattleGuest(name, stats, commands)
        {
            CanGainExperience = kit.Level < working!.MaximumCharacterLevel,
            ReadMaximumHp = () => CrossoverGuestRecord.MaximumHitPoints(working!, kit.RecordRow, kit.CharacterId, kit.MaximumHpWeapon),
            Elements = Defense(sheet.ElementDefenses),
            WeaponElements = CrossoverFf9Affinity.NineElements(Ff7GuestBattleElements.ToHost((byte)sheet.ElementAttack)),
            Accuracy = kit.Attack.Hit ?? sheet.Hit,
            WeaponStatuses = CrossoverFf9Affinity.FromEight(kit.Attack.Statuses0, kit.Attack.Statuses1),
            WeaponStatusChance = Math.Clamp(kit.Attack.StatusAttack - 100, 0, 100),
            Immune = immune,
            Resistances = resistances
        };
    }

    private int Limit(int index, int stat) => Math.Clamp(stat, 1, session.Catalog.StatLimits[index]);

    internal static BattleElementDefense Defense(IReadOnlyList<int> values)
    {
        byte immune = 0;
        byte absorb = 0;
        byte half = 0;
        byte weak = 0;
        for (int i = 0; i < values.Count; i++)
        {
            byte origin = checked((byte)(1 << i));
            byte mask = CrossoverFf9Affinity.NineElements(Ff7GuestBattleElements.ToHost(origin));
            int amount = NativeBattleDamage.Element(100, origin, values[i], false, 100);
            if (amount < 0)
            {
                absorb |= mask;
            }
            else if (amount == 0)
            {
                immune |= mask;
            }
            else if (amount < 100)
            {
                half |= mask;
            }
            else if (amount > 100)
            {
                weak |= mask;
            }
        }
        return new BattleElementDefense(immune, absorb, half, weak);
    }
}
