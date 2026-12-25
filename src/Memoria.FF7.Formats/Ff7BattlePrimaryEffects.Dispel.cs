using System.Collections.Immutable;
using System.Numerics;

namespace Memoria.FF7.Formats;

public enum Ff7BattleDispelPart
{
    BarrierLight,
    BarrierShards,
    Crystal,
    CrystalShards,
    CrystalLight,
    Emitter,
    Satellite,
    Flash
}

public sealed record Ff7BattleDispelAnchor(Ff7BattleBraverPoint Position, int Radius, short Yaw);
public sealed record Ff7BattlePrimaryDispelController(int Target, Ff7BattleDispelAnchor Anchor, ImmutableArray<ushort> Spins) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryDispelLayer(Ff7BattleDispelPart Part, Ff7BattleDispelAnchor Anchor, int Start = 0) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryDispelDraw(Ff7BattleDispelPart Part, Ff7BattleBraverPoint Position, Ff7BattleSearchScopeBasis? Basis, int Scale, int Frame, byte Weight, ImmutableArray<ushort> Spins) : Ff7BattlePrimaryDraw;

public static partial class Ff7BattlePrimaryEffects
{
    public const int BarrierShards = 64;

    public static Ff7BattlePrimaryState ScheduleDispel(Ff7BattlePrimaryState state, ushort targets, Ff7BattlePrimaryFamily family, int owner = 0)
    {
        ValidateTargets(targets);
        int step = family switch
        {
            Ff7BattlePrimaryFamily.DeBarrier => 3,
            Ff7BattlePrimaryFamily.DeSpell => 6,
            _ => throw new ArgumentOutOfRangeException(nameof(family))
        };
        PrimaryPass pass = new(state, null);
        pass.Allocate(new Ff7BattlePrimaryResourceRelease { Owner = owner });
        pass.Allocate(new Ff7BattlePrimaryTargetGroup(family, targets, step) { Owner = owner });
        return pass.Finish(state.Tick, preserveReceipts: true);
    }

    private static void InitializeDispelTarget(Ff7BattlePrimaryTargetGroup group, int target, PrimaryPass pass, Ff7BattlePrimaryContext context)
    {
        Func<int, int, Vector3> joint = context.JointPoint ?? throw new InvalidOperationException("FFVII dispelling requires the selected actor joints.");
        Ff7BattleBraverPoint position = Ff7BattleBraverPoint.At(joint(target, 0));
        bool barrier = group.Family == Ff7BattlePrimaryFamily.DeBarrier;
        int radius = Math.Min(context.UnscaledRadius(target) + 224, barrier ? 1900 : 1266);
        Ff7BattleDispelAnchor anchor = new(position, radius, barrier ? context.ActorRotation(target).Y : (short)0);
        if (barrier)
        {
            pass.Allocate(new Ff7BattlePrimaryDispelLayer(Ff7BattleDispelPart.BarrierLight, anchor) { Owner = group.Owner });
            // The initializer consumes the entire set before the next primary slot runs.
            ImmutableArray<ushort>.Builder spins = ImmutableArray.CreateBuilder<ushort>(BarrierShards);
            for (int face = 0; face < BarrierShards; face++)
            {
                spins.Add((ushort)context.NextCrt());
            }
            pass.Allocate(new Ff7BattlePrimaryDispelController(target, anchor, spins.MoveToImmutable()) { Owner = group.Owner });
        }
        else
        {
            pass.Allocate(new Ff7BattlePrimaryDispelController(target, anchor, []) { Owner = group.Owner });
            pass.Allocate(new Ff7BattlePrimaryDispelLayer(Ff7BattleDispelPart.CrystalLight, anchor) { Owner = group.Owner });
            pass.Allocate(new Ff7BattlePrimaryDispelLayer(Ff7BattleDispelPart.Emitter, anchor) { Owner = group.Owner });
        }
        pass.PositionedSounds.Add(new((ushort)(barrier ? 127 : 134), -1, 64, Point: position));
    }

