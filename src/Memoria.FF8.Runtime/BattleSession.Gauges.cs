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
        CombatCondition conditions = Ff8BattleProfile.Conditions.Read(Ff8BattleProfile.Pack(NativeSavedStatusBits(actor), NativeBattleStatusBits(actor)));
        return actor.Gauge?.Active == true ? conditions | actor.SourceDefinition.GaugeRules!.ActiveCondition : conditions;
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

    private void CompleteGaugeCommand(BattleCombatant actor, BattleActionPresentation command, int completed = 1)
    {
        if (command.Ability == BattleAbility.Technique)
        {
            BattleTechnique technique = actor.Technique(command.ActionId);
            if (technique.Stock is { } stock)
            {
                techniqueInventory = techniqueInventory.Spend(stock);
            }
            if (technique.Cost != 0)
            {
                actor.SpendTechniquePoints(technique.Cost);
            }
            if (technique.ConsumesGauge)
            {
                actor.RestoreGauge(actor.SourceDefinition.GaugeRules!.Consume!(actor.Gauge!.Value));
                return;
            }
        }
        if (actor.Gauge is { Active: true } current && actor.SourceDefinition.GaugeRules is { } rules)
        {
            bool paired = command.MagicCasts is { IsDefaultOrEmpty: false, Length: 2 } && actor.MagicPoints?.CanPair(command.ActionId) == true;
            for (int cast = 0; cast < completed && current.Active; cast++)
            {
                current = rules.Spend(current, paired);
            }
            actor.RestoreGauge(current);
        }
    }
}
