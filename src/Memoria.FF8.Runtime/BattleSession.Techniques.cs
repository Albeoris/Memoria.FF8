using System.Collections.Immutable;
using Memoria.Battle;
using Memoria.Battle.Profiles;

namespace Memoria.FF8.Runtime;

public sealed partial class BattleCombatant
{
    public int? AirborneTicks { get; internal set; }
    public ImmutableArray<BattleTechnique> Techniques => definition.Techniques;

    public BattleTechnique Technique(int id)
    {
        if ((uint)id >= Techniques.Length)
        {
            throw new InvalidOperationException("The selected technique does not belong to this participant.");
        }
        return Techniques[id];
    }

    internal BattleActionDefinition TechniqueAction(int id)
    {
        BattleTechnique technique = Technique(id);
        CombatContact? contact = technique.Contact;
        SpellEffect effect = contact?.Effect ?? new(CombatOperation.Damage);
        bool physical = contact?.Physical ?? true;
        int power = contact?.Power ?? 0;
        if (physical && effect.Operation == CombatOperation.Damage)
        {
            // A physical contact is expressed relative to the caster's ordinary weapon power.
            power = checked(PhysicalPower * power / 16);
        }
        byte formula = effect.Operation switch
        {
            CombatOperation.FixedDamage => physical ? (byte)1 : (byte)2,
            CombatOperation.Inflict when physical => 1,
            CombatOperation.Damage when physical => contact?.IgnoreDefense == true ? (byte)36 : (byte)1,
            CombatOperation.Damage or CombatOperation.Inflict => contact?.IgnoreDefense == true ? (byte)22 : (byte)2,
            CombatOperation.Heal or CombatOperation.Remove => 3,
            CombatOperation.Revive => power >= 100 ? (byte)6 : (byte)5,
            CombatOperation.CurrentHpFraction => 8,
            CombatOperation.MaximumHpFraction => 20,
            _ => 0
        };
        byte element = Ff8BattleProfile.Elements(effect.Elements);
        ulong flags = Ff8BattleProfile.Conditions.Write(effect.Conditions);
        bool representable = formula != 0 && NativeAttack != null && effect.Incompatibility(Ff8BattleProfile.Profile) == null;
        BattleNativeAction? native = !representable ? null : NativeAttack! with
        {
            Name = technique.Name,
            TargetFlags = Ff8BattleProfile.Targets(technique.Targets, 0),
            AttackType = formula,
            Hit = contact is { AlwaysHits: true } || technique.Damage != null ? byte.MaxValue : (byte)Math.Clamp(contact?.Accuracy ?? 100, 0, byte.MaxValue),
            Critical = 0,
            HitCount = 1,
            Power = (byte)Math.Clamp(power, 0, byte.MaxValue),
            Element = element,
            ElementPercent = element == 0 ? (byte)0 : (byte)100,
            Statuses0 = (byte)flags,
            Statuses1 = (uint)(flags >> 8),
            StatusAttack = (byte)((physical && flags != 0 ? 100 : 0) + Math.Clamp(contact?.Chance ?? 0, 0, 100))
        };
        BattleActionEffect result = effect.Operation switch
        {
            CombatOperation.Revive => BattleActionEffect.Revive,
            CombatOperation.Heal => BattleActionEffect.Heal,
            CombatOperation.Inflict => BattleActionEffect.Status,
            CombatOperation.Remove => BattleActionEffect.RemoveStatus,
            _ => BattleActionEffect.Damage
        };
        return new(BattleAbility.Technique, id, technique.Name, result, power, technique.Targets.Allies, technique.Targets.Scope is TargetScope.Group or TargetScope.Everyone, Available: native != null)
        {
            NativeAction = native
        };
    }
}

public sealed partial class BattleSession
{
    private TechniqueInventory techniqueInventory;
    public ImmutableDictionary<int, int> TechniqueDebits => techniqueInventory.Spent;

    public int TechniqueStock(TechniqueStock stock) => techniqueInventory.Available(stock);

