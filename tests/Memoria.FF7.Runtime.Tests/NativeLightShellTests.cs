using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

internal static class NativeLightShellTests
{
    public static void Run()
    {
        VerifyTimeline();
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        if (!string.IsNullOrWhiteSpace(root))
        {
            NativeSceneEffectTests.CheckInstalled(Ff7Installation.Discover(root), 0x00, 392, 20, Age, [(179, 0x26A), (636, 0x26A), (712, 0x26A)], sourcePan: true);
        }
    }

    private static int? Age(Ff7BattlePrimaryState state) => state.Slots.OfType<Ff7BattlePrimaryLightShellController>().FirstOrDefault()?.Age - 1;

    private static void VerifyTimeline()
    {
        int random = 0;
        Ff7BattlePrimaryContext context = new((_, _, _) => throw new InvalidOperationException(), _ => throw new InvalidOperationException(), _ => throw new InvalidOperationException(), () => ++random * 97 & 32767)
        {
            JointPoint = (actor, joint) => (actor, joint) switch
            {
                (4, 8) => new(-1100, -680, 1100),
                (0, 0) => new(425, -825, -721),
                (1, 0) => new(-320, -960, -1350),
                _ => throw new InvalidOperationException()
            }
        };
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.ScheduleLightShell(new(), 4, 3, owner: 7);
        int draws = 0;
        for (int tick = 0; tick <= 43; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            Check(state.HasOwner(7) == (tick < 43), $"Light Shell changed its owner lifetime on pass {tick}.");
            int mask = tick == 20 ? 1 : tick == 24 ? 2 : 0;
            Check(state.ImpactTargets == mask, $"Light Shell changed its target order on pass {tick}.");
            Check(mask == 0 ? state.PositionedSounds.Count == 0 : state.PositionedSounds is [{ Sound: 393, Channel: 1 } cue] && cue.Actor == mask - 1, $"Light Shell changed its impact sound on pass {tick}.");
            Ff7BattlePrimaryLightShellDraw[] batch = state.Draws.Cast<Ff7BattlePrimaryLightShellDraw>().ToArray();
            draws += batch.Length;
            if (tick == 0)
            {
                Check(batch.Select(draw => draw.Resource).SequenceEqual(Enumerable.Range(1, 13)), "Light Shell changed the eleven trail positions.");
                Check(batch[0].Position == new Ff7BattleBraverPoint(-1100, -680, 1100) && batch[1].Position == new Ff7BattleBraverPoint(-916, -566, 916) && batch[12].Position == new Ff7BattleBraverPoint(733, 453, -733), "Light Shell changed the signed trail coordinates.");
            }
            if (tick == 1)
            {
                Check(batch[1].Scale == 10240 && batch[2].Scale == 4096, "Light Shell lost its oscillating star.");
            }
            if (tick == 19)
            {
                Check(batch[0].Position == new Ff7BattleBraverPoint(344, -813, -629), "Light Shell changed its travel step.");
                Check(batch.Single(draw => draw.Resource == 15) is { Frame: 0, Scale: 8192 } spark && spark.Position == new Ff7BattleBraverPoint(-278, -1431, -1230), "Light Shell changed its spark dispersion.");
                state = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(state))!;
            }
            if (tick == 29)
            {
                Check(batch.Any(draw => draw is { Resource: 0, Scale: 11296, Frame: 9 } && draw.Position == new Ff7BattleBraverPoint(425, -825, -721)), "Light Shell lost the expanding flash after restoration.");
            }
        }
        Check(random == 162 && draws == 874, $"Light Shell consumed {random} random numbers and submitted {draws} draws.");
    }

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidOperationException(message);
        }
    }
}
