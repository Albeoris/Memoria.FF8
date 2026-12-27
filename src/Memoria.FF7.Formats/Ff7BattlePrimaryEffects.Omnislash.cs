using System.Collections.Immutable;
using System.Numerics;

namespace Memoria.FF7.Formats;

public sealed record Ff7BattlePrimaryOmnislashController(int Source, ImmutableArray<byte> Targets, Ff7BattleParticlePoint Root, Ff7BattleParticlePoint Step, short Yaw, Ff7BattleParticlePoint Origin, int Row = 0, int Scale = 24576) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryOmnislashBurst(int Target, int Row, Ff7BattleParticlePoint Point, BattleRotationWords Rotation, ImmutableArray<Ff7BattleOmnislashLine> Lines, int Growth = 0) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryOmnislashStream(ImmutableArray<Ff7BattleOmnislashLine> Lines) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryOmnislashLayer(int Resource, Ff7BattleParticlePoint Point, int Scale, BattleRotationWords Rotation = default) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryOmnislashSpray(ImmutableArray<Ff7BattleOmnislashSprite> Particles, bool Hit = false) : Ff7BattlePrimaryCallback;
public readonly record struct Ff7BattleOmnislashLine(Ff7BattleParticlePoint Point, Ff7BattleParticlePoint Step, int Scale, short Yaw = 0, byte Age = 0);
public readonly record struct Ff7BattleOmnislashSprite(Ff7BattleParticlePoint Point, Ff7BattleParticlePoint Step, short Scale);
public sealed record Ff7BattlePrimaryOmnislashModelDraw(int Resource, Ff7BattleParticlePoint Point, int Scale, BattleRotationWords Rotation = default, int Fade = 0, int? Height = null, int? Depth = null) : Ff7BattlePrimaryDraw;
public sealed record Ff7BattlePrimaryOmnislashLinesDraw(int Resource, int Frame, ImmutableArray<Ff7BattleOmnislashLine> Lines) : Ff7BattlePrimaryDraw;
public sealed record Ff7BattlePrimaryOmnislashSpriteDraw(int Resource, int Frame, ImmutableArray<Ff7BattleOmnislashSprite> Sprites) : Ff7BattlePrimaryDraw;
public sealed record Ff7BattlePrimaryOmnislashColumnDraw(Ff7BattleParticlePoint Origin, int Frame, int Height, int Light) : Ff7BattlePrimaryDraw;

public static partial class Ff7BattlePrimaryEffects
{
    // The animation moves to each target before the corresponding damage row is published.
    private static ReadOnlySpan<int> OmnislashSteps => [74, 79, 85, 91, 99, 105, 112, 120, 125, 131, 137, 145, 151, 158, 169];
    private static ReadOnlySpan<int> OmnislashStrikes => [75, 80, 86, 95, 101, 107, 115, 121, 126, 132, 141, 147, 153, 161, 243];

    public static Ff7BattlePrimaryState ScheduleOmnislash(Ff7BattlePrimaryState state, int source, ImmutableArray<byte> targets, Ff7BattlePrimaryContext context)
    {
        if (targets.IsDefaultOrEmpty || targets.Length > OmnislashSteps.Length)
        {
            throw new InvalidDataException("Omnislash requires one to fifteen resolved targets.");
        }
        new Ff7BattlePrimaryIndexedReaction(targets, 0, 1).Validate();
        Ff7BattleParticlePoint root = OmnislashPoint(context.ActorRoot!(source));
        Ff7BattleParticlePoint destination = OmnislashDestination(context, targets[0], root.Z, out _);
        Ff7BattleParticlePoint step = new((short)((destination.X - root.X) / 4), 0, (short)((destination.Z - root.Z) / 4));
        Ff7BattleParticlePoint origin = OmnislashPoint(context.JointPoint!(source, 0)) with { Y = 0 };
        return Schedule(state, new Ff7BattlePrimaryOmnislashController(source, targets, root, step, context.ActorRotation(source).Y, origin));
    }

    private static Ff7BattleParticlePoint OmnislashPoint(Vector3 p) => new((short)p.X, (short)p.Y, (short)p.Z);

    private static Ff7BattleParticlePoint OmnislashDestination(Ff7BattlePrimaryContext context, int target, short sourceZ, out short yaw)
    {
        Ff7BattleParticlePoint root = OmnislashPoint(context.ActorRoot!(target));
        int distance = context.UnscaledRadius(target) + 1500;
        yaw = (short)(root.Z < sourceZ ? 0 : 2048);
        return new(root.X, 0, (short)(root.Z + (yaw == 0 ? distance : -distance)));
    }

