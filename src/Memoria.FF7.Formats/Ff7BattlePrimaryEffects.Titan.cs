using System.Collections.Immutable;
using System.Numerics;

namespace Memoria.FF7.Formats;

public readonly record struct Ff7BattleTitanFragment(byte Speed, byte X, byte Y, byte Z);
public readonly record struct Ff7BattleTitanActor(int Slot, Ff7BattleBraverPoint Position, BattleRotationWords Rotation, BattleRotationWords? SavedRotation);
public sealed record Ff7BattlePrimaryTitanController(Ff7BattleSummonSpace Space, ushort Targets, ImmutableArray<Ff7BattleTitanFragment> Fragments, ImmutableArray<Ff7BattleTitanActor> Actors) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryTitanParticle(Ff7BattleSummonSpace Space, int Resource, int Index, int Scale, int Pitch = 0, int X = 0, int Z = 0, BattleRotationWords Rotation = default, BattleRotationWords Spin = default) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryTitanDraw(Ff7BattleSummonSpace Space, int Resource, int Frame, ImmutableArray<Ff7BattleTitanFragment> Fragments, Ff7BattlePrimaryTitanParticle? Particle = null) : Ff7BattlePrimaryDraw
{
    public static Matrix4x4 Rotation(BattleRotationWords angles, int scale = 4096) => Ff7BattleEffectMatrix.ScaledYxzMatrix(angles, scale);
}

public static partial class Ff7BattlePrimaryEffects
{
    public static ImmutableArray<Ff7BattleTitanFragment> PrepareTitan(Func<int> next)
    {
        ImmutableArray<Ff7BattleTitanFragment>.Builder fragments = ImmutableArray.CreateBuilder<Ff7BattleTitanFragment>(375);
        for (int i = 0; i < fragments.Capacity; i++)
        {
            byte speed = i < 171 ? (byte)0 : (byte)(next() % 190 + 10);
            fragments.Add(new(speed, (byte)next(), (byte)next(), (byte)next()));
        }
        return fragments.MoveToImmutable();
    }

    public static Ff7BattlePrimaryState ScheduleTitan(Ff7BattlePrimaryState state, int targetZ, int yaw, ushort targets, ImmutableArray<Ff7BattleTitanFragment> fragments, int owner = 0)
    {
        if (fragments.Length != 375)
        {
            throw new InvalidDataException("FFVII Titan requires two complete terrain fragment banks.");
        }
        PrimaryPass pass = new(state, null);
        pass.Allocate(new Ff7BattlePrimaryTitanController(new(targetZ, yaw), targets, fragments, []) { Owner = owner });
        return pass.Finish(state.Tick, preserveReceipts: true);
    }

    public static int TitanShake(int age) => age switch
    {
        >= 4 and < 14 or >= 74 and < 109 => (age & 1) == 0 ? -10 : 10,
        >= 164 and < 181 => ((age & 1) == 0 ? -1 : 1) * (100 - (age - 164) * 6),
        _ => 0
    };

    private static Ff7BattlePrimaryCallback? ExecuteTitan(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        int age = callback.Age;
        if (callback is Ff7BattlePrimaryTitanParticle particle)
        {
            int length = particle.Resource switch
            {
                1 => 8,
                2 => 16,
                3 => 15,
                _ => throw new InvalidDataException("Unrecognized Titan particle.")
            };
            if (age >= length)
            {
                return null;
            }
            pass.Emit(new Ff7BattlePrimaryTitanDraw(particle.Space, particle.Resource, age, [], particle));
            return particle with { Age = age + 1 };
        }

        Ff7BattlePrimaryTitanController controller = (Ff7BattlePrimaryTitanController)callback;
        Ff7BattlePrimaryContext context = pass.Context!;
        Ff7BattleSummonSpace space = controller.Space;
        Func<int> random = context.NextCrt;
        if (age == 0)
        {
            controller = controller with { Actors = TitanActors(controller.Targets, context, pass) };
        }
        if (age is >= 99 and <= 164)
        {
            MoveTitanActors(controller, pass);
        }
        if (age is >= 3 and <= 78 or >= 98 and <= 179)
        {
            pass.Emit(new Ff7BattlePrimaryTitanDraw(space, 0, age, controller.Fragments));
        }
        if (age is >= 19 and < 60)
        {
            for (int i = 0; i < 5; i++)
            {
                int radius = 500 + random() % 1500;
                int angle = random() & 4095;
                int x = radius * Ff7BattleSearchScopeEffect.Sine(angle) >> 12;
                int z = radius * WaveCosine(angle) >> 12;
                pass.Allocate(new Ff7BattlePrimaryTitanParticle(space, 1, -1, 12288 + random() % 20480, X: x, Z: z) { Owner = controller.Owner });
            }
        }
        if (age is >= 99 and < 163)
        {
            for (int i = 0; i < 2; i++)
            {
                int vertex = random() % 108;
                BattleRotationWords rotation = new((byte)random(), (byte)random(), (byte)random());
                BattleRotationWords spin = new((short)(random() & 15), (short)(random() & 15), (short)(random() & 15));
                pass.Allocate(new Ff7BattlePrimaryTitanParticle(space, 3, vertex, 1024 + random() % 3072, TitanPitch(age), Rotation: rotation, Spin: spin) { Owner = controller.Owner });
            }
            if (age == 99)
            {
                for (int i = 0; i < 30; i++)
                {
                    pass.Allocate(new Ff7BattlePrimaryTitanParticle(space, 1, random() % 32, 8192 + (random() & 4095)) { Owner = controller.Owner });
                }
            }
        }
        if (age is >= 164 and < 170)
        {
            for (int i = 0; i < 10; i++)
            {
                int vertex = random() % 32;
                int x = random() % 600 - 300;
                int z = random() % 600 - 300;
                int scale = 10240 + random() % 10240;
                pass.Allocate(new Ff7BattlePrimaryTitanParticle(space, 2, vertex, scale, -512 - (random() & 511), x, z) { Owner = controller.Owner });
            }
        }
        return age == 204 ? null : controller with { Age = age + 1 };
    }

