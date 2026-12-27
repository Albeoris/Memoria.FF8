using Memoria.Battle;
using Memoria.FF7.Runtime;

namespace Memoria.FF8;

internal sealed record CrossoverVisitor(string Name, int Level, int Hp, int MaxHp, int Mp, int MaxMp, int Strength, int Attack, int Defense, int Magic, int MagicDefense, int Speed, int Evade, int MagicEvade, int Luck, bool BackRow, bool LongRange, CombatAffinities Equipment, IReadOnlyList<CombatSpell> Spells, IReadOnlyList<string> Unsupported, int Accuracy = 100)
{
    internal CombatTheft Theft { get; init; }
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
                Steal = source.Link.Effects.HasFlag(Ff7MateriaCommandEffect.Steal),
                AbsorbHp = source.Link.Effects.HasFlag(Ff7MateriaCommandEffect.AbsorbHp)
                    ? (amount, hp) => Ff7NativeBattleActionResolver.LinkedRecovery(source.Link.Effects, amount, hp, 0).Hp
                    : null,
                Contacts = source.Contacts,
                RepeatUses = source.Link.QuadraMagicUses,
                Repetitions = Math.Max(1, source.Link.QuadraMagicCasts),
                ScaleDamage = source.ScaleDamage
            });
        }
        CombatTheft theft = stats.GrantedCommands.Contains((byte)Ff7BattleCommand.Mug) || stats.AttackReplacement == Ff7BattleCommand.Mug
            ? CombatTheft.Mug : stats.GrantedCommands.Contains((byte)Ff7BattleCommand.Steal) ? CombatTheft.Steal : CombatTheft.None;
        return new(guest.Name, actor.Level, stats.HitPoints, stats.MaximumHitPoints, stats.MagicPoints, stats.MaximumMagicPoints, stats.Strength, Math.Max(1, stats.Attack - stats.Strength), stats.Defense, stats.MagicAttack, stats.MagicDefense, stats.Dexterity, stats.DefensePercent, stats.MagicDefensePercent, stats.Luck, (actor.NativeRecord[32] & 1) == 0, stats.LongRangeAttack, Ff7BattleProfile.Affinities(stats.Equipment), spells, unsupported, stats.AttackPercent) { GaugeRules = guest.LimitRules, Theft = theft };
    }
}
