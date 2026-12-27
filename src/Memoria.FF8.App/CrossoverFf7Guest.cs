using Memoria.Battle;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

namespace Memoria.FF8;

internal sealed class CrossoverFf7Guest(Ff7Installation installation, Ff7SessionSave save, int character)
{
    private readonly Ff7Session.VisitingCharacter visitor = new(installation, save.Progress, character);

    public Ff7CharacterState Character => visitor.Character;
    public int WeaponModel => visitor.WeaponModel;
    public Ff7CharacterSheetStats Stats => visitor.Stats;
    public string Name { get; } = Ff7CharacterDisplayName.Resolve(save.Progress.Characters, character, installation: installation);
    public IReadOnlyList<Ff7BattleSpell> Spells => visitor.Spells;
    public IEnumerable<Ff7BattleSpell> SpellCatalog => visitor.SpellCatalog;
    public IEnumerable<Ff7BattleSpell> EnemySkills => visitor.EnemySkills();
    public IReadOnlyList<Ff7BattleSummon> Summons => visitor.Summons;
    public Ff7BattlePlayerStats BattleStats => visitor.BattleStats;
    public CombatGaugeRules? LimitRules => visitor.LimitRules();
    public byte LimitGauge => visitor.LimitGauge;
    public bool SpendLimit() => visitor.SpendLimit();
    public void KnockOut() => visitor.KnockOut();
    public void TakeEnemyHit(int damage, int maximumHp) => visitor.TakeEnemyHit(damage, maximumHp);
    public string LimitName(byte attackId) => installation.KernelText.LimitAbilityNames[attackId];

    public IEnumerable<Ff7BattleSpell> Limits()
    {
        if (Stats.LimitTechniques.Count == 0)
        {
            yield break;
        }
        var attacks = Ff7PcExecutableData.LoadBattleLimits(installation);
        foreach (byte technique in Stats.LimitTechniques)
        {
            int index = technique - 0x80;
            if ((uint)index < attacks.Count)
            {
                yield return new Ff7BattleSpell(technique, attacks[index]);
            }
        }
    }

    internal sealed record SpellSource(Ff7BattleCommand Category, string Name, Ff7BattleSpell Spell, int Contacts, Ff7LinkedCommandEffect Link, int GroupUses, int Uses)
    {
        public Ff7BattleAttack Attack => Spell.Attack;
        public CombatTargeting Targets => Ff7BattleProfile.Targets(Attack.TargetFlags, Ff7NativeBattleActionResolver.IsRevival(Attack));
        public int ScaleDamage(int amount, bool quadra, bool grouped) => Math.Sign(amount) * Ff7NativeBattleDamage.LinkedDamage(Math.Abs(amount), quadra, grouped && Targets.Scope == TargetScope.SelectableGroup, false, Spell.MpTurboLevel);
    }

    internal IEnumerable<SpellSource> ReadSpells()
    {
        foreach (Ff7BattleSpell spell in Spells)
        {
            yield return Describe(Ff7BattleCommand.Magic, spell);
        }
        foreach (Ff7BattleSpell spell in EnemySkills)
        {
            yield return Describe(Ff7BattleCommand.EnemySkill, spell);
        }
        foreach (Ff7BattleSummon summon in Summons)
        {
            yield return Describe(Ff7BattleCommand.Summon, new(summon.AttackId, summon.Attack, summon.MpTurboLevel), summon.InitialUses);
        }
    }

    private SpellSource Describe(Ff7BattleCommand category, Ff7BattleSpell spell, int uses = 0)
    {
        Ff7BattleAttack record = spell.Attack;
        int contacts = Ff7BattleSession.ContactCount(category, record);
        int groupUses = Stats.GroupTargeting.FirstOrDefault(entry => entry.Command == category && entry.Ability == spell.AttackId).Uses ?? 0;
        Ff7LinkedCommandEffect link = Ff7NativeLinkedCommandEffects.ActionEntry(Stats.LinkedCommandEffects, (byte)category, spell.AttackId);
        if (record.AdditionalEffect == 0 && record.AdditionalEffectModifier > 0)
        {
            record = record with { AdditionalEffect = byte.MaxValue };
        }
        if (category == Ff7BattleCommand.Summon)
        {
            record = record with { TargetFlags = Ff7BattleProfile.Targets(new CombatTargeting(TargetScope.Group, false, false)) };
        }
        else if ((record.TargetFlags & 8) != 0 && groupUses == 0)
        {
            record = record with { TargetFlags = (byte)(record.TargetFlags & 0xF3) };
        }
        return new(category, SpellName(spell.AttackId), spell with { Attack = record }, contacts, link, groupUses, uses);
    }

    public string CommandName(Ff7BattleCommand command) => Ff7BattleCommandResources.Load(installation).Name((byte)command);
    public string SpellName(byte attackId) => installation.KernelText.SpellNames[attackId];

    public Ff7SessionSave Apply(Ff7SessionSave destination, int hp, int mp, int experience, int abilityPoints, CombatGauge? gauge = null)
    {
        return destination with { Progress = visitor.Settle(destination.Progress, hp, mp, experience, abilityPoints, gauge) };
    }
}
