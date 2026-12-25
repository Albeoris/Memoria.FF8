using System.Collections.Immutable;
using System.Numerics;

namespace Memoria.FF7.Formats;

public sealed record Ff7BattlePrimaryFrogSongInitializer(int Target) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryFrogSongController(int Target, Ff7BattleBraverPoint Position, int Radius, Ff7BattleSearchScopeBasis? Facing = null) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryFrogSongEmitter(int Controller) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryFrogSongNote(int Controller, short Angle) : Ff7BattlePrimaryCallback;
public readonly record struct Ff7BattleFrogSongSprite(Ff7BattleBraverPoint Position, int Scale);
public sealed record Ff7BattlePrimaryFrogSongBurst(ImmutableArray<Ff7BattleFrogSongSprite> Sprites) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryFrogSongDraw(ImmutableArray<Ff7BattleFrogSongSprite> Sprites, int Frame, bool Note, byte Brightness) : Ff7BattlePrimaryDraw;

public static partial class Ff7BattlePrimaryEffects
{
    public static Ff7BattlePrimaryState ScheduleFrogSong(Ff7BattlePrimaryState state, ushort targets, int owner = 0)
    {
        ValidateTargets(targets);
        PrimaryPass pass = new(state, null);
        pass.Allocate(new Ff7BattlePrimaryResourceRelease { Owner = owner });
        pass.Allocate(new Ff7BattlePrimaryFrogSongInitializer(BitOperations.TrailingZeroCount(targets)) { Owner = owner });
        return pass.Finish(state.Tick, preserveReceipts: true);
    }

    private static Ff7BattlePrimaryCallback? ExecuteFrogSong(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        int age = callback.Age;
        switch (callback)
        {
            case Ff7BattlePrimaryFrogSongInitializer initializer:
                Ff7BattlePrimaryContext context = pass.Context ?? throw new InvalidOperationException("FFVII Frog Song requires the selected actor.");
                Ff7BattleBraverPoint point = Ff7BattleBraverPoint.At(context.JointPoint?.Invoke(initializer.Target, 0) ?? throw new InvalidOperationException("FFVII Frog Song requires the selected actor joints."));
                int radius = Math.Min(1266, context.UnscaledRadius(initializer.Target) + 224);
                int slot = pass.Allocate(new Ff7BattlePrimaryFrogSongController(initializer.Target, point, radius) { Owner = initializer.Owner });
                pass.Allocate(new Ff7BattlePrimaryFrogSongEmitter(slot) { Owner = initializer.Owner });
                return null;
            case Ff7BattlePrimaryFrogSongController controller:
                if (age == 17)
                {
                    pass.PositionedSounds.Add(new(308, -1, 64, Point: controller.Position));
                }
                if (age is >= 18 and < 54)
                {
                    pass.Allocate(new Ff7BattlePrimaryFrogSongBurst(FrogSongSprites(controller, pass.Context!.NextCrt)) { Owner = controller.Owner });
                }
                if (age == 30)
                {
                    pass.Contact(controller.Target);
                }
                Ff7BattleSearchScopeBasis? facing = controller.Facing;
                if (age <= 21)
                {
                    SceneCameraPlacement camera = pass.Context?.ScriptCamera?.Invoke() ?? throw new InvalidOperationException("FFVII Frog Song requires the current camera script output.");
                    facing = Ff7BattleEffectMatrix.FaceCameraXZ(controller.Position, camera);
                }
                return age == 60 ? null : controller with { Age = age + 1, Facing = facing };
            case Ff7BattlePrimaryFrogSongEmitter emitter:
                if (age is >= 1 and <= 20)
                {
                    short angle = (short)((7 - (age & 7)) << 9);
                    pass.Allocate(new Ff7BattlePrimaryFrogSongNote(emitter.Controller, angle) { Owner = emitter.Owner });
                }
                return age == 21 ? null : emitter with { Age = age + 1 };
            case Ff7BattlePrimaryFrogSongNote note:
                EmitFrogSongNote(note, pass);
                return age == 12 ? null : note with { Age = age + 1 };
            case Ff7BattlePrimaryFrogSongBurst burst:
                pass.Emit(new Ff7BattlePrimaryFrogSongDraw(burst.Sprites, age, false, 128));
                return age == 11 ? null : burst with { Age = age + 1 };
            default:
                throw new InvalidDataException("Unknown FFVII Frog Song callback.");
        }
    }

    private static ImmutableArray<Ff7BattleFrogSongSprite> FrogSongSprites(Ff7BattlePrimaryFrogSongController controller, Func<int> random)
    {
        Ff7BattleBraverPoint point = controller.Position;
        int height = (short)(-2 * point.Y);
        if (height == 0)
        {
            throw new InvalidDataException("FFVII Frog Song requires a nonzero vertical range.");
        }
        int radius = controller.Radius;
        int scale = (radius << 12) / 450;
        ImmutableArray<Ff7BattleFrogSongSprite>.Builder sprites = ImmutableArray.CreateBuilder<Ff7BattleFrogSongSprite>(4);
        for (int i = 0; i < 4; i++)
        {
            int size = 2048 + random() % 4096;
            short x = (short)(point.X + random() % (radius * 2) - radius);
            short y = (short)(-(random() % height));
            short z = (short)(point.Z + random() % (radius * 2) - radius);
            sprites.Add(new(new(x, y, z), size * scale >> 12));
        }
        return sprites.MoveToImmutable();
    }

    private static void EmitFrogSongNote(Ff7BattlePrimaryFrogSongNote note, PrimaryPass pass)
    {
        if (pass.Slots[note.Controller] is not Ff7BattlePrimaryFrogSongController { Facing: { } facing } controller)
        {
            throw new InvalidDataException("FFVII Frog Song lost its camera-facing note plane.");
        }
        int distance = (controller.Radius >> 2) * (note.Age + 1);
        (short cosine, short sine, _) = Ff7BattleEffectMatrix.RotateYxzRight(new(0, 0, (short)(note.Angle + note.Age * 96)));
        Ff7BattleBraverPoint offset = new((short)(distance * sine / 4096), (short)(-distance * cosine / 4096), 0);
        Ff7BattleBraverPoint position = Ff7BattleEffectMatrix.Add(controller.Position, Ff7BattleEffectMatrix.Transform(offset, facing));
        // Notes younger than eight use the last color written by any note in callback order.
        if (note.Age >= 8)
        {
            pass.FrogSongBrightness = (byte)((12 - note.Age) * 32);
        }
        pass.Emit(new Ff7BattlePrimaryFrogSongDraw([new(position, (controller.Radius << 12) / 1500)], 0, true, pass.FrogSongBrightness));
    }
}