    private static Ff7BattlePrimaryCallback? ExecuteOmnislash(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        return callback switch
        {
            Ff7BattlePrimaryOmnislashController controller => AdvanceOmnislash(controller, pass),
            Ff7BattlePrimaryOmnislashBurst burst => AdvanceOmnislashBurst(burst, pass),
            Ff7BattlePrimaryOmnislashLayer layer => AdvanceOmnislashLayer(layer, pass),
            Ff7BattlePrimaryOmnislashSpray spray => AdvanceOmnislashSpray(spray, pass),
            Ff7BattlePrimaryOmnislashStream stream => AdvanceOmnislashStream(stream, pass),
            _ => throw new InvalidDataException("Unknown Omnislash callback.")
        };
    }

    private static Ff7BattlePrimaryCallback? AdvanceOmnislash(Ff7BattlePrimaryOmnislashController controller, PrimaryPass pass)
    {
        int age = controller.Age;
        int source = controller.Source;
        int row = controller.Row;
        int scale = controller.Scale;
        short yaw = controller.Yaw;
        Ff7BattlePrimaryContext context = pass.Context!;
        switch (age)
        {
            case 0:
                pass.StageRed = 96;
                pass.StageGreen = 0;
                pass.StageBlue = 0;
                pass.FadeTo(4096, 10);
                PlaySound(654, Ff7BattleSoundRouting.PreloadedChannel);
                break;
            case 20:
                PlaySound(392, Ff7BattleSoundRouting.DirectChannel, 2);
                break;
            case 30:
                PlaySound(0, Ff7BattleSoundRouting.DirectChannel);
                break;
            case 169:
                pass.Allocate(new Ff7BattlePrimaryOmnislashStream([]) { Owner = controller.Owner });
                break;
            case 171:
                PlaySound(48, Ff7BattleSoundRouting.DirectChannel);
                pass.Allocate(new Ff7BattlePrimaryOmnislashLayer(8, OmnislashPoint(context.JointPoint!(source, 0)) with { Y = 0 }, 32512) { Owner = controller.Owner });
                break;
            case 185:
                scale = 128;
                PlaySound(577, Ff7BattleSoundRouting.PreloadedChannel);
                break;
            case 219:
                PlaySound(393, Ff7BattleSoundRouting.DirectChannel);
                break;
            case 265:
                pass.StageTransparency = 0;
                break;
            case 279:
                ReadOnlySpan<ushort> sounds = [654, 392, 26, 316, 27, 48, 577, 393, 645, 554, 6];
                foreach (ushort sound in sounds)
                {
                    pass.ReleaseSound(sound, 15);
                }
                return null;
        }
        if (age < 60)
        {
            int growth = Math.Min(age, 20);
            int height = growth * (41 - growth) * 50;
            pass.Emit(new Ff7BattlePrimaryOmnislashColumnDraw(controller.Origin, age, height, 128 - Math.Max(0, age - 52) * 16));
            if (age < 48)
            {
                LaunchOmnislashSmoke(pass, controller.Origin, 4, 600, -100);
            }
        }
        if (age is >= 20 and < 60 or >= 185 and < 225)
        {
            scale = DrawOmnislashCharge(pass, source, yaw, age, scale);
        }
        if (age is >= 69 and <= 71)
        {
            int frame = age - 68;
            Ff7BattleParticlePoint point = new((short)(controller.Root.X + frame * controller.Step.X), controller.Root.Y, (short)(controller.Root.Z + frame * controller.Step.Z));
            WriteLimitPlacement(pass, source, point, yaw);
            LaunchOmnislashSmoke(pass, point, 2, 200, -100);
            if (age == 69)
            {
                pass.PositionedSounds.Add(new(26, -1, 64, Point: new(point.X, point.Y, point.Z), Routing: Ff7BattleSoundRouting.DirectChannel));
            }
        }
        if (age is >= 171 and < 181)
        {
            LaunchOmnislashSmoke(pass, OmnislashPoint(context.JointPoint!(source, 11)), 1, 100, 100);
        }
        if (row < controller.Targets.Length && age == OmnislashSteps[row])
        {
            int target = controller.Targets[row];
            Ff7BattleParticlePoint destination = OmnislashDestination(context, target, controller.Root.Z, out yaw);
            WriteLimitPlacement(pass, source, destination, yaw);
            LaunchOmnislashSmoke(pass, OmnislashPoint(context.JointPoint!(source, 11)), 4, 200, -100);
        }
        if (row < controller.Targets.Length && age == OmnislashStrikes[row])
        {
            StrikeOmnislash(pass, source, controller.Targets[row], row, yaw);
            row++;
        }
        if (age is >= 250 and < 270)
        {
            byte light = (byte)Math.Clamp(SilkSine(Math.Max(0, age - 251) * 102) * 384 >> 12, 0, 255);
            pass.Emit(new Ff7BattlePrimaryGeyserFlashDraw(light, light, light));
        }
        return controller with { Age = age + 1, Row = row, Yaw = yaw, Scale = scale };

        void PlaySound(ushort sound, Ff7BattleSoundRouting routing, int channel = 1)
        {
            pass.PositionedSounds.Add(new(sound, -1, 64, channel, Point: Ff7BattleBraverPoint.At(context.ActorRoot!(source)), Routing: routing));
        }
    }

