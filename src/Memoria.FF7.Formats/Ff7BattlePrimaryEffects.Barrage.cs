using System.Numerics;

namespace Memoria.FF7.Formats;

public sealed record Ff7BattlePrimaryBarrageInitializer(ushort Targets, bool Shrapnel) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryBarrageController(ushort Targets, Ff7BattleCloudCenter Center, Ff7BattleCloudPath? Path) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryBarrageSprite(int StartTick, Ff7BattleCloudSprite Sprite, bool Smoke) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryBarrageDraw(Ff7BattleCloudSprite Sprite, bool Smoke, int Frame) : Ff7BattlePrimaryDraw;

public static partial class Ff7BattlePrimaryEffects
{
    public static Ff7BattlePrimaryState ScheduleBarrage(Ff7BattlePrimaryState state, ushort targets, bool shrapnel, int owner = 0)
    {
        ValidateTargets(targets);
        PrimaryPass pass = new(state, null);
        pass.Allocate(new Ff7BattlePrimaryResourceRelease { Owner = owner });
        pass.Allocate(new Ff7BattlePrimaryBarrageInitializer(targets, shrapnel) { Owner = owner });
        return pass.Finish(state.Tick, preserveReceipts: true);
    }

    private static Ff7BattlePrimaryCallback? ExecuteBarrage(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        switch (callback)
        {
            case Ff7BattlePrimaryBarrageInitializer initializer:
                Ff7BattlePrimaryContext context = pass.Context ?? throw new InvalidOperationException("FFVII explosions require the battle context.");
                Vector3 root = context.TargetMaskCenter?.Invoke(initializer.Targets) ?? throw new InvalidOperationException("FFVII explosions require the selected actor roots.");
                Ff7BattleCloudCenter center = new((short)root.X, (short)root.Z);
                Ff7BattleCloudPath? path = initializer.Shrapnel ? ShrapnelPath(center, context) : null;
                pass.Allocate(new Ff7BattlePrimaryBarrageController(initializer.Targets, path?.Center ?? center, path) { Owner = initializer.Owner });
                return null;
            case Ff7BattlePrimaryBarrageController controller:
                return AdvanceBarrage(controller, pass);
            case Ff7BattlePrimaryBarrageSprite sprite:
                int frame = pass.Tick - sprite.StartTick;
                pass.Emit(new Ff7BattlePrimaryBarrageDraw(sprite.Sprite, sprite.Smoke, frame));
                return frame >= (sprite.Smoke ? 7 : 15) ? null : sprite;
            default:
                throw new InvalidDataException("Unknown FFVII explosion callback.");
        }
    }

    private static Ff7BattleCloudPath ShrapnelPath(Ff7BattleCloudCenter center, Ff7BattlePrimaryContext context)
    {
        SceneCameraPlacement camera = context.ScriptCamera?.Invoke() ?? throw new InvalidOperationException("FFVII Shrapnel requires the current script camera.");
        (short dx, _, short dz) = Ff7BattleSearchScopeEffect.NormalizeComponents(new(center.X - camera.Position.X, 0, center.Z - camera.Position.Z), out _);
        const int distance = 3744;
        const int speed = 2 * distance / 30;
        Ff7BattleCloudCenter start = new((short)(center.X - (distance * dx >> 12)), (short)(center.Z - (distance * dz >> 12)));
        short phase = (short)(context.NextCrt() % 60 + 200);
        return new(start, new((short)(speed * dx >> 12), (short)(speed * dz >> 12)), new((short)-dz, dx), speed, phase, phase);
    }

    private static Ff7BattlePrimaryCallback? AdvanceBarrage(Ff7BattlePrimaryBarrageController controller, PrimaryPass pass)
    {
        int age = controller.Age;
        Ff7BattleCloudCenter center = controller.Center;
        Ff7BattleCloudPath? path = controller.Path;
        bool shrapnel = path.HasValue;
        if (age >= 2 && age < (shrapnel ? 35 : 37))
        {
            Func<int> next = pass.Context!.NextCrt;
            if (shrapnel)
            {
                Ff7BattleSpriteCloud cloud = new(ShrapnelSprite(center, next), ShrapnelSprite(center, next), ShrapnelSprite(center, next), ShrapnelSprite(center, next));
                pass.Allocate(new Ff7BattlePrimaryWindCloud(cloud, Shrapnel: true) { Owner = controller.Owner });
            }
            else
            {
                EmitBarrageSprite(pass, controller, next, smoke: false);
                EmitBarrageSprite(pass, controller, next, smoke: true);
            }
            if (age % (shrapnel ? 4 : 2) == 0)
            {
                pass.PositionedSounds.Add(new(124, -1, 64, Point: new(center.X, (short)(shrapnel ? 0 : -1344), center.Z)));
            }
        }
        if (age == (shrapnel ? 37 : 44))
        {
            pass.ContactMask(controller.Targets);
        }
        if (path is { } travel)
        {
            path = AdvanceCloudPath(travel, out center);
            pass.ShrapnelCenter = center;
        }
        return age >= (shrapnel ? 43 : 52) ? null : controller with { Center = center, Path = path, Age = age + 1 };
    }

    private static Ff7BattleCloudSprite ShrapnelSprite(Ff7BattleCloudCenter center, Func<int> next)
    {
        int scale = 5898 * ((next() & 4095) + 2048) >> 12;
        short x = (short)(center.X + next() % 1728 - 864);
        short y = (short)(next() % 1728 - 864);
        short z = (short)(center.Z + next() % 1728 - 864);
        return new(x, y, z, (short)scale);
    }

    private static void EmitBarrageSprite(PrimaryPass pass, Ff7BattlePrimaryBarrageController controller, Func<int> next, bool smoke)
    {
        int factor = (896 << 12) / (smoke ? 200 : 180);
        int count = 1 + (next() & 1);
        for (int index = 0; index < count; index++)
        {
            int size = smoke ? next() % 4352 + 1792 : next() % 5120 + 2048;
            short x = (short)(controller.Center.X + next() % 4928 - 2464);
            short y = (short)-(next() % 2016);
            short z = (short)(controller.Center.Z + next() % 4928 - 2464);
            // The ring consumes both samples but the draw callback only reads the first.
            if (index == 0)
            {
                Ff7BattleCloudSprite sprite = new(x, y, z, unchecked((short)(size * factor >> 12)));
                pass.Allocate(new Ff7BattlePrimaryBarrageSprite(pass.Tick, sprite, smoke) { Owner = controller.Owner });
            }
        }
    }
}
