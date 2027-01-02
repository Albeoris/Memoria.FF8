using System.Collections.Immutable;
using Memoria.Battle;
using Memoria.Battle.Profiles;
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

    private BattleGuest FromSeven(int slot, CrossoverFf7Guest member)
    {
        Ff7CharacterSheetStats sheet = member.Stats;
        Ff7EquipmentEffects equipment = sheet.Equipment;
        PartyMember stats = SevenStats(member);
        stats.Status = (int)CrossoverFf9Affinity.NineStatuses(equipment.InitialStatuses);
        List<BattleGuestCommand> commands = [];
        BattleGuestGauge? gauge = null;
        if (member.LimitRules is { } rules)
        {
            gauge = new(rules);
            commands.AddRange(member.Limits().Select(limit => SevenLimit(member, limit, gauge)));
        }
        commands.AddRange(member.ReadSpells().Select(spell => SevenSpell(member, spell)));
        Ff7BattlePlayerStats player = member.BattleStats;
        foreach (byte grant in sheet.GrantedCommands.Distinct())
        {
            Ff7BattleCommand granted = (Ff7BattleCommand)grant;
            if (granted != Ff7BattleCommand.EnemySkill && granted != sheet.AttackReplacement)
            {
                commands.Add(SevenCommand(member, player, granted));
            }
        }
        Ff7BattleCommand primary = sheet.AttackReplacement ?? Ff7BattleCommand.Attack;
        Ff7LinkedCommandEffect link = Ff7NativeLinkedCommandEffects.ActionEntry(player.LinkedCommandEffects, (byte)primary, 0);
        return new BattleGuest(Name(slot)!, stats, commands)
        {
            WeaponCommand = primary == Ff7BattleCommand.Attack && link.Effects == 0 ? null : SevenCommand(member, player, primary),
            Modifiers = member.Modifiers,
            Gauge = gauge,
            Elements = new BattleElementDefense(CrossoverFf9Affinity.NineElements(equipment.NullElements), CrossoverFf9Affinity.NineElements(equipment.AbsorbElements), CrossoverFf9Affinity.NineElements(equipment.HalfElements), CrossoverFf9Affinity.NineElements(equipment.WeakElements)),
            WeaponElements = CrossoverFf9Affinity.NineElements(sheet.WeaponAttackElements),
            WeaponStatuses = (BattleCondition)CrossoverFf9Affinity.NineStatuses(equipment.AttackStatuses),
            WeaponStatusChance = Ff7BattleProfile.StatusChance(Ff7BattleProfile.AddedEffectChance),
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

    private BattleGuest FromEight(int slot, CrossoverFf8BattleKit kit, BattleAssets? resources, FF9.Resources.BattleResources? scene = null, BattlePattern? formation = null)
    {
        BattlePlayerStats sheet = kit.Stats;
        PartyMember stats = EightStats(kit, working!.Records[kit.RecordRow]);
        stats.Status = (int)CrossoverFf9Affinity.FromEight(kit.Statuses.Saved, kit.Statuses.Battle);
        List<BattleGuestCommand> commands = [];
        Action<BattleGuestSelection, int>? ready = null;
        if (resources != null)
        {
            NativePocketStationState? pocket = document!.Progression?.Collections.PocketStation is { } saved
                ? new(NativeInputConfiguration.OriginalInitHash, saved.Values) { ChocoboName = saved.ChocoboName }
                : null;
            CrossoverGuardianDamageLimits? limits = appearance!.Ff8Host?.GuardianRules is { } rules && (rules.DefaultSummonDamageLimit != null || rules.SummonDamageLimits.Count != 0)
                ? new(rules.DefaultSummonDamageLimit, rules.SummonDamageLimits.ToImmutableDictionary())
                : null;
            foreach (CrossoverGuestAbility ability in CrossoverGuestAbilityCatalog.Read(resources, working!, kit, null, 0, DrawPolicy, limits, pocket))
            {
                if (ability.Command != 6 || scene == null)
                {
                    commands.Add(EightAbility(kit, ability, resources));
                }
            }
            if (scene != null && formation != null)
            {
                AddDrawCommands(commands, kit, resources, scene, formation);
                ready = AddLimits(commands, kit, resources, scene.Id);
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
                resistances[condition] = Math.Max(resistances.GetValueOrDefault(condition), resistance);
            }
        }
        return new BattleGuest(Name(slot)!, stats, commands)
        {
            CanGainExperience = kit.Level < working!.MaximumCharacterLevel,
            SeparateAbilityPointRecipients = true,
            Ready = ready,
            Reproject = () => FromEight(slot, eight[slot], null) with { Ready = ready },
            Elements = Defense(sheet.ElementDefenses),
            ElementPercent = (element, status, magic) => ElementPercent(sheet.ElementDefenses, element, status, kit.ElementRule, magic),
            WeaponElements = Ff9BattleProfile.Elements(Ff8BattleProfile.Elements(kit.ElementRule.Select((byte)sheet.ElementAttack))),
            WeaponElementPercent = kit.Attack.ElementPercent,
            Accuracy = kit.Attack.Hit ?? sheet.Hit,
            WeaponStatuses = CrossoverFf9Affinity.FromEight(kit.Attack.Statuses0, kit.Attack.Statuses1),
            WeaponStatusChance = Math.Clamp(kit.Attack.StatusAttack - 100, 0, 100),
            Immune = immune,
            Resistances = resistances
        };
    }

    private int Limit(int index, int stat) => Math.Clamp(stat, 1, session.Catalog.StatLimits[index]);

    internal static int? ElementPercent(ReadOnlySpan<int> values, int element, BattleCondition status, Ff8ElementRule rule = default, bool magic = false)
    {
        CombatElement kind = Ff9BattleProfile.Elements(checked((byte)element));
        byte origin = Ff8BattleProfile.Elements(kind);
        if (origin == 0 || Ff9BattleProfile.Elements(Ff8BattleProfile.Elements(origin)) != element || (origin >> values.Length) != 0)
        {
            return null;
        }
        int resistance = rule.Defense(values, origin, status.HasFlag(BattleCondition.Zombie), magic);
        return NativeBattleDamage.Element(100, origin, resistance, false, 100);
    }

    internal static BattleElementDefense Defense(IReadOnlyList<int> values)
    {
        byte immune = 0;
        byte absorb = 0;
        byte half = 0;
        byte weak = 0;
        for (int i = 0; i < values.Count; i++)
        {
            byte origin = checked((byte)(1 << i));
            byte mask = Ff9BattleProfile.Elements(Ff8BattleProfile.Elements(origin));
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
