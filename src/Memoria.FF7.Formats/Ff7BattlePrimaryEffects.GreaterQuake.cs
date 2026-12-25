using System.Collections.Immutable;
using System.Numerics;

namespace Memoria.FF7.Formats;

public readonly record struct Ff7BattleQuakeEmission(short Age, short Angle, short Scale);
public readonly record struct Ff7BattleQuakeFlash(short Age, short X, short Z);
public sealed record Ff7BattleQuakeEmissionTables(ImmutableArray<Ff7BattleQuakeEmission> Single, ImmutableArray<Ff7BattleQuakeEmission> Multiple, ImmutableArray<Ff7BattleQuakeFlash> Flashes);

public enum Ff7BattleQuakeLayer
{
    Light,
    Flash,
    Smoke,
    Ground,
    Fragments,
    Stone
}

public sealed record Ff7BattlePrimaryQuakeInitializer(ushort Targets, bool Third) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryQuakeLauncher(ushort Targets, bool Third, Ff7BattleBraverPoint Position, int Radius, ImmutableArray<ushort> Seeds) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryQuakeRing(bool Third, Ff7BattleBraverPoint Position, Ff7BattleQuakeLayer Layer, int Scale, int Angle = 0, int Index = 0, int Step = 0, int Fade = 0) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryQuakeTerrain(ushort Targets, bool Third, Ff7BattleBraverPoint Position, int Step, ImmutableArray<ushort> Seeds) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryQuakeDebris(bool Third, Ff7BattleBraverPoint Position, int U, int Scale, int Velocity, int Gravity) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryQuakeLayerDraw(bool Third, Ff7BattleBraverPoint Position, Ff7BattleQuakeLayer Layer, int Frame, int ScaleX, int ScaleY, int ScaleZ, int Angle = 0, int Index = 0, int Brightness = 128) : Ff7BattlePrimaryDraw
{
    public ImmutableArray<ushort> Seeds { get; init; } = [];
    public bool Multiple { get; init; }
}

public static partial class Ff7BattlePrimaryEffects
{
    public const int QuakeFragmentCount = 96;

    public static Ff7BattlePrimaryState ScheduleQuake2(Ff7BattlePrimaryState state, ushort targets, int owner = 0) => ScheduleGreaterQuake(state, targets, false, owner);
    public static Ff7BattlePrimaryState ScheduleQuake3(Ff7BattlePrimaryState state, ushort targets, int owner = 0) => ScheduleGreaterQuake(state, targets, true, owner);

    private static Ff7BattlePrimaryState ScheduleGreaterQuake(Ff7BattlePrimaryState state, ushort targets, bool third, int owner)
    {
        ValidateTargets(targets);
        PrimaryPass pass = new(state, null);
        pass.Allocate(new Ff7BattlePrimaryResourceRelease { Owner = owner });
        pass.Allocate(new Ff7BattlePrimaryQuakeInitializer(targets, third) { Owner = owner });
        return pass.Finish(state.Tick, preserveReceipts: true);
    }

