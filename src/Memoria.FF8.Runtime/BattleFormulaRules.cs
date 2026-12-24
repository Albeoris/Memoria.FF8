using System.Text.Json.Serialization;

namespace Memoria.FF8.Runtime;

public enum BattleExtensionKind
{
    Physical,
    Magic
}

/// <summary>A named operation attached to one or more resolved kernel records.</summary>
public sealed record BattleDamageExtension([property: JsonRequired] string Id, [property: JsonRequired] BattleExtensionKind Kind, [property: JsonRequired] string Expression)
{
    public void Validate()
    {
        if (Id is not { Length: >= 3 and <= 100 } || Id.Split('.').Length < 2 || Id.Split('.').Any(part => part.Length == 0 || !char.IsAsciiLetterLower(part[0]) || part.Any(c => !char.IsAsciiLetterLower(c) && !char.IsAsciiDigit(c) && c != '-')) || !Enum.IsDefined(Kind))
        {
            throw new InvalidDataException("Damage extensions require a qualified lowercase ID and supported damage kind.");
        }
        BattleExpression.Validate(Expression, FormulaInput.Actor | FormulaInput.Target | FormulaInput.Power | FormulaInput.Roll);
    }
}

public sealed record BattleCoverRule([property: JsonRequired] string ChancePercent, [property: JsonRequired] string Damage)
{
    public void Validate()
    {
        BattleExpression.Validate(ChancePercent, FormulaInput.Actor | FormulaInput.Target);
        BattleExpression.Validate(Damage, FormulaInput.Amount);
    }

    internal int Chance(FormulaStats protector, FormulaStats ally)
    {
        return BattleExpression.BasisPoints(ChancePercent, new(protector, ally));
    }
}

public sealed record BattleEvasionRule([property: JsonRequired] string BaseEvasion, bool IgnoreTargetLuck = false)
{
    public void Validate()
    {
        BattleExpression.Validate(BaseEvasion, FormulaInput.Growth);
    }

    internal int Project(int level, int speed, int luck, byte coefficients)
    {
        FormulaStats stats = new(0, 0, level, 0, 0, 0, 0, speed, luck);
        return BattleExpression.Evaluate(BaseEvasion, new(stats, Base: coefficients & 15, Scaling: Math.Max(1, coefficients >> 4)), 255);
    }
}

public sealed record BattlePoisonRule([property: JsonRequired] string ChancePercent, [property: JsonRequired] string Damage)
{
    public void Validate()
    {
        BattleExpression.Validate(ChancePercent, FormulaInput.Target);
        BattleExpression.Validate(Damage, FormulaInput.Target | FormulaInput.Roll);
    }
}

public sealed record RevivalParameters(bool Magic = false, bool Items = false, bool GuardianItems = false)
{
    public void Validate()
    {
        if (!Magic && !Items && !GuardianItems)
        {
            throw new InvalidDataException("Select at least one source for percentage revival.");
        }
    }

    internal static int Restore(int maximum, byte percent, int divisor, bool doubleEffect = false)
    {
        if (percent == 0)
        {
            return Math.Max(1, maximum / (doubleEffect ? 4 : divisor));
        }
        long hp = (long)maximum * Math.Min((int)percent, 100) / 100;
        return (int)Math.Clamp(doubleEffect ? hp * 2 : hp, 1, maximum);
    }
}

public sealed record BattleFormulaRules
{
    public BattleCoverRule? Cover { get; init; }
    public BattleEvasionRule? Evasion { get; init; }
    public BattlePoisonRule? EnemyPoison { get; init; }
    public BattlePoisonRule? PartyPoison { get; init; }
    public string? MissingHpHealing { get; init; }
    public RevivalParameters? Revival { get; init; }

    public void Validate()
    {
        Cover?.Validate();
        Evasion?.Validate();
        EnemyPoison?.Validate();
        PartyPoison?.Validate();
        Revival?.Validate();
        if (MissingHpHealing is not null)
        {
            BattleExpression.Validate(MissingHpHealing, FormulaInput.Actor | FormulaInput.Target | FormulaInput.Power);
        }
    }
}

public sealed partial class BattleSession
{
    private int RevivedHp(BattleNativeAction action, int maximum, bool doubled = false)
    {
        if (action.AttackType == 6)
        {
            return maximum;
        }

        int divisor = definition.Tuning.BattleMinorRevivalDivisor;
        if (action.AttackType == 5 && definition.FormulaRules?.Revival is { } revival)
        {
            if (action.KernelSection == 7 && revival.Items)
            {
                return RevivalParameters.Restore(maximum, action.RawRecord[12], divisor, doubled);
            }
            if (action.KernelSection == 1 && revival.Magic)
            {
                return RevivalParameters.Restore(maximum, action.RawRecord[15], divisor);
            }
        }
        return Math.Max(1, maximum / (doubled ? 4 : divisor));
    }

    private FormulaStats FormulaStatistics(BattleCombatant actor)
    {
        return new(actor.CurrentHp, actor.MaximumHp, actor.Level, EffectiveStat(actor, BattleStatId.Strength), EffectiveStat(actor, BattleStatId.Vitality), actor.Magic, EffectiveStat(actor, BattleStatId.Spirit), actor.Speed, actor.Luck, actor.Spirit);
    }

    private int ExtensionDamage(BattleDamageExtension extension, BattleCombatant actor, BattleCombatant target, int power, int? vitality = null, int? previewRoll = null)
    {
        FormulaStats defense = FormulaStatistics(target);
        if (vitality is int value)
        {
            defense = defense with { Vitality = value };
        }
        int roll = BattleExpression.UsesRoll(extension.Expression) ? previewRoll ?? NextRandomByte() : 0;
        return BattleExpression.Evaluate(extension.Expression, new(FormulaStatistics(actor), defense, roll, power));
    }

    private int MissingHpHealing(BattleCombatant actor, BattleCombatant target, int power)
    {
        int current = ReadNativeRecoverSourceHp(actor);
        if (definition.FormulaRules?.MissingHpHealing is not { } expression)
        {
            return actor.MaximumHp - current;
        }
        return BattleExpression.Evaluate(expression, new(FormulaStatistics(actor) with { Hp = current }, FormulaStatistics(target), Power: power));
    }

    private BattlePoisonRule? PoisonRule(BattleCombatant actor)
    {
        return actor.IsPlayer ? definition.FormulaRules?.PartyPoison : definition.FormulaRules?.EnemyPoison;
    }

    private bool ApplyPoisonAfterAction(BattleCombatant actor)
    {
        BattlePoisonRule? rule = PoisonRule(actor);
        return rule is null || RollBasisPoints(BattleExpression.BasisPoints(rule.ChancePercent, new(Target: FormulaStatistics(actor))));
    }

    private bool RollBasisPoints(int chance)
    {
        return chance >= 10_000 || chance > 0 && NextRandomByte() * 10_000 < chance * 256;
    }

    private int PoisonDamage(BattleCombatant target)
    {
        if (PoisonRule(target) is not { } rule)
        {
            return (NextRandomByte() % 5 + 5) * target.MaximumHp / 100;
        }
        int roll = BattleExpression.UsesRoll(rule.Damage) ? NextRandomByte() : 0;
        return BattleExpression.Evaluate(rule.Damage, new(Target: FormulaStatistics(target), Roll: roll));
    }
}
