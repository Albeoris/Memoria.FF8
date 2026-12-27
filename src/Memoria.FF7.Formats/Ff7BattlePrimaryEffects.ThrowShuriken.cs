namespace Memoria.FF7.Formats;

public readonly record struct Ff7BattleShurikenFragment(Ff7BattleBraverPoint End, Ff7BattleParticlePoint Step, short Angle, short Spin, Ff7BattleSearchScopeBasis FinalBasis);

public static partial class Ff7BattlePrimaryEffects
{
    private static Ff7BattlePrimaryResourceProjectile? AdvanceThrowShuriken(Ff7BattlePrimaryResourceProjectile shot, PrimaryPass pass)
    {
        int age = shot.Age;
        if (shot.Style == 2)
        {
            return AdvanceSplittingShuriken(shot, pass);
        }
        bool returning = shot.Style == 1;
        if (age == (returning ? 20 : 7))
        {
            ProjectileContact(pass, shot, 345);
        }
        if (!returning || age <= 24)
        {
            Ff7BattleBraverPoint direction = ProjectileDirection(shot.Target.Position - shot.Source.Position, out int distance);
            Ff7BattleParticlePoint step = ShurikenStep(direction, distance / (returning ? 4 : 6));
            Ff7BattleBraverPoint position = ShurikenPosition(shot.Source, step, returning ? Math.Min(age, 24 - age) : age);
            BattleRotationWords rotation = new(0, (short)(age * 700), -1024);
            Ff7BattleSearchScopeBasis basis = Ff7BattleEffectMatrix.Compose(Ff7BattleEffectMatrix.RotateYxz(rotation), ProjectileAim(direction));
            EmitProjectile(pass, shot, position, basis, !returning && age >= 22 ? (age - 22) << 9 : -1);
            if (returning && age == 6)
            {
                pass.PositionedSounds.Add(new(345, -1, 64, Point: shot.Target));
            }
        }
        return age >= ResourceProjectileMaximumAge ? null : shot with { Age = age + 1 };
    }

    private static Ff7BattlePrimaryResourceProjectile? AdvanceSplittingShuriken(Ff7BattlePrimaryResourceProjectile shot, PrimaryPass pass)
    {
        int age = shot.Age;
        if (age >= ResourceProjectileMaximumAge)
        {
            return null;
        }
        if (age == 26)
        {
            ProjectileContact(pass, shot, 341);
        }
        if (age <= 4)
        {
            Ff7BattleBraverPoint direction = ProjectileDirection(shot.Target.Position - shot.Source.Position, out _);
            Ff7BattleBraverPoint position = ShurikenPosition(shot.Source, ShurikenStep(direction, 300), age);
            EmitProjectile(pass, shot, position, ShurikenBasis(ProjectileAim(direction), age * 700), age >= 2 ? (age - 2) << 9 : -1);
        }
        else if (age >= 7)
        {
            var fragments = shot.Fragments;
            Ff7BattleSearchScopeBasis? aim = null;
            if (age < 17)
            {
                Ff7BattleBraverPoint direction = ProjectileDirection(shot.Target.Position - shot.Source.Position, out _);
                aim = ProjectileAim(direction);
                if (age <= 13)
                {
                    fragments = fragments.Add(CreateShurikenFragment(pass, shot, direction, aim));
                }
            }
            for (int i = 0; i < fragments.Length; i++)
            {
                Ff7BattleShurikenFragment fragment = fragments[i];
                int frame = age - 7 - i;
                Ff7BattleBraverPoint position = fragment.End;
                Ff7BattleSearchScopeBasis basis = fragment.FinalBasis;
                if (frame < 4)
                {
                    position = ShurikenPosition(fragment.End, fragment.Step, frame - 4);
                    basis = ShurikenBasis(aim!, fragment.Angle + frame * fragment.Spin);
                }
                int fade = frame < 4 ? (4 - frame) << 10 : age >= 25 ? (age - 25) << 10 : -1;
                EmitProjectile(pass, shot, position, basis, fade, i + 1);
                if (frame == 4)
                {
                    pass.PositionedSounds.Add(new(345, -1, 64, Point: shot.Target));
                }
            }
            return shot with { Fragments = fragments, Age = age + 1 };
        }
        return shot with { Age = age + 1 };
    }

    private static Ff7BattleShurikenFragment CreateShurikenFragment(PrimaryPass pass, Ff7BattlePrimaryResourceProjectile shot, Ff7BattleBraverPoint direction, Ff7BattleSearchScopeBasis aim)
    {
        int radius = pass.Context!.UnscaledRadius(shot.TargetSlot);
        if (radius <= 0)
        {
            throw new InvalidDataException("A splitting shuriken requires a positive target radius.");
        }
        Func<int> random = pass.Context!.NextCrt;
        short Offset(short coordinate) => (short)(coordinate + random() % (2 * radius) - radius);
        Ff7BattleBraverPoint end = new(Offset(shot.Target.X), Offset(shot.Target.Y), Offset(shot.Target.Z));
        Ff7BattleParticlePoint step = ShurikenStep(direction, 300 + random() % 150);
        short angle = (short)(300 + random() % 200);
        short spin = (short)(400 + random() % 300);
        return new(end, step, angle, spin, ShurikenBasis(aim, angle + 4 * spin));
    }

    private static Ff7BattleSearchScopeBasis ShurikenBasis(Ff7BattleSearchScopeBasis aim, int angle)
    {
        return Ff7BattleEffectMatrix.Compose(Ff7BattleEffectMatrix.RotateYxz(new((short)angle, 0, 0)), aim);
    }

    private static Ff7BattleParticlePoint ShurikenStep(Ff7BattleBraverPoint direction, int speed)
    {
        return new((short)(direction.X * speed >> 12), (short)(direction.Y * speed >> 12), (short)(direction.Z * speed >> 12));
    }

    private static Ff7BattleBraverPoint ShurikenPosition(Ff7BattleBraverPoint origin, Ff7BattleParticlePoint step, int ticks)
    {
        return new((short)(origin.X + ticks * step.X), (short)(origin.Y + ticks * step.Y), (short)(origin.Z + ticks * step.Z));
    }
}
