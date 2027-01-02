namespace Memoria.Battle;

public enum TargetScope
{
    Single,
    Group,
    SelectableGroup,
    Everyone,
    Self,
    Random
}

public readonly record struct CombatTargeting(TargetScope Scope, bool Allies, bool EitherSide, bool Revive = false)
{
    public bool CanSelect(bool self, bool ally)
    {
        if (Scope == TargetScope.Self)
        {
            return self;
        }
        return Scope == TargetScope.Everyone || EitherSide || Allies == ally;
    }
}
