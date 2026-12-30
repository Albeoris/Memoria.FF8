using Memoria.Battle;
using Memoria.FF7.Runtime;

namespace Memoria.FF8;

internal sealed record CrossoverVisitor(string Name, int Level, int Hp, int MaxHp, int Mp, int MaxMp, int Strength, int Attack, int Defense, int Magic, int MagicDefense, int Speed, int Evade, int MagicEvade, int Luck, bool BackRow, bool LongRange, CombatAffinities Equipment, IReadOnlyList<CombatSpell> Spells, IReadOnlyList<string> Unsupported, int Accuracy = 100)
{
    internal IReadOnlyList<BattleTechnique> Techniques { get; init; } = [];
    internal bool HealsWithWeapon { get; init; }
    internal CombatModifiers Modifiers { get; init; }
    internal CombatTheft Theft { get; init; }
    internal string? TheftName { get; init; }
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
            if (source.Contacts <= 0 || Ff7BattleProfile.DescribeSpell(source.Attack) is not { } effect)
            {
                unsupported.Add(source.Name);
                continue;
            }

            spells.Add(CombatSpell.Learn(source.Name, source.Attack.CastingCost, effect, catalog) with
            {
                SourceId = source.Spell.AttackId,
                Contact = Ff7BattleProfile.DescribeContact(Ff7BattleDamageAction.FromAttack(source.Attack), source.Attack, source.Attack.Elements, source.Attack.TargetFlags),
                Targets = source.Targets,
                GroupUses = source.Supply.Groups,
                Uses = source.Supply.Charges,
                Steal = source.Link.Effects.HasFlag(Ff7MateriaCommandEffect.Steal),
                FollowWithWeapon = source.Link.Effects.HasFlag(Ff7MateriaCommandEffect.AddedCut),
                AbsorbHp = source.Link.Effects.HasFlag(Ff7MateriaCommandEffect.AbsorbHp)
                    ? (amount, hp) => Ff7NativeBattleActionResolver.LinkedRecovery(source.Link.Effects, amount, hp, 0).Hp
                    : null,
                Contacts = source.Contacts,
                RepeatUses = source.Supply.Repeats,
                Repetitions = Math.Max(1, source.Link.QuadraMagicCasts),
                ScaleDamage = source.ScaleDamage
            });
        }
        CombatTheft theft = stats.GrantedCommands.Contains((byte)Ff7BattleCommand.Mug) || stats.AttackReplacement == Ff7BattleCommand.Mug
            ? CombatTheft.Mug : stats.GrantedCommands.Contains((byte)Ff7BattleCommand.Steal) ? CombatTheft.Steal : CombatTheft.None;
        return new(guest.Name, actor.Level, stats.HitPoints, stats.MaximumHitPoints, stats.MagicPoints, stats.MaximumMagicPoints, stats.Strength, Math.Max(1, stats.Attack - stats.Strength), stats.Defense, stats.MagicAttack, stats.MagicDefense, stats.Dexterity, stats.DefensePercent, stats.MagicDefensePercent, stats.Luck, (actor.NativeRecord[32] & 1) == 0, stats.LongRangeAttack, Ff7BattleProfile.Affinities(stats.Equipment), spells, unsupported, stats.AttackPercent)
        {
            Modifiers = guest.Modifiers,
            GaugeRules = guest.LimitRules,
            Theft = theft,
            TheftName = theft == CombatTheft.Steal ? guest.CommandName(Ff7BattleCommand.Steal) : null,
            Techniques = [.. guest.Limits().Select(guest.DescribeLimit), .. guest.WeaponTechniques()]
        };
    }
}
