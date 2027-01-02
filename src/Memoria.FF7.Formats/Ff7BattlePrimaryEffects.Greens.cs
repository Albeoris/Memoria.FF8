using System.Numerics;

namespace Memoria.FF7.Formats;

public sealed record Ff7BattlePrimaryGreensController(int Target, byte Variety, short X, short Y, short Z, short VelocityX, short VelocityY, short VelocityZ, short Gravity) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryGreensDraw(byte Variety, short X, short Y, short Z, bool Translucent) : Ff7BattlePrimaryDraw;

public static partial class Ff7BattlePrimaryEffects
{
    public static Ff7BattlePrimaryState ScheduleGreens(Ff7BattlePrimaryState state, int source, ushort targets, byte variety, int owner = 0)
    {
        ValidateTargets(targets);
        if (variety >= 8)
        {
            throw new ArgumentOutOfRangeException(nameof(variety));
        }
        return ScheduleGroup(state, new(Ff7BattlePrimaryFamily.Greens, targets, 0, Source: source, Variant: variety) { Owner = owner });
    }

    private static void InitializeGreensTarget(Ff7BattlePrimaryTargetGroup group, int target, PrimaryPass pass, Ff7BattlePrimaryContext context)
    {
        Func<int, int, Vector3> joint = context.JointPoint ?? throw new InvalidOperationException("FFVII greens require the throwing actor's joint.");
        Func<int, Vector3> root = context.ActorRoot ?? throw new InvalidOperationException("FFVII greens require the recipient's root.");
        Ff7BattleBraverPoint start = Ff7BattleBraverPoint.At(joint(group.Source, 0));
        Vector3 position = root(target);
        int distance = context.UnscaledRadius(target) + 300;
        int angle = context.ActorRotation(target).Y;
        short endX = (short)(position.X - (Ff7BattleSearchScopeEffect.Sine(angle) * distance >> 12));
        short endZ = (short)(position.Z - (Ff7BattleSearchScopeEffect.Sine(angle + 1024) * distance >> 12));
        short gravity = (short)((2800 - start.Y) * 2 / 196);
        pass.Allocate(new Ff7BattlePrimaryGreensController(target, group.Variant, start.X, start.Y, start.Z, (short)((endX - start.X) / 16), -200, (short)((endZ - start.Z) / 16), gravity) { Owner = group.Owner });
    }

    private static Ff7BattlePrimaryCallback? ExecuteGreens(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        Ff7BattlePrimaryGreensController greens = (Ff7BattlePrimaryGreensController)callback;
        int age = greens.Age;
        pass.Emit(new Ff7BattlePrimaryGreensDraw(greens.Variety, greens.X, greens.Y, greens.Z, age >= 30));
        if (age == 39)
        {
            pass.Contact(greens.Target);
            return null;
        }
        if (age is 15 or 19)
        {
            Func<int> next = pass.Context!.NextCrt;
            for (int index = 0; index < 5; index++)
            {
                int angle = index * 4096 / 5 + next() % 819;
                short x = (short)(greens.X + (Ff7BattleSearchScopeEffect.Sine(angle) * 100 >> 12));
                short z = (short)(greens.Z + (Ff7BattleSearchScopeEffect.Sine(angle + 1024) * 100 >> 12));
                pass.SecondaryCallbacks.Add(new Ff7BattleGunDustCallback(new(x, 0, z), 4096, 4096));
            }
            if (age == 19)
            {
                return greens with { Y = 0, Age = age + 1 };
            }
            pass.PositionedSounds.Add(new(204, -1, 64, Point: new(greens.X, greens.Y, greens.Z)));
        }
        if (age > 19)
        {
            return greens with { Age = age + 1 };
        }
        short vx = age == 15 ? (short)(greens.VelocityX / 4) : greens.VelocityX;
        short vy = age == 15 ? (short)-60 : greens.VelocityY;
        short vz = age == 15 ? (short)(greens.VelocityZ / 4) : greens.VelocityZ;
        return greens with
        {
            Age = age + 1,
            X = (short)(greens.X + vx),
            Y = (short)(greens.Y + vy),
            Z = (short)(greens.Z + vz),
            VelocityX = vx,
            VelocityY = (short)(vy + (age < 15 ? greens.Gravity : 30)),
            VelocityZ = vz
        };
    }
}
