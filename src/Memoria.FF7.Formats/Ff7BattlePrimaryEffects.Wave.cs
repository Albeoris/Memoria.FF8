using System.Numerics;
using System.Text.Json.Serialization;

namespace Memoria.FF7.Formats;

public sealed record Ff7BattleWaveGlobals(Ff7BattleSearchScopeBasis? Basis = null, short CenterStrength = 16, short BeamStrength = 8, short OrbStrength = 8)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Ff7BattleSearchScopeBasis? WaterBasis { get; init; }
}

public enum Ff7BattleSoundRouting : byte
{
    Single,
    DirectChannel,
    PreloadedChannel
}

public sealed record Ff7BattlePrimaryPositionedSound(ushort Sound, int Actor, byte FallbackPan, int Channel = 1, bool RawPan = false, Ff7BattleBraverPoint? Point = null, bool PlayCached = false, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] Ff7BattleSoundRouting Routing = default);
public sealed record Ff7BattlePrimaryWaveController(int Target, Ff7BattleBraverPoint Source, Ff7BattleBraverPoint Destination, short Length, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Water = false) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryWaveOptionalFlash([property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Ff7BattleBraverPoint? Source = null) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryWaveBeam(Ff7BattleBraverPoint Source, short LengthScale, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Water = false) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryWaveOrb(Ff7BattleBraverPoint Source, short Length, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Water = false) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryWaveCenter(Ff7BattleBraverPoint Position, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Water = false) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryWaveRing(Ff7BattleBraverPoint Position, bool Napalm = false, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Water = false, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool HellBomber = false) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryWaveExplosion(Ff7BattleBraverPoint Position, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Water = false) : Ff7BattlePrimaryCallback;
public abstract record Ff7BattlePrimaryBlastFragment(Ff7BattleBraverPoint Position, Ff7BattleBraverPoint Velocity, int Frame, short Roll) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryWaveFragment(Ff7BattleBraverPoint Position, Ff7BattleBraverPoint Velocity, int Frame, short Roll = 0, bool Napalm = false, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Water = false, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool HellBomber = false) : Ff7BattlePrimaryBlastFragment(Position, Velocity, Frame, Roll);
public sealed record Ff7BattlePrimaryWaveMeshDraw(int Model, Ff7BattleBraverPoint Position, Ff7BattleSearchScopeBasis Basis, byte Alpha, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Water = false) : Ff7BattlePrimaryDraw;
public sealed record Ff7BattlePrimaryWaveSpriteDraw(int Resource, Ff7BattleBraverPoint Position, int Frame, int Scale, byte Brightness, short Roll = 0, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Water = false) : Ff7BattlePrimaryDraw;

public static partial class Ff7BattlePrimaryEffects
{
    private static readonly Ff7BattleSearchScopeBasis WaveTurn = Ff7BattleEffectMatrix.RotateXyz(new(-1024, 0, 0));
    private static readonly Ff7BattleSearchScopeBasis WaveIdentity = Ff7BattleEffectMatrix.RotateXyz(default);

    public static Ff7BattlePrimaryState ScheduleWave(Ff7BattlePrimaryState state, int source, ushort targets, int owner = 0)
    {
        ValidateTargets(targets);
        return ScheduleGroup(state with { WaveGlobals = new(state.WaveGlobals.Basis) { WaterBasis = state.WaveGlobals.WaterBasis } }, new(Ff7BattlePrimaryFamily.Wave, targets, 4, Source: source) { Owner = owner });
    }

    public static Ff7BattlePrimaryState ScheduleWaterWave(Ff7BattlePrimaryState state, int source, ushort targets, int owner = 0)
    {
        ValidateTargets(targets);
        return ScheduleGroup(state, new(Ff7BattlePrimaryFamily.WaterWave, targets, 4, Source: source) { Owner = owner });
    }

    private static void InitializeWaveTarget(int source, int target, int owner, PrimaryPass pass, WavePass wave, bool water = false)
    {
        Ff7BattlePrimaryContext context = pass.Context ?? throw new InvalidOperationException("FFVII Wave requires its original actor owners.");
        Func<int, int, Vector3> joint = context.JointPoint ?? throw new InvalidOperationException("FFVII Wave requires original model joint selectors.");
        Ff7BattleBraverPoint origin = Ff7BattleBraverPoint.At(joint(source, water ? 6 : 9));
        Ff7BattleBraverPoint destination = Ff7BattleBraverPoint.At(joint(target, 0));
        Ff7BattleSearchScopeBasis basis = Ff7BattleSearchScopeEffect.CreateState((ushort)(1 << target), origin.Position, destination.Position, 0).Basis;
        wave.Globals = water ? wave.Globals with { WaterBasis = basis } : wave.Globals with { Basis = basis };
        pass.Allocate(new Ff7BattlePrimaryWaveController(target, origin, destination, Length(origin, destination), water) { Owner = owner });
        pass.StageRed = 0;
        pass.StageGreen = 0;
        pass.StageBlue = 0;
        pass.FadeTo(3072, 10);
        pass.PositionedSounds.Add(new(0xFA, source, 0x40));
    }

    private static Ff7BattlePrimaryCallback? ExecuteWave(Ff7BattlePrimaryCallback callback, PrimaryPass pass, WavePass wave)
    {
        switch (callback)
        {
            case Ff7BattlePrimaryWaveController controller:
                if (controller.Age == 0)
                {
                    pass.Allocate(new Ff7BattlePrimaryWaveOptionalFlash(controller.Water ? controller.Source : null) { Owner = controller.Owner });
                    pass.Allocate(new Ff7BattlePrimaryWaveBeam(controller.Source, (short)(controller.Length * 0x1200 / 3000), controller.Water) { Owner = controller.Owner });
                    pass.Allocate(new Ff7BattlePrimaryWaveOrb(controller.Source, controller.Length, controller.Water) { Owner = controller.Owner });
                }
                if (controller.Age is >= 7 and < 14)
                {
                    Func<int> random = WaveRandom(pass);
                    for (int spawn = 0; spawn < 2; spawn++)
                    {
                        Ff7BattleBraverPoint target = controller.Destination;
                        Ff7BattleBraverPoint point = new((short)(target.X + random() % 1200 - 600), (short)(target.Y + random() % 1200 - 600), (short)(target.Z + random() % 1200 - 600));
                        pass.Allocate(new Ff7BattlePrimaryWaveExplosion(point, controller.Water) { Owner = controller.Owner });
                    }
                }
                if (controller.Age == 10)
                {
                    Ff7BattleBraverPoint center = controller.Destination with { Y = 0 };
                    pass.Allocate(new Ff7BattlePrimaryWaveCenter(center, controller.Water) { Owner = controller.Owner });
                    LaunchBlastFragments(pass, center, controller.Target, controller.Owner, napalm: false, water: controller.Water);
                }
                if (controller.Age == 35)
                {
                    pass.Contact(controller.Target);
                }
                if (controller.Age == 44)
                {
                    pass.FadeTo(0, 10);
                    return null;
                }
                return controller with { Age = controller.Age + 1 };
            case Ff7BattlePrimaryWaveOptionalFlash flash:
                if (flash.Source is { } source)
                {
                    int light = Math.Min(4, 10 - flash.Age);
                    pass.Emit(new Ff7BattlePrimaryWaveSpriteDraw(9, source, flash.Age & 1, 12288 - 600 * flash.Age, ExpandEffectBrightness(light << 5), Water: true));
                }
                return flash.Age == 9 ? null : flash with { Age = flash.Age + 1 };
            case Ff7BattlePrimaryWaveBeam beam:
                Ff7BattleSearchScopeBasis aimed = Ff7BattleEffectMatrix.Compose(WaveTurn, wave.Basis(beam.Water));
                int width = 0x2000 - (beam.Age << 9);
                Ff7BattleSearchScopeBasis stretched = Ff7BattleEffectMatrix.Scale(aimed, width, beam.LengthScale * beam.Age / 6, width);
                byte beamAlpha = Ff7BattleStageFade.Alpha((short)(4096 - ((beam.Water ? 8 : wave.Globals.BeamStrength) << 8)));
                pass.Emit(new Ff7BattlePrimaryWaveMeshDraw(1, beam.Source, stretched, beamAlpha, beam.Water));
                pass.Emit(new Ff7BattlePrimaryWaveMeshDraw(2, beam.Source, stretched, beamAlpha, beam.Water));
                if (!beam.Water && beam.Age > 6)
                {
                    wave.Globals = wave.Globals with { BeamStrength = (short)(wave.Globals.BeamStrength - 2) };
                }
                return beam.Age == 9 ? null : beam with { Age = beam.Age + 1 };
            case Ff7BattlePrimaryWaveOrb orb:
                Ff7BattleSearchScopeBasis aim = wave.Basis(orb.Water);
                Ff7BattleBraverPoint offset = Ff7BattleEffectMatrix.Transform(new(0, 0, (short)(orb.Length * orb.Age / 6)), aim);
                Ff7BattleBraverPoint orbPosition = Ff7BattleEffectMatrix.Add(orb.Source, offset);
                Ff7BattleSearchScopeBasis orbBasis = Ff7BattleEffectMatrix.Scale(Ff7BattleEffectMatrix.Compose(WaveTurn, aim), 8192, 8192, 8192);
                byte orbAlpha = ExpandEffectBrightness((orb.Water ? 8 : wave.Globals.OrbStrength) << 4);
                for (int model = 3; model <= 5; model++)
                {
                    pass.Emit(new Ff7BattlePrimaryWaveMeshDraw(model, orbPosition, orbBasis, orbAlpha, orb.Water));
                }
                if (orb.Water)
                {
                    pass.Emit(new Ff7BattlePrimaryWaveSpriteDraw(9, orbPosition, orb.Age & 1, 12288, 255, Water: true));
                }
                else if (orb.Age > 2)
                {
                    wave.Globals = wave.Globals with { OrbStrength = (short)(wave.Globals.OrbStrength - 1) };
                }
                return orb.Age == 9 ? null : orb with { Age = orb.Age + 1 };
            case Ff7BattlePrimaryWaveCenter center:
                int scale = 4096 + center.Age * 300;
                short spin = (short)(center.Age << 6);
                Ff7BattleSearchScopeBasis outer = Ff7BattleEffectMatrix.Scale(Ff7BattleEffectMatrix.RotateXyz(new(0, spin, 0)), scale, scale, scale);
                int strength = center.Water ? 16 : wave.Globals.CenterStrength;
                byte centerAlpha = ExpandEffectBrightness(strength << 3);
                pass.Emit(new Ff7BattlePrimaryWaveMeshDraw(7, center.Position, outer, centerAlpha, center.Water));
                pass.Emit(new Ff7BattlePrimaryWaveMeshDraw(8, center.Position, outer, Ff7BattleStageFade.Alpha((short)(4096 - (strength << 9))), center.Water));
                int innerScale = 2048 + center.Age * 280;
                Ff7BattleSearchScopeBasis inner = Ff7BattleEffectMatrix.Scale(Ff7BattleEffectMatrix.RotateXyz(new(0, (short)-spin, 0)), innerScale, innerScale, innerScale);
                pass.Emit(new Ff7BattlePrimaryWaveMeshDraw(7, center.Position, inner, centerAlpha, center.Water));
                EmitBlastSparks(pass, center.Position, center.Age, napalm: false, water: center.Water);
                if (!center.Water && center.Age > 14)
                {
                    wave.Globals = wave.Globals with { CenterStrength = (short)(wave.Globals.CenterStrength - 1) };
                }
                return center.Age == 29 ? null : center with { Age = center.Age + 1 };
            case Ff7BattlePrimaryWaveRing ring:
                int ringScale = ring.Age * 1500;
                Ff7BattleSearchScopeBasis ringBasis = Ff7BattleEffectMatrix.Scale(WaveIdentity, ringScale, ringScale, ringScale);
                byte alpha = Ff7BattleStageFade.Alpha((short)(ring.Age << 8));
                pass.Emit(ring.Napalm ? new Ff7BattlePrimaryNapalmMeshDraw(ring.HellBomber ? 5 : 6, ring.Position, ringBasis, alpha, ring.HellBomber) : new Ff7BattlePrimaryWaveMeshDraw(6, ring.Position, ringBasis, alpha, ring.Water));
                return ring.Age == 14 ? null : ring with { Age = ring.Age + 1 };
            case Ff7BattlePrimaryWaveExplosion explosion:
                pass.Emit(new Ff7BattlePrimaryWaveSpriteDraw(explosion.Water ? 11 : 13, explosion.Position, explosion.Age, 8192, 255, Water: explosion.Water));
                return explosion.Age == (explosion.Water ? 6 : 15) ? null : explosion with { Age = explosion.Age + 1 };
            case Ff7BattlePrimaryWaveFragment fragment:
                int brightness = fragment.Age < 22 ? 8 : 30 - fragment.Age;
                byte weight = ExpandEffectBrightness(brightness << 4);
                pass.Emit(fragment.Napalm
                    ? new Ff7BattlePrimaryNapalmSpriteDraw(fragment.HellBomber && brightness == 8 ? 11 : 12, fragment.Position, fragment.Frame, 8192, weight, fragment.Roll, fragment.HellBomber)
                    : new Ff7BattlePrimaryWaveSpriteDraw(fragment.Water || brightness == 8 ? 11 : 12, fragment.Position, fragment.Frame, 8192, weight, fragment.Roll, fragment.Water));
                return AdvanceBlastFragment(fragment, 30);
            default:
                throw new NotSupportedException("FFVII Wave callback has no admitted executor.");
        }
    }

    private static void LaunchBlastFragments(PrimaryPass pass, Ff7BattleBraverPoint center, int target, int owner, bool napalm, bool water = false, bool hellBomber = false)
    {
        pass.Allocate(new Ff7BattlePrimaryWaveRing(center with { Y = -300 }, napalm, water, hellBomber) { Owner = owner });
        Func<int> random = WaveRandom(pass);
        for (int spawn = 0; spawn < 20; spawn++)
        {
            Ff7BattleBraverPoint velocity = BlastVelocity(random);
            pass.Allocate(new Ff7BattlePrimaryWaveFragment(center, velocity, random() % 7, Napalm: napalm, Water: water, HellBomber: hellBomber) { Owner = owner });
        }
        pass.PositionedSounds.Add(new(water ? (ushort)356 : (ushort)374, target, 0x40));
    }

    private static Ff7BattleBraverPoint BlastVelocity(Func<int> random, int speed = 250, int variance = 100)
    {
        Ff7BattleBraverPoint lift = new(0, (short)(-speed - variance + 2 * (random() % variance)), 0);
        BattleRotationWords rotation = new((short)(random() % 800 - 400), 0, (short)(random() % 800 - 400));
        return Ff7BattleEffectMatrix.Transform(lift, Ff7BattleEffectMatrix.RotateXyz(rotation));
    }

    private static Ff7BattlePrimaryBlastFragment? AdvanceBlastFragment(Ff7BattlePrimaryBlastFragment fragment, int duration)
    {
        if (fragment.Age + 1 == duration)
        {
            return null;
        }
        (Ff7BattleBraverPoint moved, Ff7BattleBraverPoint velocity) = StepBlastFragment(fragment.Position, fragment.Velocity);
        return fragment with { Age = fragment.Age + 1, Position = moved, Velocity = velocity, Roll = (short)(fragment.Roll + 512) };
    }

    internal static (Ff7BattleBraverPoint Position, Ff7BattleBraverPoint Velocity) StepBlastFragment(Ff7BattleBraverPoint position, Ff7BattleBraverPoint velocity)
    {
        Ff7BattleBraverPoint moved = Ff7BattleEffectMatrix.Add(position, velocity);
        short vy = velocity.Y;
        if (moved.Y > 0)
        {
            moved = moved with { Y = 0 };
            vy = (short)-vy;
        }
        return (moved, velocity with { Y = (short)(vy + 20) });
    }

    private static void EmitBlastSparks(PrimaryPass pass, Ff7BattleBraverPoint center, int age, bool napalm, bool water = false, bool hellBomber = false)
    {
        if (age < 22)
        {
            Func<int> random = WaveRandom(pass);
            int radius = age * 80;
            int count = napalm ? 4 : 6;
            for (int spawn = 0; spawn < count; spawn++)
            {
                int angle = random() & 4095;
                short x = (short)(center.X + (WaveCosine(angle) * radius >> 12));
                short z = (short)(center.Z + (Ff7BattleSearchScopeEffect.Sine(angle) * radius >> 12));
                if (hellBomber)
                {
                    pass.SecondaryCallbacks.Add(new Ff7BattleTimedBillboard(Ff7BattleBillboardBank.HellBomber, new(x, -150, z), 9));
                }
                else if (napalm)
                {
                    pass.SecondaryCallbacks.Add(new Ff7BattleWaveSpark(new(x, -150, z), Napalm: true));
                }
                else if (water)
                {
                    pass.SecondaryCallbacks.Add(new Ff7BattleTimedBillboard(Ff7BattleBillboardBank.WaterWave, new(x, -150, z), 10));
                }
                else
                {
                    pass.Wave.Sparks.Add(new(x, -150, z));
                }
            }
        }
        pass.CameraFocusYDelta = (short)(pass.CameraFocusYDelta + ((age & 1) << 4) - 8);
    }

    private static Func<int> WaveRandom(PrimaryPass pass)
    {
        return pass.Context?.NextCrt ?? throw new InvalidOperationException("FFVII Wave requires its original random owner.");
    }

    private static byte ExpandEffectBrightness(int value)
    {
        return value >= 128 ? (byte)255 : (byte)(value << 1);
    }

    private static int WaveCosine(int angle)
    {
        return (int)(Math.Cos(angle * 0.087890625f * (Math.PI / 180)) * 4096);
    }

    private sealed class WavePass(Ff7BattleWaveGlobals globals)
    {
        public Ff7BattleWaveGlobals Globals = globals;
        public Ff7BattleOutputBuffer<Ff7BattleBraverPoint> Sparks;
        public Ff7BattleSearchScopeBasis Basis(bool water) => (water ? Globals.WaterBasis : Globals.Basis) ?? throw new InvalidDataException("FFVII Wave has no original shared aiming matrix.");
    }
}