    private static Ff7BattlePrimaryCallback? ExecuteGreaterQuake(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        Ff7BattlePrimaryContext context = pass.Context ?? throw new InvalidOperationException("FFVII Quake requires the selected actor positions and battle random stream.");
        switch (callback)
        {
            case Ff7BattlePrimaryQuakeInitializer initializer:
            {
                bool third = initializer.Third;
                bool multiple = !BitOperations.IsPow2(initializer.Targets);
                Ff7BattleBraverPoint center = Ff7BattleBraverPoint.At(context.TargetMaskCenter?.Invoke(initializer.Targets) ?? throw new InvalidOperationException("FFVII Quake requires the selected actor roots."));
                Ff7BattleBraverPoint position = center;
                int radius = third ? 2048 : 1120;
                if (!multiple)
                {
                    int slot = BitOperations.TrailingZeroCount(initializer.Targets);
                    Vector3 joint = context.JointPoint?.Invoke(slot, 0) ?? throw new InvalidOperationException("FFVII Quake requires the selected actor joints.");
                    position = Ff7BattleBraverPoint.At(joint with { Y = 0 });
                    int baseRadius = unchecked((short)(context.UnscaledRadius(slot) + (third ? 512 : 224)));
                    radius = Math.Min(baseRadius, 1900);
                }

                bool cached = third && multiple;
                ushort sound = third ? (ushort)88 : (ushort)(multiple ? 212 : 64);
                pass.PositionedSounds.Add(new(sound, -1, 64, Point: center, PlayCached: cached));
                if (cached)
                {
                    pass.PositionedSounds.Add(new(89, -1, 64, Point: center, PlayCached: true));
                }
                ImmutableArray<ushort> seeds = [];
                if (third || multiple)
                {
                    ImmutableArray<ushort>.Builder random = ImmutableArray.CreateBuilder<ushort>(QuakeFragmentCount);
                    for (int face = 0; face < QuakeFragmentCount; face++)
                    {
                        random.Add((ushort)context.NextCrt());
                    }
                    seeds = random.MoveToImmutable();
                }
                pass.Allocate(new Ff7BattlePrimaryQuakeLauncher(initializer.Targets, third, position, radius, seeds) { Owner = initializer.Owner });
                return null;
            }
            case Ff7BattlePrimaryQuakeLauncher launcher:
                return LaunchQuakeLayers(launcher, pass, context);
            case Ff7BattlePrimaryQuakeRing ring:
                return AdvanceQuakeLight(ring, pass);
            case Ff7BattlePrimaryQuakeTerrain terrain:
                return AdvanceQuakeTerrain(terrain, pass, context);
            case Ff7BattlePrimaryQuakeDebris debris:
            {
                int brightness = pass.QuakeStoneBrightness(debris);
                pass.Emit(new Ff7BattlePrimaryQuakeLayerDraw(debris.Third, debris.Position, Ff7BattleQuakeLayer.Stone, debris.Age, debris.Scale, debris.Scale, 4096, Index: debris.U, Brightness: brightness));
                if (debris.Age >= 7)
                {
                    return null;
                }
                return debris with
                {
                    Age = debris.Age + 1,
                    Velocity = debris.Velocity + debris.Gravity,
                    Position = debris.Position with { Y = unchecked((short)(debris.Position.Y + debris.Velocity)) }
                };
            }
            default:
                throw new InvalidOperationException("Unexpected FFVII Quake callback.");
        }
    }

    private sealed partial class PrimaryPass
    {
        private int quakeStoneBrightness;

        public int QuakeStoneBrightness(Ff7BattlePrimaryQuakeDebris debris)
        {
            // The first four frames use the last color written to the shared sprite.
            if (debris.Age >= 4)
            {
                quakeStoneBrightness = 128 - (debris.Age - 4) * 32;
            }
            if (quakeStoneBrightness == 0)
            {
                quakeStoneBrightness = 128;
                for (int index = previous.Draws.Count - 1; index >= 0; index--)
                {
                    if (previous.Draws[index] is Ff7BattlePrimaryQuakeLayerDraw { Layer: Ff7BattleQuakeLayer.Stone } stone && stone.Third == debris.Third && stone.Owner == debris.Owner)
                    {
                        quakeStoneBrightness = stone.Brightness;
                        break;
                    }
                }
            }
            return quakeStoneBrightness;
        }
    }

