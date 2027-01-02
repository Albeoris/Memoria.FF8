using System.Collections.Immutable;
using System.Numerics;

namespace Memoria.FF7.Formats;

public sealed record Ff7BattlePrimaryHighwindController(ushort Targets, ImmutableArray<byte> Rows, Ff7BattleParticlePoint Source, Ff7BattleParticlePoint Center) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryHighwindMissile(Ff7BattleParticlePoint Position, Ff7BattleParticlePoint Velocity) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryHighwindSprite(int Resource, Ff7BattleParticlePoint Position, Ff7BattleBraverPoint? Axis = null) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryHighwindBurst(Ff7BattleParticlePoint Center) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryHighwindModelDraw(int Resource, Ff7BattleParticlePoint Position, int Width, Ff7BattleSearchScopeBasis? Aim = null) : Ff7BattlePrimaryDraw
{
    public Matrix4x4 Transform()
    {
        Matrix4x4 transform = Ff7BattleEffectMatrix.ScaledYxzMatrix(new(0, (short)(Aim is null ? 0 : 1024), 0), Width, Aim is null ? 16384 : Width, Aim);
        transform.Translation = new(Position.X, Position.Y, Position.Z);
        return transform;
    }
}

public sealed record Ff7BattlePrimaryHighwindSpriteDraw(int Resource, Ff7BattleParticlePoint Position, int Frame, Ff7BattleBraverPoint? Axis) : Ff7BattlePrimaryDraw;

public static partial class Ff7BattlePrimaryEffects
{
    public static Ff7BattlePrimaryState ScheduleHighwind(Ff7BattlePrimaryState state, int source, ushort targets, Vector3 center, ImmutableArray<byte> rows, Ff7BattlePrimaryContext context, int owner = 0)
    {
        ValidateTargets(targets);
        if (rows.IsDefaultOrEmpty || rows.Length > 18)
        {
            throw new InvalidDataException("FFVII Highwind requires a valid strike sequence.");
        }
        Vector3 root = context.ActorRoot?.Invoke(source) ?? throw new InvalidOperationException("FFVII Highwind requires the source root.");
        PrimaryPass pass = new(state, context);
        pass.Allocate(new Ff7BattlePrimaryHighwindController(targets, rows, new((short)root.X, -4000, (short)root.Z), new((short)center.X, 0, (short)center.Z)) { Owner = owner });
        return pass.Finish(state.Tick, preserveReceipts: true);
    }

    private static Ff7BattlePrimaryCallback? ExecuteHighwind(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        int age = callback.Age;
        Func<int> random = pass.Context!.NextCrt;
        switch (callback)
        {
            case Ff7BattlePrimaryHighwindController controller:
                if (age == 53)
                {
                    pass.PositionedSounds.Add(new(539, -1, 64, 2, Routing: Ff7BattleSoundRouting.PreloadedChannel));
                }
                if (age is 69 or 111)
                {
                    pass.PositionedSounds.Add(new(547, -1, 64, Routing: Ff7BattleSoundRouting.PreloadedChannel));
                }
                int wave = age < 102 ? age - 60 : age - 102;
                if (wave is >= 0 and < 30 && wave % 3 != 0)
                {
                    Ff7BattleParticlePoint start = AddCidParticleStep(controller.Source, CidParticleStep(random() & 4095, 1000));
                    Ff7BattleParticlePoint offset = random() % 3 == 0 ? CidParticleStep(random() & 4095, 4000) : new((short)(random() % 3000 - 1500), 0, (short)(random() % 3000 - 1500));
                    Ff7BattleParticlePoint end = AddCidParticleStep(controller.Center, offset);
                    Ff7BattleParticlePoint velocity = new((short)((end.X - start.X) / 10), 600, (short)((end.Z - start.Z) / 10));
                    pass.Allocate(new Ff7BattlePrimaryHighwindMissile(start, velocity) { Owner = callback.Owner });
                }
                if (wave is >= 9 and < 36 && wave % 3 == 0)
                {
                    int row = (age < 102 ? 0 : 9) + (wave - 9) / 3;
                    if (row < controller.Rows.Length)
                    {
                        pass.TargetReactions.Add(new(controller.Rows[row], false) { Row = (byte)row });
                    }
                }
                if (age == 140)
                {
                    pass.Allocate(new Ff7BattlePrimaryHighwindBurst(controller.Center) { Owner = callback.Owner });
                    pass.PositionedSounds.Add(new(124, -1, 64, Routing: Ff7BattleSoundRouting.PreloadedChannel));
                    pass.ContactMask(controller.Targets);
                }
                if (age == 169)
                {
                    pass.ClearCameraActiveAction = true;
                    pass.ReleaseSound(547, 15);
                    pass.ReleaseSound(124, 15);
                    pass.ReleaseSound(539, 15);
                    return null;
                }
                return controller with { Age = age + 1 };
            case Ff7BattlePrimaryHighwindMissile missile:
                Ff7BattleParticlePoint step = missile.Velocity;
                Ff7BattleSearchScopeBasis aim = Ff7BattleSearchScopeEffect.AimFromDirection(new(step.X, step.Y, step.Z));
                pass.Emit(new Ff7BattlePrimaryHighwindModelDraw(0, missile.Position, 8192, aim));
                Ff7BattleParticlePoint position = AddCidParticleStep(missile.Position, step);
                pass.Allocate(new Ff7BattlePrimaryHighwindSprite(2, position) { Owner = callback.Owner });
                if (age == 9)
                {
                    pass.Allocate(new Ff7BattlePrimaryHighwindSprite(4, position) { Owner = callback.Owner });
                    return null;
                }
                return missile with { Age = age + 1, Position = position, Velocity = step with { Y = (short)(step.Y - 60) } };
            case Ff7BattlePrimaryHighwindBurst burst:
                pass.Emit(new Ff7BattlePrimaryHighwindModelDraw(1, burst.Center, (20 - age) * 1600));
                if (age < 16)
                {
                    pass.Emit(new Ff7BattlePrimaryMindblowPulseDraw((byte)(240 - 15 * age)));
                    for (int i = 0; i < 3; i++)
                    {
                        short angle = (short)(random() & 4095);
                        var origin = AddCidParticleStep(burst.Center, CidParticleStep(angle, 1000));
                        var axis = Ff7BattleEffectMatrix.RotateYxz(new((short)(-500 - random() % 500), angle, 0)).Up;
                        pass.Allocate(new Ff7BattlePrimaryHighwindSprite(3, origin, axis) { Owner = callback.Owner });
                    }
                }
                return age == 19 ? null : burst with { Age = age + 1 };
            case Ff7BattlePrimaryHighwindSprite sprite:
                int frame = sprite.Resource == 2 ? age - 2 : age;
                if (frame >= 0)
                {
                    pass.Emit(new Ff7BattlePrimaryHighwindSpriteDraw(sprite.Resource, sprite.Position, frame, sprite.Axis));
                }
                return age == 7 ? null : sprite with { Age = age + 1 };
            default:
                throw new InvalidDataException("Unknown FFVII Highwind callback.");
        }
    }
}
