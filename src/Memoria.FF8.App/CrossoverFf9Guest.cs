using Memoria.Battle;
using Memoria.FF8.Runtime;
using Memoria.FF9.Formats;
using Memoria.FF9.Resources;
using Memoria.FF9.Runtime;

namespace Memoria.FF8;

internal sealed class CrossoverFf9Guest : IDisposable
{
    private readonly Ff9Resources resources;
    private readonly Ff9Session session;

    internal CrossoverFf9Guest(string? gameDirectory, byte[] payload, LaunchOptions? options = null)
    {
        if (string.IsNullOrWhiteSpace(gameDirectory))
        {
            throw new InvalidOperationException("Select the FFIX installation before using its party in another world.");
        }
        using MemoryStream stream = new(payload, writable: false);
        resources = CrossWorldSession.OpenFf9((options ?? new LaunchOptions()) with { Ff9GameDirectory = gameDirectory }, Ff9Session.ReadSaveLanguage(stream));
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

    internal CrossoverVisitor Read(int slot, bool trance = false, IReadOnlyList<int>? deployedSlots = null)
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

        CombatContact? Contact(int id) => Ff9BattleProfile.DescribeContact(session.Catalog, id);

        SpellTemplate? Describe(int id) => Contact(id) is { } contact ? new(contact.Effect, contact.Power) : null;

        int[] commands = trance ? session.Catalog.TranceMenus[member.MenuType] : session.Catalog.Menus[member.MenuType];
        SpellTemplate[] catalog = commands.SelectMany(id => session.Catalog.Commands[id].Abilities)
            .Distinct().Select(Describe).OfType<SpellTemplate>().ToArray();
        List<CombatSpell> spells = [];
        List<string> unsupported = [];
        foreach (BattleChoice choice in session.LearnedSpells(member, trance).DistinctBy(choice => choice.Ability))
        {
            string name = session.SpellName(choice.Ability);
            if (Ff9Session.IsVisitorTechnique(session.Catalog.Abilities[choice.Ability]))
            {
                continue;
            }
            if (Describe(choice.Ability) is { } template)
            {
                spells.Add(CombatSpell.Learn(name, choice.Cost, template, catalog) with
                {
                    SourceId = choice.Ability,
                    Contact = Contact(choice.Ability),
                    DoubleCast = Ff9Battle.DoubleCast(choice.CommandId),
                    Targets = Ff9BattleProfile.Targets(session.Catalog.Abilities[choice.Ability])
                });
            }
            else
            {
                unsupported.Add(name);
            }
        }
        bool longRange = (weapon.Category & 1) == 0 || member.HasSupport(SupportAbility.LongReach);
        return new(session.CharacterName(member), actor.Level, actor.Hp, actor.MaxHp, actor.Mp, actor.MaxMp, actor.Strength, member.Attack, actor.Defense, actor.Magic, actor.MagicDefense, actor.Dexterity, actor.Evasion, actor.MagicEvasion, actor.Spirit, actor.Row != 0, longRange, equipment, spells, unsupported)
        {
            HealsWithWeapon = actor.HealsWithWeapon,
            Theft = Theft(slot, trance),
            TheftName = session.StealName,
            Techniques = session.VisitorTechniques(member, trance, deployedSlots)
        };
    }

    internal void Spend(IReadOnlyDictionary<int, int> spent) => session.SpendVisitorWeapons(spent);

    internal void Apply(int slot, int hp, int mp, int experience, int abilityPoints, BattleCondition statuses, BattleCondition transferred, CombatGauge? gauge = null, bool expelled = false)
    {
        session.ReturnVisitor(Member(slot), hp, mp, experience, abilityPoints, statuses, transferred, gauge, expelled);
    }

    internal byte[] Capture() => session.Capture();

    public void Dispose()
    {
        resources.Dispose();
    }
}
