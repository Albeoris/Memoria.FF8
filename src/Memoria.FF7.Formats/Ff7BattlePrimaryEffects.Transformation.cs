using System.Collections.Immutable;
using System.Numerics;

namespace Memoria.FF7.Formats;

public sealed record Ff7BattlePrimaryTransformationController(Ff7BattlePrimaryFamily Family, int Target, Ff7BattleBraverPoint Anchor, int Radius, int Height, int YOffset, int Scale) : Ff7BattlePrimaryCallback;
public readonly record struct Ff7BattleTransformationSprite(short X, short Y, short Z, short Scale);
public sealed record Ff7BattlePrimaryTransformationCloud(Ff7BattlePrimaryFamily Family, ImmutableArray<Ff7BattleTransformationSprite> Sprites) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryTransformationDraw(Ff7BattlePrimaryFamily Family, int Frame, ImmutableArray<Ff7BattleTransformationSprite> Sprites) : Ff7BattlePrimaryDraw;

public static partial class Ff7BattlePrimaryEffects
{
    public const int ToadFrames = 12;
    public const int MiniFrames = 8;

    public static Ff7BattlePrimaryState ScheduleTransformation(Ff7BattlePrimaryState state, ushort targets, Ff7BattlePrimaryFamily family, int owner = 0)
    {
        ValidateTargets(targets);
        if (family is not (Ff7BattlePrimaryFamily.Toad or Ff7BattlePrimaryFamily.Mini))
        {
            throw new ArgumentOutOfRangeException(nameof(family));
        }
        PrimaryPass pass = new(state, null);
        pass.Allocate(new Ff7BattlePrimaryResourceRelease { Owner = owner });
        pass.Allocate(new Ff7BattlePrimaryTargetGroup(family, targets, 1) { Owner = owner });
        return pass.Finish(state.Tick, preserveReceipts: true);
    }

    private static void InitializeTransformationTarget(Ff7BattlePrimaryTargetGroup group, int target, PrimaryPass pass, Ff7BattlePrimaryContext context)
    {
        Func<int, int, Vector3> joint = context.JointPoint ?? throw new InvalidOperationException("FFVII transformation requires the target joint selectors.");
        Func<int, int> baseRadius = context.BaseCollisionRadius ?? throw new InvalidOperationException("FFVII transformation requires the unscaled target radius.");
        Ff7BattleBraverPoint anchor = Ff7BattleBraverPoint.At(joint(target, 0));
        int radius = Math.Min(unchecked((short)baseRadius(target)) + 224, 1266);
        bool mini = group.Family == Ff7BattlePrimaryFamily.Mini;
        int offset = mini ? -(anchor.Y >> 1) : 0;
        int height = unchecked((short)(mini ? offset * 4 : -anchor.Y * 2));
        if (radius <= 0 || height == 0)
        {
            throw new InvalidDataException("FFVII transformation requires a positive radius and a nonzero vertical range.");
        }
        int scale = (radius << 12) / (mini ? 540 : 450);
        pass.Allocate(new Ff7BattlePrimaryTransformationController(group.Family, target, anchor, radius, height, mini ? anchor.Y + offset : 0, scale) { Owner = group.Owner });
    }

    private static Ff7BattlePrimaryCallback? ExecuteTransformation(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        switch (callback)
        {
            case Ff7BattlePrimaryTransformationController controller:
                bool mini = controller.Family == Ff7BattlePrimaryFamily.Mini;
                if (controller.Age is >= 2 and <= 27)
                {
                    Func<int> next = pass.Context?.NextCrt ?? throw new InvalidOperationException("FFVII transformation requires the battle random stream.");
                    pass.Allocate(new Ff7BattlePrimaryTransformationCloud(controller.Family, SampleTransformationSprites(controller, mini ? 3 : 4, next)) { Owner = controller.Owner });
                }
                if (controller.Age == (mini ? 28 : 12))
                {
                    pass.Contact(controller.Target);
                    if (mini)
                    {
                        pass.PositionedSounds.Add(new(177, -1, 64, Point: controller.Anchor));
                    }
                }
                return controller.Age == (mini ? 35 : 40) ? null : controller with { Age = controller.Age + 1 };
            case Ff7BattlePrimaryTransformationCloud cloud:
                int frames = cloud.Family == Ff7BattlePrimaryFamily.Mini ? MiniFrames : ToadFrames;
                pass.Emit(new Ff7BattlePrimaryTransformationDraw(cloud.Family, cloud.Age, cloud.Sprites));
                return cloud.Age + 1 == frames ? null : cloud with { Age = cloud.Age + 1 };
            default:
                throw new InvalidDataException("Invalid FFVII transformation callback.");
        }
    }

    private static ImmutableArray<Ff7BattleTransformationSprite> SampleTransformationSprites(Ff7BattlePrimaryTransformationController controller, int count, Func<int> next)
    {
        // Even at nine targets, live groups need at most 9 × 12 × 4 of the 444 particle slots.
        ImmutableArray<Ff7BattleTransformationSprite>.Builder sprites = ImmutableArray.CreateBuilder<Ff7BattleTransformationSprite>(count);
        int diameter = controller.Radius * 2;
        for (int index = 0; index < count; index++)
        {
            short scale = (short)(controller.Scale * (2048 + (next() & 4095)) >> 12);
            short x = unchecked((short)(controller.Anchor.X + next() % diameter - controller.Radius));
            short y = unchecked((short)(controller.YOffset - next() % controller.Height));
            short z = unchecked((short)(controller.Anchor.Z + next() % diameter - controller.Radius));
            sprites.Add(new(x, y, z, scale));
        }
        return sprites.MoveToImmutable();
    }
}
