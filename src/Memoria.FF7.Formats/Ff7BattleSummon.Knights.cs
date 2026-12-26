namespace Memoria.FF7.Formats;

public static class Ff7BattleKnightMotion
{
    public static Ff7BattleBraverPoint Transform(BattleRotationWords angles, Ff7BattleBraverPoint offset, int heightScale = 4096)
    {
        Ff7BattleSearchScopeBasis basis = Ff7BattleEffectMatrix.RotateYxz(angles);
        if (heightScale != 4096)
        {
            basis = Ff7BattleEffectMatrix.Scale(basis, 4096, heightScale, 4096);
        }
        return Ff7BattleEffectMatrix.Transform(offset, basis);
    }

    public static Ff7BattleSearchScopeBasis Orientation(BattleRotationWords rotation, Ff7BattleBraverPoint? direction, BattleRotationWords turn)
    {
        Ff7BattleSearchScopeBasis basis = direction is null ? Ff7BattleEffectMatrix.RotateYxz(rotation) : Ff7BattleSearchScopeEffect.AimFromDirection(direction);
        return turn == default ? basis : Ff7BattleEffectMatrix.Compose(Ff7BattleEffectMatrix.RotateYxz(turn), basis);
    }
}