    private static Ff7BattlePrimaryCallback? ExecuteDispel(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        if (callback is Ff7BattlePrimaryDispelController controller)
        {
            return AdvanceDispelController(controller, pass);
        }

        Ff7BattlePrimaryDispelLayer layer = (Ff7BattlePrimaryDispelLayer)callback;
        Ff7BattleDispelAnchor anchor = layer.Anchor;
        int age = layer.Age;
        int last;
        switch (layer.Part)
        {
            case Ff7BattleDispelPart.BarrierLight:
                Ff7BattleBraverPoint flash = DispelPosition(anchor, DispelYaw(anchor.Yaw), anchor.Radius + 250);
                int size = (Math.Min(anchor.Radius, 1266) << 12) / 375;
                pass.Emit(new Ff7BattlePrimaryDispelDraw(layer.Part, flash, null, age is 0 or 3 ? size >> 1 : size, age, 255, []));
                if (age == 1)
                {
                    pass.Allocate(new Ff7BattlePrimaryDispelLayer(Ff7BattleDispelPart.Flash, anchor, 1) { Owner = layer.Owner });
                }
                last = 3;
                break;
            case Ff7BattleDispelPart.CrystalLight:
                Ff7BattleBraverPoint light = DispelPosition(anchor, DispelFacing(anchor, pass), anchor.Radius);
                int fade = Math.Max(0, Math.Max(8 - age, age - 43)) << 9;
                pass.Emit(new Ff7BattlePrimaryDispelDraw(layer.Part, light, null, (500 << 12) / 675, age, Ff7BattleStageFade.Alpha((short)fade), []));
                last = 51;
                break;
            case Ff7BattleDispelPart.Emitter:
                if (age is >= 12 and <= 24 && (age & 3) == 0)
                {
                    pass.Allocate(new Ff7BattlePrimaryDispelLayer(Ff7BattleDispelPart.Satellite, anchor, age) { Owner = layer.Owner });
                }
                last = 24;
                break;
            case Ff7BattleDispelPart.Satellite:
                last = 50 - layer.Start;
                int turn = Math.Max(0, age + 17 - last);
                short angle = (short)(((layer.Start - 12) << 8) + turn * 128);
                Ff7BattleSearchScopeBasis spin = Ff7BattleEffectMatrix.RotateXyz(new(0, 0, angle));
                Ff7BattleBraverPoint offset = Ff7BattleEffectMatrix.Transform(new(0, (short)(-375 - turn * 62), (short)-anchor.Radius), spin);
                Ff7BattleSearchScopeBasis facing = DispelFacing(anchor, pass);
                Ff7BattleBraverPoint position = Ff7BattleEffectMatrix.Add(anchor.Position, Ff7BattleEffectMatrix.Transform(offset, facing));
                byte weight = (byte)Math.Min(255, Math.Min(age, last - age) << 5);
                pass.Emit(new Ff7BattlePrimaryDispelDraw(layer.Part, position, Ff7BattleEffectMatrix.Compose(spin, facing), (500 << 12) / 1900, age, weight, []));
                break;
            case Ff7BattleDispelPart.Flash:
                int intensity = 65535 - age * (65535 / layer.Start);
                if (intensity <= 0)
                {
                    return null;
                }
                pass.Emit(new Ff7BattlePrimaryDispelDraw(layer.Part, anchor.Position, null, 0, age, (byte)(intensity >> 8), []));
                return layer with { Age = age + 1 };
            default:
                throw new InvalidDataException("Unknown FFVII dispel layer.");
        }
        return age >= last ? null : layer with { Age = age + 1 };
    }

    private static Ff7BattlePrimaryCallback? AdvanceDispelController(Ff7BattlePrimaryDispelController controller, PrimaryPass pass)
    {
        Ff7BattleDispelAnchor anchor = controller.Anchor;
        int age = controller.Age;
        bool barrier = controller.Spins.Length != 0;
        if (barrier)
        {
            Ff7BattleSearchScopeBasis yaw = DispelYaw(anchor.Yaw);
            Ff7BattleBraverPoint position = DispelPosition(anchor, yaw, anchor.Radius);
            pass.Emit(new Ff7BattlePrimaryDispelDraw(Ff7BattleDispelPart.BarrierShards, position, yaw, (Math.Min(anchor.Radius, 1266) << 12) / 500, age, 255, controller.Spins));
        }
        else
        {
            Ff7BattleSearchScopeBasis facing = DispelFacing(anchor, pass);
            Ff7BattleBraverPoint position = DispelPosition(anchor, facing, anchor.Radius);
            Ff7BattleSearchScopeBasis basis = Ff7BattleEffectMatrix.Compose(DispelYaw((short)(age * 48)), facing);
            if (age < 33)
            {
                pass.Emit(new Ff7BattlePrimaryDispelDraw(Ff7BattleDispelPart.Crystal, position, basis, 1024, age, (byte)Math.Min(255, age << 5), []));
            }
            else
            {
                int brightness = Math.Clamp(128 - (age - 37) * 10, 0, 128);
                pass.Emit(new Ff7BattlePrimaryDispelDraw(Ff7BattleDispelPart.CrystalShards, position, basis, 1024, age - 33, (byte)Math.Min(255, brightness * 2), []));
            }
            if (age == 31)
            {
                pass.Allocate(new Ff7BattlePrimaryDispelLayer(Ff7BattleDispelPart.Flash, anchor, 4) { Owner = controller.Owner });
            }
        }
        if (age == (barrier ? 22 : 44))
        {
            pass.Contact(controller.Target);
        }
        return age >= (barrier ? 30 : 53) ? null : controller with { Age = age + 1 };
    }

    private static Ff7BattleSearchScopeBasis DispelYaw(short angle) => Ff7BattleEffectMatrix.RotateXyz(new(0, angle, 0));

    private static Ff7BattleBraverPoint DispelPosition(Ff7BattleDispelAnchor anchor, Ff7BattleSearchScopeBasis basis, int radius)
    {
        return Ff7BattleEffectMatrix.Add(anchor.Position, Ff7BattleEffectMatrix.Transform(new(0, 0, (short)-radius), basis));
    }

    private static Ff7BattleSearchScopeBasis DispelFacing(Ff7BattleDispelAnchor anchor, PrimaryPass pass)
    {
        SceneCameraPlacement camera = pass.Context?.ScriptCamera?.Invoke() ?? throw new InvalidOperationException("FFVII DeSpell requires the current camera script output.");
        Ff7BattleBraverPoint direction = Ff7BattleSearchScopeEffect.Normalize((camera.Position - anchor.Position.Position) with { Y = 0 });
        int cross = -direction.X;
        int magnitude = (int)Math.Sqrt((cross * cross >> 12) * 4096);
        int angle = (int)(Math.Atan2(magnitude, -direction.Z) * 2048 / Math.PI);
        int axis = Ff7BattleSearchScopeEffect.Normalize(new(0, cross, 0)).Y;
        int sine = axis * Ff7BattleSearchScopeEffect.Sine(angle) >> 12;
        int cosine = Ff7BattleSearchScopeEffect.Sine(angle + 1024);
        int square = axis * axis >> 12;
        int vertical = square + ((4096 - square) * cosine >> 12);
        return new(new((short)cosine, 0, (short)-sine), new(0, (short)vertical, 0), new((short)sine, 0, (short)cosine));
    }
}
