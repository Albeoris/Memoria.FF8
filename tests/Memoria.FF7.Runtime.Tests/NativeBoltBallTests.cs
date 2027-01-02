using System.Numerics;
using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

internal static class NativeBoltBallTests
{
    public static void Run()
    {
        CheckSequence();
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        if (string.IsNullOrWhiteSpace(root))
        {
            Console.WriteLine("SKIP installed FFVII Bolt Ball. MEMORIA_FF7_GAME_DIR is unset.");
            return;
        }
        (int FormationId, ushort AttackId)[] attacks = [(192, 0x27E), (196, 0x27E), (281, 0x39F), (282, 0x39F), (284, 0x39F), (287, 0x39F), (988, 0x39F)];
        NativeSceneEffectTests.CheckInstalled(Ff7Installation.Discover(root), 0x73, null, 23, Age, attacks, prepare: PrepareWeapon);
    }

    internal static void PrepareWeapon(Ff7BattleSnapshot snapshot)
    {
        Ff7BattleActorState enemy = snapshot.Actors[1];
        if (enemy.Actor.HitPoints == 0)
        {
            snapshot.Actors[1] = enemy with { Actor = enemy.Actor with { HitPoints = enemy.Actor.MaxHitPoints } };
        }
    }

    private static int? Age(Ff7BattlePrimaryState state)
    {
        return state.Slots.OfType<Ff7BattlePrimaryBoltBallCharge>().SingleOrDefault()?.Age - 1
            ?? state.Slots.OfType<Ff7BattlePrimaryGravityController>().SingleOrDefault(callback => callback.BoltBall)?.Age + 14
            ?? state.Slots.OfType<Ff7BattlePrimaryGravityParticle>().SingleOrDefault(callback => callback.BoltBall && callback.Layer == Ff7BattleGravityLayer.Lightning)?.Age + 22;
    }

    private static void CheckSequence()
    {
        int sampled = 0;
        Vector3 Joint(int slot, int selector)
        {
            Check(sampled++ < 2 ? slot == 0 && selector == 8 : slot == 4 && selector == 0, "Bolt Ball changed its joint selection.");
            return slot == 0 ? new(-500, -200, 6200) : new(500, -300, 7400);
        }
        Ff7BattlePrimaryContext context = new((_, _, _) => throw new InvalidOperationException(), _ => default, _ => 99, () => throw new InvalidOperationException(), JointPoint: Joint)
        {
            BaseCollisionRadius = _ => 510
        };
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.ScheduleBoltBall(new(), 0, 0x10, 5);
        int[] counts = new int[6];
        for (int tick = 0; tick <= 68; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            Check(state.HasCallbacks == (tick < 68) && state.ImpactTargets == (tick == 23 ? 0x10 : 0), "Bolt Ball changed contact or retirement.");
            int sound = tick switch { 0 => 319, 15 => 80, 23 => 75, _ => -1 };
            if (sound < 0)
            {
                Check(state.PositionedSounds.Count == 0, "Bolt Ball repeated an effect sound.");
            }
            else
            {
                Ff7BattleBraverPoint expected = tick == 23 ? new(500, -300, 7400) : new(-500, -200, 6200);
                Check(state.PositionedSounds.Single() is { Point: { } point } cue && point == expected && cue.Sound == sound, "Bolt Ball changed its point sound.");
            }
            foreach (Ff7BattlePrimaryGravityDraw draw in state.Draws.Cast<Ff7BattlePrimaryGravityDraw>())
            {
                Check(draw.BoltBall && draw.Owner == 5 && draw.Radius == (draw.Layer == Ff7BattleGravityLayer.Trail ? 0 : 510), "Bolt Ball changed its resource bank or depth bias.");
                counts[(int)draw.Layer] += draw.Layer == Ff7BattleGravityLayer.Ring ? 16 : 1;
                if (tick == 15 && draw.Layer == Ff7BattleGravityLayer.Trail)
                {
                    Check(draw.Position == new Ff7BattleBraverPoint(-375, -212, 6350) && draw.Scale == 3328, "Bolt Ball changed the first trail sample.");
                }
                if (tick == 24 && draw.Layer == Ff7BattleGravityLayer.Ring && draw.Index == 0)
                {
                    Check(draw.RingPoint(draw.RingBasis(), 0) == new Ff7BattleBraverPoint(446, 192, 7466), "Bolt Ball changed the first ring spin.");
                }
                if (tick == 62 && draw.Layer == Ff7BattleGravityLayer.Orb)
                {
                    Check(draw.Scale == 308 && draw.Brightness == 255, "Bolt Ball changed its closing orb.");
                }
            }
            if (tick is 8 or 18 or 28)
            {
                state = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(state))!;
            }
        }
        Check(sampled == 6 && counts.SequenceEqual([40, 40, 800, 45, 0, 20]), "Bolt Ball changed native packet counts.");
        Ff7BattlePrimaryState normal = Ff7BattlePrimaryEffects.ScheduleGreaterDemi(new(), 0, 0x10, false);
        normal = Ff7BattlePrimaryEffects.Advance(normal, context with { JointPoint = (_, _) => Vector3.Zero });
        string json = JsonSerializer.Serialize(normal);
        Check(!json.Contains("BoltBall", StringComparison.Ordinal) && JsonSerializer.Deserialize<Ff7BattlePrimaryState>(json)!.Draws.Single() is Ff7BattlePrimaryGravityDraw { BoltBall: false }, "Original Demi state changed its sprite bank.");
    }

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidOperationException(message);
        }
    }
}
