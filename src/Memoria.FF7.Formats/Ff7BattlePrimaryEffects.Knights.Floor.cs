using System.Collections.Immutable;

namespace Memoria.FF7.Formats;

public sealed record Ff7BattlePrimaryKnightsLift(Ff7BattleSummonSpace Space, ImmutableArray<Ff7BattleKnightsActor> Actors) : Ff7BattlePrimaryCallback;
public readonly record struct Ff7BattleKnightsActor(int Slot, short Y, int Radius, short Height, int Angle, bool Visible, bool ShadowSuppressed);
public sealed record Ff7BattlePrimaryKnightsFloorDraw(Ff7BattleSummonSpace Space, int Age, Ff7BattleKnightsDust[] Dust) : Ff7BattlePrimaryDraw;
public readonly record struct Ff7BattleKnightsDust(Ff7BattleParticlePoint Position, Ff7BattleParticlePoint Step, byte Size, int Age);
public sealed record Ff7BattlePrimaryKnightsGateDraw(Ff7BattleSummonSpace Space, int Age) : Ff7BattlePrimaryDraw;

public sealed partial record Ff7BattlePrimaryKnightsController
{
    public Ff7BattleKnightsDust[] Dust { get; init; } = [];
}

public static partial class Ff7BattlePrimaryEffects
{
    private static readonly int[] KnightsFloorProfile = Enumerable.Range(0, 16).Select(ring => SummonEase(ring * 4096 / 15, -1023)).ToArray();

    public static (int Height, int Intensity) KnightsFloorRing(int age, int ring)
    {
        if (ring == 16 || age == 0)
        {
            return (0, 128);
        }
        int phase = age < 10 ? SummonEase(age * 4096 / 10, 767) : (age - 10) * 4096 / 30;
        int depth = age < 10 ? 1000 * phase >> 12 : 1000 + (500 * phase >> 12);
        int start = age < 10 ? 128 + (-32 * phase >> 12) : 96 + (-96 * phase >> 12);
        int end = age < 10 ? 128 + (-96 * phase >> 12) : 32 + (-32 * phase >> 12);
        int profile = KnightsFloorProfile[ring];
        return (depth * (4096 - profile) >> 12, start + ((end - start) * (depth * 4096 / 2500 * profile >> 12) >> 12));
    }

    private static int KnightsFloorSample(int age, int radius)
    {
        int texel = radius / 48;
        int index = texel / 6;
        if (index >= 16)
        {
            return 0;
        }
        int a = KnightsFloorRing(age, index).Height;
        int b = KnightsFloorRing(age, index + 1).Height;
        return a + ((b - a) * (texel % 6 * 4096 / 6) >> 12);
    }

    private static Ff7BattlePrimaryKnightsController TickKnightsFloor(Ff7BattlePrimaryKnightsController controller, PrimaryPass pass)
    {
        int age = controller.Age - 15;
        if (age == 0)
        {
            StartKnightsLift(controller, pass);
        }
        if (age is >= 10 and < 68)
        {
            pass.Emit(new Ff7BattlePrimaryKnightsGateDraw(controller.Space, age - 10));
        }
        if (age >= 45)
        {
            return controller;
        }
        var random = pass.Context!.NextCrt;
        Span<Ff7BattleKnightsDust> dust = stackalloc Ff7BattleKnightsDust[70];
        int count = 0;
        foreach (var piece in controller.Dust)
        {
            if (piece.Age >= 9)
            {
                continue;
            }
            var p = piece.Position;
            var step = piece.Step;
            Ff7BattleParticlePoint next = new((short)(p.X + step.X), (short)(p.Y + step.Y), (short)(p.Z + step.Z));
            Ff7BattleParticlePoint slowed = new((short)(step.X * 3328 >> 12), (short)(step.Y * 3328 >> 12), (short)(step.Z * 3328 >> 12));
            dust[count++] = new(next, slowed, piece.Size, piece.Age + 1);
        }
        int rate = age < 10 ? 1792 : (4096 - (age - 10) * 4096 / 30) * 1792 >> 12;
        for (; rate >= 256; rate -= 256)
        {
            byte size = (byte)(1 + (random() & 1));
            int angle = random() & 2047;
            int radius = 4608 * (2048 + (SummonEase(random() & 4095, 511) >> 1)) >> 12;
            int x = radius * Ff7BattleSearchScopeEffect.Sine(angle) >> 12;
            int z = radius * Ff7BattleSearchScopeEffect.Sine(angle + 1024) >> 12;
            var point = new Ff7BattleParticlePoint((short)x, (short)KnightsFloorSample(age, radius), (short)z);
            dust[count++] = new(point, new((short)(x >> 6), (short)(-200 - random() % 100), (short)(z >> 6)), size, 0);
        }
        var active = dust[..count].ToArray();
        pass.Emit(new Ff7BattlePrimaryKnightsFloorDraw(controller.Space, age, active));
        return controller with { Dust = age == 44 ? [] : active };
    }

