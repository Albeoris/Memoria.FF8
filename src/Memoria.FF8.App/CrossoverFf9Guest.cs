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

    internal CrossoverVisitor Read(int slot)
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
            return CrossoverGuestSpell.FromFf9(action, mask) is { } effect ? new(effect, action.Power) : null;
        }

        SpellTemplate[] catalog = session.Catalog.Menus[member.MenuType].SelectMany(id => session.Catalog.Commands[id].Abilities)
            .Distinct().Select(Describe).OfType<SpellTemplate>().ToArray();
        List<CombatSpell> spells = [];
        List<string> unsupported = [];
        foreach (BattleChoice choice in session.LearnedSpells(member).DistinctBy(choice => choice.Ability))
        {
            string name = session.SpellName(choice.Ability);
            if (Describe(choice.Ability) is { } template)
            {
                spells.Add(CombatSpell.Learn(name, choice.Cost, template, catalog) with
                {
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

    internal void Apply(int slot, int hp, int mp, int experience, int abilityPoints, BattleCondition statuses, BattleCondition transferred)
    {
        PartyMember member = Member(slot);
        if ((uint)hp > member.MaxHp || (uint)mp > member.MaxMp)
        {
            throw new InvalidDataException("The visiting FFIX character's vitals exceed their equipped maximum.");
        }
        member.Hp = hp;
        member.Mp = mp;
        member.Status = (int)(((uint)member.Status & ~(uint)transferred | (uint)(statuses & transferred)) & byte.MaxValue);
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
    internal static CrossoverVisitor FromSeven(CrossoverFf7Guest guest)
    {
        Ff7CharacterState actor = guest.Character;
        Ff7CharacterSheetStats stats = guest.Stats;
        SpellTemplate[] catalog = guest.SpellCatalog.Select(spell => CrossoverGuestSpell.FromFf7(spell.Attack)).OfType<SpellTemplate>().ToArray();
        List<CombatSpell> spells = [];
        List<string> unsupported = [];
        foreach (Ff7BattleSpell spell in guest.Spells)
        {
            string name = guest.SpellName(spell.AttackId);
            if (CrossoverGuestSpell.FromFf7(spell.Attack) is { } effect)
            {
                CombatTargeting targets = Ff7BattleProfile.Targets(spell.Attack.TargetFlags, effect.Effect.Operation == CombatOperation.Revive);
                int uses = stats.GroupTargeting.FirstOrDefault(entry => entry.Command == Ff7BattleCommand.Magic && entry.Ability == spell.AttackId).Uses ?? 0;
                spells.Add(CombatSpell.Learn(name, spell.Attack.CastingCost, effect, catalog) with
                {
                    GroupUses = targets.Scope == TargetScope.SelectableGroup && uses > 0 ? uses : null,
                    Targets = targets.Scope == TargetScope.SelectableGroup && uses == 0 ? targets with { Scope = TargetScope.Single } : targets
                });
            }
            else
            {
                unsupported.Add(name);
            }
        }
        return new(guest.Name, actor.Level, stats.HitPoints, stats.MaximumHitPoints, stats.MagicPoints, stats.MaximumMagicPoints, stats.Strength, Math.Max(1, stats.Attack - stats.Strength), stats.Defense, stats.MagicAttack, stats.MagicDefense, stats.Dexterity, stats.DefensePercent, stats.MagicDefensePercent, stats.Luck, (actor.NativeRecord[32] & 1) == 0, stats.LongRangeAttack, Ff7BattleProfile.Affinities(stats.Equipment), spells, unsupported, stats.AttackPercent);
    }
}
