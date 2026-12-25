using System.Numerics;
using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

internal static class NativeSandgunTests
{
    public static void Run()
    {
        VerifyTimeline(1);
        VerifyTimeline(3);
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        if (!string.IsNullOrWhiteSpace(root))
        {
            Ff7Installation installation = Ff7Installation.Discover(root);
            NativeSceneEffectTests.CheckInstalled(installation, 5, 108, 10, Age, [(122, 0x21A)], sourcePan: true, checkResult: battle => (battle.Actors[0].Actor.Statuses & Ff7NativeBattleActionResolver.Darkness) != 0);
            NativeSceneEffectTests.CheckInstalled(installation, 5, 108, 10, Age, [(493, 0x1E0)], sourcePan: true);
        }
    }

    private static int? Age(Ff7BattlePrimaryState state) => state.Slots.OfType<Ff7BattlePrimarySandgunController>().FirstOrDefault()?.Age - 1;

    private static void VerifyTimeline(ushort targets)
    {
        int random = 0;
        int samples = 0;
        Vector3 Joint(int actor, int joint) => (actor, joint) switch
        {
            (4, 8) => new(-1100, -680, 1100),
            (0, 0 or 10) => new(425, -825, -721),
            (1, 0 or 10) => new(-320, -960, -1350),
            _ => throw new InvalidOperationException()
        };
        Vector3 Point(int slot, int bone, Vector3 offset)
        {
            Check(bone == 22 && offset == Vector3.Zero, "Sandgun changed its primary target selector.");
            samples++;
            return Joint(slot, 0);
        }
        Ff7BattlePrimaryContext context = new(Point, _ => throw new InvalidOperationException(), _ => throw new InvalidOperationException(), () => ++random * 97 & 32767)
        {
            JointPoint = Joint,
            JointSelector = (slot, index) => slot == 0 && index == 0 ? 22 : throw new InvalidOperationException()
        };
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.ScheduleSandgun(new(), 4, targets, 0, owner: 7);
        int count = BitOperations.PopCount(targets);
        int end = count == 1 ? 29 : 33;
        int quads = 0;
        int sparks = 0;
        for (int tick = 0; tick <= end; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            Check(state.HasOwner(7) == (tick < end), $"Sandgun changed its owner lifetime on pass {tick}.");
            int mask = tick == 10 ? 1 : tick == 14 && count == 2 ? 2 : 0;
            Check(state.ImpactTargets == mask, $"Sandgun changed its contact order on pass {tick}.");
            Ff7BattlePrimarySandgunDraw[] batch = state.Draws.Cast<Ff7BattlePrimarySandgunDraw>().ToArray();
            sparks += batch.Count(draw => draw.Resource == 1);
            foreach (Ff7BattlePrimarySandgunDraw layer in batch.Where(draw => draw.Resource == 2))
            {
                quads += layer.Segments.Count(segment => segment.Remaining != 0);
            }
            if (tick == 0)
            {
                Check(batch is [{ Resource: 0, Frame: 0 }] && batch[0].Position == new Ff7BattleBraverPoint(-843, -680, 794) && batch[0].Basis?.Right == new Ff7BattleBraverPoint(3948, 0, -4707), "Sandgun changed its muzzle pose or submitted strands too early.");
            }
            if (tick == 2)
            {
                Ff7BattleSandgunSegment last = batch.Single(draw => draw.Resource == 2).Segments[^1];
                Check(last.Start == new Ff7BattleParticlePoint(-717, -703, 643) && last.End == new Ff7BattleParticlePoint(-760, -726, 438), $"Sandgun changed the second trail step {last}.");
                state = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(state))!;
            }
            if (tick == 11 && count == 1)
            {
                Check(batch.Single(draw => draw.Resource == 1).Position == new Ff7BattleBraverPoint(-8, -1161, -960), "Sandgun changed the first impact after restoration.");
            }
            if (tick == 23 && count == 1)
            {
                Ff7BattleSandgunSegment last = batch.Single().Segments[^1];
                Check(last is { Remaining: 1 } && last.End == new Ff7BattleParticlePoint(531, -910, -620), $"Sandgun changed the final ribbon {last}.");
            }
        }
        Check(state.Sandgun is { Direction: -1, Segments.Count: 0 } && quads == count * 1280 && sparks == count * 32 && random == count * 22 && samples == count * 4, $"Sandgun consumed {random} draws, sampled {samples} impact points, submitted {quads} quads and {sparks} sprites.");
    }

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidOperationException(message);
        }
    }
}
