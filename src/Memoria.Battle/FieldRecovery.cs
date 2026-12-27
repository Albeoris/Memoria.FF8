namespace Memoria.Battle;

/// <summary>A single target offered by its owning game's field menu. No character, item, spell or status IDs cross worlds.</summary>
public readonly record struct RecoveryTarget(int Hp, int MaxHp, int Mp, int MaxMp, int Spirit, bool Available = true, CombatCondition Conditions = CombatCondition.None)
{
    internal const CombatCondition Blocking = CombatCondition.Zombie | CombatCondition.Petrify;
    public bool CanRecover => Available && Hp > 0 && (Conditions & Blocking) == 0;
    public bool CanRevive => Available && Hp == 0 && (Conditions & Blocking) == 0;
    public bool MissingHp => CanRecover && Hp < MaxHp;
    public bool MissingMp => CanRecover && Mp < MaxMp;
}

/// <summary>One staged native recovery. The caller publishes the cost and both owners together.</summary>
public sealed class FieldRecovery
{
    public FieldRecovery(RecoveryTarget target)
    {
        if (target.MaxHp <= 0 || target.Hp < 0 || target.Hp > target.MaxHp || target.Mp < 0 || target.Mp > target.MaxMp || target.Spirit < 0)
        {
            throw new InvalidDataException("A recovery target requires exact current and maximum vitals.");
        }
        Target = target;
    }

    public RecoveryTarget Target { get; }
    public RecoveryTarget? Result { get; private set; }

    public CombatCondition Cleared => Result is { } next ? Target.Conditions & ~next.Conditions : CombatCondition.None;

    public bool Stage(int hp, int? mp = null, CombatCondition clear = CombatCondition.None)
    {
        int nextMp = mp ?? Target.Mp;
        if (!Target.Available || Result is not null || hp < Target.Hp || nextMp < Target.Mp || hp > Target.MaxHp || nextMp > Target.MaxMp)
        {
            return false;
        }
        CombatCondition remaining = Target.Conditions & ~(clear & ~CombatCondition.Death);
        bool changedVitals = hp != Target.Hp || nextMp != Target.Mp;
        if (changedVitals && ((remaining & RecoveryTarget.Blocking) != 0 || Target.Hp == 0 && hp == 0) || !changedVitals && remaining == Target.Conditions)
        {
            return false;
        }
        Result = Target with { Hp = hp, Mp = nextMp, Conditions = remaining };
        return true;
    }

    public static bool IsFreshGroup(IReadOnlyList<FieldRecovery> targets)
    {
        return targets.Count > 0 && targets.All(target => target.Result is null) && targets.Distinct().Count() == targets.Count;
    }
}
