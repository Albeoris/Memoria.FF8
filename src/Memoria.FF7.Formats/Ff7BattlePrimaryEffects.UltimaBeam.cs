using System.Numerics;

namespace Memoria.FF7.Formats;

public sealed record Ff7BattleUltimaBeamState(Ff7BattleSearchScopeBasis Aim, short Wave = 8, short Core = 8, short Blue = 0, Ff7BattleBillboardBank Bank = Ff7BattleBillboardBank.BigBreath);
public sealed record Ff7BattlePrimaryUltimaBeamController(int Source, ushort Targets, Ff7BattleBraverPoint Origin, Ff7BattleBraverPoint Step, bool BigBreath = false) : Ff7BattlePrimaryCallback;
public enum Ff7BattleUltimaBeamLayer
{
    Rays,
    Charge,
    Light,
    Wave,
    Core,
    Flash,
    Trail,
    Stone,
    Mote
}
public sealed record Ff7BattlePrimaryUltimaBeamLayer(Ff7BattleUltimaBeamLayer Layer, Ff7BattleBraverPoint Position, Ff7BattleBraverPoint? Step = null, int Model = 0, bool BigBreath = false) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryUltimaBeamParticle(Ff7BattleBraverPoint Position, Ff7BattleBraverPoint Velocity, int Frame, short Roll = 0, bool BigBreath = false) : Ff7BattlePrimaryBlastFragment(Position, Velocity, Frame, Roll);
public sealed record Ff7BattlePrimaryUltimaBeamModelDraw(int Model, Ff7BattleBraverPoint Position, Ff7BattleSearchScopeBasis Basis, byte Weight, bool BigBreath = false) : Ff7BattlePrimaryDraw
{
    public Ff7BattleBillboardBank Bank { get; init; } = BigBreath ? Ff7BattleBillboardBank.BigBreath : Ff7BattleBillboardBank.UltimaBeam;
}

public sealed record Ff7BattlePrimaryUltimaBeamSpriteDraw(int Resource, Ff7BattleBraverPoint Position, int Frame, int Scale, byte Brightness = 255, short Roll = 0, bool BigBreath = false, bool Core = false) : Ff7BattlePrimaryDraw
{
    public Ff7BattleBillboardBank Bank { get; init; } = BigBreath ? Ff7BattleBillboardBank.BigBreath : Ff7BattleBillboardBank.UltimaBeam;
}

public sealed record Ff7BattlePrimaryUltimaBeamFlashDraw(byte Blue) : Ff7BattlePrimaryDraw;

public static partial class Ff7BattlePrimaryEffects
{
    private static readonly Ff7BattleSearchScopeBasis UltimaBeamTilt = Ff7BattleEffectMatrix.RotateYxz(new(-1024, 0, 0));

    public static Ff7BattlePrimaryState ScheduleUltimaBeam(Ff7BattlePrimaryState state, int source, ushort targets, Ff7BattlePrimaryContext context, int owner = 0)
    {
        ValidateTargets(targets);
        Func<int, int, Vector3> joint = context.JointPoint ?? throw new InvalidOperationException("FFVII Ultima Beam requires the source and target joints.");
        Ff7BattleBraverPoint origin = Ff7BattleBraverPoint.At(joint(source, 15));
        Ff7BattleBraverPoint end = BeamTargetCenter(targets, joint);
        Ff7BattleSearchScopeBasis aim = BeamAim(origin, end);
        PrimaryPass pass = new(state, context) { StageRed = 0, StageGreen = 0, StageBlue = 0 };
        pass.UltimaBeam = state.UltimaBeam is { } previous ? previous with { Aim = aim, Bank = Ff7BattleBillboardBank.UltimaBeam } : new(aim, Bank: Ff7BattleBillboardBank.UltimaBeam);
        pass.Allocate(new Ff7BattlePrimaryUltimaBeamController(source, targets, origin, BeamStep(aim)) { Owner = owner });
        pass.FadeTo(4096, 16);
        return pass.Finish(state.Tick, preserveReceipts: true);
    }

    public static Ff7BattlePrimaryState ScheduleBigBreath(Ff7BattlePrimaryState state, int source, ushort targets, Ff7BattlePrimaryContext context, int owner = 0)
    {
        ValidateTargets(targets);
        Ff7BattleBraverPoint end = BeamTargetCenter(targets, context.JointPoint ?? throw new InvalidOperationException("FFVII Big Breath requires the original joints."));
        PrimaryPass pass = new(state, context) { StageRed = 0, StageGreen = 0, StageBlue = 0, BigBreath = null };
        // Big Breath holds the target center until the caster's joint is sampled on pass four.
        pass.Allocate(new Ff7BattlePrimaryUltimaBeamController(source, targets, end, new(0, 0, 0), BigBreath: true) { Owner = owner });
        pass.FadeTo(4096, 16);
        return pass.Finish(state.Tick, preserveReceipts: true);
    }

