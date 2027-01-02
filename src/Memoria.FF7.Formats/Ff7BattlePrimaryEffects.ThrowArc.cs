namespace Memoria.FF7.Formats;

public static partial class Ff7BattlePrimaryEffects
{
    private static Ff7BattlePrimaryResourceProjectile? AdvanceThrowArc(Ff7BattlePrimaryResourceProjectile shot, PrimaryPass pass)
    {
        int age = shot.Age;
        (int travel, int height, int contact, int sound, int fadeStart, int fadeStep) = shot.WeaponSelector switch
        {
            >= 32 and <= 47 when shot.Style == 0 => (12, 400, 13, 0x1E4, 24, 682),
            >= 32 and <= 47 => (18, 600, 18, 0x1E4, 24, 682),
            >= 101 and <= 113 => (20, 700, 21, 0xE1, 26, 1024),
            >= 114 and <= 126 => (16, 500, 17, 0x112, 22, 512),
            _ => throw new InvalidDataException("Invalid FFVII arcing weapon selector.")
        };
        bool aimed = travel == 12;
        int spin = shot.Spin;
        int tilt = shot.Tilt;
        if (age == 0 && !aimed)
        {
            spin = pass.Context!.NextCrt() % 200 + 180;
            tilt = pass.Context.NextCrt() % 150 + 160;
        }
        if (age == contact)
        {
            ProjectileContact(pass, shot, sound);
        }

        Ff7BattleBraverPoint direction = ProjectileDirection(shot.Target.Position - shot.Source.Position, out int distance);
        int speed = distance / travel;
        int dx = speed * direction.X >> 12;
        int dy = speed * direction.Y >> 12;
        int dz = speed * direction.Z >> 12;
        int scale = ProjectileArcScale(shot, direction);
        int phaseStep = 2048 / travel;
        int x = (short)(shot.Source.X + age * dx);
        int y = (short)(shot.Source.Y + age * dy) + Lift(age);
        int z = (short)(shot.Source.Z + age * dz);
        Ff7BattleSearchScopeBasis basis;
        if (aimed)
        {
            // Aim along the difference between successive arc positions before the model offset.
            int previousX = (short)(shot.Source.X + (age - 1) * dx);
            int previousY = (short)(shot.Source.Y + (age - 1) * dy + Lift(age - 1));
            int previousZ = (short)(shot.Source.Z + (age - 1) * dz);
            basis = ProjectileAim(Ff7BattleSearchScopeEffect.Normalize(new(x - previousX, y - previousY, z - previousZ)));
            if (age == travel)
            {
                spin = -(pass.Context!.NextCrt() % 30 + 60);
            }
        }
        else
        {
            basis = Ff7BattleEffectMatrix.RotateXyz(new((short)(spin * (age + 1)), 0, (short)(tilt * (age + 1))));
        }
        if (shot.WeaponSelector is >= 32 and <= 47)
        {
            x += basis.Forward.X * 80 / 4096;
            y += basis.Forward.Y * 80 / 4096;
            z += basis.Forward.Z * 80 / 4096;
        }
        int fade = age < fadeStart ? -1 : (age - fadeStart) * fadeStep;
        EmitProjectile(pass, shot, new(x, y, z), basis, fade);
        return age == ResourceProjectileMaximumAge ? null : shot with { Age = age + 1, Spin = spin, Tilt = tilt };

        int Lift(int frame)
        {
            // The aimed variant treats its phase word as a signed displacement from impact onward.
            if (aimed && frame >= travel)
            {
                return frame == travel ? (frame + 1) * phaseStep : (frame - travel - 1) * spin;
            }
            int phase = frame <= travel ? frame + 1 : frame - travel - 1;
            return (-height * Ff7BattleSearchScopeEffect.Sine(phase * phaseStep) >> 12) * scale;
        }
    }
}
