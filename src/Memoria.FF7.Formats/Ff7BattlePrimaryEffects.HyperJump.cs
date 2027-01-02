using System.Collections.Immutable;
using System.Text.Json.Serialization;

namespace Memoria.FF7.Formats;

public sealed record Ff7BattlePrimaryHyperJumpController(int Source, ushort Targets, ImmutableArray<Ff7BattleFragmentMotion> Fragments, Ff7BattleBraverPoint? Anchor = null) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryHyperJumpModel(int Resource, Ff7BattleBraverPoint Position, int Index = 0, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] ImmutableArray<Ff7BattleFragmentMotion> Fragments = default) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryHyperJumpBurst(Ff7BattleBraverPoint Position, ImmutableArray<Ff7BattleFragmentMotion> Fragments) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryHyperJumpModelDraw(int Resource, Ff7BattleBraverPoint Position, Ff7BattleSearchScopeBasis Basis, int Phase, byte Weight) : Ff7BattlePrimaryDraw;
public sealed record Ff7BattlePrimaryHyperJumpBurstDraw(Ff7BattleBraverPoint Position, ImmutableArray<Ff7BattleFragmentMotion> Fragments, Ff7BattleSearchScopeBasis Rotation) : Ff7BattlePrimaryDraw;

public static partial class Ff7BattlePrimaryEffects
{
    public static Ff7BattlePrimaryState ScheduleHyperJump(Ff7BattlePrimaryState state, int source, ushort targets, Func<int> random, int owner = 0)
    {
        ValidateTargets(targets);
        var parts = ImmutableArray.CreateBuilder<Ff7BattleFragmentMotion>(176);
        for (int i = 0; i < parts.Capacity; i++)
        {
            int speed = random() % 200;
            int angle = random() & 4095;
            Ff7BattleParticlePoint step = CidParticleStep(angle, speed, -100 - random() % 100);
            parts.Add(new(default, new(step.Z, step.Y, step.X)));
        }
        PrimaryPass pass = new(state, null);
        pass.Allocate(new Ff7BattlePrimaryHyperJumpController(source, targets, parts.MoveToImmutable()) { Owner = owner });
        return pass.Finish(state.Tick, preserveReceipts: true);
    }

    private static Ff7BattlePrimaryCallback? ExecuteHyperJump(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        int age = callback.Age;
        switch (callback)
        {
            case Ff7BattlePrimaryHyperJumpController controller:
                return AdvanceHyperJump(controller, pass);
            case Ff7BattlePrimaryHyperJumpModel model:
                return AdvanceHyperJumpModel(model, pass);
            case Ff7BattlePrimaryHyperJumpBurst burst:
                var spin = Ff7BattleEffectMatrix.RotateXyz(new((short)(age * 256), 0, 0));
                pass.Emit(new Ff7BattlePrimaryHyperJumpBurstDraw(burst.Position, burst.Fragments, spin));
                return age == 19 ? null : burst with { Age = age + 1, Fragments = AdvanceFragmentMotion(burst.Fragments, bounce: true) };
            default:
                throw new InvalidDataException("Unknown FFVII Hyper Jump callback.");
        }
    }

    private static Ff7BattleBraverPoint HyperJumpJoint(PrimaryPass pass, int source, int selector)
    {
        var joint = pass.Context!.JointPoint ?? throw new InvalidOperationException("FFVII Hyper Jump requires actor joints.");
        return Ff7BattleBraverPoint.At(joint(source, selector));
    }

