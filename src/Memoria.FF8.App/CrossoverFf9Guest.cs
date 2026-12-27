using Memoria.Battle;
using Memoria.FF7.Runtime;
using Memoria.FF9.Formats;
using Memoria.FF9.Resources;
using Memoria.FF9.Runtime;

namespace Memoria.FF8;

internal sealed class CrossoverFf9Guest : IDisposable
{
    private readonly Ff9Resources resources;
    private readonly Ff9Session session;

    internal CrossoverFf9Guest(string? gameDirectory, byte[] payload)
    {
        if (string.IsNullOrWhiteSpace(gameDirectory))
        {
            throw new InvalidOperationException("Select the FFIX installation before using its party in another world.");
        }
        using MemoryStream stream = new(payload, writable: false);
        resources = new(gameDirectory, Ff9Session.ReadSaveLanguage(stream));
        try
        {
            session = Ff9Session.Restore(resources, payload, retainEffectGraphics: false);
            if (session.Battle is not null)
            {
                throw new InvalidOperationException("A visiting party cannot leave an active FFIX battle.");
            }
        }
        catch
        {
            resources.Dispose();
            throw;
        }
    }

    internal Ff9Resources Resources => resources;
    internal Ff9Session Session => session;

    internal PartyMember Member(int slot)
    {
        PartyMember[] members = session.Progress.Party.Members;
        if ((uint)slot >= members.Length || members[slot].Slot != slot)
        {
            throw new InvalidDataException("The selected FFIX party record is missing.");
        }
        return members[slot];
    }

    internal CombatGaugeRules? Trance(int slot) => session.Trance(Member(slot));

    internal CombatTheft Theft(int slot, bool trance)
    {
        PartyMember member = Member(slot);
        if (!session.CanSteal(member, trance))
        {
            return CombatTheft.None;
        }
        return member.HasSupport(SupportAbility.Mug) ? CombatTheft.Mug : CombatTheft.Steal;
    }

    internal CrossoverVisitor Read(int slot, bool trance = false)
    {
        PartyMember member = Member(slot);
        BattleUnit actor = session.CreateVisitor(member);
        ItemWeapon weapon = actor.Weapon ?? throw new InvalidDataException("The FFIX visitor has no weapon.");
        BattleElementDefense defense = actor.Elements;
        uint weaponStatus = member.HasSupport(SupportAbility.AddStatus) ? session.Catalog.AddedStatuses[weapon.AddedStatus] : 0;
        ConditionMap conditions = Ff9BattleProfile.Conditions;
        CombatAffinities equipment = new(Ff9BattleProfile.Elements(checked((byte)weapon.Element)), Ff9BattleProfile.Elements(defense.Weak), Ff9BattleProfile.Elements(defense.Half), Ff9BattleProfile.Elements(defense.Immune), Ff9BattleProfile.Elements(defense.Absorb),
            conditions.Read(weaponStatus), conditions.Read(actor.ImmuneStatuses), conditions.Read(actor.Status), conditions.Read(actor.PermanentStatuses))
        {
            OnHitChance = weaponStatus != 0 ? Math.Clamp((int)weapon.Rate, 0, 100) : 0
        };

        SpellTemplate? Describe(int id)
        {
            BattleAttack action = session.Catalog.Abilities[id];
            uint mask = action.AddedStatus < session.Catalog.AddedStatuses.Length ? session.Catalog.AddedStatuses[action.AddedStatus] : 0;
            if (action.Cursor is 9 or 10 or 14 or 15)
            {
                return null;
            }
            return Ff9BattleProfile.DescribeSpell(action, mask) is { } effect ? new(effect, action.Power) : null;
        }

        int[] commands = trance ? session.Catalog.TranceMenus[member.MenuType] : session.Catalog.Menus[member.MenuType];
        SpellTemplate[] catalog = commands.SelectMany(id => session.Catalog.Commands[id].Abilities)
            .Distinct().Select(Describe).OfType<SpellTemplate>().ToArray();
        List<CombatSpell> spells = [];
        List<string> unsupported = [];
        foreach (BattleChoice choice in session.LearnedSpells(member, trance).DistinctBy(choice => choice.Ability))
        {
            string name = session.SpellName(choice.Ability);
            if (Describe(choice.Ability) is { } template)
            {
                spells.Add(CombatSpell.Learn(name, choice.Cost, template, catalog) with
                {
                    SourceId = choice.Ability,
                    DoubleCast = Ff9Battle.DoubleCast(choice.CommandId),
                    Targets = Ff9BattleProfile.Targets(session.Catalog.Abilities[choice.Ability])
                });
            }
            else
            {
                unsupported.Add(name);
            }
        }
        return new(session.CharacterName(member), actor.Level, actor.Hp, actor.MaxHp, actor.Mp, actor.MaxMp, actor.Strength, member.Attack, actor.Defense, actor.Magic, actor.MagicDefense, actor.Dexterity, actor.Evasion, actor.MagicEvasion, actor.Spirit, actor.Row != 0, (weapon.Category & 1) == 0, equipment, spells, unsupported);
    }