    public static Ff7BattlePrimaryState ScheduleWaveArtillery(Ff7BattlePrimaryState state, int source, ushort targets, Ff7BattlePrimaryContext context, byte selector, int owner = 0)
    {
        ValidateTargets(targets);
        Ff7BattleBillboardBank bank = selector switch
        {
            0x45 => Ff7BattleBillboardBank.DragonCannon,
            0x6D => Ff7BattleBillboardBank.WaveArtillery,
            _ => throw new ArgumentOutOfRangeException(nameof(selector))
        };
        Func<int, int, Vector3> joint = context.JointPoint ?? throw new InvalidOperationException("FFVII Wave Artillery requires the source and target joints.");
        Ff7BattleBraverPoint origin = Ff7BattleBraverPoint.At(joint(source, 8));
        Ff7BattleSearchScopeBasis aim = BeamAim(origin, BeamTargetCenter(targets, joint));
        PrimaryPass pass = new(state, context) { StageRed = 0, StageGreen = 0, StageBlue = 0, BigBreath = new(aim, Bank: bank) };
        pass.Allocate(new Ff7BattlePrimaryUltimaBeamController(source, targets, origin, BeamStep(aim), BigBreath: true) { Owner = owner });
        pass.FadeTo(4096, 16);
        return pass.Finish(state.Tick, preserveReceipts: true);
    }

    private static Ff7BattleBillboardBank BeamBank(PrimaryPass pass, bool breath)
    {
        return breath ? pass.BigBreath?.Bank ?? Ff7BattleBillboardBank.BigBreath : Ff7BattleBillboardBank.UltimaBeam;
    }

    private static Ff7BattleBraverPoint BeamTargetCenter(ushort targets, Func<int, int, Vector3> joint)
    {
        Vector3 center = Vector3.Zero;
        for (int target = 0; target < 10; target++)
        {
            if ((targets & 1 << target) != 0)
            {
                center += Ff7BattleBraverPoint.At(joint(target, 0)).Position;
            }
        }
        return Ff7BattleBraverPoint.At(center / BitOperations.PopCount(targets));
    }

    private static Ff7BattleSearchScopeBasis BeamAim(Ff7BattleBraverPoint origin, Ff7BattleBraverPoint end)
    {
        return Ff7BattleSearchScopeEffect.AimFromDirection(new((short)(end.X - origin.X), (short)(end.Y - origin.Y), (short)(end.Z - origin.Z)));
    }

    private static Ff7BattleBraverPoint BeamStep(Ff7BattleSearchScopeBasis aim)
    {
        return new((short)(aim.Forward.X * 600 >> 12), (short)(aim.Forward.Y * 600 >> 12), (short)(aim.Forward.Z * 600 >> 12));
    }

    private static Ff7BattlePrimaryCallback? ExecuteUltimaBeam(Ff7BattlePrimaryCallback callback, PrimaryPass pass, Ff7BattlePrimaryContext context)
    {
        int age = callback.Age;
        switch (callback)
        {
            case Ff7BattlePrimaryUltimaBeamController controller:
                Ff7BattleBillboardBank bank = BeamBank(pass, controller.BigBreath);
                if (bank == Ff7BattleBillboardBank.BigBreath && age == 4)
                {
                    Ff7BattleBraverPoint origin = Ff7BattleBraverPoint.At(context.JointPoint!(controller.Source, 8));
                    Ff7BattleSearchScopeBasis aim = BeamAim(origin, controller.Origin);
                    pass.BigBreath = new(aim);
                    controller = controller with { Origin = origin, Step = BeamStep(aim) };
                }
                AdvanceUltimaBeamController(controller, pass, context, bank);
                return age == (bank == Ff7BattleBillboardBank.DragonCannon ? 74 : 69) ? null : controller with { Age = age + 1 };
            case Ff7BattlePrimaryUltimaBeamParticle shard:
                byte brightness = ExpandEffectBrightness(Math.Min(8, 20 - age) << 4);
                pass.Emit(new Ff7BattlePrimaryUltimaBeamSpriteDraw(shard.BigBreath ? 13 : 16, shard.Position, shard.Frame, 8192, brightness, shard.Roll, shard.BigBreath) { Bank = BeamBank(pass, shard.BigBreath) });
                return AdvanceBlastFragment(shard, 20);
            case Ff7BattlePrimaryUltimaBeamLayer layer:
                return AdvanceUltimaBeamLayer(layer, pass, context);
            default:
                throw new InvalidDataException("Unknown FFVII Ultima Beam callback.");
        }
    }

