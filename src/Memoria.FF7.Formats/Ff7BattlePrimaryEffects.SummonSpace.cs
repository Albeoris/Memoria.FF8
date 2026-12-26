using System.Numerics;

namespace Memoria.FF7.Formats;

public readonly record struct Ff7BattleSummonSpace(int TargetZ, int Yaw)
{
    public int Sign => Yaw == 0 ? 1 : -1;

    public Ff7BattleParticlePoint World(int x, int y, int z) => new((short)(Sign * x), (short)y, (short)(TargetZ + Sign * z));

    public Ff7BattleParticlePoint World(Ff7BattleParticlePoint p) => World(p.X, p.Y, p.Z);

    public Ff7BattleBraverPoint World(Ff7BattleBraverPoint p) => new((short)(Sign * p.X), p.Y, (short)(TargetZ + Sign * p.Z));

    public Vector3 World(Vector3 p) => new(Sign * p.X, p.Y, TargetZ + Sign * p.Z);

    public Ff7BattleSearchScopeBasis World(Ff7BattleSearchScopeBasis basis) => Yaw == 0 ? basis : Ff7BattleEffectMatrix.Compose(basis, Ff7BattleEffectMatrix.RotateYxz(new(0, (short)Yaw, 0)));
}

public static partial class Ff7BattlePrimaryEffects
{
    internal static int SummonEase(int progress, int easing)
    {
        int magnitude = Math.Abs(easing);
        int eased = Ff7BattleWhirlsandSurface.Ease(easing < 0 ? 4096 - progress : progress, magnitude >> 8);
        if (easing < 0)
        {
            eased = 4096 - eased;
        }
        int fraction = (magnitude & 255) + 1;
        return (eased * fraction + progress * (256 - fraction)) >> 8;
    }
}
