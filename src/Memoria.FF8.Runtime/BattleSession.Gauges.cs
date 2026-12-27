using Memoria.Battle;
using Memoria.Battle.Profiles;

namespace Memoria.FF8.Runtime;

public sealed partial class BattleCombatant
{
    public CombatGauge? Gauge { get; private set; }

    internal void RestoreGauge(CombatGauge? value)
    {
        if (value.HasValue && definition.GaugeRules is null)
        {
            throw new InvalidDataException("A saved battle gauge requires its participant's rules.");
        }
        Gauge = value ?? definition.GaugeRules?.Initial;
        if (MagicPoints is { } pool && pool.GaugeActive != (Gauge?.Active == true))
        {
            MagicPoints = pool with { GaugeActive = Gauge?.Active == true };
        }
    }
}

public sealed partial class BattleSession
{
    private static CombatCondition GaugeConditions(BattleCombatant actor)
    {
        return Ff8BattleProfile.Conditions.Read(Ff8BattleProfile.Pack(NativeSavedStatusBits(actor), NativeBattleStatusBits(actor)));
    }

    internal void UpdateDamageGauge(BattleCombatant? source, BattleCombatant target, int damage)
    {
        if (target.Gauge is not { } current || target.SourceDefinition.GaugeRules is not { } rules)
        {
            return;
        }
        if (target.CurrentHp == 0)
        {
            target.RestoreGauge(rules.KnockOut(current));
        }
        else if (damage > 0 && source != null && target.IsPlayer != source.IsPlayer)
        {
            target.RestoreGauge(rules.ReceiveHit(current, GaugeConditions(target), damage, target.MaximumHp, () => NextRandomByte() << 8 | NextRandomByte()));
        }
    }

    private static void CompleteGaugeCommand(BattleCombatant actor, BattleActionPresentation command)
    {
        if (actor.Gauge is { Active: true } current && actor.SourceDefinition.GaugeRules is { } rules)
        {
            actor.RestoreGauge(rules.Spend(current, command.MagicCasts is { IsDefaultOrEmpty: false, Length: 2 }));
        }
    }
}