    private static void AdvanceUltimaBeamController(Ff7BattlePrimaryUltimaBeamController controller, PrimaryPass pass, Ff7BattlePrimaryContext context, Ff7BattleBillboardBank bank)
    {
        int age = controller.Age;
        int owner = controller.Owner;
        Ff7BattleBraverPoint origin = controller.Origin;
        bool breath = controller.BigBreath;
        if (age == (bank == Ff7BattleBillboardBank.BigBreath ? 4 : 0))
        {
            pass.Allocate(new Ff7BattlePrimaryUltimaBeamLayer(Ff7BattleUltimaBeamLayer.Rays, origin, BigBreath: breath) { Owner = owner });
            pass.Allocate(new Ff7BattlePrimaryUltimaBeamLayer(Ff7BattleUltimaBeamLayer.Charge, origin, BigBreath: breath) { Owner = owner });
            if (!breath)
            {
                pass.Allocate(new Ff7BattlePrimaryUltimaBeamLayer(Ff7BattleUltimaBeamLayer.Light, origin) { Owner = owner });
            }
            pass.PositionedSounds.Add(new(breath ? (ushort)372 : (ushort)395, controller.Source, 64));
        }
        if (!breath && age < 16)
        {
            for (int i = 0; i < 4; i++)
            {
                int angle = context.NextCrt() & 4095;
                Ff7BattleBraverPoint offset = new((short)(WaveCosine(angle) * 2000 >> 12), (short)(Ff7BattleSearchScopeEffect.Sine(angle) * 2000 >> 12), 2000);
                pass.Allocate(new Ff7BattlePrimaryUltimaBeamLayer(Ff7BattleUltimaBeamLayer.Mote, origin, offset) { Owner = owner });
            }
        }
        if (age == 20)
        {
            pass.Allocate(new Ff7BattlePrimaryUltimaBeamLayer(Ff7BattleUltimaBeamLayer.Wave, origin, BigBreath: breath) { Owner = owner });
            pass.Allocate(new Ff7BattlePrimaryUltimaBeamLayer(Ff7BattleUltimaBeamLayer.Core, origin, controller.Step, BigBreath: breath) { Owner = owner });
            pass.PositionedSounds.Add(new(bank == Ff7BattleBillboardBank.BigBreath ? (ushort)356 : (ushort)374, controller.Source, 64));
            pass.Allocate(new Ff7BattlePrimaryUltimaBeamLayer(Ff7BattleUltimaBeamLayer.Flash, origin, BigBreath: breath) { Owner = owner });
        }
        if (age == 54)
        {
            pass.FadeTo(0, 16);
        }
        if (age is >= 37 and <= 43)
        {
            for (int target = 0; target < 10; target++)
            {
                if ((controller.Targets & 1 << target) == 0)
                {
                    continue;
                }
                Ff7BattleBraverPoint point = Ff7BattleBraverPoint.At(context.JointPoint!(target, 0));
                BattleRotationWords rotation = new((short)(context.NextCrt() & 4095), 0, (short)(context.NextCrt() & 4095));
                Ff7BattleBraverPoint velocity = Ff7BattleEffectMatrix.Transform(new(0, breath ? (short)80 : (short)100, 0), Ff7BattleEffectMatrix.RotateYxz(rotation));
                pass.SecondaryCallbacks.Add(new Ff7BattleTimedBillboard(bank, point, breath ? 14 : 17) { Velocity = velocity });
            }
        }
        if (age == 40)
        {
            pass.ContactMask(controller.Targets);
            if (bank != Ff7BattleBillboardBank.BigBreath)
            {
                pass.PositionedSounds.Add(new(250, -1, 64));
            }
        }
        if (age > 20)
        {
            pass.CameraFocusYDelta += (short)(16 - (age & 1) * 32);
        }
    }