    public static int TitanPitch(int age)
    {
        int time = Math.Clamp(age - 99, 0, 65);
        int fall = Math.Max(time - 30, 0);
        return -Math.Min(10, time) * 176 / 10 - 3 * fall * fall / 2;
    }

    private static ImmutableArray<Ff7BattleTitanActor> TitanActors(ushort targets, Ff7BattlePrimaryContext context, PrimaryPass pass)
    {
        ImmutableArray<Ff7BattleTitanActor>.Builder actors = ImmutableArray.CreateBuilder<Ff7BattleTitanActor>(6);
        for (int slot = 4; slot < 10; slot++)
        {
            if (((context.ModelMask ?? targets) & (1 << slot)) == 0)
            {
                continue;
            }
            Ff7BattleBraverPoint point = Ff7BattleBraverPoint.At(context.ActorRoot!(slot));
            BattleRotationWords? saved = pass.ReadActorModel(slot).WorldRotation;
            actors.Add(new(slot, point, saved ?? context.ActorRotation(slot), saved));
        }
        // Co-located parts of a multi-model enemy share the turn even when only one is selected.
        for (int i = actors.Count - 1; i >= 0; i--)
        {
            Ff7BattleTitanActor actor = actors[i];
            if (actors.All(candidate => (targets & (1 << candidate.Slot)) == 0 || candidate.Position.X != actor.Position.X || candidate.Position.Z != actor.Position.Z))
            {
                actors.RemoveAt(i);
            }
        }
        return actors.ToImmutable();
    }

    private static void MoveTitanActors(Ff7BattlePrimaryTitanController controller, PrimaryPass pass)
    {
        Ff7BattleSummonSpace space = controller.Space;
        int pitch = TitanPitch(controller.Age + 1);
        Ff7BattleSearchScopeBasis basis = Ff7BattleEffectMatrix.RotateXyz(new((short)pitch, 0, 0));
        foreach (Ff7BattleTitanActor actor in controller.Actors)
        {
            Ff7BattleActorModelModifiers model = pass.ReadActorModel(actor.Slot);
            Ff7BattleBraverPoint start = actor.Position;
            if (controller.Age == 164)
            {
                pass.WriteActorModel(new(actor.Slot, model with { WorldRotation = actor.SavedRotation }, WorldX: start.X, WorldY: start.Y, WorldZ: start.Z));
                continue;
            }
            int z = (start.Z - space.TargetZ) * space.Sign - 5000 + Math.Max(0, controller.Age - 129) * 100;
            BattleRotationWords rotation = actor.Rotation with { X = (short)-pitch };
            model = model with { WorldRotation = rotation };
            if (z >= 0)
            {
                pass.WriteActorModel(new(actor.Slot, model));
                continue;
            }
            Ff7BattleBraverPoint transformed = Ff7BattleEffectMatrix.Transform(new((short)(start.X * space.Sign), start.Y, (short)z), basis);
            Ff7BattleParticlePoint position = space.World(transformed.X, transformed.Y, transformed.Z + 5000);
            pass.WriteActorModel(new(actor.Slot, model, WorldX: position.X, WorldY: position.Y, WorldZ: position.Z));
        }
    }
}