    private static Ff7BattlePrimaryCallback? LaunchQuakeLayers(Ff7BattlePrimaryQuakeLauncher launcher, PrimaryPass pass, Ff7BattlePrimaryContext context)
    {
        int age = launcher.Age;
        int radius = launcher.Radius;
        bool multiple = !BitOperations.IsPow2(launcher.Targets);
        Ff7BattleBraverPoint center = launcher.Position;
        int end;
        if (launcher.Third)
        {
            Ff7BattleQuakeEmissionTables tables = context.QuakeEmissionTables?.Invoke() ?? throw new InvalidOperationException("FFVII Quake3 requires the original light tables.");
            ImmutableArray<Ff7BattleQuakeEmission> lights = multiple ? tables.Multiple : tables.Single;
            for (int index = 0; index < lights.Length; index++)
            {
                Ff7BattleQuakeEmission light = lights[index];
                if (light.Age == age)
                {
                    int scale = ((radius * light.Scale >> 12) << 12) / 2500;
                    pass.Allocate(new Ff7BattlePrimaryQuakeRing(true, center, Ff7BattleQuakeLayer.Light, scale, light.Angle, index & 3, scale / 7) { Owner = launcher.Owner });
                    break;
                }
            }
            if (multiple)
            {
                foreach (Ff7BattleQuakeFlash flash in tables.Flashes)
                {
                    if (flash.Age == age)
                    {
                        QuakeFlash(pass, launcher, flash.X, flash.Z);
                        break;
                    }
                }
            }
            if (age == (multiple ? 12 : 8))
            {
                int step = radius / 12;
                pass.Allocate(new Ff7BattlePrimaryQuakeTerrain(launcher.Targets, true, center, step, launcher.Seeds) { Owner = launcher.Owner });
                if (multiple)
                {
                    pass.Allocate(new Ff7BattlePrimaryQuakeRing(true, center, Ff7BattleQuakeLayer.Smoke, step, Step: step + (step >> 1)) { Owner = launcher.Owner });
                }
            }
            end = lights[^1].Age + 1;
        }
        else
        {
            switch (age)
            {
                case 1:
                case 5:
                case 10 when multiple:
                case 14 when multiple:
                    int scale = (radius << (multiple && age < 10 ? 13 : 12)) / 2500;
                    int angle = age is 1 or 10 ? 256 : 2304;
                    int step = age switch { 1 => 186, 5 => 195, 10 => 273, _ => 315 };
                    int fade = age switch { 1 => 23, 5 when multiple => 25, 14 => 27, _ => 26 };
                    pass.Allocate(new Ff7BattlePrimaryQuakeRing(false, center, Ff7BattleQuakeLayer.Light, scale, angle, Step: step, Fade: fade) { Owner = launcher.Owner });
                    break;
                case 20:
                    QuakeFlash(pass, launcher, radius, radius - (radius >> 2));
                    break;
                case 26:
                    QuakeFlash(pass, launcher, -radius - (radius >> 2), radius - (radius >> 3));
                    break;
                case 30:
                    QuakeFlash(pass, launcher, radius >> 1, -radius - (radius >> 3));
                    break;
                case 18 when !multiple:
                case 31 when multiple:
                    pass.Allocate(new Ff7BattlePrimaryQuakeTerrain(launcher.Targets, false, center, multiple ? (radius + 896) / 24 : radius / 6, launcher.Seeds) { Owner = launcher.Owner });
                    break;
            }
            end = multiple ? 31 : 19;
        }
        return age >= end ? null : launcher with { Age = age + 1 };
    }

    private static void QuakeFlash(PrimaryPass pass, Ff7BattlePrimaryQuakeLauncher launcher, int x, int z)
    {
        Ff7BattleBraverPoint position = new(unchecked((short)(launcher.Position.X + x)), 0, unchecked((short)(launcher.Position.Z + z)));
        pass.Allocate(new Ff7BattlePrimaryQuakeRing(launcher.Third, position, Ff7BattleQuakeLayer.Flash, 4096) { Owner = launcher.Owner });
    }