    private static Ff7BattlePrimaryHyperJumpController? AdvanceHyperJump(Ff7BattlePrimaryHyperJumpController controller, PrimaryPass pass)
    {
        int age = controller.Age;
        int source = controller.Source;
        int owner = controller.Owner;
        switch (age)
        {
            case 28:
                pass.PositionedSounds.Add(new(48, source, 0));
                break;
            case 53:
                controller = controller with { Anchor = HyperJumpJoint(pass, source, 0) };
                break;
            case 54:
                pass.Allocate(new Ff7BattlePrimaryHyperJumpModel(0, controller.Anchor!, source) { Owner = owner });
                pass.PositionedSounds.Add(new(212, source, 0));
                break;
            case 60:
                var origin = HyperJumpJoint(pass, source, 0) with { Y = 0 };
                pass.Allocate(new Ff7BattlePrimaryHyperJumpModel(3, origin) { Owner = owner });
                pass.Allocate(new Ff7BattlePrimaryCidJumpSprite(true, true, new(origin.X, origin.Y, origin.Z)) { Owner = owner });
                for (int i = 0; i < 8; i++)
                {
                    pass.Allocate(new Ff7BattlePrimaryHyperJumpModel(1, origin, i) { Owner = owner });
                }
                pass.Allocate(new Ff7BattlePrimaryHyperJumpModel(5, origin, Fragments: controller.Fragments) { Owner = owner });
                controller = controller with { Anchor = origin, Fragments = [] };
                pass.PositionedSounds.Add(new(152, source, 0));
                break;
            case 80:
                pass.ContactMask(controller.Targets);
                pass.PositionedSounds.Add(new(250, source, 0));
                break;
            case 99:
                pass.ReleaseSound(48, 15);
                pass.ReleaseSound(212, 15);
                pass.ReleaseSound(152, 15);
                pass.ReleaseSound(250, 15);
                return null;
        }
        if (age is >= 60 and < 80)
        {
            var ground = controller.Anchor!;
            if (age is 60 or 62 or 64)
            {
                short y = age switch { 60 => -600, 62 => -400, _ => -800 };
                pass.Allocate(new Ff7BattlePrimaryHyperJumpModel(4, ground with { Y = y }) { Owner = owner });
            }
            Func<int> random = pass.Context!.NextCrt;
            for (int i = 0; i < 3; i++)
            {
                LaunchCidJumpSpark(pass, new(ground.X, ground.Y, ground.Z), random() & 4095, 300, -random() % 100, true);
            }
        }
        return controller with { Age = age + 1 };
    }

    private static Ff7BattlePrimaryHyperJumpModel? AdvanceHyperJumpModel(Ff7BattlePrimaryHyperJumpModel model, PrimaryPass pass)
    {
        int age = model.Age;
        var position = model.Position;
        switch (model.Resource)
        {
            case 0:
                var current = HyperJumpJoint(pass, model.Index, 0);
                var direction = new Ff7BattleBraverPoint((short)(current.X - position.X), (short)(current.Y - position.Y), (short)(current.Z - position.Z));
                var aim = Ff7BattleSearchScopeEffect.AimFromDirection(direction);
                var tilt = Ff7BattleEffectMatrix.RotateYxz(new(1024, 0, 0));
                var force = Ff7BattleEffectMatrix.Scale(Ff7BattleEffectMatrix.Compose(tilt, aim), 8192, 8192, 8192);
                pass.Emit(new Ff7BattlePrimaryHyperJumpModelDraw(0, HyperJumpJoint(pass, model.Index, 7), force, age, 255));
                return age == 5 ? null : model with { Position = current, Age = age + 1 };
            case 1:
                int band = model.Index / 4;
                int wave = (Ff7BattleSearchScopeEffect.Sine(age * 512) * 64 >> 12) * (2 * band - 1);
                var ray = Ff7BattleEffectMatrix.RotateYxz(new((short)(512 + band * 256 + wave), (short)(model.Index * 1024 + age * 256), 0));
                var basis = Ff7BattleEffectMatrix.Scale(ray, 6000, 1000 + Math.Min(age, 20) * 120, 24576);
                pass.Emit(new Ff7BattlePrimaryHyperJumpModelDraw(1, position, basis, age, Ff7BattleStageFade.Alpha((short)(Math.Max(0, age - 20) * 200))));
                return age == 39 ? null : model with { Age = age + 1 };
            case 3 or 4:
                int radius = age * 1200;
                var ring = Ff7BattleEffectMatrix.Scale(Ff7BattleEffectMatrix.RotateXyz(default), radius, radius, radius);
                pass.Emit(new Ff7BattlePrimaryHyperJumpModelDraw(model.Resource, position, ring, age, Ff7BattleStageFade.Alpha((short)(age * 200))));
                break;
            case 5:
                int scale = 8192 + age * 200;
                var dome = Ff7BattleEffectMatrix.Scale(Ff7BattleEffectMatrix.RotateYxz(default), scale, scale, scale);
                pass.Emit(new Ff7BattlePrimaryHyperJumpModelDraw(5, position, dome, age, 255));
                pass.Emit(new Ff7BattlePrimaryHyperJumpModelDraw(6, position, dome, age, 255));
                pass.Emit(new Ff7BattlePrimaryHyperJumpModelDraw(2, position, dome, age, 255));
                if (age == 19)
                {
                    pass.Allocate(new Ff7BattlePrimaryHyperJumpBurst(position, model.Fragments) { Owner = model.Owner });
                    pass.PositionedSounds.Add(new(152, 0, 0));
                }
                break;
            default:
                throw new InvalidDataException("Unknown FFVII Hyper Jump model.");
        }
        return age == 19 ? null : model with { Age = age + 1 };
    }
}
