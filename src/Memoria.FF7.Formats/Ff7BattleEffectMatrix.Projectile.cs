namespace Memoria.FF7.Formats;

internal static partial class Ff7BattleEffectMatrix
{
    public static Ff7BattleBraverPoint ApplyEighthDrag(Ff7BattleBraverPoint velocity)
    {
        return new((short)(velocity.X - velocity.X / 8), (short)(velocity.Y - velocity.Y / 8), (short)(velocity.Z - velocity.Z / 8));
    }

    public static Ff7BattleBraverPoint ProjectileStep(Ff7BattleBraverPoint source, Ff7BattleBraverPoint end, int ticks)
    {
        return new((short)((end.X - source.X) / ticks), (short)((end.Y - source.Y) / ticks), (short)((end.Z - source.Z) / ticks));
    }

    public static short ProjectileYaw(Ff7BattleBraverPoint source, Ff7BattleBraverPoint end)
    {
        return (short)(int)((double)(float)Math.Atan2(end.X - source.X, end.Z - source.Z) * (180 / Math.PI) * 11.377778f);
    }

    public static Ff7BattleSearchScopeBasis RotateProjectile(short yaw, short spin, short roll)
    {
        Ff7BattleSearchScopeBasis local = RotateZyx(new(0, spin, roll));
        return new(RotateProjectileAxis(local.Right, yaw), RotateProjectileAxis(local.Up, yaw), RotateProjectileAxis(local.Forward, yaw));
    }

    // The local axes are already words. The second rotation keeps its sine and cosine in floating point.
    public static Ff7BattleBraverPoint RotateProjectileAxis(Ff7BattleBraverPoint point, short yaw)
    {
        (float sine, float cosine) = Trig(yaw);
        short x = (short)(cosine * point.X + sine * point.Z);
        short z = (short)(cosine * point.Z - sine * point.X);
        return new(x, point.Y, z);
    }
}
