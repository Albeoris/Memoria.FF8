using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

internal static class NativeStardustMarchTests
{
    public static void Run()
    {
        VerifyTimeline();
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        if (!string.IsNullOrWhiteSpace(root))
        {
            Ff7Installation installation = Ff7Installation.Discover(root);
            NativeSceneEffectTests.CheckInstalled(installation, 0x20, 305, 70, Age, [(884, 0x353), (907, 0x353)], sourcePan: true, checkResult: battle => battle.LastHit is { AttackId: 0x353, Damage.Missed: true } && battle.Actors[0].Actor is { HitPoints: 9999, Statuses: 0 });
        }
    }

    private static int? Age(Ff7BattlePrimaryState state) => state.Slots.OfType<Ff7BattlePrimaryStardustMarchController>().FirstOrDefault()?.Age - 1;

    private static void VerifyTimeline()
    {
        int calls = 0;
        Ff7BattlePrimaryContext context = new((_, _, _) => throw new InvalidOperationException(), _ => throw new InvalidOperationException(), _ => throw new InvalidOperationException(), () => ++calls * 97 & 32767);
        Ff7BattlePrimaryState Schedule(Ff7BattlePrimaryState previous) => Ff7BattlePrimaryEffects.ScheduleStardustMarch(previous, 3, new(-1100, -680, 1100), new(355, 0, -580), owner: 6);
        Ff7BattlePrimaryState state = Schedule(new());
        int[] counts = new int[25];
        for (int tick = 0; tick <= 98; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            Check(state.ImpactTargets == (tick == 70 ? 3 : 0), $"Stardust March changed its contact at {tick}.");
            Check(state.PositionedSounds.Count == 0 && state.SecondaryCallbacks.Count == 0, "Stardust March created unexpected secondary effects.");
            if (tick < 79)
            {
                Check(state.StageTransparency == 4096, "Stardust March did not hold the dark stage.");
            }
            Ff7BattlePrimaryGeyserFlashDraw? flash = state.Draws.OfType<Ff7BattlePrimaryGeyserFlashDraw>().SingleOrDefault();
            int shade = tick == 13 ? 128 : 255 - 17 * (tick - 14);
            Check(tick is >= 13 and <= 28 ? flash is not null && flash.Red == shade && flash.Green == shade && flash.Blue == shade : flash is null, $"Stardust March changed its flash at {tick}.");
            Ff7BattlePrimaryStardustMarchDraw[] batch = state.Draws.OfType<Ff7BattlePrimaryStardustMarchDraw>().ToArray();
            foreach (Ff7BattlePrimaryStardustMarchDraw draw in batch)
            {
                counts[draw.Resource]++;
            }
            if (tick == 0)
            {
                Check(batch is [{ Resource: 20, Frame: 0, Scale: 12288, Position: { X: -1100, Y: -680, Z: 1100 } }], "Stardust March changed the source.");
            }
            if (tick == 15)
            {
                Check(batch is [{ Resource: 20, Frame: 0, Scale: 10396, Position.Y: -2180 }, { Resource: 21, Scale: 2048 }, { Resource: 1, Weight: 0 }, { Resource: 11, Weight: 0 }, { Resource: 0, Weight: 0 }, { Resource: 23, Frame: 4 }, { Resource: 24, Frame: 7 }, ..], "Stardust March changed launch order.");
                Check(batch[5].Basis?.Right == new Ff7BattleBraverPoint(-5292, 1292, 6110) && batch[5].Basis?.Up == new Ff7BattleBraverPoint(2838, 5557, 1280), $"Stardust March changed its beam projection {batch[5].Basis}.");
            }
            if (tick == 16)
            {
                Check(batch[0] is { Resource: 20, Frame: 1, Weight: 240 } && batch[4] is { Resource: 0, Weight: 31 }, "Stardust March changed its source animation.");
                Check(batch[^2] is { Resource: 22, Position: { X: -966, Y: -2093, Z: 970 } } && batch[^1] is { Resource: 17, Position: { X: -969, Y: -2023, Z: 1071 } }, $"Stardust March changed its projectile steps {batch[^2].Position} and {batch[^1].Position}.");
                state = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(state))!;
            }
            if (tick == 28)
            {
                Check(batch.Any(draw => draw is { Resource: 18, Position: { X: 734, Y: 0, Z: 694 } }), "Stardust March missed its first floor impact.");
            }
        }
        Check(state.StageTransparency == 0 && !state.HasCallbacks && state.StardustMarchFrame == 1, "Stardust March left an active callback or lost its frame.");
        Check(calls == 206 && counts.Sum() == 1703 && counts[18] == 340 && counts[20] == 30 && counts[21] == 16 && counts[22] == 375 && counts[23] == 275 && counts[24] == 275, $"Stardust March consumed {calls} draws and submitted {string.Join(',', counts)}.");
        state = Ff7BattlePrimaryEffects.Advance(Schedule(state), context);
        Check(state.Draws is [Ff7BattlePrimaryStardustMarchDraw { Resource: 20, Frame: 1 }], "Stardust March reset its source frame.");
    }

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidOperationException(message);
        }
    }
}
