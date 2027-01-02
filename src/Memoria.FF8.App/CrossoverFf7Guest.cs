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
    public CombatModifiers Modifiers => Ff7NativeBattleDamage.PersistentModifiers(Character.NativeRecord[31]);
    public CombatGaugeRules? LimitRules => visitor.LimitRules();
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

    internal BattleTechnique DescribeLimit(Ff7BattleSpell limit)
    {
        Ff7BattleAttack record = limit.Attack;
        int contacts = Ff7BattleSession.ContactCount(Ff7BattleCommand.Limit, record);
        if (record.AdditionalEffect == 0 && contacts > 0)
        {
            record = record with { AdditionalEffect = byte.MaxValue };
        }
        Ff7BattleDamageAction action = Ff7BattleDamageAction.FromAttack(record);
        CombatContact? contact = Ff7BattleProfile.DescribeContact(action, record, action.NativeElements, record.TargetFlags);
        return new BattleTechnique(LimitName(limit.AttackId), CommandName(Ff7BattleCommand.Limit), contact?.Targets ?? Ff7BattleProfile.Targets(record.TargetFlags))
        {
            SourceId = limit.AttackId,
            Contact = contact,
            Contacts = Math.Max(1, contacts),
            RequiresGauge = true,
            ConsumesGauge = true,
            UnavailableReason = contact is null ? "This Limit requires its own selection or transformation process." : null
        };
    }

    internal sealed record CommandSource(string Name, Ff7BattleDamageAction Action, Ff7LinkedCommandEffect Link, int GroupUses, int Contacts, CombatTargeting Targets, bool Weapon, bool StatusOnly, bool Steal, bool Inspect);

    internal CommandSource DescribeCommand(Ff7BattlePlayerStats player, Ff7BattleCommand command)
    {
        bool weapon = command is Ff7BattleCommand.Attack or Ff7BattleCommand.Deathblow or Ff7BattleCommand.DoubleCut or Ff7BattleCommand.FourCut or Ff7BattleCommand.SlashAll or Ff7BattleCommand.Mug or Ff7BattleCommand.Flash;
        Ff7BattleDamageAction attack = Ff7BattleSession.ReadWeaponCommandDamage(command, player.Attack);
        Ff7LinkedCommandEffect link = Ff7NativeLinkedCommandEffects.ActionEntry(player.LinkedCommandEffects, (byte)command, 0);
        int groupUses = Stats.GroupTargeting.FirstOrDefault(entry => entry.Command == command).Uses ?? 0;
        TargetScope scope = command switch
        {
            Ff7BattleCommand.FourCut => TargetScope.Random,
            Ff7BattleCommand.SlashAll or Ff7BattleCommand.Flash => TargetScope.Group,
            _ => groupUses > 0 ? TargetScope.SelectableGroup : TargetScope.Single
        };
        bool steal = command is Ff7BattleCommand.Steal or Ff7BattleCommand.Mug || link.Effects.HasFlag(Ff7MateriaCommandEffect.Steal);
        return new(CommandName(command), attack, link, groupUses, Ff7BattleSession.ContactCount(command, null), new(scope, false, false), weapon, command == Ff7BattleCommand.Flash, steal, command == Ff7BattleCommand.Sense);
    }

    internal IEnumerable<BattleTechnique> WeaponTechniques()
    {
        Ff7BattlePlayerStats player = BattleStats;
        CombatAffinities equipment = Ff7BattleProfile.Affinities(Stats.Equipment);
        foreach (Ff7BattleCommand command in Stats.GrantedCommands.Select(id => (Ff7BattleCommand)id).Append(Stats.AttackReplacement ?? Ff7BattleCommand.Attack).Distinct())
        {
            if (command is Ff7BattleCommand.Attack or Ff7BattleCommand.Steal or Ff7BattleCommand.Mug or Ff7BattleCommand.EnemySkill)
            {
                continue;
            }
            CommandSource source = DescribeCommand(player, command);
            Ff7MateriaCommandEffect effects = source.Link.Effects;
            SpellEffect effect = source.StatusOnly ? new(CombatOperation.Inflict, Conditions: CombatCondition.Death | equipment.OnHit) : new(CombatOperation.Damage, equipment.Attack, equipment.OnHit);
            yield return new(source.Name, source.Name, source.Targets)
            {
                SourceId = (byte)command,
                Contact = !source.Weapon ? null : new(effect, source.Targets, source.StatusOnly ? 0 : source.Action.Power, source.StatusOnly ? 100 : equipment.OnHitChance)
                {
                    Accuracy = source.Action.Accuracy,
                    ForceCritical = source.Action.ForceCritical,
                    AlwaysHits = source.Action.AlwaysHits,
                    Physical = true,
                    RequiresReach = !source.Action.LongRange
                },
                Contacts = source.Contacts,
                Inspect = source.Inspect,
                Theft = source.Steal ? CombatTheft.Mug : CombatTheft.None,
                FollowWithWeapon = effects.HasFlag(Ff7MateriaCommandEffect.AddedCut),
                AbsorbHp = effects.HasFlag(Ff7MateriaCommandEffect.AbsorbHp) ? (amount, hp) => Ff7NativeBattleActionResolver.LinkedRecovery(effects, amount, hp, 0).Hp : null,
                ScaleDamage = (amount, grouped) => Ff7NativeBattleDamage.LinkedDamage(amount, false, grouped, false, 0),
                UnavailableReason = source.Weapon || source.Inspect ? null : "This command needs a source selection or target record."
            };
        }
    }

    internal sealed record SpellSource(Ff7BattleCommand Category, string Name, Ff7BattleSpell Spell, int Contacts, Ff7LinkedCommandEffect Link, int GroupUses, int Uses)
    {
        public Ff7BattleAttack Attack => Spell.Attack;
        public CombatCastSupply Supply => new(Category == Ff7BattleCommand.Summon && Uses != byte.MaxValue ? Uses : null, Link.QuadraMagicUses, Targets.Scope == TargetScope.SelectableGroup ? GroupUses : null);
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
