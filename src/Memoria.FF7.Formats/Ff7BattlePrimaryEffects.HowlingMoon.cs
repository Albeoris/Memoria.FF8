using System.Numerics;

namespace Memoria.FF7.Formats;

public sealed record Ff7BattlePrimaryHowlingMoonController(int Source, ushort Targets, Ff7BattleBraverPoint? Anchor = null, Ff7BattleParticlePoint Center = default, int Radius = 0) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryHowlingMoonLayer(Ff7BattleFangSprite[] Sprites) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryHowlingMoonDraw(int Resource, int Frame, int Brightness, Ff7BattleParticlePoint Center = default, int Ripple = 0, Ff7BattleSearchScopeBasis? Basis = null, Ff7BattleFangSprite[]? Sprites = null) : Ff7BattlePrimaryDraw;

public static partial class Ff7BattlePrimaryEffects
{
    public static Ff7BattlePrimaryState ScheduleHowlingMoon(Ff7BattlePrimaryState state, int source, ushort targets, int owner = 0)
    {
        ValidateTargets(targets);
        return ScheduleWithRelease(state, new Ff7BattlePrimaryHowlingMoonController(source, targets) { Owner = owner });
    }

    private static Ff7BattlePrimaryCallback? ExecuteHowlingMoon(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        if (callback is Ff7BattlePrimaryHowlingMoonController controller)
        {
            return AdvanceHowlingMoon(controller, pass, pass.Context!);
        }
        Ff7BattlePrimaryHowlingMoonLayer layer = (Ff7BattlePrimaryHowlingMoonLayer)callback;
        int age = layer.Age;
        int brightness = 96 - Math.Max(0, age - 9) * 16;
        pass.Emit(new Ff7BattlePrimaryHowlingMoonDraw(3, age, brightness, Sprites: layer.Sprites));
        if (age == 15)
        {
            return null;
        }
        Ff7BattleFangSprite[] next = new Ff7BattleFangSprite[layer.Sprites.Length];
        for (int i = 0; i < next.Length; i++)
        {
            Ff7BattleFangSprite sprite = layer.Sprites[i];
            Ff7BattleParticlePoint p = sprite.Point;
            Ff7BattleParticlePoint v = sprite.Velocity;
            next[i] = new(new((short)(p.X + v.X), p.Y, (short)(p.Z + v.Z)), new((short)(v.X - (v.X >> 3)), 0, (short)(v.Z - (v.Z >> 3))), sprite.Scale);
        }
        return layer with { Age = age + 1, Sprites = next };
    }

