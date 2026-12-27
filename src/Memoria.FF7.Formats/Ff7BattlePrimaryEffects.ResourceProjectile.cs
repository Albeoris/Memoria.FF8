using System.Collections.Immutable;
using System.Numerics;

namespace Memoria.FF7.Formats;

public sealed record Ff7BattlePrimaryResourceProjectile(byte? WeaponSelector, int Style, Ff7BattleBraverPoint Source, Ff7BattleBraverPoint Target, short Yaw, int TargetSlot = -1) : Ff7BattlePrimaryCallback
{
    public int Spin { get; init; }
    public int Tilt { get; init; }
    public ImmutableArray<Ff7BattleShurikenFragment> Fragments { get; init; } = [];
}

public sealed record Ff7BattlePrimaryResourceProjectileDraw(byte? WeaponSelector, Ff7BattleGungnirPoint Position, Ff7BattleSearchScopeBasis Basis, int Fade, bool Additive, int Frame, int Part = 0) : Ff7BattlePrimaryDraw
{
    public Matrix4x4 WorldTransform()
    {
        Matrix4x4 result = Basis.Matrix;
        result.Translation = Position.Position;
        return result;
    }
}

public static partial class Ff7BattlePrimaryEffects
{
    public const int ResourceProjectileMaximumAge = 30;

    public static Ff7BattlePrimaryState ScheduleResourceProjectile(Ff7BattlePrimaryState state, byte? weaponSelector, int source, ushort targets, Ff7BattlePrimaryContext context)
    {
        ValidateTargets(targets);
        if (weaponSelector == 127)
        {
            // The final entry in the weapon dispatch table has no controller.
            return state;
        }

        Func<int, int, Vector3> joint = context.JointPoint ?? throw new InvalidOperationException("FFVII projectiles require the battle model joint selectors.");
        Ff7BattleBraverPoint origin = Ff7BattleBraverPoint.At(joint(source, 0));
        PrimaryPass pass = new(state, context);
        if (weaponSelector is byte selector)
        {
            int target = BitOperations.TrailingZeroCount(targets);
            int style = selector is >= 62 and <= 72 ? context.NextCrt() & 1 : WeaponStyle(selector);
            pass.Allocate(new Ff7BattlePrimaryResourceProjectile(selector, style, origin, Ff7BattleBraverPoint.At(joint(target, 0)), context.ActorRotation(source).Y, target) { Owner = 0 });
        }
        else
        {
            pass.Allocate(CreateCoinVolley(context, origin, targets, joint));
        }
        return pass.Finish(state.Tick, preserveReceipts: true);
    }

    private static int WeaponStyle(byte selector) => selector switch
    {
        33 or 36 or 38 or 39 or 40 or 42 or 44 or 46 or 47 => 1,
        76 or 78 or 83 or 88 or 90 or 96 or 98 => 1,
        85 or 95 or 97 => 2,
        <= 126 => 0,
        _ => throw new InvalidDataException("Invalid FFVII thrown weapon selector.")
    };

    private static Ff7BattlePrimaryCallback? ExecuteResourceProjectile(Ff7BattlePrimaryResourceProjectile shot, PrimaryPass pass) => shot.WeaponSelector switch
    {
        >= 32 and <= 47 or >= 101 and <= 126 => AdvanceThrowArc(shot, pass),
        >= 73 and <= 86 => AdvanceThrowSpear(shot, pass),
        >= 87 and <= 100 => AdvanceThrowShuriken(shot, pass),
        <= 72 => AdvanceThrowBlade(shot, pass),
        _ => throw new InvalidDataException("Invalid FFVII thrown weapon selector.")
    };

    private static Ff7BattlePrimaryResourceProjectile? AdvanceThrowBlade(Ff7BattlePrimaryResourceProjectile shot, PrimaryPass pass)
    {
        bool rod = shot.WeaponSelector is >= 62;
        bool spinning = shot.Style != 0;
        int travel = spinning ? 5 : rod ? 6 : 4;
        int age = shot.Age;
        if (age == travel)
        {
            ProjectileContact(pass, shot, rod ? 50 : 18);
        }

        Ff7BattleBraverPoint direction = ProjectileDirection(shot.Target.Position - shot.Source.Position, out int distance);
        int speed = distance / travel;
        int steps = spinning ? age : Math.Min(age, travel);
        int lift = 0;
        int velocity = -12;
        for (int tick = travel; tick < steps; tick++)
        {
            lift += velocity;
            velocity = (short)(velocity + (velocity >> 1));
        }

        Ff7BattleSearchScopeBasis basis = ProjectileAim(direction);
        if (spinning)
        {
            basis = Ff7BattleEffectMatrix.Compose(Ff7BattleEffectMatrix.RotateXyz(new(0, (short)(age * 800), 0)), basis);
        }
        int offset = spinning ? 0 : 380;
        Ff7BattleGungnirPoint position = new(
            (short)(shot.Source.X + steps * (speed * direction.X >> 12)) + offset * basis.Forward.X / 4096,
            (short)(shot.Source.Y + steps * (speed * direction.Y >> 12) + lift) + offset * basis.Forward.Y / 4096,
            (short)(shot.Source.Z + steps * (speed * direction.Z >> 12)) + offset * basis.Forward.Z / 4096);
        int fadeStart = spinning ? 6 : 22;
        int fadeStep = spinning ? 170 : 512;
        EmitProjectile(pass, shot, position, basis, age < fadeStart ? -1 : (age - fadeStart) * fadeStep);
        return age == ResourceProjectileMaximumAge ? null : shot with { Age = age + 1 };
    }

    private static Ff7BattleBraverPoint ProjectileDirection(Vector3 delta, out int distance)
    {
        (short x, short y, short z) = Ff7BattleSearchScopeEffect.NormalizeComponents(delta, out int squaredLength);
        distance = (int)Math.Sqrt(Math.Max(0, squaredLength));
        return new(x, y, z);
    }

    private static Ff7BattleSearchScopeBasis ProjectileAim(Ff7BattleBraverPoint direction)
    {
        int angle = EffectDirectionAngle(new(0, 0, -4096), new(direction.X, direction.Y, direction.Z), out Ff7BattleParticlePoint axis);
        return EffectAxisRotation(axis, angle);
    }

    private static int ProjectileArcScale(Ff7BattlePrimaryResourceProjectile shot, Ff7BattleBraverPoint direction)
    {
        Ff7BattleParticlePoint forward = Ff7BattleEffectMatrix.RotateXyzAxes(new(0, shot.Yaw, 0)).Forward;
        int angle = EffectDirectionAngle(new((short)-forward.X, 0, (short)-forward.Z), new(direction.X, direction.Y, direction.Z), out _);
        return angle / 190 + 1;
    }

    private static void ProjectileContact(PrimaryPass pass, Ff7BattlePrimaryResourceProjectile shot, int sound)
    {
        pass.Contact(shot.TargetSlot);
        pass.PositionedSounds.Add(new((ushort)sound, -1, 64, Point: shot.Target));
    }

    private static void EmitProjectile(PrimaryPass pass, Ff7BattlePrimaryResourceProjectile shot, Ff7BattleGungnirPoint position, Ff7BattleSearchScopeBasis basis, int fade = -1, int part = 0)
    {
        bool additive = fade >= 0 && shot is not { WeaponSelector: >= 32 and <= 47, Style: 0 };
        pass.Emit(new Ff7BattlePrimaryResourceProjectileDraw(shot.WeaponSelector, position, basis, fade, additive, shot.Age, part));
    }
}
