using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

internal static class NativeAtomicRayTests
{
    public static void Run()
    {
        VerifyTimeline(1);
        VerifyTimeline(3);
        VerifyTimeline(7);
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        if (!string.IsNullOrWhiteSpace(root))
        {
            Ff7Installation installation = Ff7Installation.Discover(root);
            NativeSceneEffectTests.CheckInstalled(installation, 0x28, 207, 90, Age, [(810, 0x2FF), (965, 0x2FF), (966, 0x2FF)], sourcePan: true, restoreWhen: battle => battle.PrimaryEffects is { } primary && Age(primary) == 29);
        }
    }

    private static int? Age(Ff7BattlePrimaryState state) => state.Slots.OfType<Ff7BattlePrimaryAtomicRayController>().FirstOrDefault()?.Age - 1;

    private static void VerifyTimeline(ushort targets)
    {
        int calls = 0;
        Ff7BattlePrimaryContext context = new((_, _, _) => throw new InvalidOperationException(), _ => throw new InvalidOperationException(), _ => throw new InvalidOperationException(), () => ++calls * 97 & 32767)
        {
            JointPoint = (actor, selector) => (actor, selector) switch
            {
                (4, 0) => new(-1100, -680, 1100),
                (0, 0) => new(425, -825, -721),
                (1, 0) => new(-300, -625, 380),
                (2, 0) => new(-400, -560, -490),
                _ => throw new InvalidOperationException()
            }
        };
        int count = System.Numerics.BitOperations.PopCount(targets);
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.ScheduleAtomicRay(new(), 4, targets, owner: 7);
        int[] counts = new int[26];
        for (int tick = 0; tick <= 116; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            int target = (tick - 90) / 4;
            int hit = tick >= 90 && (tick - 90) % 4 == 0 && target < count ? 1 << target : 0;
            Check(state.ImpactTargets == hit && state.HasOwner(7) == (tick < 104 + count * 4), $"Atomic Ray changed its contact or lifetime at {tick}.");
            Check(hit == 0 ? state.PositionedSounds.Count == 0 : state.PositionedSounds.Single() is { Sound: 250 } sound && sound.Actor == target, $"Atomic Ray changed its sound at {tick}.");
            Ff7BattlePrimaryAtomicRayDraw[] batch = state.Draws.Cast<Ff7BattlePrimaryAtomicRayDraw>().ToArray();
            foreach (Ff7BattlePrimaryAtomicRayDraw draw in batch)
            {
                counts[draw.Resource]++;
            }
            if (tick == 29)
            {
                state = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(state))!;
            }
            if (tick == 30)
            {
                Ff7BattlePrimaryAtomicRayDraw ray = batch.Single(draw => draw.Resource == 19);
                Check(count switch
                {
                    3 => ray is { Position: { X: 299, Y: -779, Z: -508 }, Basis.Right: { X: 756, Y: 8054, Z: -1282 } },
                    2 => ray is { Position: { X: 290, Y: -909, Z: -492 }, Basis.Right: { X: -1254, Y: 7810, Z: 2128 } },
                    _ => ray is { Position: { X: 257, Y: -1032, Z: -437 }, Basis.Right: { X: -2208, Y: 6940, Z: 3748 } }
                }, $"Atomic Ray changed its launch {ray}.");
            }
            if (tick == 34 && count == 2)
            {
                Ff7BattlePrimaryAtomicRayDraw[] beams = batch.Where(draw => draw.Resource == 19).ToArray();
                Check(beams is [{ Position.X: 290, Basis.Up.X: 435 }, { Position.X: -206, Basis.Up.X: 425 }] && beams[0].Basis!.Right == beams[1].Basis!.Right, "Atomic Ray lost its shared orientation or per-beam length.");
            }
            if (tick == 50 && count == 1)
            {
                Ff7BattlePrimaryAtomicRayDraw orbit = batch.First(draw => draw.Resource == 20);
                Check(orbit is { Scale: 7168, Position: { X: -48, Y: -352, Z: -1159 } }, $"Atomic Ray changed its orbit {orbit}.");
            }
            if (tick == 51 && count == 1)
            {
                Check(batch.Any(draw => draw is { Resource: 21, Position: { X: 514, Y: -639, Z: -438 } }), "Atomic Ray changed its first hitmark.");
            }
        }

        Check(calls == count * 173 && !state.HasCallbacks && state.StageTransparency == 0, $"Atomic Ray changed the final stage or consumed {calls} CRT draws.");
        Check(state.AtomicRay is { } shared && shared.CoreFrame == count * 3 && shared.FloorFade == count * 7 && shared.CoreFade == count * 7, "Atomic Ray lost its shared counters.");
        Check(counts.Sum() == count * 2404 && counts[7] == count * 224 && counts[18] == count * 272 && counts[21] + counts[24] == count * 348 && counts[24] == (count == 3 ? 12 : 0) && counts[25] == count * 112, $"Atomic Ray emitted {string.Join(',', counts)}.");
    }

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidOperationException(message);
        }
    }
}