    private static void StartKnightsLift(Ff7BattlePrimaryKnightsController controller, PrimaryPass pass)
    {
        var context = pass.Context!;
        var root = context.ActorRoot ?? throw new InvalidOperationException("FFVII Knights requires current actor positions.");
        var point = context.JointPoint ?? throw new InvalidOperationException("FFVII Knights requires target joint positions.");
        var actors = ImmutableArray.CreateBuilder<Ff7BattleKnightsActor>();
        ushort models = context.ModelMask ?? controller.Targets;
        for (int group = 0; group < 2; group++)
        {
            int mask = group == 0 ? controller.Targets : models & ~controller.Targets;
            for (int slot = 0; slot < 10; slot++)
            {
                if ((mask & (1 << slot)) == 0 || slot == 3 || (group == 1 && slot < 4))
                {
                    continue;
                }
                var position = root(slot);
                var leader = -1;
                for (int i = 0; slot >= 4 && i < actors.Count; i++)
                {
                    if (actors[i].Slot < 4)
                    {
                        continue;
                    }
                    var previous = root(actors[i].Slot);
                    if (previous.X == position.X && previous.Z == position.Z)
                    {
                        leader = i;
                        break;
                    }
                }
                if (group == 1 && leader < 0)
                {
                    continue;
                }
                int angle = context.NextCrt() & 4095;
                short height = (short)(position.Y - point(slot, 0).Y);
                if (leader >= 0)
                {
                    angle = actors[leader].Angle;
                    height = actors[leader].Height;
                }
                var model = pass.ReadActorModel(slot);
                int dz = (int)position.Z - controller.Space.TargetZ;
                int radius = (int)Math.Sqrt(position.X * position.X + (double)dz * dz) / 48;
                actors.Add(new(slot, (short)position.Y, radius, height, angle, model.Visible, model.ShadowSuppressed));
            }
        }
        pass.Allocate(new Ff7BattlePrimaryKnightsLift(controller.Space, actors.ToImmutable()) { Owner = controller.Owner });
    }

    private static Ff7BattlePrimaryKnightsLift? ExecuteKnightsLift(Ff7BattlePrimaryKnightsLift lift, PrimaryPass pass)
    {
        int age = lift.Age;
        if (age == 1025)
        {
            pass.Allocate(new Ff7BattlePrimaryKnightsShatter(lift.Space) { Owner = lift.Owner });
        }
        ushort visible = 0;
        foreach (var actor in lift.Actors)
        {
            int slot = actor.Slot;
            if (age >= 1099)
            {
                var restored = pass.ReadActorModel(slot) with { Visible = actor.Visible, ShadowSuppressed = actor.ShadowSuppressed };
                pass.WriteActorModel(new(slot, restored, WorldY: actor.Y));
            }
            else if (age == 1024)
            {
                pass.WriteActorModel(new(slot, pass.ReadActorModel(slot) with { Visible = false }, WorldY: actor.Height));
            }
            else if (age < 69)
            {
                int t = Math.Max(0, age - 39);
                int y = actor.Y + KnightsFloorSample(Math.Min(age, 38), actor.Radius) + 25 * t * (t + 1);
                var modifiers = age == 39 ? pass.ReadActorModel(slot) with { ShadowSuppressed = true } : null;
                pass.WriteActorModel(new(slot, modifiers, WorldY: (short)Math.Min(y, 25000)));
            }
            else if (age < 1024)
            {
                int y = actor.Height + (50 * Ff7BattleSearchScopeEffect.Sine(actor.Angle + (age - 69) * 128) >> 12);
                pass.WriteActorModel(new(slot, WorldY: (short)y));
                if (actor.Visible)
                {
                    visible |= (ushort)(1 << slot);
                }
            }
        }
        if (visible != 0)
        {
            pass.SceneActorMask = visible;
        }
        return age >= 1099 ? null : lift with { Age = age + 1 };
    }
}
