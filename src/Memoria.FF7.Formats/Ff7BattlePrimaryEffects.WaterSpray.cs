namespace Memoria.FF7.Formats;

public static partial class Ff7BattlePrimaryEffects
{
    private static int WaterSpraySpeed(Ff7BattleBraverPoint source, Ff7BattleBraverPoint end)
    {
        int dx = (short)(end.X - source.X);
        int dz = (short)(end.Z - source.Z);
        return (int)Math.Sqrt(dx * dx + dz * dz) / 24;
    }

    private static Ff7BattleParticlePoint WaterSprayStep(int age, short yaw, int speed)
    {
        short deflection = (short)(-Ff7BattleSearchScopeEffect.Sine(age * 136) / 16);
        Ff7BattleBraverPoint axis = Ff7BattleEffectMatrix.RotateZyx(new(0, deflection, 512)).Forward;
        Ff7BattleBraverPoint direction = Ff7BattleEffectMatrix.RotateProjectileAxis(axis, yaw);
        return new((short)(direction.X * speed / 4096), (short)(direction.Y * speed / 4096), (short)(direction.Z * speed / 4096));
    }

    private static Ff7BattleParticlePoint WaterSprayRing(Ff7BattlePrimaryContext context, int target, int age)
    {
        int angle = (age - 40) * 512 - 1024;
        Ff7BattleBraverPoint point = Ff7BattleBraverPoint.At(context.JointPoint!(target, 0));
        return new((short)(point.X + (WaveCosine(angle) * 800 >> 12)), (short)(point.Y + (Ff7BattleSearchScopeEffect.Sine(angle) * 800 >> 12)), point.Z);
    }

    private static Ff7BattleParticlePoint WaterSpraySplash(Ff7BattlePrimaryContext context, int target)
    {
        Ff7BattleBraverPoint point = Ff7BattleBraverPoint.At(context.JointPoint!(target, 0));
        Func<int> next = context.NextCrt;
        return new((short)(point.X + next() % 600 - 300), (short)(point.Y + next() % 600 - 300), (short)(point.Z + next() % 600 - 300));
    }

    private static Ff7BattleParticlePoint WaterSprayVelocity(Func<int> next)
    {
        int angle = next() & 4095;
        short dx = (short)(Ff7BattleSearchScopeEffect.Sine(angle) * 60 >> 12);
        short dz = (short)(Ff7BattleSearchScopeEffect.Sine(angle + 1024) * 60 >> 12);
        return new(dx, (short)(-150 - next() % 50), dz);
    }

    private static Ff7BattleParticlePoint WaterSprayAdvance(Ff7BattleParticlePoint point, Ff7BattleParticlePoint step)
    {
        return new((short)(point.X + step.X), (short)(point.Y + step.Y), (short)(point.Z + step.Z));
    }
}