    private static Ff7BattlePrimaryUltimaBeamLayer? AdvanceUltimaBeamLayer(Ff7BattlePrimaryUltimaBeamLayer layer, PrimaryPass pass, Ff7BattlePrimaryContext context)
    {
        int age = layer.Age;
        bool breath = layer.BigBreath;
        Ff7BattleBillboardBank bank = BeamBank(pass, breath);
        ref Ff7BattleUltimaBeamState? state = ref (breath ? ref pass.BigBreath : ref pass.UltimaBeam);
        Ff7BattleUltimaBeamState shared = state ?? throw new InvalidDataException("FFVII Ultima Beam lost its shared basis.");
        Ff7BattleBraverPoint position = layer.Position;
        Ff7BattleBraverPoint? step = layer.Step;
        int duration = 20;
        switch (layer.Layer)
        {
            case Ff7BattleUltimaBeamLayer.Rays:
                DrawBeamShell(pass, breath, 6, position, shared.Aim, age * 1500, age * 1500, Ff7BattleStageFade.Alpha((short)(age << 8)));
                break;
            case Ff7BattleUltimaBeamLayer.Charge:
                duration = bank == Ff7BattleBillboardBank.DragonCannon ? 2 : 40;
                int scale = 4096 + ((Ff7BattleSearchScopeEffect.Sine(age * 51) * 128 >> 12) << 7);
                pass.Emit(new Ff7BattlePrimaryUltimaBeamSpriteDraw(breath ? 11 : 14, position, age & 1, scale, BigBreath: breath) { Bank = bank });
                if (breath)
                {
                    break;
                }
                for (int i = 0; i < 2; i++)
                {
                    short roll = (short)((i == 0 ? age : -age) << 8);
                    Ff7BattleSearchScopeBasis turn = Ff7BattleEffectMatrix.RotateYxz(new(0, 0, roll));
                    Ff7BattleSearchScopeBasis rotated = Ff7BattleEffectMatrix.Compose(turn, shared.Aim);
                    pass.Emit(new Ff7BattlePrimaryUltimaBeamModelDraw(12 + i, position, Ff7BattleEffectMatrix.Scale(rotated, scale, scale, scale), Ff7BattleStageFade.Alpha(128)));
                }
                break;
            case Ff7BattleUltimaBeamLayer.Light:
                int extent = 4096 + age * 800;
                pass.Emit(new Ff7BattlePrimaryUltimaBeamModelDraw(7, position, Ff7BattleEffectMatrix.Scale(UltimaBeamTilt, extent, extent, extent), Ff7BattleStageFade.Alpha((short)(age << 8))));
                break;
            case Ff7BattleUltimaBeamLayer.Wave:
                int width = 16384 - age * 300;
                DrawBeamShell(pass, breath, 0, position, shared.Aim, width, age * 900, Ff7BattleStageFade.Alpha((short)(4096 - (shared.Wave << 8))), 2);
                if (age > 12)
                {
                    state = shared with { Wave = (short)(shared.Wave - 1) };
                }
                break;
            case Ff7BattleUltimaBeamLayer.Core:
                DrawBeamShell(pass, breath, 2, position, shared.Aim, 12288, 12288, ExpandEffectBrightness(shared.Core << 4), 3);
                pass.Emit(new Ff7BattlePrimaryUltimaBeamSpriteDraw(breath ? 11 : 14, position, age & 1, 16384, ExpandEffectBrightness((byte)(shared.Core * 20)), BigBreath: breath, Core: true) { Bank = bank });
                position = Ff7BattleEffectMatrix.Add(position, step!);
                SpawnBeamDebris(pass, context, position, shared.Aim, age, layer.Owner, breath);
                if (age > 12)
                {
                    state = shared with { Core = (short)(shared.Core - 1) };
                }
                break;
            case Ff7BattleUltimaBeamLayer.Flash:
                duration = 50;
                byte pulse = (byte)shared.Blue;
                pass.Emit(bank switch
                {
                    Ff7BattleBillboardBank.DragonCannon => new Ff7BattlePrimaryGeyserFlashDraw(pulse, (byte)(pulse >> 1), 0),
                    Ff7BattleBillboardBank.WaveArtillery => new Ff7BattlePrimaryGeyserFlashDraw(pulse, 0, 0),
                    _ => new Ff7BattlePrimaryUltimaBeamFlashDraw(pulse)
                });
                state = shared with { Blue = (short)(shared.Blue + (age < 16 ? 15 : age > 34 ? -15 : 0)) };
                break;
            case Ff7BattleUltimaBeamLayer.Trail:
                if (age > 2)
                {
                    int size = 16384 - age * 400;
                    DrawBeamShell(pass, breath, 5, position, shared.Aim, size, size, Ff7BattleStageFade.Alpha((short)(age * 200)));
                }
                break;
            case Ff7BattleUltimaBeamLayer.Stone:
                Ff7BattleSearchScopeBasis spin = Ff7BattleEffectMatrix.RotateXyz(new(0, 0, (short)(age << 8)));
                int stoneScale = bank == Ff7BattleBillboardBank.DragonCannon ? 5120 : breath ? 12288 : 2048;
                pass.Emit(new Ff7BattlePrimaryUltimaBeamModelDraw(layer.Model, position, Ff7BattleEffectMatrix.Scale(spin, stoneScale, stoneScale, stoneScale), ExpandEffectBrightness(128 - age * 6), breath) { Bank = bank });
                position = position with { Y = (short)(position.Y - 200) };
                break;
            case Ff7BattleUltimaBeamLayer.Mote:
                duration = 10;
                Ff7BattleBraverPoint local = step!;
                pass.Emit(new Ff7BattlePrimaryUltimaBeamSpriteDraw(18, BeamPoint(position, shared.Aim, local), age & 1, 8192));
                step = new((short)(local.X - local.X / 4), (short)(local.Y - local.Y / 4), (short)(local.Z - 200));
                break;
            default:
                throw new InvalidDataException("Unknown FFVII Ultima Beam layer.");
        }
        return age + 1 == duration ? null : layer with { Age = age + 1, Position = position, Step = step };
    }

