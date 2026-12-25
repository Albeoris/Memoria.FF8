using System.Collections.Immutable;
using System.Numerics;

namespace Memoria.FF7.Formats;

public sealed record Ff7BattlePrimaryBadBreathInitializer(ushort Targets, bool Shady = false) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryBadBreathController(ushort Targets, Ff7BattleBraverPoint Center, bool Shady = false) : Ff7BattlePrimaryCallback;
public readonly record struct Ff7BattleBadBreathSprite(Ff7BattleBraverPoint Position, int Scale);
public sealed record Ff7BattlePrimaryBadBreathCloud(ImmutableArray<Ff7BattleBadBreathSprite> Sprites, bool Shady = false) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryBadBreathDraw(ImmutableArray<Ff7BattleBadBreathSprite> Sprites, int Frame, bool Shady = false) : Ff7BattlePrimaryDraw;

public static partial class Ff7BattlePrimaryEffects
{
    public const int BadBreathFrames = 12;

    public static Ff7BattlePrimaryState ScheduleBadBreath(Ff7BattlePrimaryState state, ushort targets, int owner = 0)
    {
        ValidateTargets(targets);
        return ScheduleWithRelease(state, new Ff7BattlePrimaryBadBreathInitializer(targets) { Owner = owner });
    }

    public static Ff7BattlePrimaryState ScheduleShadyBreath(Ff7BattlePrimaryState state, ushort targets, int owner = 0)
    {
        ValidateTargets(targets);
        return Schedule(state, new Ff7BattlePrimaryBadBreathInitializer(targets, Shady: true) { Owner = owner });
    }

    private static Ff7BattlePrimaryCallback? ExecuteBadBreath(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        switch (callback)
        {
            case Ff7BattlePrimaryBadBreathInitializer initializer:
                Func<ushort, Vector3> targetCenter = pass.Context?.TargetMaskCenter ?? throw new InvalidOperationException("FFVII Bad Breath requires the selected actors' root bounds.");
                Ff7BattleBraverPoint center = Ff7BattleBraverPoint.At(targetCenter(initializer.Targets));
                pass.Allocate(new Ff7BattlePrimaryBadBreathController(initializer.Targets, center, initializer.Shady) { Owner = initializer.Owner });
                return null;

            case Ff7BattlePrimaryBadBreathController controller:
                if (controller.Age is >= 2 and <= 32)
                {
                    Func<int> random = pass.Context?.NextCrt ?? throw new InvalidOperationException("FFVII Bad Breath requires the presentation random stream.");
                    pass.Allocate(new Ff7BattlePrimaryBadBreathCloud(CreateBadBreathSprites(controller.Center, random), controller.Shady) { Owner = controller.Owner });
                }
                if (controller.Age == 40)
                {
                    pass.ContactMask(controller.Targets);
                }
                return controller.Age >= 48 ? null : controller with { Age = controller.Age + 1 };

            case Ff7BattlePrimaryBadBreathCloud cloud:
                if (cloud.Sprites.IsDefault || cloud.Sprites.Length != 4 || (uint)cloud.Age >= BadBreathFrames)
                {
                    throw new InvalidDataException("Invalid FFVII Bad Breath sprite group.");
                }
                pass.Emit(new Ff7BattlePrimaryBadBreathDraw(cloud.Sprites, cloud.Age, cloud.Shady));
                return cloud.Age + 1 == BadBreathFrames ? null : cloud with { Age = cloud.Age + 1 };

            default:
                throw new InvalidDataException("Invalid FFVII Bad Breath callback.");
        }
    }

    private static ImmutableArray<Ff7BattleBadBreathSprite> CreateBadBreathSprites(Ff7BattleBraverPoint center, Func<int> random)
    {
        // All 124 sprites fit the native 222-entry pool. Each callback keeps its four consecutive entries.
        const int radius = 2240;
        const int height = 2016;
        ImmutableArray<Ff7BattleBadBreathSprite>.Builder sprites = ImmutableArray.CreateBuilder<Ff7BattleBadBreathSprite>(4);
        for (int index = 0; index < 4; index++)
        {
            int scale = 0x27D2 * (0x800 + random() % 4096) >> 12;
            short x = unchecked((short)(center.X + random() % (2 * radius) - radius));
            short y = (short)(-(random() % height));
            short z = unchecked((short)(center.Z + random() % (2 * radius) - radius));
            sprites.Add(new(new(x, y, z), scale));
        }
        return sprites.MoveToImmutable();
    }
}