    internal void Apply(int slot, int hp, int mp, int experience, int abilityPoints, BattleCondition statuses, BattleCondition transferred, CombatGauge? gauge = null)
    {
        PartyMember member = Member(slot);
        if ((uint)hp > member.MaxHp || (uint)mp > member.MaxMp)
        {
            throw new InvalidDataException("The visiting FFIX character's vitals exceed their equipped maximum.");
        }
        member.Hp = hp;
        member.Mp = mp;
        member.Status = member.HasSupport(SupportAbility.GuardianMog) ? 0 : (int)(((uint)member.Status & ~(uint)transferred | (uint)(statuses & transferred)) & byte.MaxValue);
        if (gauge.HasValue && Trance(slot) is { } rules)
        {
            member.Trance = rules.Exit(gauge.Value);
        }
        if (hp > 0 && ((BattleCondition)member.Status & (BattleCondition.Petrify | BattleCondition.Virus | BattleCondition.Zombie)) == 0 && (experience > 0 || abilityPoints > 0))
        {
            session.Award(member, experience, abilityPoints);
        }
    }

    internal byte[] Capture() => session.Capture();

    public void Dispose()
    {
        resources.Dispose();
    }
}

internal sealed record CrossoverVisitor(string Name, int Level, int Hp, int MaxHp, int Mp, int MaxMp, int Strength, int Attack, int Defense, int Magic, int MagicDefense, int Speed, int Evade, int MagicEvade, int Luck, bool BackRow, bool LongRange, CombatAffinities Equipment, IReadOnlyList<CombatSpell> Spells, IReadOnlyList<string> Unsupported, int Accuracy = 100)
{
    internal CombatGaugeRules? GaugeRules { get; init; }

    internal static CrossoverVisitor FromSeven(CrossoverFf7Guest guest)
    {
        Ff7CharacterState actor = guest.Character;
        Ff7CharacterSheetStats stats = guest.Stats;
        SpellTemplate[] catalog = guest.SpellCatalog.Select(spell => Ff7BattleProfile.DescribeSpell(spell.Attack)).OfType<SpellTemplate>().ToArray();
        List<CombatSpell> spells = [];
        List<string> unsupported = [];
        foreach (CrossoverFf7Guest.SpellSource source in guest.ReadSpells())
        {
            if (source.Contacts <= 0 || Ff7BattleProfile.DescribeSpell(source.Attack) is not { } effect || source.Targets.Scope == TargetScope.Random)
            {
                unsupported.Add(source.Name);
                continue;
            }

            spells.Add(CombatSpell.Learn(source.Name, source.Attack.CastingCost, effect, catalog) with
            {
                Targets = source.Targets,
                GroupUses = source.Targets.Scope == TargetScope.SelectableGroup ? source.GroupUses : null,
                Uses = source.Category == Ff7BattleCommand.Summon && source.Uses != byte.MaxValue ? source.Uses : null,
                Contacts = source.Contacts,
                RepeatUses = source.Link.QuadraMagicUses,
                Repetitions = Math.Max(1, source.Link.QuadraMagicCasts),
                ScaleDamage = source.ScaleDamage
            });
        }
        return new(guest.Name, actor.Level, stats.HitPoints, stats.MaximumHitPoints, stats.MagicPoints, stats.MaximumMagicPoints, stats.Strength, Math.Max(1, stats.Attack - stats.Strength), stats.Defense, stats.MagicAttack, stats.MagicDefense, stats.Dexterity, stats.DefensePercent, stats.MagicDefensePercent, stats.Luck, (actor.NativeRecord[32] & 1) == 0, stats.LongRangeAttack, Ff7BattleProfile.Affinities(stats.Equipment), spells, unsupported, stats.AttackPercent) { GaugeRules = guest.LimitRules };
    }
}
