using System.Numerics;

namespace Memoria.FF7.Formats;

public sealed record Ff7BattlePrimaryResourceProjectile(byte? WeaponSelector, Ff7BattleBraverPoint Source, Ff7BattleBraverPoint Target) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryResourceProjectileDraw(byte? WeaponSelector, Ff7BattleBraverPoint Position, short Yaw, short Pitch) : Ff7BattlePrimaryDraw;

public static partial class Ff7BattlePrimaryEffects
{
    // TODO(TD-042): Replace the shared arc and tumble with the individual native projectile controllers.
    private const int ResourceProjectileFlight = 16;
    public const int ResourceProjectileMaximumAge = ResourceProjectileFlight + 6;

    public static Ff7BattlePrimaryState ScheduleResourceProjectile(Ff7BattlePrimaryState state, byte? weaponSelector, Vector3 source, IEnumerable<Vector3> targets)
    {
        PrimaryPass pass = new(state, null);
        Ff7BattleBraverPoint launch = Ff7BattleBraverPoint.At(source);
        foreach (Vector3 target in targets)
        {
            pass.Allocate(new Ff7BattlePrimaryResourceProjectile(weaponSelector, launch, Ff7BattleBraverPoint.At(target)) { Owner = 0 });
        }
        return pass.Finish(state.Tick, preserveReceipts: true);
    }

    private static Ff7BattlePrimaryCallback? ExecuteResourceProjectile(Ff7BattlePrimaryResourceProjectile callback, PrimaryPass pass)
    {
        bool coin = callback.WeaponSelector is null;
        int duration = coin ? ResourceProjectileMaximumAge : ResourceProjectileFlight;
        if (callback.Age > duration)
        {
            return null;
        }

        int count = coin ? 3 : 1;
        for (int projectile = 0; projectile < count; projectile++)
        {
            int age = callback.Age - projectile * 3;
            if (age is < 0 or > ResourceProjectileFlight)
            {
                continue;
            }

            float time = age / (float)ResourceProjectileFlight;
            float arc = 4 * time * (1 - time);
            Vector3 position = Vector3.Lerp(callback.Source.Position, callback.Target.Position, time);
            position.Y -= arc * (coin ? 150 + 35 * projectile : 95);
            position.X += arc * (projectile - 1) * (coin ? 45 : 0);
            short yaw = (short)(age * (coin ? 335 : 230) + projectile * 750);
            short pitch = (short)(age * 115 + projectile * 340);
            pass.Emit(new Ff7BattlePrimaryResourceProjectileDraw(callback.WeaponSelector, Ff7BattleBraverPoint.At(position), yaw, pitch));
        }
        return callback with { Age = callback.Age + 1 };
    }
}
