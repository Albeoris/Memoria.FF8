using System.Collections.Immutable;
using System.Numerics;

namespace Memoria.FF7.Formats;

public sealed record Ff7BattlePrimaryGoblinPunchInitializer(int Target) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryGoblinPunchController(int Target, Ff7BattleBraverPoint Anchor, int Radius) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryGoblinPunchSprite(Ff7BattleParticlePoint Position, int Scale, bool Blast, bool Flash) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryGoblinPunchLines(ImmutableArray<Ff7BattleGoblinPunchLine> Lines) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryGoblinPunchFlash(int Duration) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryGoblinPunchSpriteDraw(Ff7BattleParticlePoint Position, int Scale, bool Blast, int Frame) : Ff7BattlePrimaryDraw;
public sealed record Ff7BattlePrimaryGoblinPunchLinesDraw(ImmutableArray<Ff7BattleGoblinPunchLine> Lines, int Frame) : Ff7BattlePrimaryDraw;

public readonly record struct Ff7BattleGoblinPunchLine(Ff7BattleParticlePoint Origin, Ff7BattleParticlePoint Length, Ff7BattleParticlePoint Step)
{
    public Ff7BattleParticlePoint Start(int frame) => new((short)(Origin.X + Step.X * frame), (short)(Origin.Y + Step.Y * frame), (short)(Origin.Z + Step.Z * frame));
}

public static partial class Ff7BattlePrimaryEffects
{
    public static Ff7BattlePrimaryState ScheduleGoblinPunch(Ff7BattlePrimaryState state, ushort targets, int owner = 0)
    {
        ValidateTargets(targets);
        PrimaryPass pass = new(state, null);
        pass.Allocate(new Ff7BattlePrimaryResourceRelease { Owner = owner });
        pass.Allocate(new Ff7BattlePrimaryGoblinPunchInitializer(BitOperations.TrailingZeroCount(targets)) { Owner = owner });
        return pass.Finish(state.Tick, preserveReceipts: true);
    }

    private static Ff7BattlePrimaryCallback? ExecuteGoblinPunch(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        int age = callback.Age;
        switch (callback)
        {
            case Ff7BattlePrimaryGoblinPunchInitializer initializer:
                Ff7BattlePrimaryContext context = pass.Context ?? throw new InvalidOperationException("FFVII Goblin Punch requires the selected actor.");
                Ff7BattleBraverPoint anchor = Ff7BattleBraverPoint.At(context.JointPoint?.Invoke(initializer.Target, 0) ?? throw new InvalidOperationException("FFVII Goblin Punch requires the selected actor joints."));
                int radius = Math.Min(1266, context.UnscaledRadius(initializer.Target) + 224);
                pass.Allocate(new Ff7BattlePrimaryGoblinPunchController(initializer.Target, anchor, radius) { Owner = initializer.Owner });
                return null;
            case Ff7BattlePrimaryGoblinPunchController controller:
                if (age is >= 1 and <= 10)
                {
                    EmitGoblinPunch(controller, pass);
                }
                return age == 24 ? null : controller with { Age = age + 1 };
            case Ff7BattlePrimaryGoblinPunchSprite sprite:
                int scale = sprite.Blast || age == 0 ? sprite.Scale : sprite.Scale >> 1;
                pass.Emit(new Ff7BattlePrimaryGoblinPunchSpriteDraw(sprite.Position, scale, sprite.Blast, sprite.Blast ? age : 0));
                if (sprite.Flash && age == 0)
                {
                    pass.Allocate(new Ff7BattlePrimaryGoblinPunchFlash(1) { Owner = sprite.Owner });
                }
                return age == (sprite.Blast ? 11 : 1) ? null : sprite with { Age = age + 1 };
            case Ff7BattlePrimaryGoblinPunchLines lines:
                pass.Emit(new Ff7BattlePrimaryGoblinPunchLinesDraw(lines.Lines, age));
                return age == 8 ? null : lines with { Age = age + 1 };
            case Ff7BattlePrimaryGoblinPunchFlash flash:
                int level = 65535 - age * (65535 / flash.Duration);
                if (level <= 0)
                {
                    return null;
                }
                pass.Emit(new Ff7BattlePrimaryMindblowPulseDraw((byte)(level >> 8)));
                return flash with { Age = age + 1 };
            default:
                throw new InvalidDataException("Unknown FFVII Goblin Punch callback.");
        }
    }

    private static void EmitGoblinPunch(Ff7BattlePrimaryGoblinPunchController controller, PrimaryPass pass)
    {
        Func<int> next = pass.Context?.NextCrt ?? throw new InvalidOperationException("FFVII Goblin Punch requires the presentation random stream.");
        int age = controller.Age;
        int radius = controller.Radius;
        Ff7BattleBraverPoint anchor = controller.Anchor;
        if (age < 8)
        {
            int height = -(anchor.Y >> 1);
            if (height == 0 || radius == 0)
            {
                throw new InvalidDataException("FFVII Goblin Punch requires a nonzero joint height and radius.");
            }
            short x = (short)(anchor.X + Scatter());
            short y = (short)(anchor.Y - next() % (3 * height) + height);
            short z = (short)(anchor.Z + Scatter());
            int scale = (radius << 12) / 400 * ((next() & 4095) + 2048) >> 12;
            pass.Allocate(new Ff7BattlePrimaryGoblinPunchSprite(new(x, y, z), scale, false, age is 2 or 5) { Owner = controller.Owner });
            return;
        }
        if (age == 9)
        {
            pass.Allocate(new Ff7BattlePrimaryGoblinPunchFlash(4) { Owner = controller.Owner });
        }
        int baseX = Scatter();
        int baseY = Scatter();
        int baseZ = Scatter();
        int speed = 55 + radius / 8;
        ImmutableArray<Ff7BattleGoblinPunchLine>.Builder lines = ImmutableArray.CreateBuilder<Ff7BattleGoblinPunchLine>(18);
        for (int i = 0; i < 18; i++)
        {
            (short x, short y, short z) = Ff7BattleSearchScopeEffect.NormalizeComponents(new(baseX + Scatter(), baseY + Scatter(), baseZ + Scatter()), out _);
            int sum = x + y + z;
            Ff7BattleParticlePoint length = Project(140 + radius / 10 + (sum & 31));
            Ff7BattleParticlePoint step = Project(speed + (sum & 15) + (x & 15) + (sum < 0 ? speed >> 1 : 0));
            Ff7BattleParticlePoint start = new((short)(anchor.X + length.Y), (short)(anchor.Y + step.Z), (short)(anchor.Z + length.X));
            lines.Add(new(start, length, step));

            Ff7BattleParticlePoint Project(int distance) => new((short)(x * distance >> 12), (short)(y * distance >> 12), (short)(z * distance >> 12));
        }
        pass.Allocate(new Ff7BattlePrimaryGoblinPunchLines(lines.MoveToImmutable()) { Owner = controller.Owner });
        if (age == 9)
        {
            pass.Allocate(new Ff7BattlePrimaryGoblinPunchSprite(new(anchor.X, anchor.Y, anchor.Z), (radius << 12) / 350, true, false) { Owner = controller.Owner });
            pass.Contact(controller.Target);
        }

        int Scatter() => next() % (2 * radius) - radius;
    }
}