    private static Ff7BattlePrimaryHowlingMoonController? AdvanceHowlingMoon(Ff7BattlePrimaryHowlingMoonController controller, PrimaryPass pass, Ff7BattlePrimaryContext context)
    {
        int age = controller.Age;
        int source = controller.Source;
        Ff7BattleBraverPoint? anchor = controller.Anchor;
        Ff7BattleParticlePoint center = controller.Center;
        int radius = controller.Radius;
        if (age == 0)
        {
            anchor = Ff7BattleBraverPoint.At(context.JointPoint?.Invoke(source, 0) ?? throw new InvalidOperationException("FFVII Howling Moon requires a source joint."));
            radius = Math.Min(1900, context.UnscaledRadius(source) + 384);
            pass.PositionedSounds.Add(new(296, -1, 64, Point: anchor, Routing: Ff7BattleSoundRouting.DirectChannel));
            pass.PositionedSounds.Add(new(426, -1, 64, Channel: 2, Point: anchor, Routing: Ff7BattleSoundRouting.PreloadedChannel));
        }
        if (age is 2 or >= 58 and <= 60)
        {
            Vector3 origin = context.ActorRoot?.Invoke(source) ?? throw new InvalidOperationException("FFVII Howling Moon requires the actor root.");
            if (age == 2)
            {
                center = new((short)origin.X, (short)(origin.Y - 2400), (short)origin.Z);
            }
            else
            {
                Ff7BattleFangSprite[] sprites = new Ff7BattleFangSprite[16];
                for (int i = 0; i < sprites.Length; i++)
                {
                    int angle = context.NextCrt() & 4095;
                    int distance = 200 + context.NextCrt() % 80;
                    int speed = 80 + context.NextCrt() % 50;
                    int scale = 3200 * (2560 + context.NextCrt() % 1536) >> 12;
                    int dx = Ff7BattleSearchScopeEffect.Sine(angle);
                    int dz = Ff7BattleSearchScopeEffect.Sine(angle + 1024);
                    Ff7BattleParticlePoint position = new((short)(origin.X + (dx * distance >> 12)), (short)origin.Y, (short)(origin.Z + (dz * distance >> 12)));
                    sprites[i] = new(position, new((short)(dx * speed >> 12), 0, (short)(dz * speed >> 12)), scale);
                }
                pass.Allocate(new Ff7BattlePrimaryHowlingMoonLayer(sprites) { Owner = controller.Owner });
            }
        }

        if (age is >= 2 and <= 67)
        {
            SceneCameraPlacement camera = context.ScriptCamera?.Invoke() ?? throw new InvalidOperationException("FFVII Howling Moon requires its script camera.");
            int frame = age - 2;
            Vector3 delta = camera.Position - anchor!.Position;
            (short x, _, short z) = Ff7BattleSearchScopeEffect.NormalizeComponents(delta with { Y = 0 }, out _);
            Ff7BattleParticlePoint position = new((short)(center.X - (x * radius >> 12)), center.Y, (short)(center.Z - (z * radius >> 12)));
            Ff7BattleSearchScopeBasis level = Ff7BattleEffectMatrix.FaceCameraXZ(anchor, camera);
            (short dx, short dy, short dz) = Ff7BattleSearchScopeEffect.NormalizeComponents(delta, out _);
            int angle = EffectDirectionAngle(new(x, 0, z), new(dx, dy, dz), out Ff7BattleParticlePoint axis);
            Ff7BattleSearchScopeBasis pitch = EffectAxisRotation(axis, angle);
            Ff7BattleSearchScopeBasis basis = Ff7BattleEffectMatrix.Scale(Ff7BattleEffectMatrix.Compose(level, pitch), 3200, 3200, 3200);
            int ripple = frame switch
            {
                <= 12 => Ff7BattleSearchScopeEffect.Sine(frame * 85 + 1024) >> 1,
                >= 49 => Ff7BattleSearchScopeEffect.Sine((frame - 49) * 64) >> 1,
                _ => 0
            };
            int brightness = Math.Min(8, Math.Min(frame, 65 - frame)) * 12;
            pass.Emit(new Ff7BattlePrimaryHowlingMoonDraw(frame is <= 12 or >= 49 ? 1 : 0, frame, brightness, position, ripple, basis));
        }

        pass.StageRed = age < 70 ? (byte)64 : (byte)0;
        pass.StageGreen = 0;
        pass.StageBlue = 0;
        pass.StageTransparency = (short)(Math.Min(8, Math.Min(age, 70 - age)) * 256);
        if (age == 65)
        {
            pass.ContactMask(controller.Targets);
        }
        if (age == 70)
        {
            pass.PositionedSounds.Add(new(0, -1, 64, Point: anchor));
            pass.ReleaseSound(426, 15);
            return null;
        }
        return controller with { Age = age + 1, Anchor = anchor, Radius = radius, Center = center };
    }

    private static int EffectDirectionAngle(Ff7BattleParticlePoint from, Ff7BattleParticlePoint to, out Ff7BattleParticlePoint axis)
    {
        int dot = (from.X * to.X + from.Y * to.Y + from.Z * to.Z) >> 12;
        int cx = (from.Y * to.Z - from.Z * to.Y) / 4096;
        int cy = (from.Z * to.X - from.X * to.Z) / 4096;
        int cz = (from.X * to.Y - from.Y * to.X) / 4096;
        int magnitude = (int)Math.Sqrt(((cx * cx + cy * cy + cz * cz) >> 12) * 4096);
        (short ax, short ay, short az) = Ff7BattleSearchScopeEffect.NormalizeComponents(new(cx, cy, cz), out _);
        axis = new(ax, ay, az);
        return (int)(Math.Atan2(magnitude, dot) * 2048 / Math.PI);
    }

    private static Ff7BattleSearchScopeBasis EffectAxisRotation(Ff7BattleParticlePoint axisVector, int angle)
    {
        (short ax, short ay, short az) = axisVector;
        int sine = Ff7BattleSearchScopeEffect.Sine(angle);
        int cosine = Ff7BattleSearchScopeEffect.Sine(angle + 1024);
        int xy = (ax * ay >> 12) * (4096 - cosine) >> 12;
        int xz = (ax * az >> 12) * (4096 - cosine) >> 12;
        int yz = (ay * az >> 12) * (4096 - cosine) >> 12;
        int sx = ax * sine >> 12;
        int sy = ay * sine >> 12;
        int sz = az * sine >> 12;
        return new(
            new(Diagonal(ax), (short)(xy + sz), (short)(xz - sy)),
            new((short)(xy - sz), Diagonal(ay), (short)(yz + sx)),
            new((short)(xz + sy), (short)(yz - sx), Diagonal(az)));

        short Diagonal(int axis)
        {
            int square = axis * axis >> 12;
            return (short)(square + ((4096 - square) * cosine >> 12));
        }
    }

    public static int HowlingMoonRowOffset(Ff7BattlePrimaryHowlingMoonDraw draw, int row)
    {
        return draw.Ripple * Ff7BattleSearchScopeEffect.Sine(draw.Frame * 128 + row * 32) >> 12;
    }
}