    private static int DrawOmnislashCharge(PrimaryPass pass, int source, short yaw, int age, int scale)
    {
        bool final = age >= 185;
        int frame = age - (final ? 185 : 20);
        Ff7BattlePrimaryContext context = pass.Context!;
        Ff7BattleParticlePoint joint = OmnislashPoint(context.JointPoint!(source, 6));
        Ff7BattleParticlePoint anchor = joint with { Y = (short)(joint.Y + (final ? 700 : -700)), Z = (short)(joint.Z + (final ? yaw == 0 ? 500 : -500 : 0)) };
        pass.Emit(new Ff7BattlePrimaryOmnislashModelDraw(final ? 6 : 5, anchor, scale, Fade: final ? Math.Max(0, frame - 32) * 512 : 0));
        if (frame < 10)
        {
            scale = final ? scale + (10 - frame) * 20 : scale * 192 / 256;
        }
        if (frame < 28 && (final || frame >= 10))
        {
            short roll = (short)(context.NextCrt() & 4095);
            int size = final ? 8192 + (context.NextCrt() & 4095) : 32512;
            pass.Allocate(new Ff7BattlePrimaryOmnislashLayer(final ? 10 : 7, anchor, size, new(0, 0, roll)));
        }
        if (frame >= 32)
        {
            scale = final ? scale + (40 - frame) * 200 : scale * 224 / 256;
        }
        return scale;
    }

    private static void StrikeOmnislash(PrimaryPass pass, int source, int target, int row, short yaw)
    {
        ReadOnlySpan<short> angles = [1024, 512, -1, 1024, 0, 512, -1, 1024, -512, -1, 0, 1024, 512, -512, 0];
        ReadOnlySpan<byte> pulses = [32, 96, 96, 96, 96, 16, 96, 16, 96, 96, 64, 8, 32, 32, 96, 32, 96, 32, 64, 16, 32, 32, 64, 16, 32, 16, 64, 32, 16, 8, 8, 32, 16, 8, 16, 32, 16, 0, 8];
        bool final = row == 14;
        pass.TargetReactions.Add(new(target, false) { Row = checked((byte)row) });
        Ff7BattleParticlePoint point = OmnislashPoint(pass.Context!.JointPoint!(target, 0));
        BattleRotationWords angle = angles[row] == -1 ? new(1024, 0, 0) : new(0, yaw, angles[row]);
        ImmutableArray<Ff7BattleOmnislashLine> lines = OmnislashSpokes(point, row, angle, pass.Context.NextCrt);
        pass.Allocate(new Ff7BattlePrimaryOmnislashBurst(target, row, point, angle, lines));
        Ff7BattleBraverPoint root = Ff7BattleBraverPoint.At(pass.Context.ActorRoot!(source));
        pass.PositionedSounds.Add(new((ushort)(final ? 645 : 316), -1, 64, Point: root, Routing: final ? Ff7BattleSoundRouting.PreloadedChannel : Ff7BattleSoundRouting.DirectChannel));
        pass.PositionedSounds.Add(new((ushort)(final ? 554 : 27), -1, 64, 2, Point: root, Routing: Ff7BattleSoundRouting.DirectChannel));
        if (row <= 13)
        {
            pass.StageRed = row < 13 ? pulses[row * 3] : (byte)0;
            pass.StageGreen = row < 13 ? pulses[row * 3 + 1] : (byte)0;
            pass.StageBlue = row < 13 ? pulses[row * 3 + 2] : (byte)0;
        }
    }
}