    private static void DrawBeamShell(PrimaryPass pass, bool breath, int first, Ff7BattleBraverPoint position, Ff7BattleSearchScopeBasis aim, int width, int length, byte weight, int count = 1)
    {
        Ff7BattleSearchScopeBasis basis = Ff7BattleEffectMatrix.Scale(Ff7BattleEffectMatrix.Compose(UltimaBeamTilt, aim), width, length, width);
        for (int model = first; model < first + count; model++)
        {
            Ff7BattleBillboardBank bank = BeamBank(pass, breath);
            int resource = bank == Ff7BattleBillboardBank.DragonCannon && model == 1 ? 5 : model;
            pass.Emit(new Ff7BattlePrimaryUltimaBeamModelDraw(resource, position, basis, weight, breath) { Bank = bank });
        }
    }

    private static Ff7BattleBraverPoint BeamPoint(Ff7BattleBraverPoint origin, Ff7BattleSearchScopeBasis aim, Ff7BattleBraverPoint offset)
    {
        return Ff7BattleEffectMatrix.Add(origin, Ff7BattleEffectMatrix.Transform(offset, aim));
    }

    private static void SpawnBeamDebris(PrimaryPass pass, Ff7BattlePrimaryContext context, Ff7BattleBraverPoint position, Ff7BattleSearchScopeBasis aim, int age, int owner, bool breath)
    {
        Func<int> random = context.NextCrt;
        if (!breath)
        {
            int markAngle = random() & 4095;
            Ff7BattleBraverPoint offset = new((short)(WaveCosine(markAngle) * 1200 >> 12), (short)(Ff7BattleSearchScopeEffect.Sine(markAngle) * 1200 >> 12), 0);
            Ff7BattleHitmarkDefinition definition = context.Hitmarks?[68] ?? throw new InvalidOperationException("FFVII Ultima Beam requires the original hitmark table.");
            pass.SecondaryCallbacks.Add(new Ff7BattleHitmarkOwnerCallback(-1, definition, BeamPoint(position, aim, offset), 0, false));
        }
        if ((age & 1) == 0)
        {
            pass.Allocate(new Ff7BattlePrimaryUltimaBeamLayer(Ff7BattleUltimaBeamLayer.Trail, position, BigBreath: breath) { Owner = owner });
        }
        if (position.Y >= 0)
        {
            return;
        }
        int angle = random() & 4095;
        Ff7BattleBraverPoint velocity = new((short)(WaveCosine(angle) * 120 >> 12), (short)(-random() % 300 - 50), (short)(Ff7BattleSearchScopeEffect.Sine(angle) * 120 >> 12));
        pass.Allocate(new Ff7BattlePrimaryUltimaBeamParticle(position with { Y = 0 }, velocity, random() % 7, BigBreath: breath) { Owner = owner });
        if (age % 3 == 0)
        {
            Ff7BattleBraverPoint stone = new((short)(position.X + random() % 4000 - 2000), 0, (short)(position.Z + random() % 4000 - 2000));
            pass.Allocate(new Ff7BattlePrimaryUltimaBeamLayer(Ff7BattleUltimaBeamLayer.Stone, stone, Model: (breath ? 7 : 8) + (random() & 3), BigBreath: breath) { Owner = owner });
        }
    }
}