    private static Ff7BattlePrimaryCallback? AdvanceQuakeLight(Ff7BattlePrimaryQuakeRing ring, PrimaryPass pass)
    {
        int age = ring.Age;
        int x;
        int y;
        int z;
        int angle = 0;
        int brightness = 128;
        int end;
        switch (ring.Layer)
        {
            case Ff7BattleQuakeLayer.Flash:
                end = ring.Third ? 0 : 3;
                x = y = z = 4096 - Math.Max(age - 1, 0) * 2048;
                break;
            case Ff7BattleQuakeLayer.Smoke:
                end = 12;
                x = z = ((ring.Scale + age * ring.Step) << 11) / 1450;
                y = 4096 - age * 341;
                break;
            case Ff7BattleQuakeLayer.Light when ring.Third:
                end = 16;
                x = ring.Scale - ring.Step * Math.Max(0, Math.Max(7 - age, age - 9));
                y = 4096;
                z = ring.Scale;
                angle = ring.Angle - age * 64;
                break;
            case Ff7BattleQuakeLayer.Light:
                end = ring.Fade + 8;
                x = z = ring.Scale;
                y = Math.Min(4096, age * ring.Step);
                angle = ring.Angle - age * 32;
                brightness -= Math.Max(0, age - ring.Fade) * 16;
                break;
            default:
                throw new InvalidOperationException("Unexpected FFVII Quake light layer.");
        }
        pass.Emit(new Ff7BattlePrimaryQuakeLayerDraw(ring.Third, ring.Position, ring.Layer, age, x, y, z, angle, ring.Index, brightness));
        return age >= end ? null : ring with { Age = age + 1 };
    }

    private static Ff7BattlePrimaryCallback? AdvanceQuakeTerrain(Ff7BattlePrimaryQuakeTerrain terrain, PrimaryPass pass, Ff7BattlePrimaryContext context)
    {
        int age = terrain.Age;
        bool third = terrain.Third;
        bool multiple = !BitOperations.IsPow2(terrain.Targets);
        int hit = third ? (multiple ? 26 : 24) : (multiple ? 32 : 18);
        int end = third ? hit + 19 : (multiple ? 74 : 24);
        int distance = third ? Math.Min(age, 12) : multiple ? Math.Min(age, 24) : Math.Min(6, Math.Min(age, 24 - age));
        int scale = (distance * terrain.Step << 12) / (third ? 1450 : 1900);
        if (!third)
        {
            scale = Math.Clamp(scale, 0, 4096);
        }
        if (age >= hit && (third || multiple))
        {
            int frame = third ? age - hit : age - 28;
            pass.Emit(new Ff7BattlePrimaryQuakeLayerDraw(third, terrain.Position, Ff7BattleQuakeLayer.Fragments, frame, scale, scale, scale) { Seeds = terrain.Seeds, Multiple = multiple });
        }
        else
        {
            int height = third && age < 12 ? 16 : third && age < 16 ? scale - scale / 4 * (16 - age) : scale;
            pass.Emit(new Ff7BattlePrimaryQuakeLayerDraw(third, terrain.Position, Ff7BattleQuakeLayer.Ground, age, scale, height, scale) { Multiple = multiple });
        }
        if (age == hit)
        {
            pass.ContactMask(terrain.Targets);
        }
        if (third ? age < 12 : multiple && age < 23)
        {
            EmitQuakeStones(terrain, pass, context, multiple);
        }
        return age >= end ? null : terrain with { Age = age + 1 };
    }

    private static void EmitQuakeStones(Ff7BattlePrimaryQuakeTerrain terrain, PrimaryPass pass, Ff7BattlePrimaryContext context, bool multiple)
    {
        int age = terrain.Third ? terrain.Age : terrain.Age + 1;
        int range = (terrain.Age + 1) * terrain.Step >> (terrain.Third ? 1 : 0);
        int first = context.NextCrt() & 3;
        for (int index = 0; index < (multiple ? 4 : 3); index++)
        {
            short x = unchecked((short)(terrain.Position.X + context.NextCrt() % (range * 2) - range));
            short y = unchecked((short)(terrain.Position.Y - context.NextCrt() % (range >> 3)));
            short z = unchecked((short)(terrain.Position.Z + context.NextCrt() % (range * 2) - range));
            int u = ((first + index) & 3) * 32;
            int scale = (multiple ? 2048 : 1024) + (context.NextCrt() & 3) * 1365;
            int velocity = u + age * 2 - 384;
            int gravity = context.NextCrt() % 12 + age + 12;
            pass.Allocate(new Ff7BattlePrimaryQuakeDebris(terrain.Third, new(x, y, z), u + 128, scale, velocity, gravity) { Owner = terrain.Owner });
        }
    }
}