    public string? TechniqueUnavailable(BattleCombatant actor, int id, bool queued = false)
    {
        BattleTechnique technique = actor.Technique(id);
        if (technique.Unavailable(actor.Gauge, techniqueInventory, actor.MagicPoints?.Current ?? 0, GaugeConditions(actor)) is { } reason)
        {
            return reason;
        }
        if (!queued && !technique.InCurrentForm(actor.Gauge, actor.Techniques))
        {
            return "This action has been replaced in the current form.";
        }
        if (technique.Inspect && nativeScannedModels == null)
        {
            return "The current battle has no scan history.";
        }
        if (technique.Theft != CombatTheft.None && !combatants.Any(target => !target.IsPlayer && target.NativeMug != null))
        {
            return "The current enemies have no theft records.";
        }
        if (technique.ConsumesGauge && (definition.NativeLimitsDisabled == true || actor.SourceDefinition.GaugeRules?.Consume == null))
        {
            return "Limit Breaks are disabled in this battle.";
        }
        return actor.TechniqueAction(id).Available ? null : "This action has no compatible combat operation.";
    }

    private TechniqueTarget TechniqueTargetFor(BattleCombatant actor, BattleCombatant target, BattleNativeAction native, int count, int defense)
    {
        CombatCondition conditions = GaugeConditions(target);
        // Mitigation and charge consumption occur after the formula in the host's contact transaction.
        if (native.UsesPhysicalDamageFormula && conditions.HasFlag(CombatCondition.Protect))
        {
            conditions &= ~(CombatCondition.Protect | CombatCondition.Defend);
        }
        else if (native.UsesMagicDamageFormula && (native.AttackFlags & 3) == 1)
        {
            conditions &= ~CombatCondition.Shell;
        }
        return new(defense, GaugeConditions(actor), conditions, () => NextRandomByte() << 8 | NextRandomByte(), count, HasNativeFloat(NativeBattleStatusBits(target)));
    }

    private void ResolveMeal(BattleCombatant actor, BattleCombatant target, TechniqueMeal meal, string name)
    {
        if (target.IsPlayer || target.NativeSpecial is not { } data || !meal.CanSwallow(target.CurrentHp, target.MaximumHp) ||
            PrepareDevourTarget(target, data) is not { Failed: false, DevourOutcome: byte outcome })
        {
            MarkNativeContactFlags(0, 4);
            Log("Miss", actor.Id, target.Id, 0, $"{name}: {target.Name} cannot be eaten.");
            return;
        }
        MarkNativeContactFlags(1, 0);
        CommitNativeSpecialContact(actor, target, name, outcome, eject: true);
    }

    private void AdvanceTechniqueTime()
    {
        foreach (BattleAttackCommand command in actions)
        {
            if (command.Ability != BattleAbility.Technique || GetActor(command.ActorId) is not { AirborneTicks: int ticks } actor || !CanNativeBattleActorAct(actor))
            {
                continue;
            }
            TechniqueJump jump = actor.Technique(command.ActionId).Jump!;
            actor.AirborneTicks = jump.Tick(ref ticks, GaugeConditions(actor)) ? null : ticks;
            if (actor.AirborneTicks == null)
            {
                actor.Atb = 0;
            }
        }
    }

    private void ValidateAirborneActors()
    {
        foreach (BattleCombatant actor in combatants)
        {
            if (actor.AirborneTicks is not int ticks)
            {
                continue;
            }
            BattleAttackCommand[] pending = actions.Where(command => command.ActorId == actor.Id && command.Ability == BattleAbility.Technique).ToArray();
            if (pending.Length != 1 || actor.Technique(pending[0].ActionId).Jump is not { } jump || ticks < 0 || ticks > jump.Duration)
            {
                throw new InvalidDataException("A saved airborne actor requires one matching queued command and a valid duration.");
            }
        }
    }

    public IEnumerable<BattleActionDefinition> TechniqueChoices(BattleCombatant actor)
    {
        for (int id = 0; id < actor.Techniques.Length; id++)
        {
            BattleTechnique technique = actor.Techniques[id];
            if (technique.InCurrentForm(actor.Gauge, actor.Techniques))
            {
                yield return actor.TechniqueAction(id) with { Available = TechniqueUnavailable(actor, id) == null };
            }
        }
    }
}
